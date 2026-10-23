// What this file is:
// Native tests for partial moves of an imported struct (PARTIAL-MOVE-RECLAIM-001, BB2;
// BORROW-CLOSEOUT-002 C6 A), from source and from the library's published interface.
// What it does:
// Builds a library that exports a plain struct with two storage fields and a consumer that
// moves one field out of an imported value in both spellings (`o.F is P` and `let x = o.F;`)
// while reading the other, then builds the same consumer source-free against the `.bki`.
// Why and how:
// The split is binder-only: the remaining fields' locals and their reclaim come from the
// imported type's fields, which the `.bki` carries. Each build runs natively and exits 42; a
// missed reclaim fails through the allocator's leak trap and a second one traps.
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
type PartialMoveNativeTests() =
    let library =
        """module ProbeLib;
export struct Node { Data: List[u8]; Next: Option[Box[Node]]; }
export func One(in storage: Allocator): List[u8] { var d = List[u8].Create(4) catch { _ => panic, }; d.AddReserved(7); return d; }
export func NodeOf(depth: i32, in storage: Allocator): Node
{
    let d = One();
    if depth == 0 { return Node { Data: take d, Next: .None }; }
    let inner = NodeOf(depth - 1);
    let next: Option[Box[Node]] = .Some(Box[Node].Create(take inner) catch { _ => panic, });
    return Node { Data: take d, Next: take next };
}"""

    let consumer =
        """module Main;
import ProbeLib.{Node, NodeOf};
func Count(d: List[u8]): i32 { return i32.Truncate(d.AsSpan().Count()); }
func ByPattern(take head: Node): i32
{
    if head.Next is .Some(take b)
    {
        let inner = b.IntoInner();
        return Count(head.Data) + Count(inner.Data) + 10;
    }
    return Count(head.Data);
}
func ByLet(take head: Node): i32
{
    let next = head.Next;
    return Count(head.Data) + match next { .Some(take b) => Count(b.IntoInner().Data) + 20, .None => 0, };
}
export func Main(in storage: Allocator): i32
{
    return ByPattern(NodeOf(1)) + ByLet(NodeOf(2)) + 8;
}"""

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "PartialMove")>]
    member _.``an imported struct splits from source and source free``() =
        let root = Helpers.tempKernelSourcePackage consumer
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

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "partial-move-lib" |> Helpers.get, Path.Combine(output, "partial-move-lib.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)
