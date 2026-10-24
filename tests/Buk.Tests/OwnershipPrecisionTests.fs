// What this file is:
// Tests of BORROW-CLOSEOUT-002 member C6 (ownership precision) that a corpus header cannot state.
// What it does:
// (A) Builds a library with an exported plain struct and a non-exported one (reached through an
// exported constructor), and checks that a consumer package splits only the exported one: moving one
// field out of the exported struct while the other stays runs in both spellings, and the same move
// out of the non-exported struct (`let x = o.F;` SEM124) is rejected, from source and source-free
// against the `.bki` (rev-c6-2 F2, refined by CO-R87). (C) Checks SEM170's advice text: it offers
// `use` only for a type `use` can register.
// Why and how:
// A split needs the owner type's representation to be visible here: a package-local type, or an
// exported imported type whose representation is not module-owned (CO-R87); a non-exported imported
// type fails closed (PARTIAL-MOVE-RECLAIM-001, BB2; CO-R71). A valid consumer first builds the
// library and its `.bki`; each consumer then splits or fails in both library modes. A generic
// `List[T]` whose payload is in MustDrop scope has no exact
// @cleanup (SEM165), so the advice for it asks for a transfer (rev-final-s2 r2 N3).
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "native")>]
type OwnershipPrecisionTests() =
    let library =
        """module ProbeLib;
export struct Node { Data: List[u8]; Next: Option[Box[Node]]; }
struct Hidden { A: List[u8]; B: List[u8]; }
export func One(in storage: Allocator): List[u8] { var d = List[u8].Create(4) catch { _ => panic, }; d.AddReserved(7); return d; }
export func NodeOf(in storage: Allocator): Node { let d = One(); let e = One(); let next: Option[Box[Node]] = .Some(Box[Node].Create(Node { Data: take e, Next: .None }) catch { _ => panic, }); return Node { Data: take d, Next: take next }; }
export func MakeHidden(in storage: Allocator): Hidden { let a = One(); let b = One(); return Hidden { A: take a, B: take b }; }"""

    let prelude =
        """module Main;
import ProbeLib.{Node, NodeOf, MakeHidden};
func Count(d: List[u8]): i32 { return i32.Truncate(d.AsSpan().Count()); }
func Eat(take d: List[u8]): i32 { return Count(d); }
"""

    // Reads only: builds the library and its `.bki`.
    let valid =
        prelude
        + "export func Main(in storage: Allocator): i32 { let n = NodeOf(); return Count(n.Data) + 41; }"

    // CO-R87: the exported struct splits again in both spellings (`let next = n.Next;` and the `is`
    // take pattern), running 42 from source and compiling source-free.
    let splitting =
        [ "exported-let",
          prelude
          + "export func Main(in storage: Allocator): i32 { let n = NodeOf(); let next = n.Next; return Count(n.Data) + match next { .Some(take b) => Count(b.IntoInner().Data), .None => 0, } + 40; }"
          "exported-is",
          prelude
          + "export func Main(in storage: Allocator): i32 { let n = NodeOf(); if n.Next is .Some(take b) { return Count(n.Data) + Count(b.IntoInner().Data) + 40; } return 0; }" ]

    let notSplitting =
        [ "hidden-let",
          "SEM124",
          prelude
          + "export func Main(in storage: Allocator): i32 { let o = MakeHidden(); let a = o.A; return Eat(take a) + Eat(take o.B) + 28; }" ]

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "OwnershipPrecision")>]
    member _.``an imported struct splits only when exported, from source and source free``() =
        let root = Helpers.tempKernelSourcePackage valid
        let dependency = Path.Combine(root, "probe-lib")
        Directory.CreateDirectory(Path.Combine(dependency, "src")) |> ignore
        let librarySource = Path.Combine(dependency, "src", "lib.buk")
        File.WriteAllText(librarySource, library)

        File.WriteAllText(
            Path.Combine(dependency, "buk.toml"),
            "[package]\nname = \"partial-move-lib\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "lib = { path = \"probe-lib\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // The whole-owner rule for the non-exported struct: a field move out of an unsplit owner
        // (SEM124).
        let expectSplitRejected (name, code) (diagnostics: Diagnostic list) =
            let ids = diagnostics |> List.map _.Id
            Assert.True(List.contains code ids, sprintf "%s: %A" name ids)

        let rejected name (result: Result<_, CompilerFailure>) =
            match result with
            | Ok _ -> failwithf "%s: an imported struct split" (fst name)
            | Error(Helpers.Diagnosed diagnostics) -> expectSplitRejected name diagnostics
            | Error other -> failwithf "%s: %A" (fst name) other

        let rejectedSourceFree name (result: Result<_, SourceFreeConsumerFailure>) =
            match result with
            | Ok _ -> failwithf "%s: an imported struct split source-free" (fst name)
            | Error(ConsumerDiagnostics diagnostics) -> expectSplitRejected name diagnostics
            | Error other -> failwithf "%s: %A" (fst name) other

        let mainSource = Path.Combine(root, "src", "main.buk")

        for name, consumer in splitting do
            File.WriteAllText(mainSource, consumer)

            let built =
                Service.build manifest (Path.Combine(root, "out-" + name)) |> Helpers.get

            Assert.Equal(42, Helpers.run built.ExecutablePath)

        for name, code, consumer in notSplitting do
            File.WriteAllText(mainSource, consumer)
            rejected (name, code) (Service.build manifest (Path.Combine(root, "out-" + name)))

        File.Delete librarySource
        File.Delete mainSource

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let sourceFree (consumer: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "partial-move-lib" |> Helpers.get, Path.Combine(output, "partial-move-lib.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        for name, consumer in splitting do
            match sourceFree consumer with
            | Ok _ -> ()
            | Error problem -> failwithf "%s: an exported imported struct did not split source-free: %A" name problem

        for name, code, consumer in notSplitting do
            sourceFree consumer |> rejectedSourceFree (name, code)

    [<Fact; Trait("Category", "OwnershipPrecision")>]
    member _.``SEM170 advice offers use only for a registrable type``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main;\n"
            + "@must_drop struct Guard { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } }\n"
            + "func Hold[T](take a: List[T], x: i32): List[T] requires T: MustDrop { let y = x + 1; return take a; }\n"
            + "func Keep(take guard: Guard, x: i32): i32 { let y = x + 1; guard.Close(); return y; }\n"
            + "export func Main(): i32 { return 42; }\n"

        match
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
        with
        | Error diagnostics ->
            let advice owner =
                diagnostics
                |> List.find (fun diagnostic -> diagnostic.Id = "SEM170" && diagnostic.Message.Contains $"'{owner}'")

            Assert.DoesNotContain("use retained", (advice "a").Message)
            Assert.Contains("no exact @cleanup", (advice "a").Message)
            Assert.Contains("use retained = take guard;", (advice "guard").Message)
        | Ok _ -> failwith "live MustDrop owners survived a panicking addition"
