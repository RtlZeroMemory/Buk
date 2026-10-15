// What this file is:
// Actual final-bound HIR body product parity tests.
// What it does:
// Compares retained lowering and current recommit with independently empty retained
// and ordinary owners, including final unsafe reads, shifted coordinates and refusal.
// Why and how:
// Binding is independently fresh on every request. Complete HIR fingerprints and
// actual verifier outcomes remain controlling; counters establish which work ran.
namespace Buk.Tests

open System
open System.Threading
open Buk.Base
open Buk.Semantics
open Xunit

[<Trait("Slice", "hir"); Trait("Category", "HirBodyReuse")>]
type HirBodyReuseTests() =
    static let bindWithContext context source =
        let queries = QueryExecutor(retained = true)
        queries.BeginRequest()

        let reuse: BodyReuseInputs =
            { Queries = queries
              Cancellation = CancellationToken.None
              Package = "hir-products"
              Environment = "hir-products" }

        try
            Assert.Equal(0L, queries.Statistics().CacheHits)

            Helpers.parse source
            |> Binding.bindPackageModuleObserving (fun _ _ -> ()) (Some reuse) reuse.Package None context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
        finally
            queries.Release()

    static let bind source =
        bindWithContext (Helpers.semanticContext ()) source

    static let actual earlier =
        bind (
            "module Main; func Earlier(): i32 { "
            + earlier
            + " return 0; } func Add(value: i32): i32 { let other = value + 1; return other; } export func Main(): i32 { let local = 40; return Add(local) + 1; }"
        )

    static let inputs queries cancellation =
        { Queries = queries
          Cancellation = cancellation
          Package = "hir-products"
          Environment = "hir-products" }

    static let lower (queries: QueryExecutor) program =
        queries.ResetStatistics()
        queries.BeginRequest()
        let builtins = Helpers.builtins program.Module.Context

        let hir =
            Hir.lowerWithReuse (Some(inputs queries CancellationToken.None)) builtins program

        Assert.Equal(StructuralFingerprint.ofValue (Hir.lower program), StructuralFingerprint.ofValue hir)
        Hir.verify builtins hir |> Helpers.get |> ignore
        queries.RetainCurrent()
        hir

    static let count (queries: QueryExecutor) name =
        queries.Counters() |> Map.ofList |> Map.tryFind name |> Option.defaultValue 0L

    [<Fact>]
    member _.``final bound lowering products replay complete actual bodies``() =
        let queries = QueryExecutor(measure = true, retained = true)

        try
            let before = actual ""
            let first = lower queries before
            Assert.Equal(int64 first.Bodies.Length, count queries "hir-bodies-lowered")
            Assert.Equal(0L, count queries "hir-bodies-lower-replayed")
            let second = lower queries (actual "")
            Assert.Equal(StructuralFingerprint.ofValue first, StructuralFingerprint.ofValue second)
            Assert.Equal(0L, count queries "hir-bodies-lowered")
            Assert.Equal(int64 second.Bodies.Length, count queries "hir-bodies-lower-replayed")
            Assert.Equal(0L, count queries "hir-bodies-lower-refused")
        finally
            queries.Release()

    [<Fact>]
    member _.``earlier private edits recommit later bodies with exact coordinates and declarations``() =
        let queries = QueryExecutor(measure = true, retained = true)

        try
            lower queries (actual "") |> ignore
            let after = actual "let first = 1; let second = 2; _ = first + second;"
            let reused = lower queries after
            let fresh = QueryExecutor(measure = true, retained = true)

            try
                let independent = lower fresh after
                Assert.Equal(StructuralFingerprint.ofValue independent, StructuralFingerprint.ofValue reused)
                Assert.Equal(0L, count fresh "hir-bodies-lower-replayed")
                Assert.Equal(1L, count queries "hir-bodies-lowered")
                Assert.Equal(2L, count queries "hir-bodies-lower-replayed")
            finally
                fresh.Release()
        finally
            queries.Release()

    [<Theory>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``ordinary and unretained inputs create no HIR body records`` supplyInputs =
        let queries = QueryExecutor(measure = true)
        queries.BeginRequest()
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            Helpers.parse "module Main; export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        Assert.Empty(program.Module.Modules.SourceBodies)

        let reuse =
            if supplyInputs then
                Some(inputs queries CancellationToken.None)
            else
                None

        let hir = Hir.lowerWithReuse reuse builtins program
        Assert.Empty(hir.SourceCoordinates.Own)
        Assert.Equal(StructuralFingerprint.ofValue (Hir.lower program), StructuralFingerprint.ofValue hir)
        Assert.Empty(queries.Records())
        Assert.Empty(queries.Counters())
        Assert.Equal(0L, queries.Statistics().Evaluations)
        Assert.Equal(0, queries.Statistics().CacheEntries)
        Hir.verify builtins hir |> Helpers.get |> ignore
        queries.Release()

    [<Fact>]
    member _.``unsupported source origins lower through the same fresh owner without retaining``() =
        let queries = QueryExecutor(measure = true, retained = true)
        let program = actual ""

        let program =
            { program with
                Module =
                    { program.Module with
                        Modules =
                            { program.Module.Modules with
                                SourceBodies = Map.empty } } }

        try
            lower queries program |> ignore
            Assert.Equal(3L, count queries "hir-bodies-lower-refused")
            Assert.Equal(0, queries.Statistics().CacheEntries)
            lower queries program |> ignore
            Assert.Equal(3L, count queries "hir-bodies-lowered")
            Assert.Equal(0L, count queries "hir-bodies-lower-replayed")
            Assert.Equal(0, queries.Statistics().CacheEntries)
        finally
            queries.Release()

    [<Fact>]
    member _.``unsafe positive absent and last reason reads invalidate only their actual users``() =
        let program =
            bind (
                "module Main; unsafe func Value(): i32 { return 42; } "
                + "func First(): i32 { unsafe \"first reason\" { return Value(); } } "
                + "export func Main(): i32 { return First(); }"
            )

        let queries = QueryExecutor(measure = true, retained = true)

        let changed operations =
            { program with
                Module =
                    { program.Module with
                        UnsafeOperations = operations } }

        try
            lower queries program |> ignore

            let original =
                program.Module.UnsafeOperations
                |> List.find (fun row -> row.Category = UnsafeCall)

            let repeated = { original with Reason = "last reason" }

            let replaced =
                lower queries (changed (program.Module.UnsafeOperations @ [ repeated ]))

            Assert.Equal(1L, count queries "hir-bodies-lowered")
            Assert.Equal(2L, count queries "hir-bodies-lower-replayed")
            Assert.Contains(replaced.Bodies |> List.collect _.UnsafeCalls, fun row -> row.Reason = "last reason")
            queries.ResetStatistics()
            queries.BeginRequest()
            let missingProgram = changed []

            let missing =
                Hir.lowerWithReuse
                    (Some(inputs queries CancellationToken.None))
                    (Helpers.builtins program.Module.Context)
                    missingProgram

            Assert.Equal(
                StructuralFingerprint.ofValue (Hir.lower missingProgram),
                StructuralFingerprint.ofValue missing
            )

            match Hir.verify (Helpers.builtins program.Module.Context) missing with
            | Error problem -> Assert.StartsWith("HIR080", problem)
            | Ok _ -> Assert.Fail("missing final unsafe evidence was admitted")

            Assert.Equal(1L, count queries "hir-bodies-lowered")
            Assert.Equal(2L, count queries "hir-bodies-lower-replayed")
            queries.Release()
            let recovered = lower queries program
            Assert.Equal(3L, count queries "hir-bodies-lowered")
            Assert.Equal(0L, count queries "hir-bodies-lower-replayed")
            Assert.Equal(1, recovered.Bodies |> List.sumBy (fun body -> body.UnsafeCalls.Length))
        finally
            queries.Release()

    [<Fact>]
    member _.``canceled retained lowering cannot serve a current body and recovers after release``() =
        let queries = QueryExecutor(measure = true, retained = true)
        let program = actual ""

        try
            lower queries program |> ignore
            queries.ResetStatistics()
            queries.BeginRequest()
            use canceled = new CancellationTokenSource()
            canceled.Cancel()

            Assert.ThrowsAny<OperationCanceledException>(fun () ->
                Hir.lowerWithReuse
                    (Some(inputs queries canceled.Token))
                    (Helpers.builtins program.Module.Context)
                    program
                |> ignore)
            |> ignore

            Assert.Equal(0L, count queries "hir-bodies-lower-replayed")
            queries.Release()
            lower queries program |> ignore
            Assert.Equal(3L, count queries "hir-bodies-lowered")
            Assert.Equal(0L, count queries "hir-bodies-lower-replayed")
        finally
            queries.Release()

    [<Fact>]
    member _.``equal normalized callee ranks retain distinct actual function meanings``() =
        let program selected =
            bind (
                "module Main; func One(): i32 { return 41; } func Two(): i32 { return 42; } "
                + "export func Main(): i32 { return "
                + selected
                + "(); }"
            )

        let queries = QueryExecutor(measure = true, retained = true)

        try
            let before = lower queries (program "One")
            let after = lower queries (program "Two")
            Assert.NotEqual(StructuralFingerprint.ofValue before, StructuralFingerprint.ofValue after)
            Assert.Equal(1L, count queries "hir-bodies-lowered")
            Assert.Equal(2L, count queries "hir-bodies-lower-replayed")
            lower queries (program "One") |> ignore
            Assert.Equal(1L, count queries "hir-bodies-lowered")
            Assert.Equal(2L, count queries "hir-bodies-lower-replayed")
        finally
            queries.Release()

    [<Fact>]
    member _.``fresh semantic frontiers resolve every output reference against final owners``() =
        let source =
            "module Main; func Add(value: i32): i32 { let result = value + 1; return result; } "
            + "export func Main(): i32 { return Add(41); }"

        let context = Helpers.semanticContext ()
        let _, shifted = SemanticContext.addFunction context
        let _, shifted = SemanticContext.addBody shifted
        let _, shifted = SemanticContext.addLocal shifted

        let queries = QueryExecutor(measure = true, retained = true)

        try
            let first = lower queries (bindWithContext context source)
            let second = lower queries (bindWithContext shifted source)
            Assert.NotEqual(first.MainFunctionId, second.MainFunctionId)
            Assert.Equal(0L, count queries "hir-bodies-lowered")
            Assert.Equal(2L, count queries "hir-bodies-lower-replayed")
        finally
            queries.Release()

    [<Fact>]
    member _.``final declaring module answers enter actual lowering inputs``() =
        let queries = QueryExecutor(measure = true, retained = true)
        let program = actual ""

        try
            lower queries program |> ignore
            let main = program.Main.Value.FunctionId

            let changed =
                { program with
                    Module =
                        { program.Module with
                            Modules =
                                { program.Module.Modules with
                                    Functions = program.Module.Modules.Functions |> Map.add main "Changed" } } }

            queries.ResetStatistics()
            queries.BeginRequest()

            let lowered =
                Hir.lowerWithReuse
                    (Some(inputs queries CancellationToken.None))
                    (Helpers.builtins changed.Module.Context)
                    changed

            Assert.Equal(StructuralFingerprint.ofValue (Hir.lower changed), StructuralFingerprint.ofValue lowered)
            Assert.Equal("Changed", lowered.Bodies |> List.find (fun body -> body.FunctionId = main) |> _.ModuleName)
            Assert.Equal(1L, count queries "hir-bodies-lowered")
            Assert.Equal(2L, count queries "hir-bodies-lower-replayed")
        finally
            queries.Release()

    [<Fact>]
    member _.``templates generated closures and final unsafe facts preserve complete fresh HIR``() =
        let program =
            bind (
                "module Main; unsafe func Value(): i32 { return 42; } "
                + "func Generic[T](value: T): i32 { unsafe \"template reason\" { return Value(); } } "
                + "func Closed(): i32 { let action: scoped func(): i32 = || { unsafe \"generated reason\" { return Value(); } }; return action(); } "
                + "export func Main(): i32 { return Generic(0) + Closed() - 42; }"
            )

        let queries = QueryExecutor(measure = true, retained = true)

        try
            let first = lower queries program
            Assert.NotEmpty(first.FunctionTemplates)
            let second = lower queries program
            Assert.Equal(StructuralFingerprint.ofValue first, StructuralFingerprint.ofValue second)
            Assert.True(count queries "hir-bodies-lower-replayed" > 0L)

            let bodies = second.Bodies @ (second.FunctionTemplates |> List.map _.Body)
            Assert.Contains(bodies |> List.collect _.UnsafeCalls, fun site -> site.Reason = "template reason")
            Assert.Contains(bodies |> List.collect _.UnsafeCalls, fun site -> site.Reason = "generated reason")
        finally
            queries.Release()

    [<Theory>]
    [<InlineData("module Main; enum Problem { Bad } func Fail(): i32 fails Problem { fail Problem.Bad; } func Forward(): i32 fails Problem { return try Fail(); } export func Main(): i32 { let result = Forward() catch { _ => 42, }; return result; }")>]
    [<InlineData("module Main; union Choice { Left(i32), Right(i32) } func Read(value: Choice): i32 { return match value { .Left(item) => item, .Right(other) => other, }; } export func Main(): i32 { return Read(Choice.Right(42)); }")>]
    [<InlineData("module Main; enum Problem { Bad } union Choice { Item(i32), Empty } func Fail(): i32 fails Problem { fail .Bad; } func Read(value: Choice): i32 fails Problem { if value is not .Item(item) { return try Fail(); } return try Fail() + item; } export func Main(): i32 { return Read(Choice.Item(42)) catch { _ => 42, }; }")>]
    [<InlineData("module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Work(take owner: Resource): i32 { defer { owner.Close(); } return owner.Value; } export func Main(): i32 { return Work(Resource { Value: 42 }); }")>]
    member _.``implicit failure pattern return and cleanup roles replay through their final bound scope`` source =
        let queries = QueryExecutor(measure = true, retained = true)

        try
            let first = lower queries (bind source)
            let second = lower queries (bind source)
            Assert.Equal(StructuralFingerprint.ofValue first, StructuralFingerprint.ofValue second)
            Assert.Equal(0L, count queries "hir-bodies-lowered")
            Assert.Equal(int64 second.Bodies.Length, count queries "hir-bodies-lower-replayed")
            Assert.Equal(0L, count queries "hir-bodies-lower-refused")
        finally
            queries.Release()
