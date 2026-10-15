// What this file is:
// Syntax, package and binding tests. `BindingHirTests` is one xUnit collection in that domain.
// What it does:
// Parses, binds and lowers source without claiming host execution.
// Why and how:
// Callable and package cases are split so focused filters match their domain. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open System.Threading
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "syntax")>]
type BindingHirTests() =
    let coordinateOf (hir: HirProgram) functionId =
        BodyReuse.sourceCoordinate hir.SourceCoordinates functionId |> Option.get

    let coordinateProgram text =
        let context = Helpers.semanticContext ()
        let queries = QueryExecutor(measure = true, retained = true)
        queries.BeginRequest()

        let reuse: BodyReuseInputs =
            { Queries = queries
              Cancellation = CancellationToken.None
              Package = "buk.source"
              Environment = "coordinate-fixture" }

        let program =
            Binding.bindPackageModuleWithWork
                (Some reuse)
                (BodyExecutionInputs.serial ignore)
                "buk.source"
                None
                None
                None
                context
                (Helpers.parse text)
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get

        queries.Release()
        program

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``HIR lowering shares final unsafe reasons across ordinary template and generated bodies`` retained =
        let text =
            "module Main; unsafe func Value(): i32 { return 42; } "
            + "func First(): i32 { unsafe \"first reason\" { return Value(); } } "
            + "func Second(): i32 { unsafe \"second reason\" { let action: unsafe scoped func(): i32 = Value; return action(); } } "
            + "func Generic[T](value: T): i32 { unsafe \"template reason\" { return Value(); } } "
            + "func Closed(): i32 { let action: scoped func(): i32 = || { unsafe \"generated reason\" { return Value(); } }; return action(); } "
            + "export func Main(): i32 { return First() + Second() + Generic(0) + Closed() - 126; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            if retained then
                coordinateProgram text
            else
                Helpers.parse text
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get

        let hir = Hir.lower program
        Hir.verify builtins hir |> Helpers.get |> ignore
        let bodies = hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body)
        let sites = bodies |> List.collect _.UnsafeCalls

        for reason in [ "first reason"; "second reason"; "template reason"; "generated reason" ] do
            Assert.Contains(sites, fun site -> site.Reason = reason)

        let value = hir.Bodies |> List.find (fun body -> body.Name = "Value")

        for site in sites do
            match site.Target with
            | HirUnsafeFunction target -> Assert.Equal(value.FunctionId, target)
            | HirUnsafeCallable _ -> Assert.Equal("second reason", site.Reason)

            let operation =
                program.Module.UnsafeOperations
                |> List.filter (fun operation -> operation.Category = UnsafeCall && operation.Origin = site.Origin)
                |> List.last

            Assert.Equal(operation.Reason, site.Reason)

        let first = sites |> List.find (fun site -> site.Reason = "first reason")

        let repeated =
            program.Module.UnsafeOperations
            |> List.find (fun operation -> operation.Category = UnsafeCall && operation.Origin = first.Origin)

        let changed =
            Hir.lower
                { program with
                    Module =
                        { program.Module with
                            UnsafeOperations =
                                program.Module.UnsafeOperations @ [ { repeated with Reason = "last reason" } ] } }

        let changedSites =
            changed.Bodies @ (changed.FunctionTemplates |> List.map _.Body)
            |> List.collect _.UnsafeCalls

        Assert.Equal<HirUnsafeCallSite list>(
            sites
            |> List.map (fun site ->
                if site.Origin = first.Origin then
                    { site with Reason = "last reason" }
                else
                    site),
            changedSites
        )

        let missing =
            Hir.lower
                { program with
                    Module =
                        { program.Module with
                            UnsafeOperations = [] } }

        match Hir.verify builtins missing with
        | Error problem -> Assert.StartsWith("HIR080", problem)
        | Ok _ -> Assert.Fail("unsafe calls were admitted without their final source evidence")

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("", false)>]
    [<InlineData("func Earlier(): i32 { return 0; } ", false)>]
    [<InlineData("func Earlier(): i32 { var value: i32 = 0; defer { value = 1; } let callback: func(): i32 = || 0; return callback(); } ",
                 false)>]
    [<InlineData("", true)>]
    member _.``relocating an application preserves declaration and template source coordinates``
        (prefix: string, nested: bool)
        =
        let program =
            coordinateProgram (
                "module Main; "
                + prefix
                + "func Keep[T](take value: T): T { return value; } "
                + (if nested then
                       "func Outer[T](take value: T): T { return Keep(take value); } export func Main(): i32 { return Outer(42); }"
                   else
                       "export func Main(): i32 { return Keep(42); }")
            )

        let hir = Hir.lower program
        let main = hir.MainFunctionId |> Option.get

        let target =
            (hir.Bodies |> List.find (fun body -> body.FunctionId = main)).Statements
            |> List.pick (function
                | HirReturn(_, { Kind = HirCall(target, _, _, _) }, _) -> Some target
                | _ -> None)

        let application =
            hir.FunctionApplications
            |> List.find (fun application -> application.FunctionId = target)

        let mainCoordinates = coordinateOf hir main
        let templateCoordinates = coordinateOf hir application.TemplateFunctionId
        Assert.NotEqual(mainCoordinates.Own, templateCoordinates.Own)

        let rewrite =
            function
            | HirReturn(local, value, origin) ->
                match value.Kind with
                | HirCall(target, failure, edge, arguments) when target = application.FunctionId ->
                    HirReturn(
                        local,
                        { value with
                            Kind = HirCall(main, failure, edge, arguments) },
                        origin
                    )
                | _ -> invalidOp "fixture's Main return is not the application call"
            | _ -> invalidOp "fixture's Main has an unexpected statement"

        let colliding =
            { hir with
                FunctionApplications =
                    hir.FunctionApplications
                    |> List.map (fun candidate ->
                        if candidate.FunctionId = application.FunctionId then
                            { candidate with FunctionId = main }
                        else
                            candidate)
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main then
                            { body with
                                Statements = List.map rewrite body.Statements }
                        else
                            body) }

        let contracts: ImportedContractSet =
            { Contracts = []
              TypeApplications = []
              FixedArrays = []
              Conformances = []
              Relations = []
              Generics = []
              GenericAuthorities = []
              CanonicalDisjointFunctionKeys = Set.empty
              Names = ImportedNameSelection.empty }

        let prepared =
            ImportedDeclarations.prepare (ImportedTypeCatalog.prepare [] contracts Set.empty) contracts []
            |> Helpers.get
            |> ImportedGenericHir.prepare

        let completed =
            ImportedGenericHir.complete prepared program colliding |> Helpers.get |> _.Hir

        let selected (completed: HirProgram) =
            completed.FunctionApplications
            |> List.find (fun candidate ->
                candidate.TemplateFunctionId = application.TemplateFunctionId
                && candidate.Arguments = application.Arguments)

        let relocated = selected completed
        Assert.NotEqual(main, relocated.FunctionId)
        Assert.True(completed.SourceCoordinates.Own.ContainsKey main, "relocation lost the declaration's source owner")
        Assert.Equal(mainCoordinates, coordinateOf completed main)
        Assert.Equal(templateCoordinates, coordinateOf completed relocated.TemplateFunctionId)
        Assert.Equal(templateCoordinates, coordinateOf completed relocated.FunctionId)
        let fresh = ImportedGenericHir.complete prepared program hir |> Helpers.get |> _.Hir
        Assert.Equal(coordinateOf fresh main, coordinateOf completed main)

        Assert.Equal(coordinateOf fresh (selected fresh).FunctionId, coordinateOf completed relocated.FunctionId)

        for body in hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body) do
            Assert.Equal(
                BodyReuse.sourceCoordinate hir.SourceCoordinates body.FunctionId,
                BodyReuse.sourceCoordinate completed.SourceCoordinates body.FunctionId
            )

        Hir.verify (SemanticContext.builtins program.Module.Context) completed
        |> Helpers.get
        |> ignore

        for candidate in completed.FunctionApplications do
            Assert.Equal(
                BodyReuse.sourceCoordinate hir.SourceCoordinates candidate.TemplateFunctionId,
                BodyReuse.sourceCoordinate completed.SourceCoordinates candidate.FunctionId
            )

        let unavailable =
            { colliding with
                SourceCoordinates =
                    { colliding.SourceCoordinates with
                        Own = Map.remove application.TemplateFunctionId colliding.SourceCoordinates.Own } }
            |> ImportedGenericHir.complete prepared program
            |> Helpers.get
            |> _.Hir

        Assert.Equal(mainCoordinates, coordinateOf unavailable main)
        Assert.False(unavailable.SourceCoordinates.Own.ContainsKey application.TemplateFunctionId)
        Assert.False(unavailable.SourceCoordinates.Own.ContainsKey (selected unavailable).FunctionId)

        Hir.verify (SemanticContext.builtins program.Module.Context) unavailable
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "HIR")>]
    member _.``source coordinates follow moved bodies and refuse positions in another body``() =
        let lower early =
            coordinateProgram (
                "module Main; func Early(): i32 { "
                + early
                + " } export func Main(): i32 { return 42; }"
            )
            |> Hir.lower

        let before = lower "return 0;"
        let after = lower "let unused: i32 = 0; return 1;"

        let coordinate name (hir: HirProgram) =
            let body = hir.Bodies |> List.find (fun body -> body.Name = name)
            coordinateOf hir body.FunctionId

        let oldMain = coordinate "Main" before
        let newMain = coordinate "Main" after
        let oldStart, _ = oldMain.Own.Value
        let newStart, _ = newMain.Own.Value
        Assert.True(newStart > oldStart)

        let encoded =
            BodyReuse.encode oldMain.Spans oldMain.Own (oldStart + 3) |> Option.get

        Assert.Equal(newStart + 3, BodyReuse.decode newMain.Spans newMain.Own encoded)
        let otherStart, _ = (coordinate "Early" before).Own.Value
        Assert.True((BodyReuse.encode oldMain.Spans oldMain.Own (otherStart + 1)).IsNone)
        let header = BodyReuse.encode oldMain.Spans oldMain.Own 0 |> Option.get
        Assert.Equal(0, BodyReuse.decode newMain.Spans newMain.Own header)

    [<Fact; Trait("Category", "HIR")>]
    member _.``closure and defer coordinates use their recorded declaration owner``() =
        let program =
            coordinateProgram
                "module Main; export func Main(): i32 { var value: i32 = 0; defer { value = 1; } let callback: func(): i32 = || 42; return callback(); }"

        let hir = Hir.lower program
        let origins = program.Module.Modules.GeneratedFunctions
        Assert.NotEmpty origins

        Assert.Contains(
            origins.Values,
            fun origin ->
                origin.Steps
                |> List.exists (function
                    | ClosureStep _ -> true
                    | DeferStep _ -> false)
        )

        Assert.Contains(
            origins.Values,
            fun origin ->
                origin.Steps
                |> List.exists (function
                    | DeferStep _ -> true
                    | ClosureStep _ -> false)
        )

        for KeyValue(identity, origin) in origins do
            let owner = coordinateOf hir origin.Declaration
            let generated = coordinateOf hir identity
            Assert.Equal(owner.Own, generated.Own)
            Assert.Same(owner.Spans, generated.Spans)

    [<Fact; Trait("Category", "HIR")>]
    member _.``source coordinates never infer missing or header-affecting origins from ranges``() =
        let program =
            coordinateProgram
                "module Main; func Header(): i32 fails { return 0; } export func Main(): i32 { return 42; }"

        let hir = Hir.lower program
        let header = hir.Bodies |> List.find (fun body -> body.Name = "Header")
        Assert.False(hir.SourceCoordinates.Own.ContainsKey header.FunctionId)

        let unknown =
            { program with
                Module =
                    { program.Module with
                        Modules =
                            { program.Module.Modules with
                                SourceBodies = Map.empty } } }
            |> Hir.lower

        Assert.NotEmpty unknown.Bodies
        Assert.Empty unknown.SourceCoordinates.Own

    [<Fact; Trait("Category", "HIR")>]
    member _.``canonical coordinate collisions refuse unequal source owners``() =
        let spans = BodyReuse.spans [ 10, 20; 30, 40 ]
        let first: BodyReuse.Coordinates = { Spans = spans; Own = Some(10, 20) }
        let second: BodyReuse.Coordinates = { Spans = spans; Own = Some(30, 40) }
        let a, b, c = FunctionId.create 1, FunctionId.create 2, FunctionId.create 3

        let table entries : BodyReuse.SourceCoordinates =
            { Spans = spans
              Own =
                entries
                |> List.map (fun (identity, coordinate: BodyReuse.Coordinates) -> identity, coordinate.Own)
                |> Map.ofList }

        let equal =
            table [ a, first; b, first ] |> BodyReuse.withApplications [ c, a; c, b ]

        Assert.Equal(3, equal.Own.Count)
        Assert.Equal(Some first, BodyReuse.sourceCoordinate equal c)

        let unequal =
            table [ a, first; b, second ] |> BodyReuse.withApplications [ c, a; c, b ]

        Assert.False(unequal.Own.ContainsKey c)
        Assert.Equal(Some first, BodyReuse.sourceCoordinate unequal a)
        Assert.Equal(Some second, BodyReuse.sourceCoordinate unequal b)

        let unknown = FunctionId.create 4

        let unavailable =
            table [ a, first ] |> BodyReuse.withApplications [ c, unknown; unknown, c ]

        Assert.Equal(1, unavailable.Own.Count)
        Assert.Equal(Some first, BodyReuse.sourceCoordinate unavailable a)

    [<Fact; Trait("Category", "HIR")>]
    member _.``a program fingerprint walks the shared span table once``() =
        // Regression: when every function's coordinates embedded the whole package
        // span table, the verified fingerprint of a retained 50k program re-walked
        // the table per function and exceeded its node bound. The table now sits
        // beside the own-span map, so thousands of bodies fingerprint linearly and
        // independently built equal tables agree.
        let bodies = [ for index in 0..3999 -> index * 10, index * 10 + 5 ]
        let spans = BodyReuse.spans bodies

        let coordinates: BodyReuse.SourceCoordinates =
            { Spans = spans
              Own =
                bodies
                |> List.mapi (fun index own -> FunctionId.create (index + 1), Some own)
                |> Map.ofList }

        let rebuilt: BodyReuse.SourceCoordinates =
            { Spans = BodyReuse.spans bodies
              Own = coordinates.Own }

        Assert.Equal(StructuralFingerprint.ofValue coordinates, StructuralFingerprint.ofValue rebuilt)
        Assert.Same(spans, coordinates.Spans)

    [<Fact; Trait("Category", "HIR")>]
    member _.``forged alternatives reject binding identities modes types and arity``() =
        let program =
            Helpers.bind
                "module Main; union Choice { Left(i32), Right(i32) } func Read(value: Choice): i32 { return match value { .Left(item) | .Right(item) => item, }; } export func Main(): i32 { return Read(Choice.Right(42)); }"
            |> Helpers.get

        let builtins = SemanticContext.builtins program.Module.Context
        let hir = Hir.lower program
        Hir.verify builtins hir |> Helpers.get |> ignore

        let reject rewrite =
            let mutable changed = 0

            let candidate =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local,
                                                    ({ Kind = HirMatch(subject, observed, arms, result) } as value),
                                                    origin) ->
                                            changed <- changed + 1

                                            let arms =
                                                arms
                                                |> List.map (fun arm ->
                                                    { arm with
                                                        Pattern = rewrite arm.Pattern })

                                            let value =
                                                { value with
                                                    Kind = HirMatch(subject, observed, arms, result) }

                                            HirReturn(local, value, origin)
                                        | statement -> statement) }) }

            Assert.Equal(1, changed)

            match Hir.verify builtins candidate with
            | Error _ -> ()
            | Ok _ -> failwith "forged alternative admitted"

        reject (function
            | HirAlternativePattern _ -> HirAlternativePattern []
            | pattern -> pattern)

        reject (function
            | HirAlternativePattern(first :: _) -> HirAlternativePattern [ first ]
            | pattern -> pattern)

        let changeSecond rewrite =
            function
            | HirAlternativePattern [ first; HirCasePattern(owner, case, [ HirBinding(local, mode, origin) ]) ] ->
                HirAlternativePattern [ first; HirCasePattern(owner, case, [ rewrite local mode origin ]) ]
            | pattern -> pattern

        reject (
            changeSecond (fun local mode origin ->
                HirBinding(LocalId.create (LocalId.value local + 100000), mode, origin))
        )

        reject (changeSecond (fun local mode origin -> HirBinding(local, not mode, origin)))
        reject (changeSecond (fun _ _ _ -> HirBooleanPattern true))

    [<Fact; Trait("Category", "HIR")>]
    member _.``fallible Main rejects missing or forged reporting metadata``() =
        let program =
            Helpers.bind
                "module Main; enum Problem { Bad } func Swallow(take e: Problem) {} export func Main(): i32 fails Problem { fail .Bad; }"
            |> Helpers.get

        let builtins = SemanticContext.builtins program.Module.Context
        let hir = Hir.lower program

        // A user function with the reporter's exact signature is not the generated one.
        let swallow =
            hir.Bodies |> List.find (fun body -> body.Name = "Swallow") |> _.FunctionId

        let reject candidate =
            match Hir.verify builtins candidate with
            | Error problem -> Assert.Contains("HIR006", problem)
            | Ok _ -> failwith "forged startup metadata admitted"

        reject
            { hir with
                EntryFailureReports = Map.empty }

        for rewrite in
            [ (fun plan -> { plan with TypeName = "" })
              (fun plan -> { plan with Formatted = true })
              (fun plan ->
                  { plan with
                      Reporter = hir.MainFunctionId })
              (fun plan ->
                  { plan with
                      Formatted = true
                      Reporter = None })
              (fun plan -> { plan with Reporter = Some swallow }) ] do
            reject
                { hir with
                    EntryFailureReports = Map.map (fun _ plan -> rewrite plan) hir.EntryFailureReports }

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeries: (UncheckedMir -> UncheckedMir) list =
            [ fun body ->
                  { body with
                      EntryFailureReports = Map.empty }
              fun body ->
                  { body with
                      EntryFailureReports =
                          Map.map (fun _ plan -> { plan with Formatted = true }) body.EntryFailureReports } ]

        // The phase authority seals the HIR-authenticated reporter identity.
        let redirected (body: UncheckedMir) =
            { body with
                EntryFailureReports =
                    Map.map (fun _ plan -> { plan with Reporter = Some swallow }) body.EntryFailureReports }

        // The contract re-derives the nominal selection at SemanticGeneric.
        let mutable captured = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                captured <- Some body
                body)
            generic
        |> Helpers.get

        let raw = captured.Value

        match MirVerification.verifyUnchecked SemanticGeneric builtins Map.empty Map.empty raw with
        | Error problem -> failwithf "valid startup metadata rejected: %s" (MirRejection.message problem)
        | Ok _ -> ()

        for forge in forgeries do
            match MirVerification.verifyUnchecked SemanticGeneric builtins Map.empty Map.empty (forge raw) with
            | Error problem -> Assert.Contains("MIR009", MirRejection.message problem)
            | Ok _ -> failwith "forged MIR startup metadata passed the contract"

        // The phase authority seals the derived report for every later phase.
        let instantiated = generic |> Pipeline.instantiate |> Helpers.get

        for forge in redirected :: forgeries do
            match Pipeline.tryAdmitSemanticGenericUnchecked forge generic with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith "forged SemanticGeneric startup metadata admitted"

            match Pipeline.tryAdmitInstantiatedUnchecked forge instantiated with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith "forged Instantiated startup metadata admitted"

    [<Fact; Trait("Category", "HIR")>]
    member _.``negated Copy bindings do not acquire failure obligations``() =
        let program =
            Helpers.bind
                "module Main; enum Problem { Bad } union Choice { Item(i32), Empty } func Fail(): i32 fails Problem { fail .Bad; } func Read(value: Choice): i32 fails Problem { if value is not .Item(item) { return try Fail(); } return try Fail() + item; } export func Main(): i32 { return Read(Choice.Item(42)) catch { _ => 42, }; }"
            |> Helpers.get

        let builtins = SemanticContext.builtins program.Module.Context
        program |> Hir.lower |> Hir.verify builtins |> Helpers.get |> ignore

    [<Fact; Trait("Category", "MIR")>]
    member _.``generic product pattern transfers preserve return ownership``() =
        let program =
            Helpers.bind
                "module Main; enum State { Ready } struct Storage[T] { Value: T; State: State; } func Extract[T](take storage: Storage[T]): T { return match storage { Storage { Value: value, State: state } => value, }; } export func Main(): i32 { return Extract(Storage[i32] { Value: 42, State: State.Ready }); }"
            |> Helpers.get

        let builtins = SemanticContext.builtins program.Module.Context

        let generic =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        generic
        |> Pipeline.instantiate
        |> Helpers.get
        |> Pipeline.specialize
        |> Helpers.get
        |> Pipeline.primitive
        |> Helpers.get
        |> Pipeline.codegenReady
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``awaited value arms preserve borrowed result placement``() =
        let source =
            "module Main; interface Waiter { func Wait(self): bool suspends always [pure, noalloc, no_panic, no_trap]; } struct Buffer { Bytes: [u8; 8]; } func Head(waiter: erased Waiter, buffer: Buffer): Span[u8] { _ = await waiter.Wait(); return buffer.Bytes.AsSpan(); } func Serve(waiter: erased Waiter): i32 { var buffer = Buffer { Bytes: [7; 8] }; let head = if await waiter.Wait() { await Head(waiter, buffer) } else { buffer.Bytes.AsSpan() }; let count = head.Count(); buffer.Bytes[0] = 9; return if count == 8 { 42 } else { 1 }; } export func Main(): i32 { return 42; }"

        let program = Helpers.bind source |> Helpers.get
        let builtins = SemanticContext.builtins program.Module.Context

        let generic =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        generic
        |> Pipeline.instantiate
        |> Helpers.get
        |> Pipeline.specialize
        |> Helpers.get
        |> Pipeline.primitive
        |> Helpers.get
        |> Pipeline.codegenReady
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "MIR")>]
    member _.``alternative Cartesian expansion charges the MIR work budget``() =
        let program =
            Helpers.bind
                "module Main; union Choice { Left(bool), Right(bool) } func Pick(values: (Choice, Choice, Choice, Choice, Choice)): i32 { return match values { (.Left(a) | .Right(a), .Left(b) | .Right(b), .Left(c) | .Right(c), .Left(d) | .Right(d), .Left(e) | .Right(e)) => 42, }; } export func Main(): i32 { return Pick((Choice.Left(true), Choice.Left(true), Choice.Left(true), Choice.Left(true), Choice.Left(true))); }"
            |> Helpers.get

        let builtins = SemanticContext.builtins program.Module.Context
        let hir = program |> Hir.lower |> Hir.verify builtins |> Helpers.get
        let mutable work = 0

        let check () =
            work <- work + 1

            if work > 12 then
                raise (InvalidOperationException "finite alternative work budget")

        let error =
            Assert.Throws<InvalidOperationException>(fun () ->
                Pipeline.lowerWithWork (MirWork.unmetered check ignore) builtins hir |> ignore)

        Assert.Equal("finite alternative work budget", error.Message)
        Assert.Equal(13, work)

    [<Fact; Trait("Category", "HIR")>]
    member _.``fallible entry report survives every MIR phase``() =
        let program =
            Helpers.bind "module Main; enum Problem { Bad } export func Main(): i32 fails Problem { fail .Bad; }"
            |> Helpers.get

        Assert.NotEmpty program.Module.EntryFailureReports
        Assert.Equal("Problem", (program.Module.EntryFailureReports |> Map.values |> Seq.exactlyOne).TypeName)
        let builtins = SemanticContext.builtins program.Module.Context
        let hir = Hir.lower program
        Assert.NotEmpty hir.EntryFailureReports

        let ready =
            hir
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get
            |> Pipeline.codegenReady
            |> Helpers.get

        Assert.NotEmpty (Pipeline.value ready).EntryFailureReports

    [<Fact; Trait("Category", "HIR")>]
    member _.``value blocks preserve callee contracts through MIR phases``() =
        let source =
            "module Main; func Select(flag: bool): i32 { return if flag { let n = 40; n + 2 } else { 0 }; } func Early(flag: bool): i32 { let n = if flag { return 42; } else { 1 }; return n; } export func Main(): i32 { if Select(true) != 42 { return 1; } if Early(true) != 42 { return 2; } _ = Select(false); return 42; }"

        let program = Helpers.bind source |> Helpers.get
        let builtins = SemanticContext.builtins program.Module.Context
        let hir = Hir.lower program |> Hir.verify builtins |> Helpers.get
        let raw = hir |> Pipeline.lower builtins

        let checkedPhase name result =
            match result with
            | Ok value -> value
            | Error problem -> failwithf "%s: %A" name problem

        let instantiated = Pipeline.instantiate raw |> checkedPhase "instantiate"
        let specialized = Pipeline.specialize instantiated |> Helpers.get
        let primitive = Pipeline.primitive specialized |> Helpers.get
        Pipeline.codegenReady primitive |> Helpers.get |> ignore

    [<Fact; Trait("Category", "HIR")>]
    member _.``fresh scalar case tests preserve retirement facts``() =
        let source =
            "module Main; union Maybe { None, Some(u8) } func Get(): Maybe { return .Some(42); } export func Main(): i32 { if Get() is not .Some(42) { return 1; } return 42; }"

        let program = Helpers.bind source |> Helpers.get
        let builtins = SemanticContext.builtins program.Module.Context
        let hir = Hir.lower program |> Hir.verify builtins |> Helpers.get
        let generic = hir |> Pipeline.lower builtins

        let primitive =
            generic
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get

        match Pipeline.codegenReady primitive with
        | Ok _ -> ()
        | Error problem -> failwithf "%A" problem

    [<Fact; Trait("Category", "HIR")>]
    member _.``Box Get observes a checked borrowed receiver without admitting an owner copy``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func Observe(xs: [Box[i32]; 1]): View[i32] { return xs[0].Get(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore

        let rewrite rewrite =
            let mutable changed = 0

            let forged =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirReturn(local, ({ Kind = HirUnary(HirBoxGet, receiver) } as value), origin) ->
                                            changed <- changed + 1
                                            rewrite local value receiver origin
                                        | statement -> [ statement ]) }) }

            Assert.Equal(1, changed)
            forged

        let copiedOwner =
            rewrite (fun local value receiver origin ->
                [ HirLocalDeclaration(LocalId.create 998, false, receiver, origin)
                  HirReturn(local, value, origin) ])

        match Hir.verify builtins copiedOwner with
        | Error message -> Assert.Equal("HIR054 invalid Copy read through View", message)
        | Ok _ -> failwith "a borrowed Box receiver became an ordinary copied owner"

        let wrongReceiver =
            rewrite (fun local value receiver origin ->
                [ HirReturn(
                      local,
                      { value with
                          Kind = HirUnary(HirBoxGet, { receiver with Type = builtins.I64 }) },
                      origin
                  ) ])

        match Hir.verify builtins wrongReceiver with
        | Error message -> Assert.Equal("HIR054 invalid Box.Get address construction", message)
        | Ok _ -> failwith "a mismatched borrowed receiver reached Box.Get"

    [<Theory;
      InlineData("if holder.Value is .Some(token) { let alias = token; Write(alias); }", "take");
      InlineData("let alias = match flag { true => holder.Token, false => holder.Token, }; Write(alias);", "change");
      InlineData("let alias = if flag { let nested = holder.Token; nested } else { holder.Token }; Write(alias);",
                 "change");
      Trait("Category", "Semantics")>]
    member _.``held token aliases are admitted independently by HIR and MIR``(actions: string, mode: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            $"module Main; union Maybe {{ Some(MutableSpan[i32]), None }} struct Holder {{ Value: Maybe; Token: MutableSpan[i32]; }} func Write(span: MutableSpan[i32]) {{ return; }} func Use({mode} holder: Holder, flag: bool) {{ {actions} }} export func Main(): i32 {{ return 42; }}"

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        hir |> Pipeline.lower builtins |> Pipeline.instantiate |> Helpers.get |> ignore

        let mutable injected = false

        let rec forge statements =
            statements
            |> List.collect (function
                | HirLocalDeclaration(local, _, value, origin) when not injected ->
                    injected <- true
                    let operand = { value with Kind = HirLocal local }

                    [ HirLocalDeclaration(local, true, value, origin)
                      HirAssignment(
                          local,
                          { operand with
                              Kind = HirTransfer(true, None, operand) },
                          origin
                      ) ]
                | HirIf(condition, yes, no, origin) -> [ HirIf(condition, forge yes, forge no, origin) ]
                | statement -> [ statement ])

        let raw = Hir.value hir

        let forged =
            { raw with
                Bodies =
                    raw.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements = forge body.Statements }) }

        Assert.True injected

        match Hir.verify builtins forged with
        | Ok _ -> failwith "admitted a retiring transfer of a borrowed token alias"
        | Error problem -> Assert.Contains("HIR027", problem)

    [<Theory;
      InlineData("Keep(take token)");
      InlineData("let alias = token; Keep(take alias)");
      Trait("Category", "Semantics")>]
    member _.``held token pattern transfer is a located borrowed binding diagnostic``(useToken: string) =
        let source =
            $"module Main; union Holder {{ Full(MutableSpan[i32]), Empty }} struct Outer {{ Value: Holder; }} func Keep(take token: MutableSpan[i32]) {{ return; }} export func Main(): i32 {{ var values: [i32; 2] = [42; 2]; var holder = Outer {{ Value: .Full(values.AsMutableSpan()) }}; if holder.Value is .Full(token) {{ {useToken}; }} return 42; }}"

        match Helpers.bind source with
        | Ok _ -> failwith "a borrowed pattern token was transferable"
        | Error diagnostics ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal("SEM207", diagnostic.Id)
            Assert.True(diagnostic.Range.IsSome)
            Assert.Contains("borrowed", diagnostic.Message)
            Assert.DoesNotContain("Look parameter", diagnostic.Message)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``builtin stable type keys preserve canonical spellings and reject ordinal neighbors``() =
        let keys =
            BuiltinTypeIdentity.all
            |> List.map (snd >> fun spelling -> "buk.builtin/" + spelling)

        Assert.Equal(keys.Length, keys |> List.distinct |> List.length)

        for identity, spelling in BuiltinTypeIdentity.all do
            let key = "buk.builtin/" + spelling
            Assert.Equal(key, BuiltinTypeIdentity.stableKey identity)
            Assert.Equal(Some identity, BuiltinTypeIdentity.tryParseStableKey key)

            for neighbor in
                [ key.ToUpperInvariant()
                  key + "\u0000"
                  key + "\u00ad"
                  key + "\u200b"
                  key + "/other" ] do
                Assert.Equal(None, BuiltinTypeIdentity.tryParseStableKey neighbor)

        for absent in
            [ null
              ""
              "i32"
              "buk.builtin/"
              "buk.builtin/Other"
              "buk.builtin/predicate/Copy" ] do
            Assert.Equal(None, BuiltinTypeIdentity.tryParseStableKey absent)

    [<Fact; Trait("Category", "HIR"); HostileTestId("ASTRA-001-OPAQUE-HIR-OWNER")>]
    member _.``HIR rejects forged external represented opaque construction and projection``() =
        let sources =
            [ "module Main; opaque Hidden: i32 { } func Make(): Hidden { return Hidden { Value: 1 }; } export func Main(): i32 { return 0; }"
              "module Main; opaque Hidden: i32 { } func Read(value: Hidden): i32 { return value.Value; } export func Main(): i32 { return 0; }" ]

        for source in sources do
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let hir =
                Helpers.parse source
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower

            let forged =
                { hir with
                    Types =
                        hir.Types
                        |> List.map (fun definition ->
                            match definition.Kind with
                            | HirOpaque _ -> { definition with ModuleOwned = false }
                            | _ -> definition) }

            Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``call authority distinguishes disjoint fields``() =
        let context = Helpers.semanticContext ()

        let admitted =
            "module Main; struct Pair { Left: i32; Right: i32; } func ObserveAndChange(observed: i32, change changed: i32) { return; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; ObserveAndChange(pair.Left, change pair.Right); return pair.Left + pair.Right; }"
            |> Helpers.parse
            |> Binding.bindModule context

        Assert.True(Result.isOk admitted)

        // Two-phase reservation: a later shared Copy read of the reserved place is
        // compatible (language/borrowing.md); overlapping reservations are not.
        let twoPhase =
            "module Main; struct Pair { Left: i32; Right: i32; } func ChangeAndObserve(change changed: i32, observed: i32) { return; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; ChangeAndObserve(change pair.Left, pair.Left); return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        Assert.True(Result.isOk twoPhase)

        let rejected =
            "module Main; struct Pair { Left: i32; Right: i32; } func ChangeBoth(change changed: i32, change other: i32) { return; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; ChangeBoth(change pair.Left, change pair.Left); return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        // Conflicting call authority is MIR's alone (BORROW-OWNERS-002, owner decision 4):
        // the binder admits the call, and MIR's BorrowArguments reports SEM125 at it
        // (SemanticFoundationOwnershipTests "invalid ownership authority fails closed").
        Assert.True(Result.isOk rejected)

    [<Fact;
      Trait("Category", "Semantics");
      HostileTestId("SEM-BUILTIN-LOOKALIKE");
      PrimitiveFamilyEvidence("scalar-types", "ordinary-lookalike-denial", "SEM-BUILTIN-LOOKALIKE");
      PrimitiveFamilyEvidence("storage-types", "ordinary-lookalike-denial", "SEM-BUILTIN-LOOKALIKE")>]
    member _.``every compiler-owned type spelling is reserved``() =
        let covered =
            [ BuiltinTypeIdentity.I8
              BuiltinTypeIdentity.I16
              BuiltinTypeIdentity.I32
              BuiltinTypeIdentity.I64
              BuiltinTypeIdentity.ISize
              BuiltinTypeIdentity.U8
              BuiltinTypeIdentity.U16
              BuiltinTypeIdentity.U32
              BuiltinTypeIdentity.U64
              BuiltinTypeIdentity.USize
              BuiltinTypeIdentity.Bool
              BuiltinTypeIdentity.Rune
              BuiltinTypeIdentity.Unit
              BuiltinTypeIdentity.StringView
              BuiltinTypeIdentity.Allocator
              BuiltinTypeIdentity.AllocError
              BuiltinTypeIdentity.Box
              BuiltinTypeIdentity.View
              BuiltinTypeIdentity.MutView
              BuiltinTypeIdentity.Span
              BuiltinTypeIdentity.MutableSpan
              BuiltinTypeIdentity.List
              BuiltinTypeIdentity.SmallList
              BuiltinTypeIdentity.SmallListIterator
              BuiltinTypeIdentity.OwnedArray
              BuiltinTypeIdentity.Shared
              BuiltinTypeIdentity.Weak
              BuiltinTypeIdentity.Atomic ]

        for identity in covered do
            let name = BuiltinTypeIdentity.name identity

            let result =
                $"module Main; struct {name} {{ Value: i32; }} export func Main(): i32 {{ return 42; }}"
                |> Helpers.parse
                |> Binding.bindModule (Helpers.semanticContext ())

            match result with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM041")
            | Ok _ -> failwithf "compiler-owned type '%s' was hijacked by a local declaration" name

    // `C` owns the compiler's C ABI identities (`C.Size`, `C.Int`...). Without the
    // reservation, `enum C { Size, ... func From }` made `C.Size.From(41)` silently lower to
    // the builtin conversion instead of naming the user's declaration.
    [<Theory; Trait("Category", "Semantics")>]
    [<InlineData("enum C { Size, Other, func From(self, value: usize): C { return C.Other; } } export func Main(): i32 { let size = C.Size.From(41); return 0; }",
                 "SEM041",
                 "reserved type 'C'")>]
    [<InlineData("struct C { Value: i32; } export func Main(): i32 { return 0; }", "SEM041", "reserved type 'C'")>]
    [<InlineData("type C = i32; export func Main(): i32 { return 0; }", "SEM041", "reserved type alias 'C'")>]
    [<InlineData("interface C { } export func Main(): i32 { return 0; }", "SEM085", "reserved interface 'C'")>]
    [<InlineData("func C(): i32 { return 1; } export func Main(): i32 { return C(); }",
                 "SEM348",
                 "reserved function name 'C': 'C.*' names compiler-owned builtin types")>]
    [<InlineData("const C: i32 = 1; export func Main(): i32 { return C; }",
                 "SEM348",
                 "reserved constant name 'C': 'C.*' names compiler-owned builtin types")>]
    member _.``the C ABI qualifier is a reserved module scope declaration name``
        (source: string, id: string, message: string)
        =
        match
            $"module Main; {source}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            let reserved = diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = id)
            let diagnostic = Assert.Single reserved
            Assert.Equal(message, diagnostic.Message)
            Assert.Equal(Some(TextRange.create (source.IndexOf " C" + 1 + "module Main; ".Length) 1), diagnostic.Range)
        | Ok _ -> failwith "a declaration named C was admitted"

    // G7 RR-30: SEM149 names the storage owner's type and advises a spelling the compiler admits.
    [<Theory; Trait("Category", "Semantics")>]
    [<InlineData("var box = try Box[i32].Create(42); let other = box;",
                 "binding a 'Box[i32]' from a local would make a second owner of its storage: keep using the original local, or pass it on with `take` as a call argument")>]
    [<InlineData("try Box[i32].Create(42);",
                 "result of type 'Box[i32]' owns storage, which an expression statement cannot drop: discard it with `_ =`, bind it with an owning `let`, or pass it on with `take`")>]
    [<InlineData("if true { try Hold.Make(); }",
                 "result of type 'Hold' holds storage, which an expression statement cannot drop: discard it with `_ =`, bind it with an owning `let`, or pass it on with `take`")>]
    member _.``SEM149 names the storage owner and an admitted spelling``(statements: string, message: string) =
        match
            $"module Main; struct Hold {{ Items: List[i32]; func Make(in storage: Allocator): Hold fails AllocError {{ return Hold {{ Items: try List[i32].Create(1) }}; }} }} func Run(in storage: Allocator): i32 fails AllocError {{ {statements} return 1; }} export func Main(in storage: Allocator): i32 {{ return Run() catch {{ _ => 1, }}; }}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            let diagnostic =
                Assert.Single(diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM149"))

            Assert.Equal(message, diagnostic.Message)
        | Ok _ -> failwith "a storage owner without an owning binding was admitted"

    // ERA1 A42: SEM153 names the storage kind it rejects, and a closure literal's failure
    // type obeys the header rule (before A42 a List was called "Box", and a closure failing
    // with its List capture reached the infrastructure error HIR049).
    [<Theory; Trait("Category", "Semantics")>]
    [<InlineData("func Fail(take xs: List[i32]): i32 fails List[i32] { fail xs; }",
                 "List failure type requires owner provenance")>]
    [<InlineData("func Fail(take box: Box[i32]): i32 fails Box[i32] { fail box; }",
                 "Box failure type requires owner provenance")>]
    [<InlineData("interface Bad { func Fail(value: Self): i32 fails List[i32]; }",
                 "List failure type requires owner provenance")>]
    [<InlineData("func Call[E](take f: func take(): i32 fails E): i32 { return f() catch { _ => 1, }; } func Run(take xs: List[i32]): i32 { return Call([take xs] || { fail xs; }); }",
                 "List failure type requires owner provenance")>]
    [<InlineData("func Call(take f: func take(): i32 fails List[i32]): i32 { return f() catch { _ => 1, }; }",
                 "List match subject requires owner provenance")>]
    member _.``SEM153 names the storage kind of a failure without owner provenance``
        (declarations: string, message: string)
        =
        match
            $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            let diagnostic =
                Assert.Single(diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM153"))

            Assert.Equal(message, diagnostic.Message)
        | Ok _ -> failwith "a storage failure without owner provenance was admitted"

    [<Theory; Trait("Category", "Semantics")>]
    [<InlineData("module C;")>]
    [<InlineData("module C.Tools;")>]
    member _.``a module path cannot claim the C ABI namespace``(header: string) =
        match
            $"{header} export func Main(): i32 {{ return 0; }}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal("SEM348", diagnostic.Id)
            Assert.Equal("reserved module name 'C': 'C.*' names compiler-owned builtin types", diagnostic.Message)
            Assert.Equal(Some(TextRange.create "module ".Length 1), diagnostic.Range)
        | Ok _ -> failwith "a module path starting with C was admitted"

    // Only module scope declarations are reserved: members (cases, fields, methods), generic
    // parameters (Std.Runtime's `Runtime[C]`) and a module path merely containing C remain
    // ordinary, and a local `C` shadows the qualifier like a local `u8`.
    [<Fact; Trait("Category", "Semantics")>]
    member _.``members generic parameters and locals may still be named C``() =
        let admitted =
            [ "module Main; enum Choice { A, B, C } struct Row { C: i32; } struct Cell { Value: i32; func C(self): i32 { return self.Value; } } func Same[C](value: C): C requires C: Copy { return value; } export func Main(): i32 { let row = Row { C: 1 }; let cell = Cell { Value: 1 }; let C = Same(40); return C + row.C + cell.C(); }"
              "module Tools.C; export func Main(): i32 { return 0; }" ]

        for source in admitted do
            source
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get
            |> ignore

        // A local named C is an ordinary receiver, not the C ABI namespace.
        match
            "module Main; export func Main(): i32 { let C: i32 = 1; let size = C.Size.From(41); return 0; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Id = "SEM348" || diagnostic.Id = "SEM041")
        | Ok _ -> failwith "a local C was read as the C ABI namespace"

    [<Fact; Trait("Category", "Semantics")>]
    member _.``exported body effects are inferred without source annotations``() =
        let context = Helpers.semanticContext ()

        let module' =
            "module Main; export func Answer(): i32 { return 42; } export func Main(): i32 { return Answer(); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let answer =
            module'.Functions |> List.find (fun function' -> function'.Name = "Answer")

        Assert.True(answer.Pure)
        Assert.True(answer.NoAlloc)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``mutual recursion publishes effects discovered after the recursive edge``() =
        let module' =
            "module Main; func First(in storage: Allocator): i32 fails AllocError { let value = try Second(); let items = try List[i32].Create(1); return value; } func Second(in storage: Allocator): i32 fails AllocError { return try First(); } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        for name in [ "First"; "Second" ] do
            let function' =
                module'.Functions |> List.find (fun candidate -> candidate.Name = name)

            Assert.False(function'.Pure)
            Assert.False(function'.NoAlloc)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``atomic arguments participate in effect summary propagation``() =
        let module' =
            "module Main; func Allocate(in storage: Allocator): i32 fails AllocError { let values = try List[i32].Create(1); return 1; } func Wrap(in storage: Allocator): i32 fails AllocError { let value = Atomic[i32].Create(try Allocate()); return 0; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let wrapper = module'.Functions |> List.find (_.Name >> (=) "Wrap")
        Assert.False(wrapper.Pure)
        Assert.False(wrapper.NoAlloc)

    [<Fact; Trait("Category", "Semantics"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``summary propagation handles deep duplicated call graphs without recursive DFS``() =
        let source = System.Text.StringBuilder("module Main; ")
        let depth = 500
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        for index = 0 to depth - 1 do
            source.Append($"func F{index}(): i32 {{ return F{index + 1}() + F{index + 1}(); }} ")
            |> ignore

        source.Append($"func F{depth}(): i32 {{ return 1; }} export func Main(): i32 {{ return F0(); }}")
        |> ignore

        let module' =
            source.ToString() |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let first = module'.Functions |> List.find (_.Name >> (=) "F0")
        Assert.True(first.Pure)
        Assert.True(first.NoAlloc)

        module'
        |> EntryPoint.validateExecutable builtins
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> ignore

    [<Fact; Trait("Category", "Semantics"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``atomic operands preserve execution access and nested generic facts``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let module' =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pick[T](ignored: T, value: i32): i32 { return value; } func Wrap[T](value: T): T requires T: Copy { let atomic = Atomic[i32].Create(Pick[T](value, 1)); return value; } func Suspend(waiter: erased Waiter): i32 { let atomic = Atomic[i32].Create(await waiter.Wait()); return 0; } export func Main(): i32 { return Wrap[i32](42); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let suspend = module'.Functions |> List.find (_.Name >> (=) "Suspend")
        Assert.Equal(Suspending, suspend.ActualExecution)

        let wrapTemplate =
            module'.FunctionTemplates |> List.find (_.Function.Name >> (=) "Wrap")

        let pickTemplate =
            module'.FunctionTemplates |> List.find (_.Function.Name >> (=) "Pick")

        let wrap =
            module'.FunctionApplications
            |> List.find (fun application -> application.TemplateFunctionId = wrapTemplate.Function.FunctionId)

        Assert.Contains(
            module'.FunctionApplications,
            fun application ->
                application.TemplateFunctionId = pickTemplate.Function.FunctionId
                && application.Arguments = wrap.Arguments
        )

        let hir =
            module'
            |> EntryPoint.validateExecutable builtins
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        // The template's access summary is produced on MIR (P5), never by the binder.
        Assert.Equal(AccessSummary.independent, wrapTemplate.Function.AccessSummary)

        Assert.NotEqual(
            AccessSummary.independent,
            (Helpers.contracts builtins hir).Functions[wrapTemplate.Function.FunctionId].AccessSummary
        )

    [<Fact; Trait("Category", "Semantics"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``await-for bodies participate in inferred effect ceilings``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            "module Main; union Option[T] { None, Some(T) } func Allocate(in storage: Allocator): i32 fails AllocError { let items = try List[i32].Create(1); return 0; } func Work(in storage: Allocator): i32 fails AllocError { let values: [i32; 1] = [42]; await for value in values { let item = try Allocate(); } return 0; } export func Main(): i32 { return 42; }"
            |> Helpers.bindKernelFixture context
            |> Helpers.get

        let module' = program.Module
        let work = module'.Functions |> List.find (_.Name >> (=) "Work")
        Assert.False(work.Pure)
        Assert.False(work.NoAlloc)

        program
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> ignore

    [<Fact; Trait("Category", "HIR")>]
    member _.``binding selects Main and HIR is autonomous``() =
        let context = Helpers.semanticContext ()
        let bound = Helpers.bind Helpers.canonical |> Helpers.get

        match bound.Main.Value.Body.Statements with
        | [ BoundReturn(_, { Kind = BoundInt32Constant 42 }, _) ] -> ()
        | statements -> failwithf "unexpected bound body %A" statements

        Assert.Equal(Helpers.i32 context, bound.Main.Value.ResultType)
        let hir = bound |> Hir.lower |> Hir.verify (Helpers.builtins context) |> Helpers.get
        Assert.Contains("return const.i32 42", Hir.dump hir)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR authenticates consuming defer obligations``() =
        let bound =
            Helpers.bind
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Work(take owner: Resource): i32 { defer { owner.Close(); } return owner.Value; } export func Main(): i32 { return Work(Resource { Value: 42 }); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        Hir.verify builtins hir |> Helpers.get |> ignore

        let duplicateCleanup, _ = SemanticContext.addCleanup bound.Module.Context

        for duplicate in [ false; true ] do
            let forged =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirDefer(_, target, captures, origin) as statement ->
                                            if duplicate then
                                                [ statement; HirDefer(duplicateCleanup, target, captures, origin) ]
                                            else
                                                []
                                        | statement -> [ statement ]) }) }

            match Hir.verify builtins forged with
            | Error message -> Assert.Contains((if duplicate then "HIR044" else "HIR046"), message)
            | Ok _ -> failwith "unauthenticated consuming defer obligation was admitted"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged defer action shape``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; export func Main(): i32 { var value = 0; defer { value = 1; } return value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, _, captures, origin) ->
                                        HirDefer(cleanupId, FunctionId.create 999, captures, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forged |> Result.isError)

        let forgedBinary =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(cleanupId, target, captures @ captures, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedBinary |> Result.isError)

        let forgedUnknownLocal =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(
                                            cleanupId,
                                            target,
                                            captures
                                            |> List.map (fun (_, mode, typeId, cleanup) ->
                                                LocalId.create 999, mode, typeId, cleanup),
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedUnknownLocal |> Result.isError)

        let forgedCaptureModeAndType =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(
                                            cleanupId,
                                            target,
                                            captures
                                            |> List.map (fun (local, _, _, cleanup) ->
                                                local, Take, builtins.Bool, cleanup),
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedCaptureModeAndType |> Result.isError)

        let liveHir =
            Helpers.parse
                "module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } return output; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let main =
            liveHir.Bodies
            |> List.find (fun body -> body.FunctionId = liveHir.MainFunctionId.Value)

        let sourceLocal =
            main.Statements
            |> List.choose (function
                | HirLocalDeclaration(local, false, { Kind = HirInt32Constant 1 }, _) -> Some local
                | _ -> None)
            |> List.exactlyOne

        let consume =
            liveHir.Bodies
            |> List.find (fun body -> body.FunctionId <> liveHir.MainFunctionId.Value)

        let forgedRetirement =
            { liveHir with
                Bodies =
                    liveHir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> liveHir.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, _, origin) ->
                                            HirReturn(
                                                local,
                                                { Kind =
                                                    HirCall(
                                                        consume.FunctionId,
                                                        None,
                                                        None,
                                                        [ { Kind =
                                                              HirPass(
                                                                  0,
                                                                  Take,
                                                                  true,
                                                                  None,
                                                                  { Kind = HirLocal sourceLocal
                                                                    Type = builtins.I32
                                                                    Origin = origin }
                                                              )
                                                            Type = builtins.I32
                                                            Origin = origin } ]
                                                    )
                                                  Type = builtins.I32
                                                  Origin = origin },
                                                origin
                                            )
                                        | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedRetirement |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR and MIR reject transfer outside return or aggregate storage``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } func Make(): R { use value = R { Value: 1 }; return take value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let transfer =
            hir.Bodies
            |> List.collect _.Statements
            |> List.pick (function
                | HirReturn(_, ({ Kind = HirTransfer _ } as value), _) -> Some value
                | _ -> None)

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if
                            body.Statements
                            |> List.exists (function
                                | HirReturn(_, { Kind = HirTransfer _ }, _) -> true
                                | _ -> false)
                        then
                            { body with
                                Statements = HirExpressionStatement(transfer, transfer.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(Error "HIR048 invalid storage transfer placement", Hir.verify builtins forgedHir)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = body.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions =
                                                    MirEvaluate
                                                        { Kind =
                                                            MirTransfer(
                                                                false,
                                                                None,
                                                                { Kind = MirUnitConstant
                                                                  Type = builtins.Unit }
                                                            )
                                                          Type = builtins.Unit }
                                                    :: block.Instructions }
                                        else
                                            block) }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic with
        | Error problem when problem.StartsWith("MIR056 invalid storage transfer placement") -> ()
        | result -> failwithf "expected invalid storage transfer rejection, got %A" result

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR admits complete field owners in local declarations and contextual Copy stores but rejects partial owners``
        ()
        =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let contextualCopy =
            Helpers.parse
                "module Main; struct Payload { Values: List[i32]; } struct Pair[B] { Value: Payload; Sibling: B; } struct Destination { Value: Payload; } func Store[B](take source: Pair[B], change destination: Destination) requires B: Copy { destination.Value = source.Value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins contextualCopy |> Result.isOk)

        Assert.True(
            contextualCopy.FunctionTemplates
            |> List.collect (_.Body.Statements)
            |> List.exists (function
                | HirFieldAssignment(_, { Kind = HirTransfer(true, _, { Kind = HirField _ }) }, _) -> true
                | _ -> false)
        )

        let completeLocalOwner =
            Helpers.parse
                "module Main; struct Payload { Values: List[i32]; } struct Pair { Value: Payload; Sibling: i32; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[i32].Create(1); values.AddReserved(42); let source = Pair { Value: Payload { Values: values }, Sibling: 7 }; let payload = source.Value; return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins completeLocalOwner |> Result.isOk)

        Assert.True(
            completeLocalOwner.Bodies
            |> List.collect _.Statements
            |> List.exists (function
                | HirLocalDeclaration(_, _, { Kind = HirTransfer(true, _, { Kind = HirField _ }) }, _) -> true
                | _ -> false)
        )

        let partialOwner =
            Helpers.parse
                "module Main; @move_only struct Token { Value: i32; } struct Pair { First: Token; Second: Token; } export func Main(): i32 { let pair = Pair { First: Token { Value: 1 }, Second: Token { Value: 2 } }; return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins partialOwner |> Result.isOk)

        let main =
            partialOwner.Bodies
            |> List.find (fun body -> body.FunctionId = partialOwner.MainFunctionId.Value)

        let pairDefinition =
            partialOwner.Types |> List.find (fun definition -> definition.Name = "Pair")

        let firstField =
            pairDefinition.Fields |> List.find (fun field -> field.Name = "First")

        let ownerLocal, ownerType =
            main.Statements
            |> List.pick (function
                | HirLocalDeclaration(local, _, value, _) when value.Type = pairDefinition.TypeId ->
                    Some(local, value.Type)
                | _ -> None)

        let origin = TextRange.create 0 1

        let projected: HirExpression =
            { Kind =
                HirField(
                    { Kind = HirLocal ownerLocal
                      Type = ownerType
                      Origin = origin },
                    firstField.FieldId
                )
              Type = firstField.Type
              Origin = origin }

        let forgedValue: HirExpression =
            { Kind = HirTransfer(true, None, projected)
              Type = firstField.Type
              Origin = origin }

        let forged =
            { partialOwner with
                Bodies =
                    partialOwner.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> partialOwner.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirLocalDeclaration(local, _, _, _) as declaration when local = ownerLocal ->
                                            [ declaration
                                              HirLocalDeclaration(LocalId.create 998, false, forgedValue, origin) ]
                                        | statement -> [ statement ]) }) }

        Assert.Equal(Error "HIR048 invalid storage transfer placement", Hir.verify builtins forged)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects a transferred field store without destination authority``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; struct Holder { Value: List[i32]; } export func Main(in storage: Allocator): i32 { var source = List[i32].Create(1) catch { _ => trap, }; var holder = Holder { Value: List[i32].Create(1) catch { _ => trap, } }; holder.Value = source; return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins hir |> Result.isOk)

        let destination =
            hir.Bodies
            |> List.collect _.Statements
            |> List.pick (function
                | HirFieldAssignment({ Kind = HirField({ Kind = HirLocal local }, _) }, _, _) -> Some local
                | _ -> None)

        let mutable changed = 0

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local, true, value, origin) when local = destination ->
                                        changed <- changed + 1
                                        HirLocalDeclaration(local, false, value, origin)
                                    | statement -> statement) }) }

        Assert.Equal(1, changed)
        Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR preserves MutableSpan field types and authenticates their storage slot``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; struct Holder { S: MutableSpan[i32]; } func Store(h: Holder, dst: MutView[Holder]) { dst.S = h.S; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins hir |> Result.isOk)

        let rewriteStore rewrite =
            let mutable changed = 0

            let rewritten =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            if body.Name <> "Store" then
                                body
                            else
                                { body with
                                    Statements =
                                        body.Statements
                                        |> List.map (function
                                            | HirFieldAssignment(target, value, origin) ->
                                                changed <- changed + 1
                                                rewrite target value origin
                                            | statement -> statement) }) }

            Assert.Equal(1, changed)
            rewritten

        let wrongSlotValue =
            rewriteStore (fun target value origin ->
                HirFieldAssignment(
                    target,
                    { Kind = HirInt32Constant 7
                      Type = builtins.I32
                      Origin = value.Origin },
                    origin
                ))

        Assert.Equal(Error "HIR004 malformed statement", Hir.verify builtins wrongSlotValue)

        let forgedProjection =
            rewriteStore (fun target value origin ->
                Assert.Equal(value.Type, target.Type)
                Assert.NotEqual(target.Type, builtins.I32)
                HirFieldAssignment({ target with Type = builtins.I32 }, value, origin))

        Assert.Equal(Error "HIR010 invalid field projection", Hir.verify builtins forgedProjection)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR authenticates cleanup owner and complete field coverage for with-update products``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct Handle { Value: i32; N: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { use h = Handle { Value: 0, N: 2 }; use other = Handle { Value: 1, N: 3 }; use k = take h with { Value: 40 }; return k.Value + k.N + other.Value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins hir |> Result.isOk)

        let mainBody = hir.Bodies |> List.find (fun body -> body.Name = "Main")

        let isCarrier (value: HirExpression) =
            match value.Kind with
            | HirTransfer(true, Some _, { Kind = HirField({ Kind = HirLocal _ }, _) }) -> true
            | _ -> false

        let updateIndex =
            mainBody.Statements
            |> List.findIndex (function
                | HirUse(_, _, _, { Kind = HirProduct(_, fields) }, _) -> fields |> List.exists (snd >> isCarrier)
                | _ -> false)

        let (ownerLocal, carrierField, _) =
            mainBody.Statements
            |> List.skip updateIndex
            |> List.tryPick (function
                | HirUse(_, _, _, { Kind = HirProduct(_, fields) }, _) ->
                    fields
                    |> List.tryPick (fun (field, value) ->
                        match value.Kind with
                        | HirTransfer(true, Some cleanup, { Kind = HirField({ Kind = HirLocal owner }, _) }) ->
                            Some(owner, field, cleanup)
                        | _ -> None)
                | _ -> None)
            |> Option.get

        let otherCleanup =
            mainBody.Statements
            |> List.take updateIndex
            |> List.tryPick (function
                | HirUse(cleanup, local, _, _, _) when local <> ownerLocal -> Some cleanup
                | _ -> None)
            |> Option.get

        let rewriteCarrier (rewriteFields: (FieldId * HirExpression) list -> (FieldId * HirExpression) list) =
            let mutable changed = 0

            let rewritten =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirUse(cleanup,
                                                 local,
                                                 target,
                                                 ({ Kind = HirProduct(typeId, fields) } as value),
                                                 origin) when fields |> List.exists (snd >> isCarrier) ->
                                            changed <- changed + 1

                                            HirUse(
                                                cleanup,
                                                local,
                                                target,
                                                { value with
                                                    Kind = HirProduct(typeId, rewriteFields fields) },
                                                origin
                                            )
                                        | statement -> statement) }) }

            Assert.Equal(1, changed)
            rewritten

        let setCarrierCleanup cleanup =
            rewriteCarrier (fun fields ->
                fields
                |> List.map (fun (field, value) ->
                    match value.Kind with
                    | HirTransfer(true, Some _, source) when field = carrierField ->
                        field,
                        { value with
                            Kind = HirTransfer(true, Some cleanup, source) }
                    | _ -> field, value))

        let unknownOwner = setCarrierCleanup (CleanupId.create 999)
        Assert.Equal(Error "HIR047 invalid cleanup transfer disarm", Hir.verify builtins unknownOwner)

        let otherOwner = setCarrierCleanup otherCleanup
        Assert.Equal(Error "HIR047 invalid cleanup transfer disarm", Hir.verify builtins otherOwner)

        let incompleteCoverage =
            rewriteCarrier (fun fields -> fields |> List.filter (fun (field, _) -> field = carrierField))

        Assert.True(Hir.verify builtins incompleteCoverage |> Result.isError)

        let mismatchedCoverage =
            rewriteCarrier (fun fields ->
                fields
                |> List.map (fun (field, value) ->
                    if field = carrierField then
                        field, value
                    else
                        carrierField, value))

        Assert.True(Hir.verify builtins mismatchedCoverage |> Result.isError)

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("module Main; func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(x): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(storage: Allocator): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(in first: Allocator, in second: Allocator): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(): nope { return 42; }")>]
    [<InlineData("module Main;")>]
    member _.``invalid entry contracts fail closed``(text: string) =
        Assert.True(Helpers.bind text |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``duplicate Main is one name bound twice before entry policy``() =
        let result =
            let context = Helpers.semanticContext ()

            Helpers.parse "module Main; export func Main(): i32 { return 1; } export func Main(): i32 { return 2; }"
            |> Binding.bindModule context

        match result with
        | Error diagnostics -> Assert.Equal<string list>([ "SEM370" ], diagnostics |> List.map _.Id |> List.distinct)
        | Ok _ -> failwith "two Main functions in one module must not bind"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects invalid types and calls``() =
        let context = Helpers.semanticContext ()
        let valid = Helpers.verifiedHir 1 |> Hir.value
        let body = valid.Bodies |> List.exactlyOne

        let invalidType =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                valid.Types
                [ { body with
                      ResultType = TypeId.create 0 } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidType |> Result.isError)

        let badCall: HirExpression =
            { Kind = HirCall(FunctionId.create 999, None, None, [])
              Type = Helpers.i32 context
              Origin = TextRange.create 0 1 }

        let invalidCall =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                valid.Types
                [ { body with
                      Statements = [ HirReturn(LocalId.create 999, badCall, TextRange.create 0 1) ] } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidCall |> Result.isError)

        let invalidRelations =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 99; Path = [] } ]) ]
            |> Helpers.get

        let invalidRelationRoot =
            { valid with
                Bodies =
                    [ { body with
                          Relations = invalidRelations } ] }

        Assert.True(Hir.verify (Helpers.builtins context) invalidRelationRoot |> Result.isError)

        let invalidMainParameter =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                valid.Types
                [ { body with
                      Parameters =
                          [ { LocalId = LocalId.create 999
                              Role = Ordinary
                              Mode = Look
                              Type = (Helpers.builtins context).Allocator
                              Origin = TextRange.create 0 1 } ] } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidMainParameter |> Result.isError)

        let recursiveTypeId = TypeId.create 999

        let recursiveType: HirTypeDefinition =
            { TypeId = recursiveTypeId
              Name = "Recursive"
              Kind = HirStruct
              Representation = None
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Self"
                    Type = recursiveTypeId } ]
              Cases = []
              FiniteScalar = None }

        let invalidRecursive =
            Hir.createUnchecked valid.Context valid.ModuleName valid.MainFunctionId.Value [ recursiveType ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidRecursive |> Result.isError)

        let builtinType =
            { recursiveType with
                TypeId = (Helpers.builtins context).Allocator
                Fields = [] }

        let invalidBuiltin =
            Hir.createUnchecked valid.Context valid.ModuleName valid.MainFunctionId.Value [ builtinType ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidBuiltin |> Result.isError)

        let opaqueWithCase =
            { recursiveType with
                Kind = HirOpaque(Helpers.i32 context)
                Fields =
                    [ { FieldId = FieldId.create 998
                        Name = "Value"
                        Type = Helpers.i32 context } ]
                Cases =
                    [ { CaseId = CaseId.create 999
                        Name = "Forged"
                        Fields = []
                        DiscriminantBits = None
                        FlagsRole = OrdinaryEnumCase } ] }

        let invalidOpaque =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                [ opaqueWithCase ]
                valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidOpaque |> Result.isError)

        let allocatorProgram =
            Helpers.parse "module Main; export func Main(in storage: Allocator): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let allocatorBody = allocatorProgram.Bodies |> List.exactlyOne
        let allocatorParameter = allocatorBody.Parameters |> List.exactlyOne

        let invalidAllocatorLocal =
            { allocatorProgram with
                Bodies =
                    [ { allocatorBody with
                          Statements =
                              HirLocalDeclaration(
                                  LocalId.create 998,
                                  false,
                                  { Kind = HirLocal allocatorParameter.LocalId
                                    Type = (Helpers.builtins context).Allocator
                                    Origin = TextRange.create 0 1 },
                                  TextRange.create 0 1
                              )
                              :: allocatorBody.Statements } ] }

        Assert.True(Hir.verify (Helpers.builtins context) invalidAllocatorLocal |> Result.isError)

        let transportedAllocatorProgram =
            Helpers.parse
                "module Main; func Inspect(in storage: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Inspect(in: storage); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let inspectBody =
            transportedAllocatorProgram.Bodies
            |> List.find (fun candidate -> candidate.FunctionId <> transportedAllocatorProgram.MainFunctionId.Value)

        let replaceInspect replacement =
            { transportedAllocatorProgram with
                Bodies =
                    transportedAllocatorProgram.Bodies
                    |> List.map (fun candidate ->
                        if candidate.FunctionId = inspectBody.FunctionId then
                            replacement
                        else
                            candidate) }

        let invalidAllocatorParameter =
            replaceInspect
                { inspectBody with
                    Parameters =
                        inspectBody.Parameters
                        |> List.map (fun parameter ->
                            { parameter with
                                Role = UsingCapability }) }

        Assert.True(
            Hir.verify (Helpers.builtins context) invalidAllocatorParameter
            |> Result.isError
        )

        let invalidAllocatorFailure =
            replaceInspect
                { inspectBody with
                    FailureType = Some((Helpers.builtins context).Allocator) }

        Assert.True(Hir.verify (Helpers.builtins context) invalidAllocatorFailure |> Result.isError)

        let applicationContext = Helpers.semanticContext ()

        let applicationProgram =
            Helpers.parse
                "module Main; func Entry[T](): i32 { return 42; } export func Main(): i32 { return Entry[i32](); }"
            |> Binding.bindModule applicationContext
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins applicationContext))
            |> Helpers.get
            |> Hir.lower

        let application = applicationProgram.FunctionApplications |> List.exactlyOne

        let invalidApplicationMain =
            { applicationProgram with
                MainFunctionId = Some application.FunctionId }

        Assert.True(
            Hir.verify (Helpers.builtins applicationContext) invalidApplicationMain
            |> Result.isError
        )

        let invalidApplicationArity =
            { applicationProgram with
                FunctionApplications = [ { application with Arguments = [] } ] }

        Assert.True(
            Hir.verify (Helpers.builtins applicationContext) invalidApplicationArity
            |> Result.isError
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects forged Box patterns and infers composite ownership``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.parse
                "module Main; func Inspect(take box: Box[i32]): i32 { return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let inspect =
            valid.Bodies
            |> List.find (fun body -> body.FunctionId <> valid.MainFunctionId.Value)

        let parameter = inspect.Parameters |> List.exactlyOne
        let origin = TextRange.create 0 1

        let subject: HirExpression =
            { Kind = HirLocal parameter.LocalId
              Type = parameter.Type
              Origin = origin }

        let value: HirExpression =
            { Kind = HirInt32Constant 42
              Type = builtins.I32
              Origin = origin }

        let matched: HirExpression =
            { Kind =
                HirMatch(
                    subject,
                    LocalId.create 998,
                    [ { Pattern = HirWildcard
                        Selection = None
                        Condition = None
                        Value = value
                        Origin = origin } ],
                    LocalId.create 997
                )
              Type = builtins.I32
              Origin = origin }

        let forgedSubject =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                Statements = [ HirReturn(LocalId.create 995, matched, origin) ] }
                        else
                            body) }

        Assert.True(Hir.verify builtins forgedSubject |> Result.isError)

        let duplicate = LocalId.create 996

        let forgedAlias =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                Statements = HirLocalDeclaration(duplicate, false, subject, origin) :: body.Statements }
                        else
                            body) }

        match Hir.verify builtins forgedAlias with
        | Error message -> Assert.Equal("HIR043 Box owner requires fresh provenance", message)
        | Ok _ -> failwith "forged Box alias reached MIR"

        let allocationContext = Helpers.semanticContext ()
        let allocationBuiltins = Helpers.builtins allocationContext

        let allocation =
            Helpers.parse
                "module Main; func Consume(take box: Box[i32]): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { var box = try Box[i32].Create(42); return Consume(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"
            |> Binding.bindModule allocationContext
            |> Result.bind (EntryPoint.validateExecutable allocationBuiltins)
            |> Helpers.get
            |> Hir.lower

        let mutableBoxBody, mutableBoxLocal, initializer, declarationOrigin =
            allocation.Bodies
            |> List.pick (fun body ->
                body.Statements
                |> List.tryPick (function
                    | HirLocalDeclaration(local, true, value, declarationOrigin) when
                        value.Type <> allocationBuiltins.I32
                        ->
                        Some(body, local, value, declarationOrigin)
                    | _ -> None))

        // Replacing an obligation-free Box by assignment is admitted in HIR; MIR
        // reclaims the old storage at the store (native evidence: the FFI counter
        // test "view writes reclaim old storage and evaluate computed receivers once").
        let boxReplacement =
            { allocation with
                Bodies =
                    allocation.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = mutableBoxBody.FunctionId then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (fun statement ->
                                        match statement with
                                        | HirLocalDeclaration(local, _, _, _) when local = mutableBoxLocal ->
                                            [ statement
                                              HirAssignment(mutableBoxLocal, initializer, declarationOrigin) ]
                                        | _ -> [ statement ]) }
                        else
                            body) }

        match Hir.verify allocationBuiltins boxReplacement with
        | Ok _ -> ()
        | Error message -> failwithf "obligation-free Box replacement was rejected: %s" message

        let forgedFailure =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                FailureType = Some parameter.Type }
                        else
                            body) }

        match Hir.verify builtins forgedFailure with
        | Error message -> Assert.Equal("HIR007 invalid body", message)
        | Ok _ -> failwith "forged Box failure type reached MIR"

        let authorityContext = Helpers.semanticContext ()
        let authorityBuiltins = Helpers.builtins authorityContext

        let authoritySource =
            "module Main; interface Owner { func Observe(value: Self, take box: Box[i32]): i32; } struct Cell { Id: i32; } conform Cell to Owner { func Observe(value: Cell, take box: Box[i32]): i32 { return 42; } } func Use[T](value: T, take box: Box[i32]): i32 requires T: Owner { return T.Observe(value, take box); } func Run(in storage: Allocator): i32 fails AllocError { let cell = Cell { Id: 1 }; let box = try Box[i32].Create(42); return Use[Cell](cell, take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let authorityHir =
            Helpers.parse authoritySource
            |> Binding.bindModule authorityContext
            |> Result.bind (EntryPoint.validateExecutable authorityBuiltins)
            |> Helpers.get
            |> Hir.lower

        let forgedAuthority =
            { authorityHir with
                Interfaces =
                    authorityHir.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        ParameterModes =
                                            method'.ParameterModes
                                            |> List.map (function
                                                | Take -> Look
                                                | mode -> mode) }) }) }

        Assert.True(Hir.verify authorityBuiltins forgedAuthority |> Result.isError)

        let boxType = parameter.Type

        let holder: HirTypeDefinition =
            { TypeId = TypeId.create 999
              Name = "Holder"
              Kind = HirStruct
              Representation = None
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Value"
                    Type = boxType } ]
              Cases = []
              FiniteScalar = None }

        Assert.True(
            Hir.verify
                builtins
                { valid with
                    Types = valid.Types @ [ holder ]
                    TypeModules = Map.add holder.TypeId "Main" valid.TypeModules }
            |> Result.isOk
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects forged Change authority``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Edit(change value: i32): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirLocalDeclaration(local, true, value, origin) ->
                                            HirLocalDeclaration(local, false, value, origin)
                                        | statement -> statement) }) }

        Assert.True(Hir.verify (Helpers.builtins context) forged |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects a captured failure call outside its boundary``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { return F() catch { .Bad => 42, }; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, { Kind = HirCatch(call, _, _, _) }, origin) ->
                                            HirReturn(local, call, origin)
                                        | statement -> statement) }) }

        match Hir.verify (Helpers.builtins context) forged with
        | Error message -> Assert.Equal("HIR035 captured failure edge escaped its boundary", message)
        | Ok _ -> failwith "forged captured failure reached MIR"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier authenticates nominal Result control``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.bindKernelFixture
                context
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): i32 fails E { fail E.Bad; } func G(): Result[i32,E] { return attempt F(); } export func Main(): i32 { return match G() { .Ok(value) => value, .Err(_) => 42, }; }"
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                AuthenticatedTypes = valid.AuthenticatedTypes |> Map.remove ResultType }

        Assert.True(Hir.verify (Helpers.builtins context) forged |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier authenticates Take and retirement``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let main =
            valid.Bodies
            |> List.find (fun body -> body.FunctionId = valid.MainFunctionId.Value)

        let retiredLocal =
            main.Statements
            |> List.pick (function
                | HirLocalDeclaration(local, _, _, _) -> Some local
                | _ -> None)

        let useAfterTake =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirReturn _ as returned ->
                                            [ HirExpressionStatement(
                                                  { Kind = HirLocal retiredLocal
                                                    Type = Helpers.i32 context
                                                    Origin = TextRange.create 0 1 },
                                                  TextRange.create 0 1
                                              )
                                              returned ]
                                        | statement -> [ statement ]) }) }

        Assert.True(Hir.verify (Helpers.builtins context) useAfterTake |> Result.isError)

        let generic =
            Helpers.parse
                "module Main; func Consume[T](take value: T): T { return value; } func Forward[T](take value: T): T { return Consume[T](take value); } export func Main(): i32 { return Forward[i32](42); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let implicitNonCopy =
            { generic with
                FunctionTemplates =
                    generic.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                { template.Body with
                                    Statements =
                                        template.Body.Statements
                                        |> List.map (function
                                            | HirReturn(local,
                                                        ({ Kind = HirCall(target, failureType, failure, arguments) } as call),
                                                        origin) ->
                                                HirReturn(
                                                    local,
                                                    { call with
                                                        Kind =
                                                            HirCall(
                                                                target,
                                                                failureType,
                                                                failure,
                                                                arguments
                                                                |> List.map (fun argument ->
                                                                    match argument.Kind with
                                                                    | HirPass(index, Take, true, disarm, passed) ->
                                                                        { argument with
                                                                            Kind =
                                                                                HirPass(
                                                                                    index,
                                                                                    Take,
                                                                                    false,
                                                                                    disarm,
                                                                                    passed
                                                                                ) }
                                                                    | _ -> argument)
                                                            ) },
                                                    origin
                                                )
                                            | statement -> statement) } }) }

        Assert.True(Hir.verify (Helpers.builtins context) implicitNonCopy |> Result.isError)
