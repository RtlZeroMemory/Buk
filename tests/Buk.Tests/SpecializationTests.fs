namespace Buk.Tests

open Buk.Codegen

open System
open System.IO
open System.Runtime.CompilerServices
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

module private ConformanceIndexTestFacts =
    let row identity parameter : MirConformance =
        { ConformanceId = ConformanceId.create identity
          ParentConformanceId = None
          Parameters =
            [ { TypeId = parameter
                Kind = ConcreteTypeKind } ]
          Constraints = []
          TargetTypeId = parameter
          InterfaceId = InterfaceId.create 1
          InterfaceArguments = []
          AssociatedTypes = []
          AssociatedConsts = []
          AssociatedRelations = []
          MethodBindings = [] }

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let temporary force =
        let rows = [ row 100 (TypeId.create 10) ]
        let index = MirFacts.conformanceIndex rows

        if force then
            MirFacts.selectExactConformance
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                index
                (TypeId.create 20)
                rows.Head.InterfaceId
                []
            |> ignore

        WeakReference<MirConformance list>(rows), WeakReference<MirConformanceIndex>(index)

[<Trait("Slice", "semantics")>]
type SpecializationTests() =
    [<Fact; Trait("Category", "Specialization")>]
    member _.``MIR conformance indexes share exact lists with concurrent publication and weak retention``() =
        let temporary =
            [ ConformanceIndexTestFacts.temporary false
              ConformanceIndexTestFacts.temporary true ]

        for _ in 1..3 do
            GC.Collect()
            GC.WaitForPendingFinalizers()

        Assert.All(
            temporary,
            fun (rows, index) ->
                Assert.False(fst (rows.TryGetTarget()))
                Assert.False(fst (index.TryGetTarget()))
        )

        let first = ConformanceIndexTestFacts.row 1 (TypeId.create 10)
        let last = ConformanceIndexTestFacts.row 1 (TypeId.create 11)
        let rows = [ first; last ]
        let published = Array.zeroCreate<MirConformanceIndex> 32

        System.Threading.Tasks.Parallel.For(
            0,
            published.Length,
            fun position -> published[position] <- MirFacts.conformanceIndex rows
        )
        |> ignore

        Assert.All(published, fun index -> Assert.Same(published[0], index))
        Assert.Same(published[0], MirFacts.conformanceIndex rows)
        Assert.Same(rows, MirFacts.conformanceRows published[0])

        let select index =
            MirFacts.selectExactConformance
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                index
                (TypeId.create 20)
                first.InterfaceId
                []

        let expected =
            MirFacts.ExactConformance(last, Map.ofList [ TypeId.create 11, TypeId.create 20 ])

        Assert.All(published, fun index -> Assert.Equal(expected, select index))

        let cloned = rows |> List.toArray |> Array.toList |> MirFacts.conformanceIndex
        Assert.NotSame(published[0], cloned)
        Assert.Equal(expected, select cloned)
        let reversed = MirFacts.conformanceIndex (List.rev rows)
        Assert.NotSame(published[0], reversed)

        Assert.Equal(
            MirFacts.ExactConformance(first, Map.ofList [ TypeId.create 10, TypeId.create 20 ]),
            select reversed
        )

        let nonmatchingLast =
            { last with
                Parameters = []
                TargetTypeId = TypeId.create 21 }

        let changed = MirFacts.conformanceIndex [ first; nonmatchingLast ]
        Assert.NotSame(published[0], changed)

        Assert.Equal(
            MirFacts.ExactConformance(first, Map.ofList [ TypeId.create 10, TypeId.create 20 ]),
            select changed
        )

        let wrongArity =
            rows
            |> List.map (fun row ->
                { row with
                    InterfaceArguments = [ TypeId.create 20 ] })
            |> MirFacts.conformanceIndex

        Assert.NotSame(published[0], wrongArity)
        Assert.Equal(MirFacts.NoExactConformance, select wrongArity)
        let empty = MirFacts.conformanceIndex []
        Assert.Same(empty, MirFacts.conformanceIndex [])
        Assert.Empty(MirFacts.conformanceRows empty)
        Assert.Equal(MirFacts.NoExactConformance, select empty)

    [<Fact; Trait("Category", "Specialization")>]
    member _.``MIR conformance indexes preserve duplicate rows and snapshot selection``() =
        let interfaceId = InterfaceId.create 1
        let parameter = TypeId.create 10
        let otherParameter = TypeId.create 11
        let actual = TypeId.create 20

        let row identity parameter : MirConformance =
            { ConformanceId = ConformanceId.create identity
              ParentConformanceId = None
              Parameters =
                [ { TypeId = parameter
                    Kind = ConcreteTypeKind } ]
              Constraints = []
              TargetTypeId = parameter
              InterfaceId = interfaceId
              InterfaceArguments = []
              AssociatedTypes = []
              AssociatedConsts = []
              AssociatedRelations = []
              MethodBindings = [] }

        let select rows =
            MirFacts.selectExactConformance
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                (MirFacts.conformanceIndex rows)
                actual
                interfaceId
                []

        let first = row 1 parameter
        let last = row 1 otherParameter

        Assert.Equal(MirFacts.ExactConformance(last, Map.ofList [ otherParameter, actual ]), select [ first; last ])
        Assert.Equal(MirFacts.ExactConformance(first, Map.ofList [ parameter, actual ]), select [ last; first ])
        Assert.Equal(MirFacts.AmbiguousExactConformance, select [ first; row 2 otherParameter ])

        Assert.Equal(
            MirFacts.NoExactConformance,
            select
                [ { first with
                      InterfaceArguments = [ actual ] } ]
        )

        Assert.Equal(
            MirFacts.NoExactConformance,
            select
                [ { first with
                      InterfaceId = InterfaceId.create 2 } ]
        )

        let child =
            { first with
                ConformanceId = ConformanceId.create 2
                ParentConformanceId = Some first.ConformanceId }

        Assert.Equal(MirFacts.ExactConformance(child, Map.ofList [ parameter, actual ]), select [ child; first ])

    [<Fact; Trait("Category", "Specialization")>]
    member _.``MIR conformance index retains matching work charges across duplicate rows``() =
        let bound =
            Helpers.bind
                "module Main; struct Cell { Value: i32; } interface Mark { } conform Cell to Mark; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let body = MirLowering.lower builtins hir
        let definition = body.Types |> List.find (fun value -> value.Name = "Cell")

        let tuple =
            { definition with
                Kind = MirTuple(List.replicate 131071 builtins.I32) }

        let conformance = body.Conformances.Head

        let select index =
            MirFacts.selectExactConformance
                Map.empty
                Map.empty
                (Map.ofList [ tuple.TypeId, tuple ])
                Map.empty
                index
                tuple.TypeId
                conformance.InterfaceId
                []

        let accepted = MirFacts.conformanceIndex (List.replicate 8 conformance)
        let rejected = MirFacts.conformanceIndex (List.replicate 9 conformance)

        // Each row charges its root and every equal tuple element. Exactly the
        // admitted limit succeeds; a warmed index never retains match work.
        for _ in 1..2 do
            Assert.Equal(MirFacts.ExactConformance(conformance, Map.empty), select accepted)

            let error =
                Assert.Throws<InvalidOperationException>(fun () -> select rejected |> ignore)

            Assert.Equal("BND001 MIR conformance matching exceeds the admitted work budget", error.Message)

        Assert.Equal(MirFacts.ExactConformance(conformance, Map.empty), select accepted)

    [<Fact; Trait("Category", "Specialization")>]
    member _.``MIR conformance indexes read current catalogs and absent prerequisites on every selection``() =
        let bound =
            Helpers.bind
                "module Main; struct Cell { Value: i32; } interface Mark { } conform Cell to Mark; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let body = MirLowering.lower builtins hir
        let definition = body.Types |> List.find (fun value -> value.Name = "Cell")

        let pattern =
            { definition with
                TypeId = TypeId.create 100000
                Kind = MirTuple [ builtins.I32 ] }

        let actual =
            { pattern with
                TypeId = TypeId.create 100001 }

        let row =
            { body.Conformances.Head with
                TargetTypeId = pattern.TypeId }

        let rows = [ row; row ]
        let index = MirFacts.conformanceIndex rows
        Assert.Same(rows, MirFacts.conformanceRows index)

        let select definitions applications =
            MirFacts.selectExactConformance
                Map.empty
                applications
                definitions
                Map.empty
                index
                actual.TypeId
                row.InterfaceId
                []

        let matching = Map.ofList [ pattern.TypeId, pattern; actual.TypeId, actual ]

        let differing =
            Map.add
                actual.TypeId
                { actual with
                    Kind = MirTuple [ builtins.U32 ] }
                matching

        let expected = MirFacts.ExactConformance(row, Map.empty)
        Assert.Equal(expected, select matching Map.empty)
        Assert.Equal(MirFacts.NoExactConformance, select differing Map.empty)
        Assert.Equal(expected, select matching Map.empty)

        // Application meaning is also a current query input. These rows take
        // precedence over tuple definitions in the existing matching owner.
        let application typeId arguments : MirTypeApplication =
            { TypeId = typeId
              TemplateTypeId = TypeId.create 100002
              Arguments = arguments
              FieldIds = []
              CaseIds = []
              Concrete = true }

        let applications =
            Map.ofList
                [ pattern.TypeId, application pattern.TypeId [ builtins.I32 ]
                  actual.TypeId, application actual.TypeId [ builtins.U32 ] ]

        Assert.Equal(MirFacts.NoExactConformance, select matching applications)
        Assert.Equal(expected, select matching Map.empty)

        let parameter = TypeId.create 100003
        let required = InterfaceId.create 100004

        let generic =
            { row with
                Parameters =
                    [ { TypeId = parameter
                        Kind = ConcreteTypeKind } ]
                TargetTypeId = parameter
                Constraints =
                    [ { Subject = parameter
                        InterfaceId = required
                        Arguments = [] } ] }

        let genericIndex = MirFacts.conformanceIndex [ generic ]

        let selectAvailable available =
            MirFacts.selectExactConformanceWithConstraints
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                genericIndex
                available
                actual.TypeId
                generic.InterfaceId
                []

        let absent = [ builtins.I32, required, [] ]
        let present = [ actual.TypeId, required, [] ]
        Assert.Equal(MirFacts.NoExactConformance, selectAvailable absent)

        Assert.Equal(
            MirFacts.ExactConformance(generic, Map.ofList [ parameter, actual.TypeId ]),
            selectAvailable present
        )

        Assert.Equal(MirFacts.NoExactConformance, selectAvailable absent)

    [<Fact; Trait("Category", "Specialization")>]
    member _.``interface prerequisite expansion bounds changing instances``() =
        let error =
            Assert.Throws<InvalidOperationException>(fun () ->
                Specialization.expandPrerequisites (fun instance -> [ instance + 1 ]) [ 0 ]
                |> ignore)

        Assert.StartsWith("BND001 interface prerequisite expansion", error.Message)

    [<Fact; Trait("Category", "Specialization"); Trait("Category", "Native")>]
    member _.``strict child specialization is selected``() =
        let source =
            "module Main; struct Holder[T] { Value: T; } interface Readable { func Read(value: Self): i32; } conform[T] Holder[T] to Readable { func Read(value: Holder[T]): i32 { return 1; } } conform Holder[i32] to Readable { func Read(value: Holder[i32]): i32 { return value.Value; } } func Get[T](value: T): i32 requires T: Readable { return T.Read(value); } export func Main(): i32 { return Get[Holder[i32]](Holder[i32] { Value: 42 }); }"

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let child = bound.Conformances |> List.find (_.Parameters.IsEmpty)
        Assert.True(child.ParentConformanceId.IsSome)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Specialization")>]
    [<InlineData("module Main; struct Holder[T] { Value: T; } interface Mark { } conform[T] Holder[T] to Mark; conform[X] Holder[X] to Mark;",
                 "SEM293")>]
    [<InlineData("module Main; struct Pair[A,B] { Left: A; Right: B; } interface Mark { } conform[T] Pair[T,i32] to Mark; conform[T] Pair[i32,T] to Mark;",
                 "SEM294")>]
    member _.``non-strict and sibling specializations fail closed``(source: string, expected: string) =
        match source |> Helpers.parse |> Binding.bindModule (Helpers.semanticContext ()) with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "invalid specialization was accepted"

    [<Fact; Trait("Category", "Specialization")>]
    member _.``specialization preserves associated public contract``() =
        let source =
            "module Main; struct Holder[T] { Value: T; } interface Tagged { type Item; } conform[T] Holder[T] to Tagged { type Item = T; } conform Holder[i32] to Tagged { type Item = bool; }"

        match source |> Helpers.parse |> Binding.bindModule (Helpers.semanticContext ()) with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM296")
        | Ok _ -> failwith "contract-changing specialization was accepted"

    [<Fact; Trait("Category", "Specialization"); Trait("Category", "HKT")>]
    member _.``constructor specialization records its parent``() =
        let source =
            "module Main; union Outcome[T,E] { Ok(T), Error(E) } interface Preserve { func Keep[A](take value: Self[A]): Self[A]; } conform[E] Outcome[_,E] to Preserve { func Keep[A](take value: Outcome[A,E]): Outcome[A,E] { return take value; } } conform Outcome[_,i32] to Preserve { func Keep[A](take value: Outcome[A,i32]): Outcome[A,i32] { return take value; } }"

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let child = bound.Conformances |> List.find (_.Parameters.IsEmpty)
        Assert.True(child.ParentConformanceId.IsSome)

    [<Fact; Trait("Category", "Specialization"); Trait("Category", "SourceFree")>]
    member _.``source-free selection preserves sealed specialization``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context
        let package = StableKey.create "specialization_source_free" |> Helpers.get
        let signer, verifier = ProjectionAuthority.createEphemeral ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-specialization-" + Guid.NewGuid().ToString("N"))

        let path = Path.Combine(root, "specialization.bki")
        Directory.CreateDirectory root |> ignore

        try
            let bound =
                "module Library; export struct Holder[T] { Value: T; } export interface Readable { func Read(value: Self): i32; } conform[T] Holder[T] to Readable { func Read(value: Holder[T]): i32 { return 1; } } conform Holder[i32] to Readable { func Read(value: Holder[i32]): i32 { return value.Value; } } export func Get[T](value: T): i32 requires T: Readable { return T.Read(value); }"
                |> Helpers.parse
                |> Binding.bindModule context
                |> Helpers.get

            let preliminary =
                Service.projectPackageInterface package "test" builtins bound [] None None
                |> Helpers.get

            let overlay =
                Projection.publicAbiTypeKeys
                    preliminary.Declarations
                    preliminary.TypeApplications
                    preliminary.FixedArrays
                |> Set.toList
                |> List.map (fun key -> key, { Size = 4; Alignment = 4 })
                |> Projection.targetOverlay target.Triple 64

            let projection =
                Service.projectPackageInterface package "test" builtins bound [ overlay ] None None
                |> Helpers.get

            let child =
                projection.Conformances
                |> List.tryFind (_.GenericParameters.IsEmpty)
                |> Option.defaultWith (fun () ->
                    failwithf "projected conformances: %A" (projection.Conformances |> List.map _.GenericParameters))

            Assert.True(child.ParentConformanceKey.IsSome)

            let forged =
                { projection with
                    Conformances =
                        projection.Conformances
                        |> List.map (fun conformance ->
                            if conformance.ConformanceKey = child.ConformanceKey then
                                { conformance with
                                    ParentConformanceKey = Some child.ConformanceKey }
                            else
                                conformance) }

            match Projection.emit signer (path + ".forged") forged with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "expected forged specialization rejection, got %A" result

            let stale =
                { projection with
                    Conformances =
                        projection.Conformances
                        |> List.map (fun conformance ->
                            if conformance.ConformanceKey = child.ConformanceKey then
                                { conformance with
                                    ParentConformanceKey = None }
                            else
                                conformance) }

            match Projection.emit signer (path + ".stale") stale with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "expected stale specialization rejection, got %A" result

            match
                Projection.semanticPackageDiff
                    projection.Declarations
                    projection.FixedArrays
                    projection.Conformances
                    stale.Declarations
                    stale.FixedArrays
                    stale.Conformances
            with
            | [ Changed(key, [ "conformance" ]) ] -> Assert.Equal(child.ConformanceKey, key)
            | changes -> failwithf "unexpected specialization API diff: %A" changes

            Projection.emit signer path projection |> Helpers.get |> ignore

            let dependency =
                Service.loadSourceFreeDependency verifier package "test" path |> Helpers.get

            let compiled =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create 92)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Library.{Get, Holder}; export func Main(): i32 { return Get[Holder[i32]](Holder[i32] { Value: 42 }); }")
                    dependency
                |> Helpers.get

            Assert.NotEmpty(NativeObjects.entries compiled.Artifact.Objects)
            let ready: UncheckedMir = Pipeline.value compiled.Mir
            Assert.Empty ready.Conformances
            let selection = Assert.Single ready.SpecializationSelections
            Assert.True(selection.ParentConformanceId.IsSome)

            let foreign =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create 93)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Library.{Holder, Readable}; conform Holder[bool] to Readable { func Read(value: Holder[bool]): i32 { return 0; } } export func Main(): i32 { return 0; }")
                    dependency

            match foreign with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM295")
            | result -> failwithf "expected foreign specialization rejection, got %A" result
        finally
            Directory.Delete(root, true)
