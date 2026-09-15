namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics")>]
type SpecializationTests() =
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

            let holder = projection.Declarations |> List.find (_.Name >> (=) "Holder")
            let readable = projection.Declarations |> List.find (_.Name >> (=) "Readable")
            let get = projection.Declarations |> List.find (_.Name >> (=) "Get")
            let roots = [ holder.DeclarationKey; readable.DeclarationKey; get.DeclarationKey ]

            let compiled =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create 92)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { return Get[Holder[i32]](Holder[i32] { Value: 42 }); }")
                    roots
                    dependency
                |> Helpers.get

            Assert.NotEmpty compiled.Artifact.ObjectBytes
            let ready: UncheckedMir = Pipeline.value compiled.Mir
            Assert.Empty ready.Conformances
            let selection = Assert.Single ready.SpecializationSelections
            Assert.True(selection.ParentConformanceId.IsSome)

            let foreign =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create 93)
                    (Encoding.UTF8.GetBytes
                        "module Main; conform Holder[bool] to Readable { func Read(value: Holder[bool]): i32 { return 0; } } export func Main(): i32 { return 0; }")
                    roots
                    dependency

            match foreign with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM295")
            | result -> failwithf "expected foreign specialization rejection, got %A" result
        finally
            Directory.Delete(root, true)
