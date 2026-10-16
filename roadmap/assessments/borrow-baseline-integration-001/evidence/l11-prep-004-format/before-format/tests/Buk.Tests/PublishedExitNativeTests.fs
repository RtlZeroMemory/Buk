// What this file is:
// Native tests for the published panic exit of library functions (A27).
// What it does:
// Builds a library and an executable consumer from source and runs them, then deletes the library
// and Kernel sources and links a source-free consumer against the same library object. A forged
// projection pins the library-build check (BKI505) in both directions.
// Why and how:
// A library function's panic exit is the ABI its consumers call. The projection publishes the HIR
// exit fact, in which an interface call counts every conformance of its slot. The library's code
// generator follows that published contract (MirFunction.PublishedPanic), so the consumer and the
// library agree even when the body cannot panic. Each probe returns a distinct code on failure.
namespace Buk.Tests

open System.IO
open System.Text
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "native")>]
type PublishedExitNativeTests() =
    // `Loud` is the only conformance of the Eq slot that can panic; every call below reaches
    // `Calm` or `Pair`, whose bodies cannot panic, through that slot.
    let library =
        """module Exits;
import Std.Kernel.{Eq};
export struct Calm { Value: i32; }
struct Loud { Value: i32; }
export struct Pair { Inner: Calm; }
conform Calm to Eq { func Equals(self, other: Calm): bool { return self.Value == other.Value; } }
conform Loud to Eq { func Equals(self, other: Loud): bool { if self.Value == 0 { panic; } return self.Value == other.Value; } }
conform Pair to Eq { func Equals(self, other: Pair): bool { return self.Inner == other.Inner; } }
func Helper(): i32 {
    let first = Calm { Value: 1 };
    let second = Calm { Value: 2 };
    if first != second { return 42; }
    return 1;
}
export func Probe(): i32 {
    let first = Calm { Value: 1 };
    let second = Calm { Value: 2 };
    if first != second { return 42; }
    return 1;
}
export func ProbeGeneric[T](value: T): i32 {
    return Helper();
}
export func Boom(value: i32): i32 {
    if value == 0 { panic; }
    return value;
}
export func LoudProbe(): i32 {
    let first = Loud { Value: 1 };
    let second = Loud { Value: 2 };
    if first != second { return 42; }
    return 1;
}
@derive(Eq) export union Maybe[T] { Nothing, Just(T) }
@derive(Eq) export struct Tagged { A: i32; B: Maybe[i32]; }
export func SameTagged(first: Tagged, second: Tagged): bool { return first == second; }"""

    // A non-generic export, a generic export whose consumer-side instantiation calls a private
    // helper by symbol, an imported conformance method (true and false results), an export
    // that can panic, and a derived Eq over a generic derived union (X1: exit 101 before A27).
    let consumer =
        """module Main;
import Exits.{Calm, Pair, Probe, ProbeGeneric, Boom, LoudProbe, Maybe, Tagged, SameTagged};
export func Main(): i32 {
    if Probe() != 42 { return 1; }
    if ProbeGeneric[i32](7) != 42 { return 2; }
    let first = Pair { Inner: Calm { Value: 1 } };
    let same = Pair { Inner: Calm { Value: 1 } };
    let second = Pair { Inner: Calm { Value: 2 } };
    if not (first == same) { return 3; }
    if first == second { return 4; }
    if Boom(5) != 5 { return 5; }
    if LoudProbe() != 42 { return 6; }
    let tagged = Tagged { A: 1, B: Maybe.Just(2) };
    if not SameTagged(tagged, Tagged { A: 1, B: Maybe.Just(2) }) { return 7; }
    if SameTagged(tagged, Tagged { A: 1, B: Maybe[i32].Nothing }) { return 8; }
    return 42;
}"""

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a library function's panic exit follows its published contract across a package boundary``() =
        let root = Helpers.tempKernelSourcePackage consumer
        let dependency = Path.Combine(root, "exits")
        Directory.CreateDirectory(Path.Combine(dependency, "src")) |> ignore
        let librarySource = Path.Combine(dependency, "src", "exits.buk")
        File.WriteAllText(librarySource, library)

        File.WriteAllText(
            Path.Combine(dependency, "buk.toml"),
            "[package]\nname = \"published-exits\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "exits = { path = \"exits\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "published-exits" |> Helpers.get, Path.Combine(output, "published-exits.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Projection")>]
    member _.``a projected panic exit that disagrees with the library ABI is an internal error``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let bound =
            Text.admit
                (SourceFileId.create 3)
                (Encoding.UTF8.GetBytes
                    "module Exits; export func Boom(value: i32): i32 { if value == 0 { panic; } return value; } export func Calm(value: i32): i32 { return value; }")
            |> Helpers.get
            |> Parser.parse
            |> Binding.bindModule context
            |> Helpers.get

        // A36 (ruling FR1 D4): source is lowered through the production HIR route.
        let hir =
            Helpers.lowerHir { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let projection, symbols =
            Projection.projectModuleWithClosureAndSymbols
                []
                []
                []
                []
                (StableKey.create "published-exits" |> Helpers.get)
                ProjectionCohort.current
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                None
            |> Helpers.get

        let unit =
            hir
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get

        Assert.Equal(None, PackageCompilation.publishedExitProblem unit symbols projection)

        let flip name =
            { projection with
                Declarations =
                    projection.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration contract when declaration.Name = name ->
                            { declaration with
                                Shape =
                                    FunctionDeclaration
                                        { contract with
                                            MayPanic = not contract.MayPanic } }
                        | _ -> declaration) }

        for name, published in [ "Boom", "false"; "Calm", "true" ] do
            match PackageCompilation.publishedExitProblem unit symbols (flip name) with
            | Some problem ->
                Assert.StartsWith("BKI505", problem)
                Assert.Contains($"published MayPanic={published}", problem)
            | None -> failwithf "expected BKI505 for a forged %s exit" name
