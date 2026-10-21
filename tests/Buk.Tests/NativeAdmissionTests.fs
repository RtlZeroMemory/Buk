// What this file is:
// Semantic admission and language-behavior tests. `NativeAdmissionTests` is one xUnit collection in that domain.
// What it does:
// Binds source, verifies HIR/MIR neighbors and runs selected native proofs.
// Why and how:
// Unit-layer cases stay off the native pipeline so they can run beside host execution. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Xunit

[<Trait("Slice", "semantics")>]
type NativeAdmissionTests() =

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Projection")>]
    member _.``source free callable layout authentication rejects stale two word contracts``() =
        let model =
            "module Model; export type Action = func(i32): i32; func Local(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage model

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse model
            |> Binding.bindPackageModule "callablemodel" None None None context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "callablemodel" |> Helpers.get

        let projected =
            Projection.projectModule
                package
                ProjectionCohort.current
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                None
            |> Helpers.get

        let required =
            Projection.tryPublicAbiTypeKeys projected.Declarations projected.TypeApplications projected.FixedArrays
            |> Helpers.get
            |> Set.toList

        Assert.NotEmpty(required)

        let callable =
            projected.Declarations
            |> List.filter (fun value ->
                match value.Shape with
                | TypeDeclaration { Kind = CallableTypeContract _ } -> true
                | _ -> false)
            |> Assert.Single

        Assert.Equal<StableKey list>([ callable.DeclarationKey ], required)
        let signer, trust = ProjectionAuthority.createEphemeral ()
        let host = Target.admittedHost () |> Helpers.get

        let source =
            "module Main; import Model.{Action}; export func Main(): i32 { let action: Action = |value| value; return action(42); }"

        for size in [ 16; 24 ] do
            let overlay =
                Projection.targetOverlay
                    host.Triple
                    64
                    (required |> List.map (fun key -> key, { Size = size; Alignment = 8 }))

            let path = Path.Combine(root, string size + ".bki")

            Projection.emit signer path { projected with Targets = [ overlay ] }
            |> Helpers.get
            |> ignore

            let dependency =
                Service.loadSourceFreeDependency trust package ProjectionCohort.current path
                |> Helpers.get

            let names =
                projected.Declarations
                |> List.filter (fun value -> value.Name = "Action")
                |> List.map _.DeclarationKey

            Assert.NotEmpty(names)

            match
                Service.compileSourceFreeConsumer
                    host
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes source)
                    dependency
            with
            | Error(ConsumerVerification problem) when size = 16 ->
                Assert.Contains("BKI503", problem)
                Assert.Contains(StableKey.value callable.DeclarationKey, problem)
            | Ok compiled when size = 24 -> Assert.NotEmpty(NativeObjects.entries compiled.Artifact.Objects)
            | other -> failwithf "unexpected callable layout outcome for %d: %A" size other

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData(false, "let index: bool = false;"); InlineData(true, "let index: bool = false;")>]
    [<InlineData(false, "let index: i32 = 0;"); InlineData(true, "let index: i32 = 0;")>]
    [<InlineData(false, "const index: bool = false;"); InlineData(true, "const index: bool = false;")>]
    [<InlineData(false, "const index: i32 = 0;"); InlineData(true, "const index: i32 = 0;")>]
    member _.``fixed-array index admission rejects exact non-usize values before verification``
        (field: bool, index: string)
        =
        let receiver = if field then "holder.Values" else "values"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ Values: [i32; 1]; }} export func Main(): i32 {{ let values = [42]; let holder = Holder {{ Values: [42] }}; {index} return {receiver}[index]; }}"

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun value -> value.Id = "SEM218" && value.Stage = "binding")
        | other -> failwithf "invalid index did not produce a source admission diagnostic: %A" other
