// What this file is:
// Borrow, memory and explanation tests. `BorrowRelationNativeTests` is one xUnit collection in that domain.
// What it does:
// Checks ownership facts, explanations and relation adversaries.
// Why and how:
// Malformed IR neighbors stay independent of native execution proofs. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "borrow")>]
type BorrowRelationNativeTests() =
    // Builds a package with the compiler as its own process, bounded in time and in memory (4
    // GiB) and killed on either bound, so a compile-time regression of the borrow recovery
    // fails its test instead of exhausting the machine: the exit code, the output and the
    // elapsed time.
    static let boundedBuild (root: string) (bound: TimeSpan) =
        let start =
            Diagnostics.ProcessStartInfo(
                Helpers.compilerPath (),
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        [ "build"; Path.Combine(root, "buk.toml"); "--out"; Path.Combine(root, "out") ]
        |> List.iter start.ArgumentList.Add

        let clock = Diagnostics.Stopwatch.StartNew()
        use child = Diagnostics.Process.Start start
        let stdout = child.StandardOutput.ReadToEndAsync()
        let stderr = child.StandardError.ReadToEndAsync()
        let memoryBound = 4L * 1024L * 1024L * 1024L
        let mutable exceeded = None

        while exceeded.IsNone && not (child.WaitForExit 250) do
            child.Refresh()

            if clock.Elapsed > bound then
                exceeded <- Some $"{bound.TotalSeconds} seconds"
            else
                // The child may exit between the wait and this read.
                let memory =
                    try
                        child.PrivateMemorySize64
                    with :? InvalidOperationException ->
                        0L

                if memory > memoryBound then
                    exceeded <- Some $"{memory} bytes"

        match exceeded with
        | Some limit ->
            child.Kill true
            child.WaitForExit()
            failwithf "the derived-write recovery exceeded %s" limit
        | None -> child.ExitCode, stdout.Result + stderr.Result, clock.Elapsed

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``artifact-only opaque shared result preserves both sources and mixed producer rejects before publication``
        ()
        =
        let consumer =
            """module Main;
import Opaque.Api.{Make, Sum};
export func Main(): i32 {
    var left: [u8; 2] = [42; 2]; var right: [u8; 2] = [1; 2];
    let p = Make(left.AsSpan(), right.AsSpan());
    return Sum(p);
}"""

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "opaque")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        let honest =
            """module Opaque.Api;

view struct Pair { A: Span[u8]; B: Span[u8]; }
export opaque P: Pair;
func Read(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
export func Make(a: Span[u8], b: Span[u8]): P { return P { Value: Pair { A: a, B: b } }; }
export func Sum(p: P): i32 { return i32.From(Read(p.Value.A)) + i32.From(Read(p.Value.B)); }
"""

        File.WriteAllText(librarySource, honest)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"opaque\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "opaque = { path = \"opaque\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(43, Helpers.run artifact.ExecutablePath)

        // Source is physically removed. The consumer sees P and its admitted
        // relations, never Pair or the producer's hidden fields.
        Directory.Delete(Path.Combine(library, "src"), true)
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let compile source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "opaque" |> Helpers.get, Path.Combine(output, "opaque.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(43, Helpers.run executable)

        for source in [ "left"; "right" ] do
            match compile (consumer.Replace("    return Sum(p);", $"    {source}[0] = 7; return Sum(p);")) with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | other -> failwithf "artifact-only opaque backing conflict was lost: %A" other

        // FN3 stage 2, class B (BP-R114): the mixed producer publishes the mixed-authority pair
        // (shared from a, exclusive from b) with the existing atoms, and a source-free consumer
        // loans a shared and b exclusive for p's life.
        Directory.CreateDirectory(Path.GetDirectoryName librarySource) |> ignore

        let mixed =
            honest
                .Replace("B: Span[u8]", "B: MutableSpan[u8]")
                .Replace("b: Span[u8]", "change b: [u8; 2]")
                .Replace("B: b }", "B: b.AsMutableSpan() }")
                .Replace("Read(p.Value.B)", "Read(p.Value.B.AsSpan())")

        let mixedConsumer =
            consumer.Replace("Make(left.AsSpan(), right.AsSpan())", "Make(left.AsSpan(), change right)")

        File.WriteAllText(librarySource, mixed)
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), mixedConsumer)

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let mixedOutput = Path.Combine(root, "mixed-out")
        let mixedArtifact = Service.build manifest mixedOutput |> Helpers.get
        Assert.Equal(43, Helpers.run mixedArtifact.ExecutablePath)

        let descriptor = File.ReadAllText(Path.Combine(mixedOutput, "opaque.bki"))
        Assert.Contains("shared|", descriptor)
        Assert.Contains("exclusive|", descriptor)

        Directory.Delete(Path.Combine(library, "src"), true)
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compileMixed source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "opaque" |> Helpers.get, Path.Combine(mixedOutput, "opaque.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(mixedOutput, "Buk.Std.Kernel.bki"),
                  true ]

        let mixedCompiled = compileMixed mixedConsumer |> Helpers.get

        let mixedExecutable =
            NativeSupport.linkPublishedConsumer
                mixedArtifact
                mixedCompiled.Artifact.Objects
                []
                (Path.Combine(root, "mixed-source-free"))

        Assert.Equal(43, Helpers.run mixedExecutable)

        // The three unsafe twins, source-free: a write of the shared source, a read of the
        // exclusive source and a second exclusive loan, each while p is live.
        for edit in
            [ "    left[0] = 7; return Sum(p);"
              "    let k = right[0]; return Sum(p) + i32.From(k) - 1;"
              "    let q = Make(left.AsSpan(), change right); return Sum(p) + Sum(q) - 43;" ] do
            match compileMixed (mixedConsumer.Replace("    return Sum(p);", edit)) with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | other -> failwithf "artifact-only mixed-authority loan was lost (%s): %A" edit other

        // Producer refusals before publication, which check the producer, not a consumer of an
        // artifact that could never be built: the swapped-authority statement (a Look write
        // token stated shared, a Change input stated exclusive, while the body returns the
        // token's split exclusively) is SEM358. A Look source above a Change source (B0 ABOVE)
        // widens to the authorised ancestor (BP-R167), which exposes this producer's own error:
        // G states a borrow of the whole s, live while s.Y is borrowed mutably (SEM202).
        Directory.CreateDirectory(Path.GetDirectoryName librarySource) |> ignore
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { return 42; }")

        let swapped =
            """module Opaque.Api;

view struct Pair { A: Span[u8]; B: MutableSpan[u8]; }
export opaque P: Pair;
export struct Impl { Arr: [u8; 2]; }
export func Make(t: MutableSpan[u8], change s: Impl): P [borrows(result, t), borrows(result, s), backed_by(result, t, s)] { let (first, rest) = t.SplitAtMut(1); return P { Value: Pair { A: s.Arr.AsSpan(), B: first } }; }
"""

        let above =
            """module Opaque.Api;

view struct Pair { A: Span[u8]; B: MutableSpan[u8]; }
export opaque P: Pair;
export struct Two { X: [u8; 2]; Y: [u8; 2]; }
func G(t: Two): Span[u8] [borrows(result, t), backed_by(result, t)] { return t.X.AsSpan(); }
export func Make(change s: Two): P { return P { Value: Pair { A: G(s), B: s.Y.AsMutableSpan() } }; }
"""

        for library', expected in [ swapped, "SEM358"; above, "SEM202" ] do
            File.WriteAllText(librarySource, library')

            Service.grantResolvedAuthority (Path.Combine(library, "buk.toml")) [ "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

            match Service.build manifest (Path.Combine(root, "refused-" + expected)) with
            | Error(PackageDiagnostics(_, diagnostics)) ->
                let diagnostic = Assert.Single diagnostics
                Assert.Equal(expected, diagnostic.Id)
                Assert.True(diagnostic.Range.IsSome)
                Assert.Contains((if expected = "SEM202" then "'s'" else "'Make'"), diagnostic.Message)
            | other -> failwithf "%s producer did not reject before publication: %A" expected other

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``imported callables refine a callable type with fewer atoms from source and source-free``() =
        // FN3 stage 2, class A (BP-R114) across packages: an imported function coerced to a
        // callable type whose reading borrows more paths, and a value of an imported narrower
        // callable type passed where the wider one is required. Callers loan by the callable
        // type, so a write of a source while the wider-only path is used stays SEM202.
        let consumer =
            """module Main;
import Joins.Api.{Mk, Two, Byte, Narrow};
func Read(t: Two): i32 { return match t.B { .Some(s) => i32.From(Byte(s)), .None => i32.From(Byte(t.A)), }; }
func Use(f: func(Span[u8]): Two): i32 { var y: [u8; 2] = [40; 2]; let u = f(y.AsSpan()); return Read(u); }
export func Main(): i32 {
    var x: [u8; 2] = [42; 2];
    let f: func(Span[u8]): Two = Mk; let t = f(x.AsSpan());
    let n: Narrow = Mk;
    return Read(t) + Use(n) - 40;
}"""

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "joins")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "api.buk"),
            """module Joins.Api;

export view struct Two { A: Span[u8]; B: Option[Span[u8]]; }
export type Narrow = func(a: Span[u8]): (Two) [borrows(result.A, a), backed_by(result.A, a)];
export func Mk(a: Span[u8]): Two { return Two { A: a, B: Option[Span[u8]].None }; }
export func Byte(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"joins\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "joins = { path = \"joins\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        // The twins: a write of x while only t.B, which the callable type's reading borrows
        // and Mk's own contract does not, is used; and a write of y inside the wider callable's
        // caller while u.B is used.
        let twins =
            [ consumer.Replace(
                  "    return Read(t) + Use(n) - 40;",
                  "    x[0] = 7; let k = match t.B { .Some(s) => i32.From(Byte(s)), .None => 42, }; return k + Use(n) - 40;"
              )
              consumer.Replace(
                  "let u = f(y.AsSpan()); return Read(u);",
                  "let u = f(y.AsSpan()); y[0] = 7; return match u.B { .Some(s) => i32.From(Byte(s)), .None => 40, };"
              ) ]

        for twin in twins do
            File.WriteAllText(Path.Combine(root, "src", "main.buk"), twin)

            match Service.build manifest (Path.Combine(root, "twin-out")) with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | other -> failwithf "callable-type loan was lost from source: %A" other

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), consumer)
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Directory.Delete(Path.Combine(library, "src"), true)
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compile source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "joins" |> Helpers.get, Path.Combine(output, "joins.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        for twin in twins do
            match compile twin with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | other -> failwithf "callable-type loan was lost source-free: %A" other

    [<Theory; InlineData("mixed-opaque-valid", 42); InlineData("mixed-opaque-write", 0); Trait("Category", "BorrowCore")>]
    member _.``mixed opaque producer is the mixed-authority pair and a live shared-source write is located``
        (name: string, expected: int)
        =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let source =
            File.ReadAllText(Path.Combine(repository, "tests", "borrow-matrix", "relation-completion", name + ".buk"))

        let root = Helpers.tempKernelSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")), expected with
        | Ok artifact, 42 -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error(Helpers.Diagnosed diagnostics), 0 ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal("SEM202", diagnostic.Id)
            Assert.True(diagnostic.Range.IsSome)
        | other -> failwithf "unexpected mixed opaque outcome: %A" other

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``artifact-only array Box identity reads payload and rejects a live backing write``() =
        let consumer =
            """module Main;
import Boxes.Api.{Id};  import Std.Memory.{BoundsError};
func Read(s: Span[u8]): u8 { return match s.GetChecked(0) { .Some(v) => v, .None => 0, }; }
export func Main(in storage: Allocator): i32 {
    var a: [u8; 2] = [42, 7];
    let box = Box[Span[u8]].Create(a.AsSpan()) catch { _ => trap, };
    let items: [Box[Span[u8]]; 1] = [take box];
    let result = Id(take items);
    let payload: Span[u8] = result[0].Get();
    return i32.From(Read(payload));
}"""

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "boxes")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")
        File.WriteAllText(librarySource, "module Boxes.Api; export func Id[T](take value: T): T { return value; }")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"boxes\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "boxes = { path = \"boxes\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Directory.Delete(Path.Combine(library, "src"), true)
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(Directory.Exists(Path.Combine(library, "src")))

        let compile source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "boxes" |> Helpers.get, Path.Combine(output, "boxes.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true
                  StableKey.create "Buk.Std.Memory" |> Helpers.get, Path.Combine(output, "Buk.Std.Memory.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let illegal =
            consumer.Replace("    return i32.From(Read(payload));", "    a[0] = 9; return i32.From(Read(payload));")

        match compile illegal with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected artifact-only Box failure: %A" failure
        | Ok _ -> failwith "artifact-only Box payload lost its backing lifetime"

    // BORROW-PRECISION-REPAIRS-001 R1 (RR-15): a library publishes a Cursor whose Iterator
    // conformance states `.StableShared`; the consumer's generic Pull instantiated at it reads
    // that associated relation from the interface, so the item is a shared borrow of the
    // iterator, in the source build and in the source-free consumer compile; a write of the array
    // the item views before the read stays SEM202 there. (A generic Pull published by the library
    // and instantiated at a consumer type fails before this repair, as BP-R28's
    // consumer-generic-step ABI002 row records.)
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``artifact-only conformance associated relation reaches a generic Pull and rejects a live write``() =
        let consumer =
            """module Main;
import Std.Kernel.{Iterator};
import Iters.Api.{Cursor};
func Pull[I](change it: I): Option[I.Item] fails I.Error requires I: Iterator
{
    return try await I.Next(change it);
}
func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    var c = Cursor { Items: a.AsSpan(), Left: 2 };
    let first = match await Pull(change c) { .Some(item) => item, .None => trap, };
    let seen = ReadS(first);
    a[0] = 7;
    return i32.From(seen);
}"""

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "iters")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "api.buk"),
            """module Iters.Api;
import Std.Kernel.{Iterator};
export struct Cursor
{
    Items: Span[u8];
    Left: i32;
    export func Next(change self): Option[Span[u8]]
    {
        if self.Left <= 0 { return .None; }
        self.Left = self.Left - 1;
        return .Some(self.Items);
    }
}
conform Cursor to Iterator
{
    relation ItemRelation = .StableShared;
}
"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"iters\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "iters = { path = \"iters\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Directory.Delete(Path.Combine(library, "src"), true)
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(Directory.Exists(Path.Combine(library, "src")))

        let compile source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "iters" |> Helpers.get, Path.Combine(output, "iters.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let illegal =
            consumer.Replace(
                "    let seen = ReadS(first);\n    a[0] = 7;",
                "    a[0] = 7;\n    let seen = ReadS(first);"
            )

        Assert.NotEqual<string>(consumer, illegal)

        match compile illegal with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected artifact-only Pull failure: %A" failure
        | Ok _ -> failwith "artifact-only Pull item lost its borrow of the array"

    // BORROW-PRECISION-REPAIRS-001 R3 and R4 across a package boundary: the library's mutually
    // recursive view functions read in one `+` chain (R3), and its Wrap, a direct-call forward of a
    // Take List beside a lent view (R4), admitted by the producer and read from the interface by
    // the consumer. A view kept across a write of its cell, and a Wrap result holding a scratch
    // List that leaves the block, stay rejected in the source-free consumer compile.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``artifact-only plus chain and direct wrap forward run and keep their rejections``() =
        let consumer =
            """module Main;
import Chain.Api.{Cell, See, A0M0, A1M0, Wrap, Total};
import Std.Memory.{BoundsError};
func Run(x: Span[u32], in storage: Allocator): u32 {
    var l = List[u32].Create(4) catch { _ => panic, };
    l.AddReserved(1);
    let p = Wrap(take l, x);
    return Total(p);
}
export func Main(in storage: Allocator): i32 {
    var c = Cell { Value: 7 };
    let d = Cell { Value: 33 };
    let a = See(c);
    let b = See(d);
    let y = A0M0(a, b, 1).Value + A1M0(a, b, 2).Value;
    let x: [u32; 1] = [1];
    return y + i32.Truncate(Run(x.AsSpan()));
}"""

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "chain")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "api.buk"),
            """module Chain.Api;
export view struct W { Value: i32; }
export struct Cell { Value: i32; }
export struct Pair { A: Span[u32]; L: List[u32]; }
export func See(source: Cell): W [borrows(result, source)] { return W { Value: source.Value }; }
export func A0M0(left: W, right: W, n: i32): W { if n <= 0 { return left; } return A0M1(right, left, n - 1); }
func A0M1(left: W, right: W, n: i32): W { if n <= 0 { return left; } return A0M0(right, left, n - 1); }
export func A1M0(left: W, right: W, n: i32): W { if n <= 0 { return left; } return A1M1(right, left, n - 1); }
func A1M1(left: W, right: W, n: i32): W { if n <= 0 { return left; } return A1M0(right, left, n - 1); }
func Head(s: Span[u32]): u32 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
func P(take l: List[u32], a: Span[u32]): Pair { return Pair { A: a, L: take l }; }
export func Wrap(take l: List[u32], a: Span[u32]): Pair { return P(take l, a); }
export func Total(p: Pair): u32 { return Head(p.L.AsSpan()) + Head(p.A); }
"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"chain\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\nmemory = { path = \"../../Std.Memory\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "chain = { path = \"chain\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Directory.Delete(Path.Combine(library, "src"), true)
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(Directory.Exists(Path.Combine(library, "src")))

        let compile source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "chain" |> Helpers.get, Path.Combine(output, "chain.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true
                  StableKey.create "Buk.Std.Memory" |> Helpers.get, Path.Combine(output, "Buk.Std.Memory.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let kept =
            consumer.Replace(
                "    let y = A0M0(a, b, 1).Value + A1M0(a, b, 2).Value;",
                "    let k = A0M0(a, b, 1);\n    c.Value = 9;\n    let y = k.Value + A1M0(a, b, 2).Value;"
            )

        let scratch =
            consumer
                .Replace(
                    "func Run(x: Span[u32], in storage: Allocator): u32 {\n    var l = List[u32].Create(4) catch { _ => panic, };\n    l.AddReserved(1);\n    let p = Wrap(take l, x);\n    return Total(p);\n}",
                    "func Run(x: Span[u32], in storage: Allocator): u32 {\n    let p = Escape(x);\n    return Total(p);\n}\nfunc Escape(x: Span[u32]): Pair {\n    scratch 128 as temp {\n        var l = List[u32].Create(4, in: temp) catch { _ => panic, };\n        l.AddReserved(1);\n        return Wrap(take l, x);\n    }\n}"
                )
                .Replace("import Chain.Api.{Cell,", "import Chain.Api.{Pair, Cell,")

        for name, source, id in [ "kept", kept, "SEM202"; "scratch", scratch, "SEM351" ] do
            Assert.NotEqual<string>(consumer, source)

            match compile source with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = id)
            | Error failure -> failwithf "%s: unexpected artifact-only failure: %A" name failure
            | Ok _ -> failwithf "%s: the artifact-only consumer accepted an unsafe twin" name

    // LOOP-CALL-RESULT-ORIGINS-001 (review p18): a copied descriptor whose callee lives in
    // another package. Its result relation comes from the library's interface, and the copy
    // still carries the loan the backedge store gives `s`: the reallocating `list.Add` before
    // `v`'s read is SEM202 in the source build and in the source-free consumer compile. The
    // read-first twin builds and runs 42.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a loop-carried copied descriptor from another package keeps its backedge loans``() =
        let consumer readFirst =
            let body =
                if readFirst then
                    "total = total + Head(v); list.Add(7) catch { _ => trap, };"
                else
                    "list.Add(7) catch { _ => trap, }; total = total + Head(v);"

            [ "module Main;"
              "import XLib.Api.{Pass}; import Std.Memory.{BoundsError};"
              "func Head(values: Span[i32]): i32 { return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; }"
              "export func Main(in storage: Allocator): i32 {"
              "    var list = List[i32].Create(1) catch { _ => trap, };"
              "    list.AddReserved(42);"
              "    var other: [i32; 1] = [5; 1];"
              "    var n = 0;"
              "    var total = 0;"
              "    var s = other.AsSpan();"
              "    while n < 3 {"
              "        let v = Pass(s);"
              "        " + body
              "        s = list.AsSpan();"
              "        n = n + 1;"
              "    }"
              "    return total - 47;"
              "}" ]
            |> String.concat "\n"

        let package readFirst =
            let root = Helpers.tempKernelSourcePackage (consumer readFirst)
            let library = Path.Combine(root, "xlib")
            Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(library, "src", "api.buk"),
                "module XLib.Api; export func Pass(values: Span[i32]): Span[i32] { return values; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"xlib\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
            )

            let manifest = Path.Combine(root, "buk.toml")
            File.AppendAllText(manifest, "xlib = { path = \"xlib\" }\n")

            Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
            |> Helpers.get
            |> ignore

            root, manifest

        let rejectedRoot, rejectedManifest = package false

        match Service.build rejectedManifest (Path.Combine(rejectedRoot, "out")) with
        | Error(Helpers.Diagnosed diagnostics) -> Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id)
        | Error failure -> failwithf "unexpected cross-package loop failure: %A" failure
        | Ok _ -> failwith "a loop-carried view reached v through another package's Pass and was not borrowed"

        let root, manifest = package true
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let compile source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "xlib" |> Helpers.get, Path.Combine(output, "xlib.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true
                  StableKey.create "Buk.Std.Memory" |> Helpers.get, Path.Combine(output, "Buk.Std.Memory.bki"), true ]

        // The source package helper normalizes the consumer's imports: compile what it wrote.
        let written root =
            File.ReadAllText(Path.Combine(root, "src", "main.buk"))

        compile (written root) |> Helpers.get |> ignore

        match compile (written rejectedRoot) with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id)
        | Error failure -> failwithf "unexpected source-free loop failure: %A" failure
        | Ok _ -> failwith "the source-free consumer accepted the loop-carried copied descriptor"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``MutableSpan SplitAtMut creates checked disjoint mutable halves``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 2] = [Cell { Value: 1 }, Cell { Value: 2 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(1); let first = left.GetMutChecked(0); let second = right.GetMutChecked(0); let changedLeft = match first { .None => 0, .Some(item) => Write(item, 20), }; let changedRight = match second { .None => 0, .Some(item) => Write(item, 22), }; return changedLeft + changedRight; }"

        let context = Helpers.semanticContext ()

        let hir = Helpers.bindKernelFixture context source |> Helpers.get |> Hir.lower

        let verified =
            match Hir.verify (Helpers.builtins context) hir with
            | Ok verified -> verified
            | Error problem -> failwith $"{problem}\n{hir}"

        let generic = Pipeline.lower (Helpers.builtins context) verified
        let mutable lowered = None

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            lowered <- Some body
            body)
        |> Helpers.get

        Assert.Contains(
            lowered.Value.Functions |> List.collect _.Blocks,
            fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(_, MirMutableSpanSplitAt, _, _, _, _)) -> true
                | _ -> false
        )

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_split_in_bounds", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan GetDisjointMut returns request ordered views``() =
        let source =
            "module Main; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 3] = [Cell { Value: 1 }, Cell { Value: 2 }, Cell { Value: 3 }]; var span = values.AsMutableSpan(); let indices: [usize; 2] = [2, 0]; var selected = span.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; Write(selected[0], 20); Write(selected[1], 22); return values[2].Value * 100 + values[0].Value; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2022, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(3, 0, 11); InlineData(1, 1, 13); InlineData(3, 3, 11)>]
    [<Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan GetDisjointMut rejects invalid index sets``(first: int, second: int, expected: int) =
        let source =
            $"module Main; struct Cell {{ Value: i32; }} func Probe(): i32 fails DisjointIndexError {{ var values: [Cell; 3] = [Cell {{ Value: 1 }}, Cell {{ Value: 2 }}, Cell {{ Value: 3 }}]; var span = values.AsMutableSpan(); let indices: [usize; 2] = [{first}, {second}]; var selected = try span.GetDisjointMut(indices); return 7; }} export func Main(): i32 {{ return Probe() catch {{ .OutOfBounds => 11, .Duplicate => 13, }}; }}"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan GetDisjointMut handles one requested view``() =
        let source =
            "module Main; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 2] = [Cell { Value: 1 }, Cell { Value: 2 }]; var span = values.AsMutableSpan(); let indices: [usize; 1] = [1]; var selected = span.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; return Write(selected[0], 42); }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan GetDisjointMut handles an empty request``() =
        let source =
            "module Main; struct Cell { Value: i32; } export func Main(): i32 { var values: [Cell; 1] = [Cell { Value: 1 }]; var span = values.AsMutableSpan(); let indices: [usize; 0] = []; var selected = span.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; return 42; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List GetDisjointMut forwards its initialized span``() =
        let source =
            "module Main; import Std.Kernel.{CapacityError, DisjointIndexError, Never, Rejected}; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(3); values.AddReserved(Cell { Value: 1 }); values.AddReserved(Cell { Value: 2 }); values.AddReserved(Cell { Value: 3 }); let indices: [usize; 2] = [2, 0]; var selected = values.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; Write(selected[0], 20); Write(selected[1], 22); let first = match values.GetChecked(2) { .None => 0, .Some(value) => value.Value, }; let second = match values.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; return first * 100 + second; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => panic, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2022, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``canonical GetDisjointMut is keyed by its declaring module, not the primary module``() =
        // MD1: a member file that sorts before every Kernel file makes another module the
        // package's primary module; the canonical function must still be found in Std.Kernel.
        let source =
            "module Main; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 3] = [Cell { Value: 1 }, Cell { Value: 2 }, Cell { Value: 3 }]; let indices: [usize; 2] = [2, 0]; var selected = values.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; Write(selected[0], 20); Write(selected[1], 22); return values[2].Value * 100 + values[0].Value; }"

        let root = Helpers.tempKernelSourcePackage source
        let kernel = Path.Combine(Path.GetDirectoryName root, "Std.Kernel")
        let primary = Path.Combine(kernel, "src", "0-primary.buk")

        File.WriteAllText(
            primary,
            "module Std.Kernel.Primary;\n\ninternal func PrimaryMarker(): i32\n{\n    return 0;\n}\n"
        )

        Assert.Equal(primary, List.head (Helpers.packageSourceFiles kernel))

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2022, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``native fixed array GetDisjointMut forwards through MutableSpan``() =
        let source =
            "module Main; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 3] = [Cell { Value: 1 }, Cell { Value: 2 }, Cell { Value: 3 }]; let indices: [usize; 2] = [2, 0]; var selected = values.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; Write(selected[0], 20); Write(selected[1], 22); return values[2].Value * 100 + values[0].Value; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2022, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``SmallList GetDisjointMut forwards through MutableSpan``() =
        let source =
            "module Main; import Std.Kernel.{CapacityError, DisjointIndexError, Never, Rejected}; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } func Run(in storage: Allocator): i32 fails AllocError { var values = SmallList[Cell, 3].Create(); values.Add(Cell { Value: 1 }) catch { _ => panic, }; values.Add(Cell { Value: 2 }) catch { _ => panic, }; values.Add(Cell { Value: 3 }) catch { _ => panic, }; let indices: [usize; 2] = [2, 0]; var selected = values.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; Write(selected[0], 20); Write(selected[1], 22); let first = match values.GetChecked(2) { .None => 0, .Some(value) => value.Value, }; let second = match values.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; return first * 100 + second; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => panic, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2022, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``OwnedArray GetDisjointMut forwards through MutableSpan``() =
        let source =
            "module Main; import Std.Kernel.{CapacityError, DisjointIndexError, Never, Rejected}; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } func Run(in storage: Allocator): i32 fails AllocError { var source = try List[Cell].Create(3); source.AddReserved(Cell { Value: 1 }); source.AddReserved(Cell { Value: 2 }); source.AddReserved(Cell { Value: 3 }); var values = OwnedArray[Cell].FromList(take source); let indices: [usize; 2] = [2, 0]; var selected = values.GetDisjointMut(indices) catch { .OutOfBounds => panic, .Duplicate => panic, }; Write(selected[0], 20); Write(selected[1], 22); let first = match values.GetChecked(2) { .None => 0, .Some(value) => value.Value, }; let second = match values.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; return first * 100 + second; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => panic, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2022, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Mut retains earlier partition items``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 2] = [Cell { Value: 1 }, Cell { Value: 2 }]; var iterator = values.Mut(); let first = match iterator.Next() { .Some(item) => item, .None => panic, }; let second = match iterator.Next() { .Some(item) => item, .None => panic, }; return Write(first, 20) + Write(second, 22); }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Mut publishes three disjoint successive items``() =
        let source =
            "module Main; struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 3] = [Cell { Value: 1 }, Cell { Value: 2 }, Cell { Value: 3 }]; var iterator = values.Mut(); let first = match iterator.Next() { .Some(item) => item, .None => panic, }; let second = match iterator.Next() { .Some(item) => item, .None => panic, }; let third = match iterator.Next() { .Some(item) => item, .None => panic, }; return Write(first, 20) + Write(second, 22) + Write(third, 0); }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``MutableSpan SplitAtMut keeps its token and supports nested partitions``() =
        let context = Helpers.semanticContext ()

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } export func Main(): i32 { var values: [Cell; 2] = [Cell { Value: 1 }, Cell { Value: 2 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(1); let alias = span.GetMutChecked(0); return 42; }"
        |> Helpers.get
        |> ignore

        let source =
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } func Change(change span: MutableSpan[Cell], value: i32): i32 { return match span.GetMutChecked(0) { .None => 0, .Some(item) => Write(item, value), }; } export func Main(): i32 { var values: [Cell; 4] = [Cell { Value: 1 }, Cell { Value: 2 }, Cell { Value: 3 }, Cell { Value: 4 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(2); let (first, second) = left.SplitAtMut(1); let (third, fourth) = right.SplitAtMut(1); return Change(change first, 9) + Change(change second, 10) + Change(change third, 11) + Change(change fourth, 12); }"

        Helpers.bindKernelFixture context source
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> Pipeline.lower (Helpers.builtins context)
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // A body relation pin may publish a wider contract than the body needs. Removing it keeps
    // every statement but narrows the verified body relations, so it is not equivalent; the
    // textual HIR dump renders statements only and used to offer CAN006 for it.
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``relation removal fixes require the complete verified program to be unchanged``() =
        let fixes source =
            let root = Helpers.tempSourcePackage source

            Service.semanticReport "check" (Path.Combine(root, "buk.toml"))
            |> Helpers.get
            |> _.Fixes
            |> List.filter (fun fix -> fix.Id = "CAN006")

        let program pin =
            $"module Main; view struct TestView {{ Value: i32; }} func Pick(left: TestView, right: TestView): TestView [{pin}] {{ return left; }} export func Main(): i32 {{ return Pick(TestView {{ Value: 42 }}, TestView {{ Value: 1 }}).Value; }}"

        Assert.Single(fixes (program "borrows(result, left)")) |> ignore
        Assert.Empty(fixes (program "borrows(result, left), borrows(result, right)"))

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``versioned semantic reports share facts tests and fingerprinted fixes``() =
        let source =
            "module Main; union E { Bad } union Never {} union Option[T] { None, Some(T) } enum Choice { A, B, C } struct Cell { Value: i32; } interface LegacyLens { func Shared(self): Self [borrows(result, self), backed_by(result, self)]; } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { Value: i32; func Next(change self): Option[i32] { return Option[i32].None; } } conform Cursor to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; } func Lend(values: Span[Cell]): Option[View[Cell]] [borrows(result.Some, values), backed_by(result.Some, values)] { return values.GetChecked(0); } func Identity[T](value: T): T requires T: Copy { return value; } func Fallible(take value: i32): i32 fails E { fail E.Bad; } func Forward(): i32 fails E { return Fallible(1) catch { error => fail error, }; } func UnitHelper() { return; } func Boolean(flag: bool) { match flag { true => UnitHelper(), false => UnitHelper(), }; } func Merge(flag: bool): i32 { var value = 0; if flag { value = 20; } else { value = 22; } return value; } func Ladder(choice: Choice): i32 { if choice is .A { return 20; } else { if choice is .B { return 22; } else { return 0; } } } func Allocate(in storage: Allocator): i32 { return 0; } export func Main(): i32 { return Identity[i32](42); }"

        let source =
            source
                .Replace(" union Never {}", "")
                .Replace(
                    "interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } ",
                    "interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } "
                )
                .Replace(
                    "conform Cursor to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; }",
                    "conform Cursor to Iterator { type Item = i32; relation ItemRelation = .Independent; }"
                )
                .Replace(
                    "func Lend(values: Span[Cell]): Option[View[Cell]] [borrows(result.Some, values), backed_by(result.Some, values)] { return values.GetChecked(0); }",
                    "func Lend(values: Span[Cell]): Span[Cell] [borrows(result, values), backed_by(result, values)] { return values.Prefix(1); }"
                )

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for operation in [ "check"; "allocation"; "borrow"; "iterator"; "ownership"; "failure" ] do
            let report = Service.semanticReport operation manifest |> Helpers.get
            Assert.Equal(1, report.SchemaVersion)
            Assert.Equal(operation, report.Operation)
            Assert.NotEmpty(report.SourceFingerprint)
            Assert.Empty(report.Diagnostics)
            Assert.NotEmpty(report.Facts)

        let check = Service.semanticReport "check" manifest |> Helpers.get
        let fix = check.Fixes |> List.find (_.Id >> (=) "CAN004")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN001")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN002")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN003")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN005")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN006")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN007")
        Assert.Equal(1, check.Fixes |> List.filter (fun fix -> fix.Id = "CAN008") |> List.length)
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN009")

        let fixedSource =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix |> Helpers.get

        Assert.DoesNotContain("Identity[i32](42)", Encoding.UTF8.GetString fixedSource)
        Assert.Contains("\"schemaVersion\": 1", Service.renderSemanticReport check)

        let canonicalSource =
            Service.applySemanticFixes (Encoding.UTF8.GetBytes source) check.Fixes
            |> Helpers.get

        let canonicalRoot =
            Helpers.tempSourcePackage (Encoding.UTF8.GetString canonicalSource)

        Service.build (Path.Combine(canonicalRoot, "buk.toml")) (Path.Combine(canonicalRoot, "out"))
        |> Helpers.get
        |> ignore

        match Service.applySemanticFix (Encoding.UTF8.GetBytes(source + " ")) fix with
        | Error problem -> Assert.StartsWith("SVC003", problem)
        | Ok _ -> failwith "stale semantic fix was applied"

        let oldAllocator =
            "module Main; func Legacy(using storage: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Legacy(); }"

        let oldRoot = Helpers.tempSourcePackage oldAllocator

        let migration =
            Service.semanticReport "check" (Path.Combine(oldRoot, "buk.toml"))
            |> Helpers.get

        Assert.Contains(migration.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM148")
        let migrationFix = migration.Fixes |> List.exactlyOne
        Assert.Equal("CAN010", migrationFix.Id)

        let migrated =
            Service.applySemanticFix (Encoding.UTF8.GetBytes oldAllocator) migrationFix
            |> Helpers.get

        let migratedRoot = Helpers.tempSourcePackage (Encoding.UTF8.GetString migrated)

        Service.build (Path.Combine(migratedRoot, "buk.toml")) (Path.Combine(migratedRoot, "out"))
        |> Helpers.get
        |> ignore

        let tests = Service.semanticReport "test" manifest |> Helpers.get
        Assert.Equal("passed", tests.Tests |> List.exactlyOne |> _.Outcome)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``inferred infallible Iterator survives the native pipeline``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; import Std.Kernel.{Iterator}; struct Counter { Value: i32; func Next(change self): Option[i32] { self.Value = self.Value + 1; return Option[i32].Some(self.Value); } } conform Counter to Iterator; export func Main(): i32 { var counter = Counter { Value: 41 }; let next = counter.Next(); return match next { .None => 0, .Some(value) => value, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // G7 DQ-01/DQ-03: one SEM202 per source conflict, naming the live view the user must end
    // (not a loan the conflicting operation issues on its own place), worded by the access.
    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("let p = a.AsSpan(); a[0] = 7; if p.Count() == 4 { return 42; } return 1;",
                 "'a' is changed here while 'p', which borrows from it, is still live")>]
    [<InlineData("let m = a.AsMutableSpan(); let x = a[0]; if m.Count() == 4 { return x; } return 1;",
                 "'a' is read here while 'm', which borrows from it, is still live")>]
    [<InlineData("let p = a.AsSpan(); let q = b.AsSpan(); a[0] = 7; b[0] = 7; if p.Count() + q.Count() == 8 { return 42; } return 1;",
                 "'a' is changed here while 'p', which borrows from it, is still live|'b' is changed here while 'q', which borrows from it, is still live")>]
    member _.``each source borrow conflict is one SEM202 naming its live view``(statements: string, expected: string) =
        let root =
            Helpers.tempKernelSourcePackage
                $"module Main; export func Main(): i32 {{ var a: [i32; 4] = [1; 4]; var b: [i32; 4] = [1; 4]; {statements} }}"

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let messages =
                diagnostics
                |> List.filter (fun diagnostic -> diagnostic.Id = "SEM202")
                |> List.map _.Message
                |> List.sort

            Assert.Equal<string list>(expected.Split('|') |> List.ofArray, messages)
        | Error problem -> failwith $"borrow conflict was not source-linked: {problem}"
        | Ok _ -> failwith "a borrow conflict was admitted"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``generic interface specialization applies exclusive ItemRelation``() =
        let prefix =
            "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; } struct Cursor { Value: i32; func Next(change self): i32 [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] { self.Value = self.Value + 1; return self.Value; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; }"

        let accepted =
            prefix
            + " func Twice[T](change value: T): i32 requires T: Iterator { let first = T.Next(change value); first; let second = T.Next(change value); second; return 2; } export func Main(): i32 { var cursor = Cursor { Value: 0 }; return Twice[Cursor](change cursor); }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Twice[T](change value: T): i32 requires T: Iterator { let first = T.Next(change value); let second = T.Next(change value); first; second; return 2; } export func Main(): i32 { var cursor = Cursor { Value: 0 }; return Twice[Cursor](change cursor); }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let diagnostic =
                diagnostics
                |> List.tryFind (fun diagnostic ->
                    diagnostic.Id = "SEM202"
                    && diagnostic.Message = "'value' is changed here while 'first', which borrows from it, is still live")
                |> Option.defaultWith (fun () ->
                    diagnostics |> List.map Diagnostics.render |> String.concat "\n" |> failwith)

            Assert.Equal("borrow", diagnostic.Stage)
            Assert.True(diagnostic.Range.IsSome)
            // Each related span says what happened there; the primary span is the activation.
            let labels = diagnostic.Related |> List.map _.Label
            Assert.Contains("'value' is borrowed here", labels)
            Assert.Contains("'first' is used later here", labels)
            Assert.Contains("'value' is declared here", labels)
            Assert.Equal(labels.Length, (diagnostic.Related |> List.distinctBy _.Span).Length)

            // The fact, then the advice (BORROW-WITNESS-001 T3.2/T3.3): a change has two repairs
            // that observe different values, so both are named and no fix is offered (C26).
            Assert.Equal<string list>(
                [ "'first' holds an exclusive borrow of 'value'"
                  "help: end that use of 'first' before 'value' is changed, or borrow from 'value' again after it"
                  "no automatic fix: the two repairs compile and observe different values (the value before the change, or after it)" ],
                diagnostic.Notes
            )

            Assert.DoesNotContain(diagnostic.Notes, fun note -> note.Contains("related source span"))
            Assert.DoesNotContain(diagnostic.Notes, fun note -> note.Contains("solver point"))
        | Error problem -> failwith $"borrow conflict was not source-linked: {problem}"
        | Ok _ -> failwith "generic exclusive ItemRelation allowed a conflicting Next"

        let explanation =
            Service.semanticExplanation "borrow" (Path.Combine(rejectedRoot, "buk.toml"))
            |> Helpers.get
            |> Service.renderSemanticExplanation false

        Assert.Contains("'value' is changed here while 'first', which borrows from it, is still live", explanation)
        Assert.Contains(": 'value' is borrowed here", explanation)
        Assert.Contains(": 'first' is used later here", explanation)
        Assert.Contains(": 'value' is declared here", explanation)
        Assert.DoesNotContain("related source span", explanation)
        Assert.DoesNotContain("solver point", explanation)

        // The relation facts of the semantic `borrow` operation (EXPLAIN-BORROW-QUERY-001).
        let acceptedExplanation =
            (Service.semanticReport "borrow" (Path.Combine(root, "buk.toml")) |> Helpers.get).Facts
            |> List.collect (fun fact -> fact.Properties |> List.map snd)
            |> String.concat "\n"

        Assert.Contains("ItemRelation =", acceptedExplanation)
        // The expansion is RelationAtom's explicit text (PERF-IDENTITY-001 R68, DIAG r1 F4).
        Assert.Contains("ItemRelation = .ExclusiveLend; expansion = exclusive|", acceptedExplanation)

    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    [<InlineData(".SharedLend")>]
    member _.``generic interface applies shared and forwarded ItemRelation``(selection: string) =
        let prefix =
            $"module Main; view struct TestView {{ Value: i32; }} interface Iterator {{ relation ItemRelation = .Independent; func Next(change self): TestView [applies(Self.ItemRelation, result, self)]; }} struct Cursor {{ Current: TestView; func Next(change self): TestView [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] {{ return self.Current; }} }} conform Cursor to Iterator {{ relation ItemRelation = {selection}; }}"

        let accepted =
            prefix
            + " func Twice[T](change value: T): i32 requires T: Iterator { let first = T.Next(change value); let snapshot = first.Value; let second = T.Next(change value); return snapshot + second.Value; } export func Main(): i32 { var cursor = Cursor { Current: TestView { Value: 21 } }; return Twice[Cursor](change cursor); }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Twice[T](change value: T): i32 requires T: Iterator { let first = T.Next(change value); let second = T.Next(change value); return first.Value + second.Value; } export func Main(): i32 { var cursor = Cursor { Current: TestView { Value: 21 } }; return Twice[Cursor](change cursor); }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error problem -> failwith $"shared lending conflict was not source-linked: {problem}"
        | Ok _ -> failwith $"{selection} allowed a live item across the next Change"

    // Names are the first identifier token of a declaration, so a `use` binding is named
    // by its binding, and a borrowed result kept in a field is a user diagnostic.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``MIR borrow diagnostics name use bindings and stored borrowed results``() =
        let useBound =
            "module Main; view struct TestView { Value: i32; } @move_only @must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { use cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value; }"

        let root = Helpers.tempSourcePackage useBound

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed [ diagnostic ]) ->
            Assert.Equal(
                "'cell' is reset here while 'borrowed', which borrows from it, is still live",
                diagnostic.Message
            )

            Assert.Contains("'cell' is declared here", diagnostic.Related |> List.map _.Label)

            Assert.Equal<string list>(
                [ "'borrowed' borrows from 'cell' until 'cell' is reset"
                  "help: end that use of 'borrowed' before 'cell' is reset, or borrow from 'cell' again after it"
                  "no automatic fix: the two repairs compile and observe different values (the value before the change, or after it)" ],
                diagnostic.Notes
            )
        | result -> failwithf "expected one SEM202 naming the use binding, got %A" result

        let stored =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } view struct Holder { Saved: TestView; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Store(change holder: Holder, source: Cell) { holder.Saved = Borrow(source); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage stored

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) -> RuntimeSupport.expectUserRule "SEM351" "'Store'" diagnostics
        | result -> failwithf "expected SEM351 for a stored borrowed result, got %A" result

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``local escape diagnostics name the backing and locate the exit``() =
        let cases =
            [ "module Main; func Escape(): Span[u8] { let local: [u8; 4] = [7; 4]; return local.AsSpan(); } export func Main(): i32 { return 42; }"
              "module Main; union EscapeError { Bad(Span[u8]) } struct Cell { Bytes: [u8; 4]; } func Get(cell: Cell): Span[u8] { return cell.Bytes.AsSpan(); } func Escape(): i32 fails EscapeError { let local = Cell { Bytes: [7; 4] }; fail EscapeError.Bad(Get(local)); } export func Main(): i32 { return 42; }" ]

        for source in cases do
            let root = Helpers.tempSourcePackage source

            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
            | Error(Helpers.Diagnosed [ diagnostic ]) ->
                Assert.Equal("SEM351", diagnostic.Id)
                Assert.Contains("'local'", diagnostic.Message)
                Assert.Contains("'local' is declared here", diagnostic.Related |> List.map _.Label)

                let exitStart =
                    let failed = source.IndexOf("fail EscapeError", StringComparison.Ordinal)

                    if failed >= 0 then
                        failed
                    else
                        source.IndexOf("return local.AsSpan", StringComparison.Ordinal)

                let origin =
                    diagnostic.Range
                    |> Option.defaultWith (fun () -> failwith "SEM351 lacks exit origin")

                Assert.InRange(origin.Start, exitStart, exitStart + 5)
            | result -> failwithf "expected one located SEM351 naming local, got %A" result

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("reset", "Reset")>]
    [<InlineData("rewind", "Rewind")>]
    member _.``borrow diagnostics name arena generation invalidators``(event: string, operation: string) =
        let source =
            $"module Main; view struct TestView {{ Value: i32; }} struct Cell {{ Value: i32; }} func Borrow(source: Cell): TestView [invalidated_by(result, {event}(source))] {{ return TestView {{ Value: source.Value }}; }} func {operation}(change source: Cell) [invalidated_by(source, {event}(source))] {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {operation}(change cell); return borrowed.Value; }}"

        let root = Helpers.tempSourcePackage source

        let explanation =
            Service.semanticExplanation "borrow" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let conflict =
            explanation.Explanations
            |> List.find (_.Name >> (=) "conflicting borrow activation")

        Assert.NotEmpty(conflict.Witnesses)
        Assert.True(conflict.UnsupportedReason.IsSome)
        Assert.Contains("borrow-conflict", Service.renderSemanticExplanation false explanation)
        Assert.Contains(conflict.SubjectIdentity, Service.renderSemanticExplanation true explanation)
        let human = Service.renderSemanticExplanation false explanation

        for field in
            [ "activation:"
              "borrow-issued:"
              "later-use:"
              "source-place:"
              "borrowed-item:"
              "cell"
              "borrowed"
              event ] do
            Assert.Contains(field, human)

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let diagnostic =
                diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "SEM202")

            let verb = if event = "reset" then "reset" else "rewound"

            Assert.Equal(
                $"'cell' is {verb} here while 'borrowed', which borrows from it, is still live",
                diagnostic.Message
            )

            Assert.True(diagnostic.Range.IsSome)
            Assert.NotEmpty(diagnostic.Related)
        | Error problem -> failwith $"{event} conflict was not source-linked: {problem}"
        | Ok _ -> failwith $"{event} accepted while a generation-bound item remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span checked access crosses HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union Option[T] { None, Some(T) } func Read(values: Span[i32], index: usize): Option[View[i32]] [borrows(result.Some, values), backed_by(result.Some, values)] { let count = values.Count(); return values.GetChecked(index); } func Mut(change values: MutableSpan[i32], index: usize): Option[MutView[i32]] [borrows(result.Some, values), backed_by(result.Some, values), invalidated_by(result.Some, next_change(values))] { let count = values.Count(); let shared = values.AsSpan(); return values.GetMutChecked(index); } func ListRead(values: List[i32], index: usize): Option[View[i32]] [borrows(result.Some, values), backed_by(result.Some, values), invalidated_by(result.Some, next_change(values))] { return values.GetChecked(index); } func ListShape(change values: List[i32]): usize { let count = values.Count(); let capacity = values.Capacity(); let empty = values.IsEmpty(); let shared = values.AsSpan(); shared.Count(); let mutable = values.AsMutableSpan(); mutable.Count(); return count + capacity; } export func Main(): i32 { return 42; }"

        Helpers.bindKernelFixture context source
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_checked", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("list_span_address", (artifact.LlvmText.Value |> Helpers.get))

        match
            Helpers.bind
                "module Main; func Read(values: Span[i32], index: usize): i32 { let item = values.GetChecked(index); return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "Span.GetChecked fabricated a non-Option result"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List Create owns contiguous capacity and reclaims it``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Run(in storage: Allocator): i32 fails AllocError { let values = try List[i32].Create(4); if values.Count() == 0 { if values.Capacity() == 4 { if values.IsEmpty() { return 42; } } } return 1; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 2, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("list_capacity_value", (artifact.LlvmText.Value |> Helpers.get))

        Assert.Contains(
            (if System.OperatingSystem.IsWindows() then
                 "@HeapFree"
             else
                 "@free"),
            (artifact.LlvmText.Value |> Helpers.get)
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List AddReserved initializes address backed Span elements``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Shape(item: Option[View[Cell]]): i32 { return 0; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); let selected = span.GetChecked(1); return match selected { .None => 0, .Some(value) => value.Value, }; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("list_add_reserved", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("span_checked", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List Reserve grows captured storage and preserves elements``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Shape(item: Option[View[Cell]]): i32 { return 0; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(1); values.AddReserved(Cell { Value: 20 }); try values.Reserve(2); values.AddReserved(Cell { Value: 22 }); let first = values.GetChecked(0); let second = values.GetChecked(1); let left = match first { .None => 0, .Some(value) => value.Value, }; let right = match second { .None => 0, .Some(value) => value.Value, }; return left + right; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let resizeCall =
            if OperatingSystem.IsWindows() then
                "call ptr @HeapReAlloc"
            else
                "call ptr @realloc"

        Assert.Contains(resizeCall, (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List Add grows through captured storage``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Rejected[T,E] { Value: T; Error: E; } struct Cell { Value: i32; } func Shape(item: Option[View[Cell]]): i32 { return 0; }  func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(1); values.Add(Cell { Value: 20 }) catch { _ => {}, }; values.Add(Cell { Value: 22 }) catch { _ => {}, }; let first = values.GetChecked(0); let second = values.GetChecked(1); let left = match first { .None => 0, .Some(value) => value.Value, }; let right = match second { .None => 0, .Some(value) => value.Value, }; return left + right; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let resizeCall =
            if OperatingSystem.IsWindows() then
                "call ptr @HeapReAlloc"
            else
                "call ptr @realloc"

        Assert.Contains(resizeCall, (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``List mutation waits for checked View last use``() =
        let prefix =
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Shape(item: Option[View[Cell]]): i32 { return 0; }"

        let accepted =
            prefix
            + " func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 42 }); let item = values.GetChecked(0); let snapshot = match item { .None => 0, .Some(borrowed) => borrowed.Value, }; values.AddReserved(Cell { Value: 1 }); return snapshot; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let acceptedRoot = Helpers.tempKernelSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(acceptedRoot, "buk.toml")) (Path.Combine(acceptedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 42 }); let item = values.GetChecked(0); values.AddReserved(Cell { Value: 1 }); return match item { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let rejectedRoot = Helpers.tempKernelSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "List.AddReserved accepted while a checked View remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan checked mutation writes original backing``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func MutableShape(item: Option[MutView[Cell]]): i32 { return 0; } func SharedShape(item: Option[View[Cell]]): i32 { return 0; } func Write(item: MutView[Cell]): i32 { item.Value = 42; return item.Value; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(1); values.AddReserved(Cell { Value: 1 }); var span = values.AsMutableSpan(); let selected = span.GetMutChecked(0); let changed = match selected { .None => 0, .Some(borrowed) => Write(borrowed), }; let shared = values.GetChecked(0); return match shared { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_element", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``source Span iterator lends address backed Views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } interface Iterator { relation ItemRelation = .Independent; func Next(change self): Option[View[Cell]] [applies(Self.ItemRelation, result.Some, self)]; } func Lend(values: Span[Cell], index: usize): Option[View[Cell]] { return values.GetChecked(index); } view struct CellSpanIterator { Values: Span[Cell]; Index: usize; func Next(change self): Option[View[Cell]] { let values = self.Values; let index = self.Index; self.Index = index + 1; return Lend(values, index); } } conform CellSpanIterator to Iterator { relation ItemRelation = .Forwarded; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); var iterator = CellSpanIterator { Values: span, Index: 0 }; let first = iterator.Next(); return match first { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(20, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span Iter advances a stable shared cursor``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Shape(item: Option[View[Cell]]): i32 { return 0; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); var iterator = span.Iter(); let first = iterator.Next(); let second = iterator.Next(); let left = match first { .None => 0, .Some(item) => item.Value, }; let right = match second { .None => 0, .Some(item) => item.Value, }; return left + right; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(62, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_next_cursor_count", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Iter lends stable shared Views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Shape(item: Option[View[Cell]]): i32 { return 0; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); var span = values.AsMutableSpan(); var iterator = span.Iter(); let first = iterator.Next(); let second = iterator.Next(); let left = match first { .None => 0, .Some(item) => item.Value, }; let right = match second { .None => 0, .Some(item) => item.Value, }; return left + right; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(62, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Mut advances through disjoint exclusive items``() =
        let accepted =
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func MutableShape(item: Option[MutView[Cell]]): i32 { return 0; } func SharedShape(item: Option[View[Cell]]): i32 { return 0; } func Write(item: MutView[Cell], value: i32): i32 { item.Value = value; return item.Value; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 1 }); values.AddReserved(Cell { Value: 2 }); var span = values.AsMutableSpan(); var iterator = span.Mut(); let first = iterator.Next(); let changed = match first { .None => 0, .Some(item) => Write(item, 20), }; let second = iterator.Next(); let changedAgain = match second { .None => 0, .Some(item) => Write(item, 42), }; let shared = values.AsSpan(); let selected = shared.GetChecked(1); return match selected { .None => 0, .Some(item) => item.Value, }; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempKernelSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let partitioned =
            accepted.Replace(
                "let changed = match first { .None => 0, .Some(item) => Write(item, 20), }; let second = iterator.Next();",
                "let second = iterator.Next(); let changed = match first { .None => 0, .Some(item) => Write(item, 20), };"
            )

        let partitionedRoot = Helpers.tempKernelSourcePackage partitioned

        let partitionedArtifact =
            Service.build (Path.Combine(partitionedRoot, "buk.toml")) (Path.Combine(partitionedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run partitionedArtifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List Iter and Mut use the lending span cursors``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func SharedShape(item: Option[View[Cell]]): i32 { return 0; } func MutableShape(item: Option[MutView[Cell]]): i32 { return 0; } func Write(item: MutView[Cell]): i32 { item.Value = item.Value + 1; return item.Value; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 41 }); var shared = values.Iter(); let first = shared.Next(); let observed = match first { .None => 0, .Some(item) => item.Value, }; var mutable = values.Mut(); let second = mutable.Next(); let changed = match second { .None => 0, .Some(item) => Write(item), }; return observed + changed; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(41, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List IntoIter transfers ordered owned items``() =
        let prefix =
            "module Main; union Option[T] { None, Some(T) } func Shape(item: Option[i32]): i32 { return 0; }"

        let accepted =
            prefix
            + " func Run(in storage: Allocator): i32 fails AllocError { var values = try List[i32].Create(3); values.AddReserved(20); values.AddReserved(22); var iterator = take values.IntoIter(); let first = iterator.Next(); let second = iterator.Next(); let end = iterator.Next(); let left = match first { .None => 0, .Some(item) => item, }; let right = match second { .None => 0, .Some(item) => item, }; let finished = match end { .None => 0, .Some(item) => item, }; return left + right + finished; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempKernelSourcePackage accepted

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains(
            (if System.OperatingSystem.IsWindows() then
                 "@HeapFree"
             else
                 "@free"),
            (artifact.LlvmText.Value |> Helpers.get)
        )

        let rejected =
            prefix
            + " func Run(in storage: Allocator): i32 fails AllocError { var values = try List[i32].Create(1); var iterator = take values.IntoIter(); return values.Count(); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let rejectedRoot = Helpers.tempKernelSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "List.IntoIter left the transferred owner available"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``nested Copy fields mutate through Change places``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Inner { Value: i32; } struct Outer { Item: Inner; } func Set(change value: Outer) { value.Item.Value = 42; } export func Main(): i32 { var value = Outer { Item: Inner { Value: 0 } }; Set(change value); return value.Item.Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let aliasingRoot =
            Helpers.tempSourcePackage
                "module Main; struct Duo { Left: i32; Right: i32; } func Touch(change value: Duo): i32 { value.Right = 42; return 1; } export func Main(): i32 { var value = Duo { Left: 0, Right: 0 }; value.Left = Touch(change value); return value.Right; }"

        let aliasingArtifact =
            Service.build (Path.Combine(aliasingRoot, "buk.toml")) (Path.Combine(aliasingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run aliasingArtifact.ExecutablePath)

        match
            Helpers.bind
                "module Main; struct Cell { Value: i32; } export func Main(): i32 { let value = Cell { Value: 0 }; value.Value = 42; return value.Value; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "immutable field assignment reached HIR"

        let mustDropPrefix =
            "module Main; @must_drop struct Token { Value: i32; @cleanup func Close(take self) { return; } } struct Holder { Item: Token; } func Replace(change holder: Holder, take item: Token) { holder.Item = "

        match Helpers.bind (mustDropPrefix + "item; } export func Main(): i32 { return 42; }") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM120")
        | Ok _ -> failwith "implicit transfer from Take parameter reached HIR"

        match Helpers.bind (mustDropPrefix + "take item; } export func Main(): i32 { return 42; }") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM203")
        | Ok _ -> failwith "MustDrop field replacement reached HIR"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``boundary return loans import into MIR NLL``() =
        let accepted =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value; }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let lower source =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let assertConflict source =
            let hir =
                source
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins

            match hir with
            | Error problem -> failwith $"unexpected HIR conflict {problem}: {source}"
            | Ok verified ->
                match
                    verified
                    |> Pipeline.lower builtins
                    |> Pipeline.tryAdmitSemanticGenericUnchecked id
                with
                // A borrow returned by a call in one call's arguments beside a Change of
                // its source is conflicting call authority (MIR066, SEM125); a stated
                // relation weaker than its body is rejected at its return (SEM358, P6 of
                // decision BA6, formerly HIR053), and a stated failure set weaker than a fail
                // exit at that fail (SEM358, decision FR1, BP-R228).
                | Error problem when
                    problem.StartsWith("MIR061")
                    || problem.StartsWith("MIR066")
                    || problem.StartsWith("MIR062 a return lies outside")
                    || problem.StartsWith("MIR062 a fail exit lies outside")
                    ->
                    ()
                | Error problem -> failwith $"unexpected MIR conflict {problem}: {source}"
                | Ok _ -> failwith $"expected imported boundary conflict: {source}"

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return borrowed.Value + cell.Value;"
        )
        |> assertConflict

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "let alias = borrowed; Edit(change cell); return alias.Value + cell.Value;"
        )
        |> assertConflict

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "var alias = borrowed; Edit(change cell); return alias.Value + cell.Value;"
        )
        |> assertConflict

        accepted
            .Replace(", no_panic, no_trap", "")
            .Replace(
                "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
                "Edit(change cell); return borrowed.Value + cell.Value;"
            )
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(change source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return cell.Value + borrowed.Value; }"
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } interface Lending { func Borrow(source: Self): TestView [relation result = .SharedFrom(source)]; func Edit(change source: Self); } struct Cell { Value: i32; } conform Cell to Lending { func Borrow(source: Cell): TestView [relation result = .SharedFrom(source)] { return TestView { Value: source.Value }; } func Edit(change source: Cell) { source.Value = 42; } } func Use[T](change source: T): i32 requires T: Lending { let borrowed = T.Borrow(source); T.Edit(change source); return borrowed.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; return Use[Cell](change cell); }"
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Read(borrowed: TestView, change source: Cell): i32 [pure, noalloc, no_panic, no_trap] { return borrowed.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; return Read(Borrow(cell), change cell); }"
        |> assertConflict

        for source in
            [ "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(source: Cell): TestView [pure, noalloc, no_panic, no_trap] { return Borrow(source); } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(source: Cell): TestView [pure, noalloc, no_panic, no_trap] { let borrowed = Borrow(source); return borrowed; } export func Main(): i32 { return 42; }" ] do
            match source |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Ok _ -> ()
            | Error problem -> failwith $"inferred call relation rejected: {problem}"

        "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Identity(value: TestView): TestView [pure, noalloc, no_panic, no_trap] { return value; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Identity(borrowed); Edit(change cell); return forwarded.Value; }"
        |> assertConflict

        let forwarded =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(source: TestView): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return source; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Forward(borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value; }"

        match forwarded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"forwarded relation rejected: {problem}"

        let forwardedRoot = Helpers.tempSourcePackage forwarded

        let forwardedArtifact =
            Service.build (Path.Combine(forwardedRoot, "buk.toml")) (Path.Combine(forwardedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run forwardedArtifact.ExecutablePath)

        let inferredForwarded =
            forwarded.Replace(
                "func Forward(source: TestView): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)]",
                "func Forward(source: TestView): TestView [pure, noalloc, no_panic, no_trap]"
            )

        match inferredForwarded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred forwarding rejected: {problem}"

        inferredForwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let genericForwarded =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Identity[T](value: T): T requires T: Copy { return value; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Identity[TestView](borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value; }"

        let genericRoot = Helpers.tempSourcePackage genericForwarded

        let genericArtifact =
            Service.build (Path.Combine(genericRoot, "buk.toml")) (Path.Combine(genericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run genericArtifact.ExecutablePath)

        genericForwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        // The relation must also flow through a generic local alias. Decision
        // GC4 makes an unproven T behind a Look parameter borrowed, so the
        // alias body states `requires T: Copy` to return the copied value.
        let genericAlias =
            genericForwarded.Replace(
                "func Identity[T](value: T): T requires T: Copy { return value; }",
                "func Identity[T](value: T): T requires T: Copy { let alias = value; return alias; }"
            )

        let genericAliasRoot = Helpers.tempSourcePackage genericAlias

        let genericAliasArtifact =
            Service.build (Path.Combine(genericAliasRoot, "buk.toml")) (Path.Combine(genericAliasRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run genericAliasArtifact.ExecutablePath)

        let projectedGenericRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { Value: i32; } view struct Holder[T] { Item: T; } func Get[T](holder: Holder[T]): T requires T: Copy { return holder.Item; } export func Main(): i32 { let holder = Holder[TestView] { Item: TestView { Value: 42 } }; let picked = Get[TestView](holder); return picked.Value; }"

        let projectedGenericArtifact =
            Service.build (Path.Combine(projectedGenericRoot, "buk.toml")) (Path.Combine(projectedGenericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run projectedGenericArtifact.ExecutablePath)

        let changedGenericRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { Value: i32; } func Identity[T](change value: T): T requires T: Copy { return value; } export func Main(): i32 { var value = TestView { Value: 42 }; return Identity[TestView](change value).Value; }"

        let changedGenericArtifact =
            Service.build (Path.Combine(changedGenericRoot, "buk.toml")) (Path.Combine(changedGenericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run changedGenericArtifact.ExecutablePath)

        let initializedChangeRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { Value: i32; } func Identity(change value: TestView): TestView { var unrelated = 0; return value; } export func Main(): i32 { var value = TestView { Value: 42 }; let result = Identity(change value); return result.Value; }"

        let initializedChangeArtifact =
            Service.build (Path.Combine(initializedChangeRoot, "buk.toml")) (Path.Combine(initializedChangeRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run initializedChangeArtifact.ExecutablePath)

        let ownedSeverRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Detach(ignored: TestView): TestView { return TestView { Value: 42 }; } func Edit(change source: Cell) { source.Value = 1; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let detached = Detach(borrowed); Edit(change cell); return detached.Value; }"

        let ownedSeverArtifact =
            Service.build (Path.Combine(ownedSeverRoot, "buk.toml")) (Path.Combine(ownedSeverRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run ownedSeverArtifact.ExecutablePath)

        // A stated relation its body does not cover is rejected at its return on MIR (SEM358,
        // P6 of decision BA6).
        let dishonest =
            "module Main; view struct TestView { Value: i32; } func Wrong(left: TestView, right: TestView): TestView [borrows(result, left)] { return right; } export func Main(): i32 { return 42; }"
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match dishonest with
        | Error problem when problem.StartsWith("MIR062 a return lies outside") -> ()
        | Error problem -> failwith $"wrong dishonest-summary firewall: {problem}"
        | Ok _ -> failwith "dishonest body relation summary was admitted"

        let inferredIdentity =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } func Identity(value: TestView): TestView { return value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let inferredRelations =
            Helpers.admittedRelations builtins inferredIdentity "Identity"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            inferredRelations
        )

        // An irreducible summary is rejected on MIR: its contract is not produced, or a
        // stated one does not cover its body (P3 and P6 of decision BA6).
        let assertSummaryRejected source =
            match source |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Error problem when problem.StartsWith("MIR06") -> ()
            | Error problem -> failwith $"wrong irreducible-summary firewall: {problem}"
            | Ok _ -> failwith "irreducible view summary was admitted"

        let mutableInference =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } func Mutable(source: TestView): TestView { var alias = source; return alias; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let mutableRelations =
            Helpers.admittedRelations builtins mutableInference "Mutable"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            mutableRelations
        )

        let aggregateInference =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } func Wrap(source: TestView): Holder { return Holder { Item: source }; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let aggregateRelations =
            Helpers.admittedRelations builtins aggregateInference "Wrap"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [ "Item" ] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            aggregateRelations
        )

        for source in
            [ "module Main; view struct TestView { Value: i32; } union Holder { Empty, Item(TestView) } func Wrap(source: TestView): Holder { return Holder.Item(source); } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { Value: i32; } union Holder { Empty, Item(TestView) } func Pick(source: Holder): TestView { return match source { .Empty => TestView { Value: 42 }, .Item(item) => item, }; } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { Value: i32; } func Make(): TestView { return TestView { Value: 42 }; } func Forward(): TestView { let made = Make(); return made; } export func Main(): i32 { return Forward().Value; }"
              "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } func Wrap(source: TestView): Holder { return Holder { Item: source }; } func Forward(source: TestView): Holder { let holder = Wrap(source); return holder; } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(source: Cell, again: bool): TestView { if again { return Forward(source, false); } return Borrow(source); } export func Main(): i32 { return 42; }" ] do
            match source |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Ok _ -> ()
            | Error problem -> failwith $"sum/match relation inference rejected: {problem}"

        Helpers.parse
            "module Main; view struct TestView { Value: i32; } func Make(): TestView { let value = TestView { Value: 42 }; return value; } export func Main(): i32 { return 42; }"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> ignore

        // Two Change sources on different return paths reduce to shared alternatives
        // for a Copy descriptor (RE1); exclusive slot access does not alter its payload.
        let pickRelations =
            "module Main; view struct TestView { Value: i32; } func Pick(change left: TestView, change right: TestView): TestView { if true { return left; } return right; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> fun verified -> Helpers.admittedRelations builtins verified "Pick"
            |> RelationDescriptor.relations

        Assert.Contains(
            SharedBorrow(
                { Root = ResultRoot; Path = [] },
                [ { Root = ParameterRoot 0; Path = [] }; { Root = ParameterRoot 1; Path = [] } ]
            ),
            pickRelations
        )

        let relations source name =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> fun verified -> Helpers.admittedRelations builtins verified name
            |> RelationDescriptor.relations

        let rewritten =
            relations
                "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } func Rewrite(change holder: Holder, replacement: TestView): TestView { holder.Item = replacement; return holder.Item; } export func Main(): i32 { return 42; }"
                "Rewrite"

        Assert.Contains(
            rewritten,
            function
            | BackedBy(target, sources) ->
                target = { Root = ParameterRoot 0; Path = [] }
                && List.contains { Root = ParameterRoot 1; Path = [] } sources
            | _ -> false
        )

        Assert.Contains(
            rewritten,
            function
            | SharedBorrow(target, sources) ->
                target = { Root = ResultRoot; Path = [] }
                && not sources.IsEmpty
                && sources
                   |> List.forall (fun source ->
                       source = { Root = ParameterRoot 0
                                  Path = [ "Item" ] }
                       || source = { Root = ParameterRoot 1; Path = [] })
            | _ -> false
        )

        // A Change pass is an in-place write into the whole local (G2a, WC-15): after
        // Rewrite, `holder` holds only values it held or values Rewrite retains (none),
        // so the returned field borrows `holder` alone and the summary is reducible.
        // Before G2a a Change-passed local had no origin and this was rejected as
        // irreducible (MIR062); a caller still cannot use the result past a later Change
        // of the holder (tests/corpus/fail/relations/g2a-hidden-change-result-loan.buk).
        let hiddenRelations =
            "module Main; union E { Bad } view struct TestView { Value: i32; } view struct Holder { Item: TestView; } func Rewrite(change holder: Holder): i32 fails E { holder.Item = TestView { Value: 1 }; fail E.Bad; } func Hidden(change holder: Holder): TestView { let ignored = Rewrite(change holder) catch { .Bad => 0, }; return holder.Item; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> fun verified -> Helpers.admittedRelations builtins verified "Hidden"
            |> RelationDescriptor.relations

        Assert.NotEmpty hiddenRelations

        for relation in hiddenRelations do
            match relation with
            | SharedBorrow(target, sources) ->
                Assert.Equal(ResultRoot, target.Root)
                Assert.All(sources, (fun source -> Assert.Equal(ParameterRoot 0, source.Root)))
            | other -> failwith $"unexpected Hidden relation: {other}"

        let duplicated =
            relations
                "module Main; view struct TestView { Value: i32; } view struct Pair { Left: TestView; Right: TestView; } func Duplicate(change source: TestView): Pair { return Pair { Left: source, Right: source }; } export func Main(): i32 { return 42; }"
                "Duplicate"

        Assert.Equal<BoundaryRelation list>(
            [ for field in [ "Left"; "Right" ] ->
                  SharedBorrow({ Root = ResultRoot; Path = [ field ] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            duplicated
        )

        "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } func Wrong(left: TestView, right: TestView): Holder [borrows(result.Item, left)] { return Holder { Item: right }; } export func Main(): i32 { return 42; }"
        |> assertSummaryRejected

        "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } interface Choose { func Choose(left: Self, right: TestView): TestView [relation result = .SharedFrom(left)]; } conform Holder to Choose { func Choose(left: Holder, right: TestView): TestView [relation result = .SharedFrom(left)] { return right; } } export func Main(): i32 { return 42; }"
        |> assertSummaryRejected

        let twoSourceIdentity =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } func First(left: TestView, right: TestView): TestView { return left; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let forgedSource =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 1; Path = [] } ]) ]
            |> Helpers.get

        match
            twoSourceIdentity
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations = forgedSource }
                            else
                                function') })
        with
        | Error _ -> ()
        | Ok _ -> failwith "forged direct source admitted"

        let aggregateForgery =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } func Wrap(left: TestView, right: TestView): Holder { return Holder { Item: left }; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let forgedAggregateSource =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [ "Item" ] }, [ { Root = ParameterRoot 1; Path = [] } ]) ]
            |> Helpers.get

        match
            aggregateForgery
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations = forgedAggregateSource }
                            else
                                function') })
        with
        | Error _ -> ()
        | Ok _ -> failwith "forged aggregate source admitted"

        let terminatorMutation =
            Helpers.parse
                "module Main; union E { Bad } view struct TestView { Value: i32; } view struct Holder { Item: TestView; } func Observe(holder: Holder): i32 fails E { return holder.Item.Value; } func Identity(change holder: Holder): TestView { let ignored = Observe(holder) catch { .Bad => 0, }; return holder.Item; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let changeArgument (value: MirValue) =
            match value.Kind with
            | MirPass(index, Look, retires, disarm, nested) ->
                { value with
                    Kind = MirPass(index, Change, retires, disarm, nested) }
            | MirPass _ -> value
            | _ ->
                { value with
                    Kind = MirPass(0, Change, false, None, value) }

        let changeTerminator =
            function
            | MirInvoke(target, arguments, success, failure) ->
                MirInvoke(target, arguments |> List.map changeArgument, success, failure)
            | MirInvokeNoPanic(target, arguments, success) ->
                MirInvokeNoPanic(target, arguments |> List.map changeArgument, success)
            | MirInvokePanic(target, arguments, success, panic) ->
                MirInvokePanic(target, arguments |> List.map changeArgument, success, panic)
            | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                MirInvokeFailurePanic(target, arguments |> List.map changeArgument, success, failure, panic)
            | terminator -> terminator

        let terminatorForgery =
            terminatorMutation
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                function'.ResultType <> builtins.I32
                                && function'.Parameters |> List.exists (fun parameter -> parameter.Mode = Change)
                            then
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Terminator = block.Terminator |> Option.map changeTerminator }) }
                            elif function'.ResultType = builtins.I32 && function'.Parameters.Length = 1 then
                                { function' with
                                    Parameters =
                                        function'.Parameters
                                        |> List.map (fun parameter -> { parameter with Mode = Change }) }
                            else
                                function') })

        match terminatorForgery with
        | Error problem when problem.StartsWith("MIR062") -> ()
        | Error problem -> failwith $"wrong terminator-mutation firewall: {problem}"
        | Ok _ -> failwith "terminator-side Change mutation authenticated an exclusive return"

        forwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let inferredCallForwarding =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Forward2(source: Cell): TestView { return Forward1(source); } func Forward1(source: Cell): TestView { return Borrow(source); } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let forwarded = Forward2(cell); Edit(change cell); return forwarded.Value; }"

        inferredCallForwarding |> assertConflict

        match
            inferredCallForwarding.Replace(
                "Edit(change cell); return forwarded.Value;",
                "let snapshot = forwarded.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred call forwarding rejected after last use: {problem}"

        let inferredMatch =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(left: TestView, right: TestView, first: bool): TestView { let selected = match first { true => left, false => right, }; return selected; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; let right = Cell { Value: 1 }; let leftView = Borrow(left); let rightView = Borrow(right); let selected = Select(leftView, rightView, true); Edit(change left); return selected.Value; }"

        inferredMatch |> assertConflict

        match
            inferredMatch.Replace(
                "Edit(change left); return selected.Value;",
                "let snapshot = selected.Value; Edit(change left); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred match relation rejected after last use: {problem}"

        let inferredCatch =
            "module Main; union E { Bad } view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Maybe(source: TestView): TestView fails E { if false { fail E.Bad; } return source; } func Recover(success: TestView, fallback: TestView): TestView { let recovered = Maybe(success) catch { .Bad => fallback, }; return recovered; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let fallback = Cell { Value: 1 }; let borrowed = Borrow(cell); let fallbackView = Borrow(fallback); let recovered = Recover(borrowed, fallbackView); Edit(change cell); return recovered.Value; }"

        inferredCatch |> assertConflict

        match
            inferredCatch.Replace(
                "Edit(change cell); return recovered.Value;",
                "let snapshot = recovered.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred catch relation rejected after last use: {problem}"

        for unwrap in
            [ "func Unwrap(source: TestView): TestView { return match Wrap(source) { .Empty => source, .Item(item) => item, }; }"
              "func Unwrap(source: TestView): TestView { let holder = Wrap(source); return match holder { .Empty => source, .Item(item) => item, }; }" ] do
            $"module Main; view struct TestView {{ Value: i32; }} union Holder {{ Empty, Item(TestView) }} struct Cell {{ Value: i32; }} func Borrow(source: Cell): TestView [borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} func Wrap(source: TestView): Holder {{ return Holder.Item(source); }} {unwrap} func Edit(change source: Cell) {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let unwrapped = Unwrap(Borrow(cell)); Edit(change cell); return unwrapped.Value; }}"
            |> assertConflict

        "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Lend(source: i32): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(left: i32, right: i32, first: bool): TestView { let selected = match first { true => left, false => right, }; return Lend(selected); } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; let right = Cell { Value: 1 }; let selected = Select(left.Value, right.Value, true); Edit(change left); return selected.Value; }"
        |> assertConflict

        for source in
            [ "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(source: TestView, first: bool): TestView { return match first { true => source, false => panic, }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let selected = Select(Borrow(cell), true); Edit(change cell); return selected.Value; }"
              "module Main; union E { Bad } view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Recover(fallback: TestView): TestView { return (fail E.Bad) catch { .Bad => fallback, }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let recovered = Recover(Borrow(cell)); Edit(change cell); return recovered.Value; }"
              "module Main; union E { Bad } view struct TestView { Value: i32; } struct Cell { Value: i32; } func Lend(source: i32): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(source: i32, first: bool): TestView fails E { return Lend(match first { true => source, false => fail E.Bad, }); } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let selected = Select(cell.Value, true) catch { .Bad => TestView { Value: 0 }, }; Edit(change cell); return selected.Value; }"
              "module Main; union E { Bad } view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Keep(ignored: bool, fallback: TestView): TestView { return fallback; } func Recover(fallback: TestView): TestView { return Keep((fail E.Bad == true) catch { .Bad => false, }, fallback); } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let recovered = Recover(Borrow(cell)); Edit(change cell); return recovered.Value; }" ] do
            source |> assertConflict

        for joined, alias in
            [ "view struct Pair { Item: TestView; } func Select(alias: Pair, other: TestView, first: bool): TestView { let joined = match first { true => alias, false => Pair { Item: other }, }; return joined.Item; }",
              "Pair { Item: Borrow(left) }"
              "union Pair { Item(TestView) } func Select(alias: Pair, other: TestView, first: bool): TestView { let joined = match first { true => alias, false => Pair.Item(other), }; return match joined { .Item(item) => item, }; }",
              "Pair.Item(Borrow(left))" ] do
            let source =
                $"module Main; view struct TestView {{ Value: i32; }} struct Cell {{ Value: i32; }} func Borrow(source: Cell): TestView [borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} {joined} func Edit(change source: Cell) {{ source.Value = 42; }} export func Main(): i32 {{ var left = Cell {{ Value: 0 }}; var right = Cell {{ Value: 1 }}; let alias = {alias}; let selected = Select(alias, Borrow(right), true); Edit(change left); return selected.Value; }}"

            source |> assertConflict
            source.Replace("Edit(change left)", "Edit(change right)") |> assertConflict

        let projectedScalarJoin =
            "module Main; view struct TestView { Value: i32; } view struct Pair { Item: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Lend(source: i32): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(alias: Pair, other: i32, first: bool): TestView { let joined = match first { true => alias, false => Pair { Item: alias.Item, Other: other }, }; return Lend(joined.Other); } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let alias = Pair { Item: Borrow(left), Other: left.Value }; let selected = Select(alias, right.Value, true); Edit(change left); return selected.Value; }"

        projectedScalarJoin |> assertConflict

        projectedScalarJoin.Replace("Edit(change left)", "Edit(change right)")
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } view struct Pair { Other: i32; } struct Cell { Value: i32; } func Lend(source: i32): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(alias: Pair): TestView { return Lend(alias.Other); } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let alias = Pair { Other: cell.Value }; let selected = Select(alias); Edit(change cell); return selected.Value; }"
        |> assertConflict

        let ownedScalarSnapshot =
            "module Main; view struct TestView { Value: i32; } struct Snapshot { Other: i32; } struct Cell { Value: i32; } func Lend(source: i32): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(snapshot: Snapshot): TestView { return Lend(snapshot.Other); } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let snapshot = Snapshot { Other: cell.Value }; let selected = Select(snapshot); Edit(change cell); return selected.Value; }"

        match ownedScalarSnapshot |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"owning scalar snapshot inherited its initializer loan: {problem}"

        let fatalGuard =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(unreachable: TestView, reachable: TestView, first: bool): TestView { return match first { true if panic => unreachable, true => reachable, false => reachable, }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let leftView = Borrow(left); let rightView = Borrow(right); let selected = Select(leftView, rightView, true); Edit(change left); return selected.Value; }"

        match fatalGuard |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"fatal match guard invented a loan: {problem}"

        fatalGuard.Replace("Edit(change left)", "Edit(change right)") |> assertConflict

        let fatalPrefix =
            "module Main; union E { Bad } view struct TestView { Value: i32; } func Keep(left: i32, right: i32): TestView { return TestView { Value: 0 }; } func Dead(fallback: TestView): TestView { return Keep(panic, fail E.Bad) catch { .Bad => fallback, }; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        let dead = fatalPrefix.Bodies |> List.find (fun body -> body.Parameters.Length = 1)
        Assert.Empty(RelationDescriptor.relations dead.Relations)

        let scalarJoin =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } func Lend(source: i32): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(left: i32, right: i32, first: bool): TestView { let selected = match first { true => left, false => right, }; return Lend(selected); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        for forged in
            [ [ Owned { Root = ResultRoot; Path = [] } ]
              [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ] ] do
            match
                scalarJoin
                |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.Parameters.Length = 3 then
                                    { function' with
                                        Relations = RelationDescriptor.create forged |> Helpers.get }
                                else
                                    function') })
            with
            | Error problem when
                problem.StartsWith("MIR062")
                || problem.StartsWith("MIR061 returned borrow is backed by a callee local")
                ->
                ()
            | Error problem -> failwith $"wrong scalar-join summary firewall: {problem}"
            | Ok _ -> failwith "forged scalar-join summary admitted"

        let inferredGenericCall =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Identity[T](value: T): T requires T: Copy { return value; } func Through[T](value: T): T requires T: Copy { let forwarded = Identity[T](value); return forwarded; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Through[TestView](borrowed); Edit(change cell); return forwarded.Value; }"

        inferredGenericCall |> assertConflict

        match
            inferredGenericCall.Replace(
                "Edit(change cell); return forwarded.Value;",
                "let snapshot = forwarded.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.instantiate
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred generic call rejected after last use: {problem}"

        let inferredGenericScc =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Rotate[T](left: T, right: T, recurse: bool): T requires T: Copy { if recurse { return Rotate[T](right, left, false); } return left; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let selected = Rotate[TestView](Borrow(left), Borrow(right), true); Edit(change left); return selected.Value; }"

        inferredGenericScc |> assertConflict

        inferredGenericScc.Replace("Edit(change left)", "Edit(change right)")
        |> assertConflict

        match
            inferredGenericScc.Replace(
                "Edit(change left); return selected.Value;",
                "let snapshot = selected.Value; Edit(change left); return snapshot;"
            )
            |> lower
            |> Pipeline.instantiate
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred generic SCC rejected after last use: {problem}"

        forwarded.Replace(
            "let forwarded = Forward(borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "let alias = borrowed; let forwarded = Forward(alias); Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let weakened =
            forwarded.Replace(
                "func Forward(source: TestView): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)]",
                "func Forward(source: TestView): TestView [pure, noalloc, no_panic, no_trap, backed_by(result, source)]"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        // A stated contract weaker than its body is rejected on MIR (P6 of decision BA6).
        match weakened with
        | Error problem when problem.StartsWith("MIR06") -> ()
        | Error problem -> failwith $"wrong weakened-summary firewall: {problem}"
        | Ok _ -> failwith "weakened body relation summary was admitted"

        "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [backed_by(result, source), invalidated_by(result, next_change(source))] { return TestView { Value: source.Value }; } func Forward(source: TestView): TestView [backed_by(result, source)] { return source; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Forward(borrowed); Edit(change cell); return forwarded.Value; }"
        |> assertConflict

        let downgraded =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(change source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Downgrade(source: TestView): TestView [borrows(result, source)] { return source; } export func Main(): i32 { var cell = Cell { Value: 42 }; let exclusive = Borrow(change cell); let shared = Downgrade(exclusive); return shared.Value; }"

        match downgraded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive downgrade rejected: {problem}"

        let touched (body: string) =
            downgraded
                .Replace("let exclusive =", "var exclusive =")
                .Replace("export func Main", $"func Touch(change source: TestView) {{ {body} }} export func Main")
                .Replace("return shared.Value;", "Touch(change exclusive); return shared.Value;")

        touched "source.Value = 0;" |> assertConflict

        // CALL-ACCESS-001: a verified-empty access summary proves no access, so a
        // Touch that changes nothing leaves the downgraded borrow usable.
        match touched "return;" |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"verified-empty Touch rejected: {problem}"

        downgraded
            .Replace("export func Main", "func Edit(change source: Cell) { source.Value = 0; } export func Main")
            .Replace("return shared.Value;", "Edit(change cell); return shared.Value;")
        |> assertConflict

        match
            downgraded
                .Replace("export func Main", "func Edit(change source: Cell) { source.Value = 0; } export func Main")
                .Replace("return shared.Value;", "let value = shared.Value; Edit(change cell); return value;")
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive parent rejected after shared last use: {problem}"

        "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(source: Cell): TestView [borrows(result, source.Value)] { return Borrow(source); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } view struct Pair { Borrowed: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): Pair [borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(pair: Pair): TestView [borrows(result, pair)] { return pair.Borrowed; } func Escape(source: Cell): TestView [borrows(result, source)] { let pair = Borrow(source); return Pick(pair); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } view struct Pair { Borrowed: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): Pair [borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(pair: Pair): TestView [borrows(result, pair)] { return pair.Borrowed; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let picked = Pick(pair); Edit(change cell); return picked.Value; }"
        |> assertConflict

        let projectedForward =
            "module Main; view struct TestView { Value: i32; } view struct Pair { Borrowed: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(pair: Pair): TestView [borrows(result, pair.Borrowed)] { return pair.Borrowed; } export func Main(): i32 { let cell = Cell { Value: 42 }; let pair = Borrow(cell); let picked = Pick(pair); return picked.Value; }"

        projectedForward
        |> lower
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        "module Main; view struct TestView { Value: i32; } view struct Pair { Borrowed: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Ref(value: i32): TestView [borrows(result, value)] { return TestView { Value: value }; } func Escape(source: Cell): TestView [borrows(result, source)] { let pair = Borrow(source); return Ref(pair.Other); } export func Main(): i32 { return 42; }"
        |> assertConflict

        let extractedView =
            "module Main; view struct TestView { Value: i32; } view struct Pair { Borrowed: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let inner = pair.Borrowed; Edit(change cell); return inner.Value; }"

        extractedView |> assertConflict

        match
            extractedView.Replace(
                "let inner = pair.Borrowed; Edit(change cell); return inner.Value;",
                "let snapshot = pair.Other; Edit(change cell); return snapshot + cell.Value;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"scalar aggregate projection rejected: {problem}"

        "module Main; view struct TestView[T] { Value: T; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView[i32] [borrows(result, source)] { return TestView[i32] { Value: source.Value }; } func Escape(source: Cell): i32 fails TestView[i32] [borrows(result, source)] { fail Borrow(source); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } struct Holder { Item: TestView; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Wrap(value: TestView): Holder [pure, noalloc, no_panic, no_trap] { return Holder { Item: value }; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let holder = Wrap(borrowed); Edit(change cell); return holder.Item.Value; }"
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } union Holder { Empty, Item(TestView) } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Wrap(value: TestView): Holder [pure, noalloc, no_panic, no_trap] { return Holder.Item(value); } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let holder = Wrap(borrowed); Edit(change cell); return match holder { .Empty => cell.Value, .Item(item) => item.Value + cell.Value, }; }"
        |> assertConflict

        "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Observe(holder: Holder, change source: Cell): i32 [pure, noalloc, no_panic, no_trap] { source.Value = 1; return holder.Item.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); return Observe(Holder { Item: borrowed }, change cell); }"
        |> assertConflict

        // CARRIED-LOAN-CONTAINERS-001: Save retains `holder` in `store` (its inferred
        // retention), so the caller's `store` keeps `cell` borrowed: admitted while
        // `cell` is untouched, a conflict when `cell` changes before `store` is read.
        let retained =
            "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } struct Store { Saved: Holder; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Save(holder: Holder, change store: Store): i32 [pure, noalloc, no_panic, no_trap] { store.Saved = holder; return 0; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; var store = Store { Saved: Holder { Item: TestView { Value: 0 } } }; let borrowed = Borrow(cell); let saved = Save(Holder { Item: borrowed }, change store); return saved + store.Saved.Item.Value; }"

        match retained |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"retaining boundary store rejected: {problem}"

        retained.Replace(
            "return saved + store.Saved.Item.Value;",
            "Edit(change cell); return saved + store.Saved.Item.Value;"
        )
        |> assertConflict

        for binding in [ "let"; "var" ] do
            $"module Main; view struct TestView {{ Value: i32; }} view struct Holder {{ Item: TestView; }} struct Cell {{ Value: i32; }} func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {binding} holder = Holder {{ Item: borrowed }}; Edit(change cell); return holder.Item.Value; }}"
            |> assertConflict

        // A borrowing call result stored into an owning holder's field carries its loans
        // on that field (borrowing.md, "an owning container of borrowed values still
        // borrows those values' backing"): admitted while the source is unchanged, and a
        // conflict when the source changes before the holder is read
        // (BORROW-PRECISION-CLOSEOUT-001; formerly rejected wholesale as an escape).
        let fieldStored =
            "module Main; view struct TestView { Value: i32; } struct Holder { Item: TestView; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; var holder = Holder { Item: TestView { Value: 0 } }; holder.Item = Borrow(cell); return holder.Item.Value; }"

        match fieldStored |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"field-stored boundary loan rejected: {problem}"

        fieldStored.Replace("return holder.Item.Value;", "Edit(change cell); return holder.Item.Value;")
        |> assertConflict

        fieldStored.Replace(
            "return holder.Item.Value;",
            "let copy = holder; Edit(change cell); return copy.Item.Value;"
        )
        |> assertConflict

        let backingOnly =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, backed_by(result, source)] { return TestView { Value: source.Value }; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Edit(change cell); return borrowed.Value + cell.Value; }"

        match backingOnly |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"backing-only mutation rejected: {problem}"

        backingOnly
            .Replace(
                "func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; }",
                "func Consume(take source: Cell): i32 [pure, noalloc, no_panic, no_trap] { return source.Value; }"
            )
            .Replace(
                "Edit(change cell); return borrowed.Value + cell.Value;",
                "let consumed = Consume(take cell); return borrowed.Value + consumed;"
            )
        |> assertConflict

        let invalidatedByChange =
            backingOnly.Replace(
                "backed_by(result, source)",
                "backed_by(result, source), invalidated_by(result, next_change(source))"
            )

        invalidatedByChange |> assertConflict

        match
            invalidatedByChange.Replace(
                "Edit(change cell); return borrowed.Value + cell.Value;",
                "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"next-change remained live after last use: {problem}"

        for event, operation, otherEvent, otherOperation in
            [ "reset", "Reset", "rewind", "Rewind"
              "rewind", "Rewind", "reset", "Reset"
              "release", "Release", "reset", "Reset" ] do
            let mode = if event = "release" then "take" else "change"
            let otherMode = if otherEvent = "release" then "take" else "change"

            let eventSource =
                $"module Main; view struct TestView {{ Value: i32; }} struct Cell {{ Value: i32; }} func Borrow(source: Cell): TestView [invalidated_by(result, {event}(source))] {{ return TestView {{ Value: source.Value }}; }} func {operation}({mode} source: Cell) [invalidated_by(source, {event}(source))] {{ }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {operation}({mode} cell); return borrowed.Value; }}"

            eventSource |> assertConflict

            let afterLastUse =
                eventSource.Replace(
                    $"{operation}({mode} cell); return borrowed.Value;",
                    $"let snapshot = borrowed.Value; {operation}({mode} cell); return snapshot;"
                )
                |> lower
                |> Pipeline.tryAdmitSemanticGenericUnchecked id

            match afterLastUse with
            | Ok _ -> ()
            | Error problem -> failwith $"{event} remained live after last use: {problem}"

            let inverseEvent =
                eventSource
                    .Replace($"func {operation}", $"func {otherOperation}")
                    .Replace($"({mode} source: Cell)", $"({otherMode} source: Cell)")
                    .Replace($"{operation}({mode} cell)", $"{otherOperation}({otherMode} cell)")
                    .Replace(
                        $"invalidated_by(source, {event}(source))",
                        $"invalidated_by(source, {otherEvent}(source))"
                    )
                |> lower
                |> Pipeline.tryAdmitSemanticGenericUnchecked id

            match inverseEvent with
            | Ok _ -> ()
            | Error problem -> failwith $"{event} dependency confused with {otherEvent}: {problem}"

        let resetOnly =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Edit(change cell); return borrowed.Value; }"

        match resetOnly |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"reset dependency confused with ordinary Change: {problem}"

        let retainedRelease =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [retained_until(result, release(source))] { return TestView { Value: source.Value }; } func Release(take source: Cell) [invalidated_by(source, release(source))] { } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Release(take cell); return borrowed.Value; }"

        retainedRelease |> assertConflict

        let generationReset =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [generation_bound(result, source)] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value; }"

        generationReset |> assertConflict

        let resetAuthority =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Reset(change cell); return snapshot; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forgeResetEffect transform =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ParameterRoot _ }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    Relations = transform function'.Relations }
                            else
                                function') })

        match forgeResetEffect (fun _ -> RelationDescriptor.independent) with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong deleted-effect firewall: {problem}"
        | Ok _ -> failwith "deleted reset effect crossed MIR authority"

        match
            forgeResetEffect (fun relations ->
                RelationDescriptor.relations relations
                |> List.map (function
                    | InvalidatedBy(target, Reset source) -> InvalidatedBy(target, Rewind source)
                    | relation -> relation)
                |> RelationDescriptor.create
                |> Helpers.get)
        with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong retagged-effect firewall: {problem}"
        | Ok _ -> failwith "retagged reset effect crossed MIR authority"

        let forgeResetDependency transform =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ResultRoot }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    Relations = transform function'.Relations }
                            else
                                function') })

        match forgeResetDependency (fun _ -> RelationDescriptor.independent) with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong deleted-dependency firewall: {problem}"
        | Ok _ -> failwith "deleted reset dependency crossed MIR authority"

        match
            forgeResetDependency (fun relations ->
                RelationDescriptor.relations relations
                |> List.map (function
                    | InvalidatedBy(target, Reset source) -> InvalidatedBy(target, Rewind source)
                    | relation -> relation)
                |> RelationDescriptor.create
                |> Helpers.get)
        with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong retagged-dependency firewall: {problem}"
        | Ok _ -> failwith "retagged reset dependency crossed MIR authority"

        let renamedEffect =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ParameterRoot _ }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    FunctionId = FunctionId.create 999999 }
                            else
                                function') })

        match renamedEffect with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong renamed-effect firewall: {problem}"
        | Ok _ -> failwith "renamed reset effect crossed MIR identity authority"

        // DG2 (DIAG-003 item 12, BORROW-PRECISION-001 T4.5): an unstated wrapper's reset of its
        // Change parameter is inferred into its contract, so callers see the event.
        let resetWrapper =
            Helpers.parse
                "module Main; struct Cell { Value: i32; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { } func Forward(change source: Cell) { Reset(change source); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        resetWrapper
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let source = { Root = ParameterRoot 0; Path = [] }

        Assert.Contains(
            InvalidatedBy(source, Reset source),
            Helpers.admittedRelations builtins resetWrapper "Forward"
            |> RelationDescriptor.relations
        )

        let transferredRelease export =
            $"module Main; @move_only struct Cell {{ Value: i32; }} func Release(take source: Cell) [invalidated_by(source, release(source))] {{ }} func Forward(take source: Cell) {export} {{ let owned = source; Release(take owned); }} export func Main(): i32 {{ return 42; }}"
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        // DG2 (T4.5): an unstated contract infers the release of the Take parameter it transfers
        // through a local, so the release reaches callers through the contract.
        match transferredRelease "" with
        | Ok _ ->
            let inferred =
                "module Main; @move_only struct Cell { Value: i32; } func Release(take source: Cell) [invalidated_by(source, release(source))] { } func Forward(take source: Cell) { let owned = source; Release(take owned); } export func Main(): i32 { return 42; }"
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins
                |> Helpers.get

            Assert.Contains(
                InvalidatedBy(source, Release source),
                Helpers.admittedRelations builtins inferred "Forward"
                |> RelationDescriptor.relations
            )
        | Error problem -> failwith $"inferred transferred release was rejected: {problem}"

        match transferredRelease "[invalidated_by(source, release(source))]" with
        | Ok _ -> ()
        | Error problem -> failwith $"exported transferred release was rejected: {problem}"

        match
            "module Main; @move_only struct Cell { Value: i32; } union Holder { Empty, Item(Cell) } func Release(take source: Cell): i32 [invalidated_by(source, release(source))] { return 0; } func Forward(take source: Holder): i32 [invalidated_by(source.Item.Item1, release(source.Item.Item1))] { return match source { .Empty => 0, .Item(item) => Release(take item), }; } export func Main(): i32 { return 42; }"
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"union-payload event export was rejected: {problem}"

        let familyAuthority =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source), retained_until(result, release(source))] { return TestView { Value: source.Value }; } func Escape(source: Cell, ignored: i32): TestView [borrows(result, source), retained_until(result, release(source))] { return Borrow(source); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let familyForgery =
            familyAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations =
                                        RelationDescriptor.relations function'.Relations
                                        |> List.map (function
                                            | RetainedUntil(target, Release source) ->
                                                InvalidatedBy(target, Release source)
                                            | relation -> relation)
                                        |> RelationDescriptor.create
                                        |> Helpers.get }
                            else
                                function') })

        match familyForgery with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong family-authority firewall: {problem}"
        | Ok _ -> failwith "retention provenance authenticated as invalidation"

        for nativeSource, liveSource in
            [ "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset[T](change source: T) [invalidated_by(source, reset(source))] { } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Reset[Cell](change cell); return snapshot; }",
              "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset[T](change source: T) [invalidated_by(source, reset(source))] { } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); Reset[Cell](change cell); return borrowed.Value; }"
              "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } interface Resettable { func Reset(change self) [invalidated_by(self, reset(self))]; } conform Cell to Resettable { func Reset(change self) [invalidated_by(self, reset(self))] { } } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Apply[T](change source: T) [invalidated_by(source, reset(source))] requires T: Resettable { T.Reset(change source); } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Apply[Cell](change cell); return snapshot; }",
              "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } interface Resettable { func Reset(change self) [invalidated_by(self, reset(self))]; } conform Cell to Resettable { func Reset(change self) [invalidated_by(self, reset(self))] { } } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Apply[T](change source: T) [invalidated_by(source, reset(source))] requires T: Resettable { T.Reset(change source); } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); Apply[Cell](change cell); return borrowed.Value; }" ] do
            let nativeRoot = Helpers.tempSourcePackage nativeSource

            let nativeArtifact =
                Service.build (Path.Combine(nativeRoot, "buk.toml")) (Path.Combine(nativeRoot, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run nativeArtifact.ExecutablePath)

            match liveSource |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Error problem when problem.StartsWith("MIR061") -> ()
            | Error problem -> failwith $"wrong resolved-event firewall: {problem}"
            | Ok _ -> failwith $"resolved reset event did not invalidate a live dependency: {liveSource}"

        "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Observe(value: TestView, owner: Cell): i32 [pure, noalloc, no_panic, no_trap, retained_until(value, release(owner))] { return value.Value; } export func Main(): i32 { let observed = Observe(TestView { Value: 42 }, Cell { Value: 0 }); return observed; }"
        |> assertConflict

        let exclusiveInvalidated =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(change source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source), invalidated_by(result, next_change(source))] { return TestView { Value: source.Value }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Value; }"

        match exclusiveInvalidated |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive invalidation rejected: {problem}"

        let projectedExclusiveInvalidated =
            "module Main; view struct TestView { Value: i32; } view struct Pair { Item: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(change source: Cell): Pair [pure, noalloc, no_panic, no_trap, borrows(result, source), invalidated_by(result.Item, next_change(source))] { return Pair { Item: TestView { Value: source.Value }, Other: 0 }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Item.Value; }"

        match
            projectedExclusiveInvalidated
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"projected exclusive invalidation rejected: {problem}"

        let inverseProjectedInvalidated =
            "module Main; view struct TestView { Value: i32; } view struct Pair { Item: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(change source: Cell): Pair [pure, noalloc, no_panic, no_trap, borrows(result.Item, source), invalidated_by(result, next_change(source))] { return Pair { Item: TestView { Value: source.Value }, Other: 0 }; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Item.Value + borrowed.Other; }"

        match
            inverseProjectedInvalidated
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inverse projected invalidation rejected: {problem}"

        inverseProjectedInvalidated.Replace(
            "return borrowed.Item.Value + borrowed.Other;",
            "let item = borrowed.Item.Value; Edit(change cell); return item + borrowed.Other;"
        )
        |> assertConflict

        let disjointChange =
            "module Main; view struct TestView { Value: i32; } view struct Holder { Item: TestView; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Observe(holder: Holder, change other: Cell): i32 [pure, noalloc, no_panic, no_trap] { other.Value = 42; return holder.Item.Value; } export func Main(): i32 { let cell = Cell { Value: 0 }; var other = Cell { Value: 0 }; let borrowed = Borrow(cell); let observed = Observe(Holder { Item: borrowed }, change other); return observed + borrowed.Value + other.Value; }"

        match disjointChange |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"disjoint Change rejected: {problem}"

        let projected =
            "module Main; view struct TestView { Value: i32; } view struct Pair { Borrowed: TestView; Other: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): Pair [pure, noalloc, no_panic, no_trap, borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Edit(change source: Cell) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let other = pair.Other; Edit(change cell); return other + cell.Value; }"

        match projected |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"scalar projected backing rejected: {problem}"

        projected.Replace(
            "let other = pair.Other; Edit(change cell); return other + cell.Value;",
            "Edit(change cell); return pair.Borrowed.Value + cell.Value;"
        )
        |> assertConflict

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``associated independent relation crosses native compilation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32; } export func Main(): i32 { return 42; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("field", true);
      InlineData("receiver", true);
      InlineData("failure", true);
      InlineData("scalar", false);
      Trait("Category", "BorrowCore");
      Trait("Category", "Native")>]
    member _.``Writer bytes cannot survive the call in receiver storage``(shape: string, retain: bool) =
        let body =
            match shape with
            | "field" -> "self.Saved = bytes; return bytes.Count();"
            | "receiver" -> "self = Sink { Saved: bytes, Count: bytes.Count() }; return bytes.Count();"
            | "failure" -> "self.Saved = bytes; fail TestFault;"
            | _ -> "self.Count = bytes.Count(); return bytes.Count();"

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let io =
            File
                .ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "IO.buk"))
                .Replace("module Std.IO;", "module Main;")

        let source =
            io
            + $"""
const TestLength: usize = 2;
const TestInitialCount: usize = 0;
const TestOriginalByte: u8 = 7;
const TestNewByte: u8 = 9;
const TestFault: i32 = 23;
const TestPassed: i32 = 42;
const TestFailed: i32 = 0;
view struct Sink {{ Saved: Span[u8]; Count: usize; }}
conform Sink to Writer {{
    type Error = i32;
    func Write(change self, bytes: Span[u8]): usize fails i32 {{ {body} }}
}}
func Run(): i32 fails WriteAllError[i32] {{
    var kept: [u8; TestLength] = [TestOriginalByte; TestLength];
    var bytes: [u8; TestLength] = [TestOriginalByte; TestLength];
    var sink = Sink {{ Saved: kept.AsSpan(), Count: TestInitialCount }};
    try WriteAll(change sink, bytes.AsSpan());
    bytes = [TestNewByte; TestLength];
    if sink.Saved.Count() == TestLength and sink.Count == TestLength {{ return TestPassed; }}
    return TestFailed;
}}
export func Main(): i32 {{ return Run() catch {{ _ => TestFailed, }}; }}
"""

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins

        // CARRIED-LOAN-CONTAINERS-001: the store is Write's retention of `bytes` in
        // `self`, and the Writer slot states none, so the conformance does not refine
        // its slot (SEM356 in source diagnostics, located on MIR: decision BA6).
        if retain then
            match hir |> Helpers.get |> Pipeline.lower builtins |> Pipeline.instantiate with
            | Error(SourceViolation violation) ->
                Assert.Contains(
                    violation.Rules,
                    fun rule ->
                        (match rule.Rule with
                         | ConformanceRelationNotRefined _ -> true
                         | _ -> false)
                )
            | Error problem -> failwith $"wrong rejection: {MirRejection.message problem}"
            | Ok _ -> failwith "Writer retained its call-only source backing"
        else
            hir
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
            |> Helpers.get

            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(true); InlineData(false); Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span suffix retains backing until its last use``(conflict: bool) =
        let operation =
            if conflict then
                "bytes = [Replacement; Capacity]; let count = suffix.Count();"
            else
                "let count = suffix.Count(); bytes = [Replacement; Capacity];"

        let source =
            $"""module Main;
const Capacity: usize = 3;
const Start: usize = 1;
const Expected: usize = 2;
const Initial: u8 = 7;
const Replacement: u8 = 9;
const Passed: i32 = 42;
const Failed: i32 = 0;
export func Main(): i32 {{
    var bytes: [u8; Capacity] = [Initial; Capacity];
    let suffix = bytes.AsSpan().Suffix(Start);
    {operation}
    if count == Expected {{ return Passed; }}
    return Failed;
}}
"""

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let result =
            hir |> Pipeline.lower builtins |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if conflict then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "suffix lost its backing loan before its last use"
        else
            result |> Helpers.get
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span suffix snapshots receiver before an argument replaces its descriptor``() =
        let source =
            """module Main;
const OriginalLength: usize = 3;
const EmptyLength: usize = 0;
const Start: usize = 1;
const ExpectedLength: usize = 2;
const Original: u8 = 7;
const Passed: i32 = 42;
const Failed: i32 = 0;
func Shorten(change receiver: Span[u8]): usize {
    receiver = receiver.Prefix(EmptyLength);
    return Start;
}
export func Main(): i32 {
    let original: [u8; OriginalLength] = [Original; OriginalLength];
    var receiver = original.AsSpan();
    let suffix = receiver.Suffix(Shorten(change receiver));
    if suffix.Count() == ExpectedLength and receiver.Count() == EmptyLength { return Passed; }
    return Failed;
}
"""


        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // A Look receiver or parameter that a result relation names is lent by address. The
    // source-free consumer plans that passing from the projected relations, so it must
    // agree with the library object's own definition across the package boundary; a
    // generic capsule instantiated by the consumer and a callable adapter the consumer
    // builds for the library's callable parameter use the same plan.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free consumer lends by-value Look receivers and parameters by address``() =
        let consumer =
            """module Main;
import Views.Buffer.{Apply, Buffer, Fill, Holder, Mark, MarkFirst, Marking, MarkOf, Through};
func Churn(depth: i32): i32 { var filler: [i32; 256] = [9; 256]; if depth == 0 { return filler[3]; } return Churn(depth - 1) + filler[5] - filler[7]; }
func Twice(buffer: Buffer): i32 { return buffer.Value + buffer.Value; }
func Forward(buffer: Buffer, depth: i32): View[i32] { if depth > 0 { return Forward(buffer, depth - 1); } return Through[Buffer](buffer, Churn(8)); }
struct LocalBuffer { Value: i32; }
conform LocalBuffer to Marking { func MarkLater(self, noise: i32): View[i32] [pure, noalloc, no_panic, no_trap] { return self.Value; } }
func Erased(value: erased Marking, noise: i32): View[i32] [relation result = .SharedFrom(value)] { return value.MarkLater(noise); }
export func Main(): i32 {
    let first = Fill(20); let second = Fill(22);
    let holder = Holder[i32] { Items: [5; 8], Value: 3 };
    let own = first.Mark(); let other = MarkOf(second); let held = holder.Get();
    let direct = MarkFirst(first, Churn(8));
    let receiver = first.MarkLater(Churn(8));
    let callable: Mark = MarkFirst;
    let indirect = callable(first, Churn(8));
    let bounded = Through[Buffer](first, Churn(8));
    let forwarded = Forward(first, 2);
    let local = LocalBuffer { Value: 20 };
    let erasedResult = Erased(local, Churn(8));
    let noise = Churn(8);
    if noise != 9 or held != 3 or Apply(Twice, first) != 40 { return 1; }
    if direct != 20 or receiver != 20 or indirect != 20 or bounded != 20 or forwarded != 20 or erasedResult != 20 { return 2; }
    return own + other;
}"""

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "views")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "buffer.buk")

        File.WriteAllText(
            librarySource,
            """module Views.Buffer;
export interface Marking { func MarkLater(self, noise: i32): View[i32] [relation result = .SharedFrom(self), pure, noalloc, no_panic, no_trap]; }
export struct Buffer { Bytes: [i32; 64]; Value: i32; export func Mark(self): View[i32] { return self.Value; } }
conform Buffer to Marking { func MarkLater(self, noise: i32): View[i32] [pure, noalloc, no_panic, no_trap] { return self.Value; } }
export func MarkOf(buffer: Buffer): View[i32] { return buffer.Value; }
export type Mark = func(Buffer, i32): View[i32];
export func MarkFirst(buffer: Buffer, noise: i32): View[i32] [borrows(result, buffer), backed_by(result, buffer)] { return buffer.Value; }
export func Through[T](value: T, noise: i32): View[i32] [relation result = .SharedFrom(value)] requires T: Marking { return value.MarkLater(noise); }
export func Fill(seed: i32): Buffer { return Buffer { Bytes: [seed; 64], Value: seed }; }
export struct Holder[T] { Items: [T; 8]; Value: T; export func Get(self): View[T] { return self.Value; } }
export func Apply(func project(buffer: Buffer): i32, buffer: Buffer): i32 { return project(buffer); }"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"viewsbuffer\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nviews = { path = \"views\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "viewsbuffer" |> Helpers.get, Path.Combine(output, "viewsbuffer.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflicts =
            [ "module Main; import Views.Buffer.{Buffer,Fill,MarkFirst}; func Edit(change value: Buffer): i32 { value.Value = 0; return 9; } export func Main(): i32 { var buffer = Fill(20); let held = MarkFirst(buffer, Edit(change buffer)); return held + 22; }"
              "module Main; import Views.Buffer.{Buffer,Fill,Mark,MarkFirst}; func Edit(change value: Buffer): i32 { value.Value = 0; return 9; } export func Main(): i32 { var buffer = Fill(20); let callable: Mark = MarkFirst; let held = callable(buffer, Edit(change buffer)); return held + 22; }"
              "module Main; import Views.Buffer.{Buffer,Fill,Through}; func Edit(change value: Buffer): i32 { value.Value = 0; return 9; } export func Main(): i32 { var buffer = Fill(20); let held = Through[Buffer](buffer, Edit(change buffer)); return held + 22; }"
              "module Main; import Views.Buffer.{Marking}; struct LocalBuffer { Value: i32; } conform LocalBuffer to Marking { func MarkLater(self, noise: i32): View[i32] [pure, noalloc, no_panic, no_trap] { return self.Value; } } func Erased(value: erased Marking, noise: i32): View[i32] [relation result = .SharedFrom(value)] { return value.MarkLater(noise); } func Edit(change value: LocalBuffer): i32 { value.Value = 0; return 9; } export func Main(): i32 { var buffer = LocalBuffer { Value: 20 }; let held = Erased(buffer, Edit(change buffer)); return held + 22; }"
              "module Main; import Views.Buffer.{Buffer,Fill,MarkFirst}; func Consume(take value: Buffer): i32 { return 9; } export func Main(): i32 { let buffer = Fill(20); let held = MarkFirst(buffer, Consume(take buffer)); return held + 22; }"
              "module Main; import Views.Buffer.{Buffer,Fill,Mark,MarkFirst}; func Consume(take value: Buffer): i32 { return 9; } export func Main(): i32 { let buffer = Fill(20); let callable: Mark = MarkFirst; let held = callable(buffer, Consume(take buffer)); return held + 22; }"
              "module Main; import Views.Buffer.{Buffer,Fill,Through}; func Consume(take value: Buffer): i32 { return 9; } export func Main(): i32 { let buffer = Fill(20); let held = Through[Buffer](buffer, Consume(take buffer)); return held + 22; }"
              "module Main; import Views.Buffer.{Marking}; struct LocalBuffer { Value: i32; } conform LocalBuffer to Marking { func MarkLater(self, noise: i32): View[i32] [pure, noalloc, no_panic, no_trap] { return self.Value; } } func Erased(value: erased Marking, noise: i32): View[i32] [relation result = .SharedFrom(value)] { return value.MarkLater(noise); } func Consume(take value: LocalBuffer): i32 { return 9; } export func Main(): i32 { let buffer = LocalBuffer { Value: 20 }; let held = Erased(buffer, Consume(take buffer)); return held + 22; }" ]

        for index, source in conflicts |> List.indexed do
            match
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create (index + 2))
                    (Encoding.UTF8.GetBytes source)
                    [ StableKey.create "viewsbuffer" |> Helpers.get, Path.Combine(output, "viewsbuffer.bki"), true ]
            with
            // OD1: a later argument that changes or moves the lent place is SEM125.
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM125")
            | Error failure -> failwithf "unexpected source-free later argument failure %d: %A" index failure
            | Ok _ -> failwithf "source-free later argument route %d lost its loan conflict" index

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free owner replacement and OwnedArray split keep their contracts``() =
        let consumer =
            """module Main;
import Grow.Model.{Make, Spare, State};
func GrowField(change state: State, in storage: Allocator) fails AllocError {
    state.Bytes = try Make(state.Bytes.Count() * 2);
}
func GrowParameter(change bytes: OwnedArray[u8], in storage: Allocator) fails AllocError {
    bytes = try Make(bytes.Count() * 2);
}
func GrowWhole(change state: State, in storage: Allocator) fails AllocError {
    let filled = state.Filled;
    state = State { Bytes: try Make(state.Bytes.Count() * 2), Filled: filled };
}
func Run(in storage: Allocator): i32 fails AllocError {
    var state = State { Bytes: try Make(2), Filled: 0 };
    try GrowField(change state);
    try GrowParameter(change state.Bytes);
    try GrowWhole(change state);
    var bytes = try Make(4);
    let spare = Spare(change bytes, 1);
    if spare.Count() != 3 { return 0; }
    return i32.Truncate(state.Bytes.Count()) + 26;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"""

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "grow")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Grow.Model; export struct State { Bytes: OwnedArray[u8]; Filled: usize; } export func Make(count: usize, in storage: Allocator): OwnedArray[u8] fails AllocError { var bytes = try List[u8].Create(count); while bytes.Count() < count { bytes.AddReserved(7); } return OwnedArray[u8].FromList(take bytes); } export func Spare(change bytes: OwnedArray[u8], start: usize): MutableSpan[u8] { var all = bytes.AsMutableSpan(); let (prefix, rest) = all.SplitAtMut(start); return rest; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"growmodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "grow = { path = \"grow\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "growmodel" |> Helpers.get, Path.Combine(output, "growmodel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflict =
            "module Main; import Grow.Model.{Make,Spare}; func Run(in storage: Allocator): i32 fails AllocError { var bytes = try Make(4); let spare = Spare(change bytes, 1); let whole = bytes.AsSpan(); return i32.Truncate(whole.Count() + spare.Count()); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        match
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 2)
                (Encoding.UTF8.GetBytes conflict)
                [ StableKey.create "growmodel" |> Helpers.get, Path.Combine(output, "growmodel.bki"), true ]
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | result -> failwithf "source-free OwnedArray split lost its source conflict: %A" result

    // CALL-ACCESS-001 (H-06, H-07, H-08) through a .bki: a nested change pass is in the
    // published access summary, a verified-empty summary proves no access, and a call
    // through a callable value applies its Change parameter. Each verdict equals the
    // in-source corpus case (tests/corpus/*/memory-safety/call-access-*.buk).
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free calls apply the callee's whole access``() =
        let prelude =
            "module Main; import Std.Kernel.{Rejected}; import Calls.Api.{Grow, Nested, NestedOnly, Untouched}; func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }"

        let consumer =
            prelude
            + " export func Main(in storage: Allocator): i32 { var a: [u8; 4] = [42; 4]; let v = a.AsSpan(); let z = Untouched(change a); let first = ReadS(v); let n = Nested(change a) + NestedOnly(change a); var list = List[u8].Create(1) catch { _ => trap, }; list.AddReserved(42); let g: func(change l: List[u8]) = Grow; g(change list); return i32.From(first) + z + n + i32.From(a[0]) - 7 + i32.Truncate(list.Count()) - 2; }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "calls")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Calls.Api; import Std.Kernel.{Rejected}; func Inner(change x: [u8; 4]): i32 { x[0] = 7; return 0; } func Outer(n: i32): i32 { return n; } export func NestedOnly(change p: [u8; 4]): i32 { return Outer(Inner(change p)); } export func Nested(change p: [u8; 4]): i32 { let k = p[1]; return Outer(Inner(change p)) + i32.From(k) - 42; } export func Untouched(change p: [u8; 4]): i32 { return 0; } export func Grow(change l: List[u8]) { l.Add(7) catch { _ => trap, }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"callsapi\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "calls = { path = \"calls\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "callsapi" |> Helpers.get, Path.Combine(output, "callsapi.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflicts =
            [ "a nested change pass only (H-07)",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let v = a.AsSpan(); let z = NestedOnly(change a); return i32.From(ReadS(v)) + z; }"
              "a nested change pass beside a read (H-06)",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let v = a.AsSpan(); let z = Nested(change a); return i32.From(ReadS(v)) + z; }"
              "a call through a callable local (H-08)",
              " export func Main(in storage: Allocator): i32 { var list = List[u8].Create(1) catch { _ => trap, }; list.AddReserved(42); let g: func(change l: List[u8]) = Grow; let v = list.AsSpan(); g(change list); return i32.From(ReadS(v)); }" ]

        for index, (name, body) in conflicts |> List.indexed do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create (index + 2))
                    (Encoding.UTF8.GetBytes(prelude + body))
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id)
            | result -> failwithf "source-free %s lost its conflict: %A" name result

    // CALL-ACCESS-002 (BR-80, OD2b) through a .bki: a function that writes through a
    // write token it takes by Look publishes a Change of that token, the projection
    // admits it, and a consumer's call conflicts with a live view derived from the
    // token (as in tests/corpus/fail/memory-safety/call-access-look-token-write.buk).
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free Look write token writes are applied``() =
        let prelude =
            "module Main;  import Token.Api.{Poke, PokeWith}; func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }"

        let consumer =
            prelude
            + " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let m = a.AsMutableSpan(); let r = m.AsSpan(); let before = ReadS(r); Poke(m); PokeWith(m, 1); return i32.From(before) + i32.From(a[0]) - 7; }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "token")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Token.Api;  export func Poke(s: MutableSpan[u8]) { unsafe \"index 0 is within the span\" { s.AsPointer().Offset(0).Write(7); } } export func PokeWith[T](s: MutableSpan[u8], ignored: T) { Poke(s); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"tokenapi\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "token = { path = \"token\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "tokenapi" |> Helpers.get, Path.Combine(output, "tokenapi.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflicts =
            [ "a write through a Look token",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let m = a.AsMutableSpan(); let r = m.AsSpan(); Poke(m); return i32.From(ReadS(r)); }"
              "a generic forwarder of a Look token",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let m = a.AsMutableSpan(); let r = m.AsSpan(); PokeWith(m, 1); return i32.From(ReadS(r)); }" ]

        for index, (name, body) in conflicts |> List.indexed do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create (index + 2))
                    (Encoding.UTF8.GetBytes(prelude + body))
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id)
            | result -> failwithf "source-free %s lost its conflict: %A" name result

    // FR1 B1 (final review s5-F1, xp/x5; recheck B1-R1, xp PutO; B1-R3, xp/rlib2 PutOB;
    // B1-R4) through a .bki: a callee that writes through a MutView held in a `take` struct
    // parameter, directly, wrapped in an Option, or in a Box payload it moves out, stores
    // into the caller's referent. A borrow-free payload written with Set and Replace
    // reaches the caller's array from source and source-free, as does one written through
    // a token a library generic container hands back from its `take self` method
    // (40 + 2 + 0 + 3 + 4 + 5 + 1 - 13). A library whose callee stores a view of its own
    // local array there is rejected when it builds (SEM351, once per callee), where it once
    // published a contract with no escape and its consumers read freed stack; a
    // source-free consumer that writes a dying view through the container's token is
    // rejected (SEM202).
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free take aggregate token writes are applied and an escaping store fails at the library``() =
        let consumer =
            "module Main; import Token.Api.{Cell, VC, OC, OBC, Bag, Put, Swap, PutO, PutB, PutOB}; export func Main(in storage: Allocator): i32 { var arr: [Cell; 6] = [Cell { N: 1 }, Cell { N: 1 }, Cell { N: 1 }, Cell { N: 1 }, Cell { N: 1 }, Cell { N: 1 }]; var got = 0; { var m = arr.AsMutableSpan(); let v = match m.GetMutChecked(0) { .Some(x) => x, .None => trap, }; Put(take VC { V: v }); } { var m = arr.AsMutableSpan(); let v = match m.GetMutChecked(1) { .Some(x) => x, .None => trap, }; got = Swap(take VC { V: v }); } { var m = arr.AsMutableSpan(); let v = match m.GetMutChecked(2) { .Some(x) => x, .None => trap, }; PutO(take OC { V: .Some(v) }); } { var m = arr.AsMutableSpan(); let v = match m.GetMutChecked(3) { .Some(x) => x, .None => trap, }; let b = Box[VC].Create(VC { V: v }) catch { _ => trap, }; PutB(take b); } { var m = arr.AsMutableSpan(); let v = match m.GetMutChecked(4) { .Some(x) => x, .None => trap, }; let b = Box[VC].Create(VC { V: v }) catch { _ => trap, }; PutOB(take OBC { B: .Some(take b) }); } { var m = arr.AsMutableSpan(); let v = match m.GetMutChecked(5) { .Some(x) => x, .None => trap, }; match Bag[MutView[Cell]] { Item: .Some(v) }.Take() { .Some(x) => { x.Set(take Cell { N: 5 }); }, .None => {}, }; } return arr[0].N + arr[1].N + arr[2].N + arr[3].N + arr[4].N + arr[5].N + got - 13; }"

        let api =
            "module Token.Api; export struct Cell { N: i32; } export struct Holder { S: Span[u8]; } export struct VC { V: MutView[Cell]; } export func Put(take vc: VC) { vc.V.Set(take Cell { N: 40 }); } export func Swap(take vc: VC): i32 { let old = vc.V.Replace(take Cell { N: 2 }); return old.N; } export struct OC { V: Option[MutView[Cell]]; } export func PutO(take o: OC) { if o.V is .Some(x) { x.Set(take Cell { N: 0 }); } } export func PutB(take o: Box[VC]) { var inner = o.IntoInner(); inner.V.Set(take Cell { N: 3 }); } export struct OBC { B: Option[Box[VC]]; } export func PutOB(take o: OBC) { let ob = o.B; match ob { .Some(bx) => { var inner = bx.IntoInner(); inner.V.Set(take Cell { N: 4 }); }, .None => {}, }; } export struct Bag[T] { Item: Option[T]; export func Take(take self): Option[T] { return self.Item; } }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "token")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")
        File.WriteAllText(librarySource, api)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"tokenapi\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "token = { path = \"token\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "tokenapi" |> Helpers.get, Path.Combine(output, "tokenapi.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        // A view of a block-local array written through the token the container hands
        // back outlives that array (B1-R4).
        let dying =
            "module Main; import Token.Api.{Holder, Bag}; func Read(arr: [Holder; 1]): u8 { return match arr[0].S.GetChecked(0) { .None => 9, .Some(v) => v, }; } export func Main(): i32 { let z: [u8; 1] = [42; 1]; var arr: [Holder; 1] = [Holder { S: z.AsSpan() }]; { let a: [u8; 4] = [1; 4]; var m = arr.AsMutableSpan(); let v = match m.GetMutChecked(0) { .Some(x) => x, .None => trap, }; match Bag[MutView[Holder]] { Item: .Some(v) }.Take() { .Some(x) => { x.Set(take Holder { S: a.AsSpan() }); }, .None => {}, }; } return i32.From(Read(arr)); }"

        match Service.compilePublishedSourceFree host (SourceFileId.create 2) (Encoding.UTF8.GetBytes dying) bundle with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id)
        | result -> failwithf "source-free container token write lost its conflict: %A" result

        // The escaping callees: a view of a local array stored through the token, directly,
        // behind an Option and in a moved-out Box payload. Borrow verification reports the
        // first failing body, so each one is built on its own.
        let escaping =
            [ "PutS",
              " export struct VH { V: MutView[Holder]; } export func PutS(take vh: VH) { let a: [u8; 4] = [1; 4]; vh.V.Set(take Holder { S: a.AsSpan() }); }"
              "PutOS",
              " export struct OH { V: Option[MutView[Holder]]; } export func PutOS(take o: OH) { let a: [u8; 4] = [1; 4]; if o.V is .Some(x) { x.Set(take Holder { S: a.AsSpan() }); } }"
              "PutBS",
              " export struct VH { V: MutView[Holder]; } export func PutBS(take o: Box[VH]) { let a: [u8; 4] = [1; 4]; var inner = o.IntoInner(); inner.V.Set(take Holder { S: a.AsSpan() }); }"
              "PutOBS",
              " export struct VH { V: MutView[Holder]; } export struct OB { B: Option[Box[VH]]; } export func PutOBS(take o: OB) { let a: [u8; 4] = [1; 4]; let ob = o.B; match ob { .Some(bx) => { var inner = bx.IntoInner(); inner.V.Set(take Holder { S: a.AsSpan() }); }, .None => {}, }; }" ]

        for index, (name, callee) in escaping |> List.indexed do
            File.WriteAllText(librarySource, api + callee)

            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, $"escaping-out-{index}")) with
            | Error(PackageDiagnostics(_, diagnostics)) ->
                let diagnostic = Assert.Single diagnostics
                Assert.Equal("SEM351", diagnostic.Id)
                Assert.Contains($"'{name}'", diagnostic.Message)
            | other -> failwithf "the escaping token store in %s was published: %A" name other

    // FR1 B4 (s5 G1, wrong code on main): a library's generic functions that wrap a `take`
    // input in an Option, a struct and a union publish the EL1 reading of their applications,
    // which backs the whole wrapper by the whole input. A consumer that keeps the payload
    // keeps the loans the input carried: from source and source-free, an array that outlives
    // the kept payloads runs (10 + 12 + 20), and one that dies while a payload is kept is
    // SEM202 for each wrapper, where the caller once lost the loan and read freed stack.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a library's generic take wrappers keep their input's loans from source and source-free``() =
        let prelude =
            "module Main; import Wrap.Api.{Holder, W, R, GiveO, GiveW, GiveR}; func Head(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; } "

        let consumer =
            prelude
            + "export func Main(): i32 { let a: [u8; 1] = [10; 1]; let b: [u8; 1] = [12; 1]; let c: [u8; 1] = [20; 1]; let z: [u8; 1] = [0; 1]; var k1 = Holder { S: z.AsSpan() }; var k2 = Holder { S: z.AsSpan() }; var k3 = Holder { S: z.AsSpan() }; { if GiveO(take Holder { S: a.AsSpan() }) is .Some(v) { k1 = v; } } { let w = GiveW(take Holder { S: b.AsSpan() }); k2 = match w { W { X: v } => v, }; } { match GiveR(take Holder { S: c.AsSpan() }) { .Back(v) => { k3 = v; }, .Ok(_) => {}, }; } return i32.From(Head(k1.S)) + i32.From(Head(k2.S)) + i32.From(Head(k3.S)); }"

        let api =
            "module Wrap.Api; export struct Holder { S: Span[u8]; } export struct W[T] { X: T; } export union R[T] { Ok(i32), Back(T) } export func GiveO[T](take h: T): Option[T] { return .Some(take h); } export func GiveW[T](take h: T): W[T] { return W[T] { X: take h }; } export func GiveR[T](take h: T): R[T] { return R[T].Back(take h); }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "wrap")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        File.WriteAllText(Path.Combine(library, "src", "api.buk"), api)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"wrapapi\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "wrap = { path = \"wrap\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "wrapapi" |> Helpers.get, Path.Combine(output, "wrapapi.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let dying =
            [ "GiveO", "if GiveO(take Holder { S: a.AsSpan() }) is .Some(v) { keep = v; }"
              "GiveW", "let w = GiveW(take Holder { S: a.AsSpan() }); keep = match w { W { X: v } => v, };"
              "GiveR", "match GiveR(take Holder { S: a.AsSpan() }) { .Back(v) => { keep = v; }, .Ok(_) => {}, };" ]

        for index, (name, keep) in dying |> List.indexed do
            let source =
                prelude
                + $"export func Main(): i32 {{ let z: [u8; 1] = [42; 1]; var keep = Holder {{ S: z.AsSpan() }}; {{ let a: [u8; 4] = [1; 4]; {keep} }} return i32.From(Head(keep.S)); }}"

            File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, $"dying-out-{index}")) with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id)
            | other -> failwithf "the dying payload kept through %s was accepted from source: %A" name other

            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create (index + 2))
                    (Encoding.UTF8.GetBytes source)
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id)
            | result -> failwithf "the dying payload kept through %s was accepted source-free: %A" name result

    // FR1 C1 (final review s1-F1): a library's generic Look discard (`_ = t;`) only reads
    // its borrowed argument. Instantiated by a consumer with a Box and a List it runs from
    // source and source-free (the instance was MIR045), and the consumer still owns both
    // afterwards (1 + 1 + 3 + 1 + 36).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a library generic Look discard instantiated with Box and List runs from source and source-free``() =
        let consumer =
            "module Main; import Look.Api.{LookT}; export func Main(in storage: Allocator): i32 { let b = Box[i32].Create(3) catch { _ => trap, }; var l = List[i32].Create(2) catch { _ => trap, }; l.AddReserved(1); return LookT(b) + LookT(l) + b.Get() + i32.Truncate(l.AsSpan().Count()) + 36; }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "look")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "api.buk"),
            "module Look.Api; export func LookT[T](t: T): i32 { _ = t; return 1; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"lookapi\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "look = { path = \"look\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "lookapi" |> Helpers.get, Path.Combine(output, "lookapi.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    // TAKE-VIEW-RETURN-LOAN-001 (BA1; H-04, H-14) through a .bki: a Take parameter
    // published as a transfer source keeps the supplied view's loans in the result,
    // for a concrete, a shared, a generic (capsule) and a struct-wrapping callee, and
    // a local's view passed through the imported identity still cannot escape. Each
    // verdict equals the in-source corpus case (tests/corpus/*/memory-safety/take-transfer-*.buk).
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free take transfer keeps the supplied view's loans``() =
        let prelude =
            "module Main; import Take.Api.{Pass, PassG, PassS, Wrap}; func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; } func ReadX(s: MutableSpan[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }"

        let consumer =
            prelude
            + " export func Main(): i32 { var a: [u8; 4] = [10; 4]; let p = Pass(take a.AsMutableSpan()); let x = ReadX(p); let q = PassG(take a.AsMutableSpan()); let y = ReadX(q); let s = PassS(take a.AsSpan()); let z = ReadS(s); let g = PassG(take a.AsSpan()); let u = ReadS(g); let w = Wrap(take a.AsMutableSpan()); let v: u8 = match w.S.GetChecked(0) { .None => 9, .Some(e) => e, }; a[0] = 2; return i32.From(x) + i32.From(y) + i32.From(z) + i32.From(u) + i32.From(v) + i32.From(a[0]) - 10; }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "take")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Take.Api; export struct W { S: MutableSpan[u8]; } export func Pass(take s: MutableSpan[u8]): MutableSpan[u8] { return s; } export func PassS(take s: Span[u8]): Span[u8] { return s; } export func PassG[T](take x: T): T { return x; } export func Wrap(take s: MutableSpan[u8]): W { return W { S: s }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"takeapi\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "take = { path = \"take\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "takeapi" |> Helpers.get, Path.Combine(output, "takeapi.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let rejected =
            [ "an exclusive view through a concrete Take identity",
              "SEM202",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let p = Pass(take a.AsMutableSpan()); a[0] = 7; return i32.From(ReadX(p)); }"
              "a shared view through a concrete Take identity",
              "SEM202",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let p = PassS(take a.AsSpan()); a[0] = 7; return i32.From(ReadS(p)); }"
              "an exclusive view through a generic Take identity",
              "SEM202",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let p = PassG(take a.AsMutableSpan()); a[0] = 7; return i32.From(ReadX(p)); }"
              "a shared view through a generic Take identity",
              "SEM202",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let p = PassG(take a.AsSpan()); a[0] = 7; return i32.From(ReadS(p)); }"
              "a view wrapped in a struct by a Take constructor function",
              "SEM202",
              " export func Main(): i32 { var a: [u8; 4] = [42; 4]; let w = Wrap(take a.AsMutableSpan()); a[0] = 7; let v: u8 = match w.S.GetChecked(0) { .None => 9, .Some(e) => e, }; return i32.From(v); }"
              "a local's view returned through the imported identity",
              "SEM351",
              " func Make(): MutableSpan[u8] { var local: [u8; 4] = [42; 4]; return Pass(take local.AsMutableSpan()); } export func Main(): i32 { let v = Make(); return i32.Truncate(v.Count()) + 38; }" ]

        for index, (name, expected, body) in rejected |> List.indexed do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create (index + 2))
                    (Encoding.UTF8.GetBytes(prelude + body))
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                // Every diagnostic is the verdict; each conflicting loan reports, as in source.
                Assert.NotEmpty diagnostics
                Assert.All(diagnostics, fun diagnostic -> Assert.Equal(expected, diagnostic.Id))
            | result -> failwithf "source-free %s lost its verdict: %A" name result

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free write token lends exclusive subviews and keeps shared downgrade``() =
        let consumer =
            "module Main; import Write.Model.{Holder,Rest,SlotAt,FillSpan,ReadSpan,ReadSlot,WriteCopy,WriteHolder,SwapSlot}; func Carrier(): i32 { var a: [u8; 1] = [20]; var b: [u8; 1] = [22]; var holders: [Span[u8]; 1] = [a.AsSpan()]; var slot = match holders.GetMutChecked(0) { .Some(item) => item, .None => panic, }; let old = SwapSlot[Span[u8]](change slot, b.AsSpan()); return i32.From(old[0]) + i32.From(slot[0]); } export func Main(): i32 { if Carrier() != 42 { return 3; } var bytes: [u8; 4] = [0; 4]; let span = bytes.AsMutableSpan(); FillSpan[u8](span, 7); let rest = Rest(span); rest[1] = 22; if rest.Count() != 3 { return 1; } let slot = SlotAt(span, 1); WriteCopy[u8](slot, 19); if ReadSlot[u8](slot) != 19 { return 2; } var holder = Holder { Slot: slot }; WriteHolder(change holder, 20); if bytes[0] != 7 { return 4; } return i32.From(ReadSpan[u8](bytes.AsSpan(), 1)) + i32.From(bytes[2]); }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "write")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Write.Model; export view struct Holder { Slot: MutView[u8]; } export func WriteSlot(slot: MutView[u8]) { slot.Set(42); } export func SwapSlot[T](change slot: MutView[T], take incoming: T): T { return slot.Replace(take incoming); } export func ReadSpan[T](bytes: Span[T], index: usize): T requires T: Copy { return bytes[index]; } export func FillSpan[T](bytes: MutableSpan[T], value: T) requires T: Copy { bytes[0] = value; } export func ReadSlot[T](slot: MutView[T]): T requires T: Copy { return slot.Get(); } export func WriteCopy[T](slot: MutView[T], value: T) requires T: Copy { slot.Set(take value); } export func WriteHolder(change holder: Holder, value: u8) { holder.Slot.Set(value); } export func Rest(bytes: MutableSpan[u8]): MutableSpan[u8] { let (head, rest) = bytes.SplitAtMut(1); return rest; } export func SlotAt(bytes: MutableSpan[u8], index: usize): MutView[u8] { return match bytes.GetMutChecked(index) { .None => panic, .Some(slot) => slot, }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"writemodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "write = { path = \"write\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "writemodel" |> Helpers.get, Path.Combine(output, "writemodel.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let downgraded =
            "module Main; import Write.Model.{Holder,WriteSlot}; func Bad(holder: Holder) { WriteSlot(holder.Slot); } export func Main(): i32 { return 42; }"

        match
            Service.compilePublishedSourceFree host (SourceFileId.create 2) (Encoding.UTF8.GetBytes downgraded) bundle
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected source-free shared downgrade failure: %A" failure
        | Ok _ -> failwith "source-free shared access restored write authority"

        let takeFailures =
            [ "SEM117", "func Bad(slot: MutView[u8]): u8 { let value: u8 = 42; slot.Set(take value); return value; }"
              "SEM117",
              "func Bad(slot: MutView[u8]): u8 { let value: u8 = 42; slot.Replace(take value); return value; }"
              "SEM120",
              "@move_only struct Cell { Value: i32; } func Bad(slot: MutView[Cell], take value: Cell) { slot.Set(value); }"
              "SEM120", "func Bad[T](slot: MutView[T], take value: T): T { return slot.Replace(value); }" ]

        for index, (expected, body) in takeFailures |> List.indexed do
            let source = "module Main; " + body + " export func Main(): i32 { return 42; }"

            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create (index + 4))
                    (Encoding.UTF8.GetBytes source)
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.NotEmpty diagnostics
                Assert.All(diagnostics, fun diagnostic -> Assert.Equal(expected, diagnostic.Id))
            | result -> failwithf "source-free view update lost its Take verdict: %A" result

        for afterExchange in [ "a[0] = 0; return i32.From(old[0]);"; "b[0] = 0; return i32.From(slot[0]);" ] do
            let source =
                "module Main; import Write.Model.{SwapSlot}; export func Main(): i32 { var a: [u8; 1] = [20]; var b: [u8; 1] = [22]; var holders: [Span[u8]; 1] = [a.AsSpan()]; var slot = match holders.GetMutChecked(0) { .Some(item) => item, .None => panic, }; let old = SwapSlot[Span[u8]](change slot, b.AsSpan()); "
                + afterExchange
                + " }"

            match
                Service.compilePublishedSourceFree host (SourceFileId.create 3) (Encoding.UTF8.GetBytes source) bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | result -> failwithf "source-free exchange lost a carried payload loan: %A" result

    // PR69 A10 (decision BP-VIEW-ALIAS-RETENTION): an exported Store retains its taken token
    // through a match-bound element token of a local MutableSpan alias of its Change array.
    // With the library's source deleted, the projected retention still lands on the array:
    // reading the stored token runs (42), and writing the token's source while the array is
    // read afterwards is SEM202 at the write, as in source (view-alias-retention-source-write).
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free alias-retaining Store keeps its token loan on the array``() =
        let consumer write =
            "module Main; import Retain.Model.{Holder,Store,Observe}; export func Main(): i32 { var a: [u8; 4] = [42; 4]; var b: [u8; 4] = [1; 4]; var h = Holder { S: a.AsMutableSpan() }; var slots: [Holder; 1] = [Holder { S: b.AsMutableSpan() }]; Store(take h.S, change slots); "
            + write
            + "return i32.From(Observe(slots[0])); }"

        let valid = consumer ""
        let root = Helpers.tempKernelSourcePackage valid
        let library = Path.Combine(root, "retain")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Retain.Model; export struct Holder { S: MutableSpan[u8]; } export func Store(take token: MutableSpan[u8], change slots: [Holder; 1]) { var alias = slots.AsMutableSpan(); let item = match alias.GetMutChecked(0) { .Some(x) => x, .None => trap, }; item.S = token; } export func Observe(holder: Holder): u8 { return match holder.S.GetChecked(0) { .Some(value) => value, .None => 0, }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"retainmodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "retain = { path = \"retain\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "retainmodel" |> Helpers.get, Path.Combine(output, "retainmodel.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes valid) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let written = consumer "a[0] = 7; "

        match
            Service.compilePublishedSourceFree host (SourceFileId.create 2) (Encoding.UTF8.GetBytes written) bundle
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            let problem = Assert.Single diagnostics
            Assert.Equal("SEM202", problem.Id)
            Assert.Equal(written.IndexOf "a[0] = 7", problem.Range.Value.Start)
        | result -> failwithf "source-free Store lost the retained token loan: %A" result

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free interface and split result facts preserve backing``() =
        let consumer =
            "module Main; import Tail.Model.{Buffer,Spare,Tailed,Through}; struct LocalBuffer { Bytes: [u8; 8]; } conform LocalBuffer to Tailed { func Tail(self): Span[u8] [pure, noalloc, no_panic, no_trap] { return self.Bytes.AsSpan(); } } func Erased(value: erased Tailed): Span[u8] [relation result = .SharedFrom(value)] { return value.Tail(); } export func Main(): i32 { let buffer = Buffer { Bytes: [7; 8] }; if buffer.Tail().Count() != 8 { return 1; } if Through[Buffer](buffer).Count() != 8 { return 2; } let local = LocalBuffer { Bytes: [7; 8] }; if Erased(local).Count() != 8 { return 3; } var bytes: [u8; 4] = [0; 4]; let spare = Spare(change bytes, 1); unsafe \"index 0 is within the span\" { spare.AsPointer().Offset(0).Write(42); } return i32.From(bytes[1]); }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "tail")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Tail.Model; export interface Tailed { func Tail(self): Span[u8] [relation result = .SharedFrom(self), pure, noalloc, no_panic, no_trap]; } export struct Buffer { Bytes: [u8; 8]; } conform Buffer to Tailed { func Tail(self): Span[u8] [pure, noalloc, no_panic, no_trap] { return self.Bytes.AsSpan(); } } export func Through[T](value: T): Span[u8] requires T: Tailed { return value.Tail(); } export func Spare(change bytes: [u8; 4], start: usize): MutableSpan[u8] { var all = bytes.AsMutableSpan(); let (prefix, rest) = all.SplitAtMut(start); return rest; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"tailmodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "\n[dependencies]\ntail = { path = \"tail\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "tailmodel" |> Helpers.get, Path.Combine(output, "tailmodel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflicts =
            [ "module Main; import Tail.Model.{Buffer,Tailed}; func Touch(change buffer: Buffer) { buffer = Buffer { Bytes: [1; 8] }; } export func Main(): i32 { var buffer = Buffer { Bytes: [7; 8] }; let tail = buffer.Tail(); Touch(change buffer); return i32.Truncate(tail.Count()); }"
              "module Main; import Tail.Model.{Buffer,Through}; func Touch(change buffer: Buffer) { buffer = Buffer { Bytes: [1; 8] }; } export func Main(): i32 { var buffer = Buffer { Bytes: [7; 8] }; let tail = Through[Buffer](buffer); Touch(change buffer); return i32.Truncate(tail.Count()); }"
              "module Main; import Tail.Model.{Tailed}; struct LocalBuffer { Bytes: [u8; 8]; } conform LocalBuffer to Tailed { func Tail(self): Span[u8] [pure, noalloc,no_panic,no_trap] { return self.Bytes.AsSpan(); } } func Erased(value: erased Tailed): Span[u8] [relation result = .SharedFrom(value)] { return value.Tail(); } func Touch(change buffer: LocalBuffer) { buffer = LocalBuffer { Bytes: [1; 8] }; } export func Main(): i32 { var buffer = LocalBuffer { Bytes: [7; 8] }; let tail = Erased(buffer); Touch(change buffer); return i32.Truncate(tail.Count()); }"
              "module Main; import Tail.Model.{Spare}; export func Main(): i32 { var bytes: [u8; 4] = [0; 4]; let spare = Spare(change bytes, 1); let first = bytes[0]; if first == 0 { return i32.Truncate(spare.Count()); } return 1; }" ]

        for index, source in conflicts |> List.indexed do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create (index + 2))
                    (Encoding.UTF8.GetBytes source)
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | result -> failwithf "source-free result route %d lost its source conflict: %A" index result

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``interface result reading implies only surviving sources``() =
        // EL1 with BA1 (RR-20): a take receiver is destroyed by the call, so it lends
        // nothing; the slot reads as shared from the parameter, and its result is backed
        // by the parameter and by what the taken receiver carried (a transfer source).
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        let interface' =
            "module Main; struct Buffer { Bytes: [u8; 8]; } interface Tailed { func Tail(take self, source: Buffer): Span[u8]; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get
            |> _.Interfaces
            |> List.exactlyOne

        let result = { Root = ResultRoot; Path = [] }
        let source = { Root = ParameterRoot 0; Path = [] }

        Assert.Equal(
            RelationDescriptor.create
                [ SharedBorrow(result, [ source ])
                  BackedBy(result, [ { Root = ReceiverRoot; Path = [] }; source ]) ]
            |> Helpers.get,
            (List.exactlyOne interface'.Methods).Relations
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free caller sees result facts across interface and conformance packages``() =
        let consumer =
            "module Main; import Tail.Contract.{Tailed}; import Tail.Implementation.{Buffer}; func Through[T](value: T): usize requires T: Tailed { return value.Tail().Count(); } export func Main(): i32 { let buffer = Buffer { Bytes: [7; 8] }; if buffer.Tail().Count() == 8 and Through[Buffer](buffer) == 8 { return 42; } return 0; }"

        let root = Helpers.tempSourcePackage consumer
        let contract = Path.Combine(root, "contract")
        let implementation = Path.Combine(root, "implementation")
        Directory.CreateDirectory(Path.Combine(contract, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(implementation, "src")) |> ignore
        let contractSource = Path.Combine(contract, "src", "contract.buk")
        let implementationSource = Path.Combine(implementation, "src", "implementation.buk")

        File.WriteAllText(
            contractSource,
            "module Tail.Contract; export interface Tailed { func Tail(self): Span[u8] [relation result = .SharedFrom(self)]; }"
        )

        File.WriteAllText(
            implementationSource,
            "module Tail.Implementation; import Tail.Contract.{Tailed}; export struct Buffer { Bytes: [u8; 8]; } conform Buffer to Tailed { func Tail(self): Span[u8] { return self.Bytes.AsSpan(); } }"
        )

        File.WriteAllText(
            Path.Combine(contract, "buk.toml"),
            "[package]\nname = \"tailcontract\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(implementation, "buk.toml"),
            "[package]\nname = \"tailimplementation\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\ncontract = { path = \"../contract\" }\n"
        )

        File.AppendAllText(
            Path.Combine(root, "buk.toml"),
            "\n[dependencies]\ncontract = { path = \"contract\" }\nimplementation = { path = \"implementation\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete contractSource
        File.Delete implementationSource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "tailcontract" |> Helpers.get, Path.Combine(output, "tailcontract.bki"), true
              StableKey.create "tailimplementation" |> Helpers.get, Path.Combine(output, "tailimplementation.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflict =
            "module Main; import Tail.Contract.{Tailed}; import Tail.Implementation.{Buffer}; export func Main(): i32 { var buffer = Buffer { Bytes: [7; 8] }; let tail = buffer.Tail(); buffer.Bytes[0] = 1; return i32.Truncate(tail.Count()); }"

        match
            Service.compilePublishedSourceFree host (SourceFileId.create 2) (Encoding.UTF8.GetBytes conflict) bundle
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | result -> failwithf "three-package result source conflict was lost: %A" result

    // RE1 across a package boundary: the .bki carries the exclusive and shared source
    // lists, so a source-free consumer loans every listed source exactly as a source
    // consumer does, through direct calls, a callable type and a generic bound.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free consumers loan every source of an any-source result``() =
        let consumer =
            "module Main; import Picks.Pick.{Buffer, Chooser, Either, Holder, Make, Pick, PickView, Through}; export func Main(): i32 { var left = Make(1); var right = Make(2); let first = Pick(change left, change right, true); let firstCount = i32.Truncate(first.Count()); left.Set(10); right.Set(20); let either: Either = Pick; let second = either(change left, change right, false); let secondCount = i32.Truncate(second.Count()); let seen = PickView(left, right, true); let seenCount = i32.Truncate(seen.Count()); var holder = Holder { Bytes: [7; 6] }; let bounded = i32.Truncate(Through(change holder, change right, true)); left.Set(left.First() + 0); return i32.From(left.First()) + i32.From(right.First()) + firstCount + secondCount + seenCount + bounded - 6; }"

        let conflict =
            "module Main; import Picks.Pick.{Make, Pick}; export func Main(): i32 { var left = Make(1); var right = Make(2); let picked = Pick(change left, change right, true); let peek = right.First(); if picked.Count() == 4 { return 42; } return i32.From(peek); }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "picks")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "pick.buk")

        File.WriteAllText(
            librarySource,
            "module Picks.Pick; export struct Buffer { Bytes: [u8; 4]; export func First(self): u8 { return self.Bytes[0]; } export func Set(change self, value: u8) { self.Bytes[0] = value; } } export func Make(seed: u8): Buffer { return Buffer { Bytes: [seed; 4] }; } export func Pick(change left: Buffer, change right: Buffer, first: bool): MutableSpan[u8] { if first { return left.Bytes.AsMutableSpan(); } return right.Bytes.AsMutableSpan(); } export func PickView(left: Buffer, right: Buffer, first: bool): Span[u8] [relation result = .SharedFrom(left, right)] { if first { return left.Bytes.AsSpan(); } return right.Bytes.AsSpan(); } export type Either = func(change left: Buffer, change right: Buffer, first: bool): MutableSpan[u8] [relation result = .ExclusiveFrom(left, right)]; export interface Chooser { func Choose(change self, change other: Buffer, first: bool): MutableSpan[u8] [relation result = .ExclusiveFrom(self, other)]; } export struct Holder { Bytes: [u8; 6]; } conform Holder to Chooser { func Choose(change self, change other: Buffer, first: bool): MutableSpan[u8] { if first { return self.Bytes.AsMutableSpan(); } return other.Bytes.AsMutableSpan(); } } export func Through[T](change value: T, change other: Buffer, first: bool): usize requires T: Chooser { return value.Choose(change other, first).Count(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"picks\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\npicks = { path = \"picks\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let compile (source: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "picks" |> Helpers.get, Path.Combine(output, "picks.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile conflict with
        | Error failure -> Assert.Contains("SEM202", $"%A{failure}")
        | Ok _ -> failwith "a source-free consumer released an unreturned listed source"

    // EL1 across a package boundary: an unannotated slot's implied reading is stored in
    // the slot descriptor, so a source-free consumer loans exactly what a source consumer
    // loans (composite paths included), and an implied callable spelling and the
    // explicit one coerce both ways after import, also through a generic.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free consumers apply EL1 readings of slots and callable types``() =
        let consumer =
            "module Main; import Readings.Api.{Buffer, Explicit, Generic, Holder, Implied, Make, Splitter, Tail, Tailed, UseExplicit, UseImplied}; export func Main(): i32 { var holder = Holder { Bytes: [1; 4] }; var other = Make(2); let pair = holder.Split(other); let read = i32.Truncate(pair.R.Count()); other.Set(3); let tail = holder.Tail(); let tailCount = i32.Truncate(tail.Count()); let implied: Implied = Tail; let explicit: Explicit = Tail; let coerced = UseExplicit(implied, other) + UseImplied(explicit, other) + Generic[Buffer](explicit, other); return read + tailCount + i32.Truncate(coerced) + i32.From(other.First()) + 19; }"

        // The Take retires `other`: an implicit Take of the Copy Buffer only reads it
        // (BORROW-OWNERS-002 D-2).
        let conflict =
            "module Main; import Readings.Api.{Consume, Holder, Make, Splitter}; export func Main(): i32 { var holder = Holder { Bytes: [1; 4] }; let other = Make(2); let pair = holder.Split(other); let consumed = Consume(take other); if pair.R.Count() == 4 { return 42; } return i32.From(consumed); }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "readings")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Readings.Api; export struct Buffer { Bytes: [u8; 4]; export func First(self): u8 { return self.Bytes[0]; } export func Set(change self, value: u8) { self.Bytes[0] = value; } } export func Make(seed: u8): Buffer { return Buffer { Bytes: [seed; 4] }; } export func Consume(take buffer: Buffer): u8 { return buffer.Bytes[0]; } export view struct Pair { W: MutableSpan[u8]; R: Span[u8]; } export interface Splitter { func Split(change self, other: Buffer): Pair; } export interface Tailed { func Tail(self): Span[u8]; } export struct Holder { Bytes: [u8; 4]; } conform Holder to Splitter { func Split(change self, other: Buffer): Pair { return Pair { W: self.Bytes.AsMutableSpan(), R: other.Bytes.AsSpan() }; } } conform Holder to Tailed { func Tail(self): Span[u8] { return self.Bytes.AsSpan(); } } export type Implied = func(buffer: Buffer): Span[u8]; export type Explicit = func(buffer: Buffer): Span[u8] [relation result = .SharedFrom(self, buffer)]; export func Tail(buffer: Buffer): Span[u8] { return buffer.Bytes.AsSpan(); } export func UseImplied(get: Implied, buffer: Buffer): usize { return get(buffer).Count(); } export func UseExplicit(get: Explicit, buffer: Buffer): usize { return get(buffer).Count(); } export func Generic[T](get: func(T): Span[u8], value: T): usize { return get(value).Count(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"readings\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nreadings = { path = \"readings\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compile (source: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "readings" |> Helpers.get, Path.Combine(output, "readings.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile conflict with
        | Error failure -> Assert.Contains("SEM202", $"%A{failure}")
        | Ok _ -> failwith "a source-free consumer released the read path's second source"

    // FN2 (REPLACE-RESULT-BACKING-001): an exported exchange, inferred (`Swap`) and stated
    // (`Stated`), publishes `prior_backed_by(result, slot)`, and so does a wrapper forwarding its
    // token to `Swap` (`Forward`, rev-relations-r1 P2-2). A source-free consumer keeps
    // exactly the loans a source consumer keeps: the old payload's (`first`) while the
    // result is live, and no loan of the token, so writing the incoming source (`second`)
    // after the call runs 42, and writing `first` while `old` is live is SEM202.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free consumers read prior payload exchanges like source consumers``() =
        let program call write =
            "module Main; import Exchange.Api.{Forward, Stated, Swap}; export func Main(): i32 { var first: [u8; 1] = [42]; var second: [u8; 1] = [7]; var holders: [Span[u8]; 1] = [first.AsSpan()]; var slot = match holders.GetMutChecked(0) { .Some(item) => item, .None => panic, }; let old = "
            + call
            + "(change slot, second.AsSpan()); "
            + write
            + " return i32.From(old[0]); }"

        let valid call = program call "second[0] = 1;"
        let conflict call = program call "first[0] = 1;"

        let root = Helpers.tempKernelSourcePackage (valid "Swap")
        let library = Path.Combine(root, "exchange")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Exchange.Api; export func Swap(change slot: MutView[Span[u8]], next: Span[u8]): Span[u8] { return slot.Replace(next); } export func Stated(change slot: MutView[Span[u8]], next: Span[u8]): Span[u8] [prior_backed_by(result, slot), backed_by(slot, next)] { return slot.Replace(next); } export func Forward(change slot: MutView[Span[u8]], next: Span[u8]): Span[u8] { return Swap(change slot, next); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"exchange\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "exchange = { path = \"exchange\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for index, call in [ "Swap"; "Stated"; "Forward" ] |> List.indexed do
            File.WriteAllText(Path.Combine(root, "src", "main.buk"), valid call)

            let built =
                Service.build manifest (Path.Combine(root, $"out-valid-{index}")) |> Helpers.get

            Assert.Equal(42, Helpers.run built.ExecutablePath)
            File.WriteAllText(Path.Combine(root, "src", "main.buk"), conflict call)

            match Service.build manifest (Path.Combine(root, $"out-conflict-{index}")) with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.True(diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = "SEM202"))
            | result -> failwithf "a source consumer released the old payload's loan: %A" result

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compile id (source: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create id)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "exchange" |> Helpers.get, Path.Combine(output, "exchange.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        for index, call in [ "Swap"; "Stated"; "Forward" ] |> List.indexed do
            let compiled = compile (2 * index + 1) (valid call) |> Helpers.get

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.Objects
                    []
                    (Path.Combine(root, $"source-free-{index}"))

            Assert.Equal(42, Helpers.run executable)

            match compile (2 * index + 2) (conflict call) with
            | Error failure -> Assert.Contains("SEM202", $"%A{failure}")
            | Ok _ -> failwith "a source-free consumer released the old payload's loan"

    // BA11 (BORROW-PRECISION-001 T4.1): a `take self` slot over Self describes nothing at
    // its declaration and reads its transfer at the conformance. A source-free consumer
    // calling it through the library's generic forwarder keeps the transferred view's
    // loan exactly as a source consumer does: a later write runs, a write while the
    // result is live is SEM202 from both.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free consumers read BA11 transfers of slots over Self``() =
        let consumer =
            "module Main; import Rewraps.Api.{Go, Holder}; export func Main(): i32 { var a: [u8; 2] = [42; 2]; let h = Go(take Holder { S: a.AsSpan() }); let v = i32.From(h.S[0]); a[0] = 7; return v; }"

        let conflict =
            "module Main; import Rewraps.Api.{Go, Holder}; export func Main(): i32 { var a: [u8; 2] = [42; 2]; let h = Go(take Holder { S: a.AsSpan() }); a[0] = 7; return i32.From(h.S[0]); }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "rewraps")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Rewraps.Api; export interface Rewrap { func Again(take self): Self; } export struct Holder { S: Span[u8]; } conform Holder to Rewrap { func Again(take self): Holder { return self; } } export func Go[H](take h: H): H requires H: Rewrap { return h.Again(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"rewraps\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nrewraps = { path = \"rewraps\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), conflict)

        match Service.build manifest (Path.Combine(root, "out-conflict")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.True(diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = "SEM202"))
        | result -> failwithf "a source consumer released the transferred view's loan: %A" result

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compile (source: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "rewraps" |> Helpers.get, Path.Combine(output, "rewraps.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile conflict with
        | Error failure -> Assert.Contains("SEM202", $"%A{failure}")
        | Ok _ -> failwith "a source-free consumer released the transferred view's loan"

    // Implied equals explicit for slots (RE3): the stored slot descriptor of an
    // unannotated slot and of its equivalent annotation have one relation identity.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Projection")>]
    member _.``implied and explicit slot readings project one relation identity``() =
        let project (slot: string) =
            let context = SemanticContext.create ()

            let bound =
                $"module Aggregate.Api; export struct Buffer {{ Bytes: [u8; 4]; }} export view struct Pair {{ W: MutableSpan[u8]; R: Span[u8]; }} export interface Splitter {{ {slot} }}"
                |> Helpers.parse
                |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
                |> Helpers.get

            let projected =
                Service.projectPackageInterface
                    (StableKey.create "model" |> Helpers.get)
                    ProjectionCohort.current
                    (SemanticContext.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            let splitter =
                projected.Declarations
                |> List.find (fun declaration -> declaration.Name = "Splitter")

            match splitter.Shape with
            | InterfaceDeclaration interface' -> (List.exactlyOne interface'.Methods).Relations
            | _ -> failwith "expected the Splitter interface"

        let implied = project "func Split(change self, other: Buffer): Pair;"

        let explicit =
            project
                "func Split(change self, other: Buffer): Pair [relation result.W = .ExclusiveFrom(self), relation result.R = .SharedFrom(self, other)];"

        Assert.NotEmpty implied
        Assert.Equal<ContentHash list>(explicit, implied)

    // EL1 rule 3 diagnostics list every fixing annotation as a hint and apply none
    // (OD3, DIAG-003 item 26): SEM355 at a slot, SEM357 at a call.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``EL1 rule 3 diagnostics list the fixing annotations as hints``() =
        let diagnostics source =
            let root = Helpers.tempSourcePackage source

            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
            | Error(Helpers.Diagnosed values) -> values
            | result -> failwithf "expected user diagnostics, got %A" result

        let slot =
            diagnostics
                "module Main; interface Picker { func Pick(change self, change other: [u8; 4]): MutableSpan[u8]; } export func Main(): i32 { return 42; }"
            |> List.exactlyOne

        Assert.Equal("SEM355", slot.Id)

        Assert.Equal<string list>(
            [ "hint: [relation result = .ExclusiveFrom(self)]"
              "hint: [relation result = .ExclusiveFrom(other)]"
              "hint: [relation result = .ExclusiveFrom(self, other)]" ],
            slot.Notes
        )

        let call =
            diagnostics
                "module Main; struct Buffer { Bytes: [u8; 4]; } func Apply(pick: func(change Buffer, change Buffer): MutableSpan[u8], change left: Buffer, change right: Buffer): usize { return pick(change left, change right).Count(); } export func Main(): i32 { return 42; }"
            |> List.exactlyOne

        Assert.Equal("SEM357", call.Id)

        Assert.Equal<string list>(
            [ "hint: name the callable's parameters and state [relation result = .ExclusiveFrom(parameter0)]"
              "hint: name the callable's parameters and state [relation result = .ExclusiveFrom(parameter1)]"
              "hint: name the callable's parameters and state [relation result = .ExclusiveFrom(parameter0, parameter1)]" ],
            call.Notes
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``artifact-only Copy descriptor Get and Swap preserve old new backing and authority``() =
        let consumer =
            "module Main; import Descriptors.Api.{H,Get,Swap}; func Read(s: Span[u8]): u8 { return match s.GetChecked(0) { .Some(v) => v, .None => 0, }; } export func Main(): i32 { let a: [u8; 2] = [42; 2]; let b: [u8; 2] = [1; 2]; var slot = H { S: a.AsSpan() }; let copied = Get(change slot); let old = Swap(change slot, H { S: b.AsSpan() }); let copiedValue = Read(copied.S); let oldValue = Read(old.S); let newValue = Read(slot.S); if copiedValue != 42 { return 1; } if oldValue != 42 { return 2; } if newValue != 1 { return 3; } return i32.From(copiedValue) + i32.From(oldValue) + i32.From(newValue); }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "descriptors")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Descriptors.Api; export view struct H { S: Span[u8]; } export func Get[T](change slot: T): T requires T: Copy { return slot; } export func Swap[T](change slot: T, value: T): T requires T: Copy { let old = slot; slot = value; return old; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"descriptors\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "descriptors = { path = \"descriptors\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(85, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let compile source =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "descriptors" |> Helpers.get, Path.Combine(output, "descriptors.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(85, Helpers.run executable)

        for source, expected in
            [ "module Main; import Descriptors.Api.{H,Get}; export func Main(): i32 { var a: [u8; 2] = [42; 2]; var slot = H { S: a.AsSpan() }; let r = Get(change slot); a[0] = 7; return i32.Truncate(r.S.Count()); }",
              "SEM202"
              "module Main; import Descriptors.Api.{Get}; view struct W { S: MutableSpan[u8]; } export func Main(): i32 { var a: [u8; 2] = [42; 2]; var slot = W { S: a.AsMutableSpan() }; let r = Get(change slot); return i32.Truncate(r.S.Count()); }",
              "SEM095" ] do
            match compile source with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
            | Error failure -> failwithf "unexpected artifact-only descriptor failure: %A" failure
            | Ok _ -> failwithf "artifact-only descriptor lost %s" expected

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "MemorySafety")>]
    member _.``borrow diagnostics retain exact pattern binding names and ranges``() =
        let source =
            "module Main; union Holder { Empty, Full(MutableSpan[u8]) } export func Main(): i32 { var bytes: [u8; 1] = [42]; var holder = Holder.Full(bytes.AsMutableSpan()); if holder is .Full(token) { let observed = token.AsSpan(); token[0] = 7; return i32.From(observed[0]); } return 0; }"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let conflict = diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "SEM202")
            Assert.Contains("'token'", conflict.Message)

            let declared =
                conflict.Related
                |> List.find (fun related -> related.Label = "'token' is declared here")

            Assert.Equal(source.IndexOf(".Full(token)", StringComparison.Ordinal) + 6, declared.Span.Start)
            Assert.Equal(5, declared.Span.Length)
        | result -> failwithf "pattern conflict did not produce a source diagnostic: %A" result

    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "MemorySafety")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``concrete view exchange returns old backing separately from incoming retention``(mutateOld: bool) =
        let write = if mutateOld then "first[0] = 1;" else "second[0] = 1;"

        let source =
            "module Main; func Swap(change slot: MutView[Span[u8]], value: Span[u8]): Span[u8] { return slot.Replace(value); } "
            + $"export func Main(): i32 {{ var first: [u8; 1] = [42]; var second: [u8; 1] = [7]; var holders: [Span[u8]; 1] = [first.AsSpan()]; var slot = match holders.GetMutChecked(0) {{ .Some(item) => item, .None => panic, }}; let old = Swap(change slot, second.AsSpan()); {write} return i32.From(old[0]); }}"

        let root = Helpers.tempKernelSourcePackage source

        // FN2 (REPLACE-RESULT-BACKING-001): Swap's result is inferred as the payload the token's
        // referent held at entry, `prior_backed_by(result, slot)`, so `old` keeps `first`'s
        // loan and no loan of the token: writing `second`, which only the retired holders
        // keep, runs 42 natively; writing `first` while `old` is live stays SEM202 at the
        // write (the PR69 retention fix stays in force for the holders).
        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok artifact when not mutateOld -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error(Helpers.Diagnosed diagnostics) when mutateOld ->
            let conflict =
                diagnostics
                |> List.find (fun diagnostic ->
                    diagnostic.Id = "SEM202"
                    && diagnostic.Message.StartsWith("'first' is changed here"))

            Assert.Equal(Some write.Length, conflict.Range |> Option.map _.Length)
        | result -> failwithf "view exchange changed the old-payload contract: %A" result

    // BP-R225: a closure that captures a token derived from a list and stores its argument into
    // the element's field made the derived-write join restart under every growing carrier
    // prefix: the build reached 45 GB before its timeout. The join is keyed by local, so no
    // growing prefix restarts it; its repetition per nested recovery is BP-R238's (the scaling
    // rows below). The compiler runs bounded in time and memory (boundedBuild).
    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "MemorySafety")>]
    [<InlineData("temp")>]
    [<InlineData("storage")>]
    member _.``a closure writing through a derived token compiles within a bounded budget``(written: string) =
        let source =
            "module Main; struct Inner { C: Box[i32]; } struct Pair { A: i32; B: Box[i32]; I: Inner; } "
            + "export func Main(in storage: Allocator): i32 { var keep = List[Pair].Create(1, in: storage) catch { _ => trap, }; "
            + "scratch 256 as temp { var xs = List[Pair].Create(1, in: storage) catch { _ => trap, }; "
            + "let b0 = Box[i32].Create(1, in: storage) catch { _ => trap, }; let b1 = Box[i32].Create(1, in: storage) catch { _ => trap, }; "
            + "xs.AddReserved(Pair { A: 0, B: b0, I: Inner { C: b1 } }); "
            + $"let t = Box[i32].Create(41, in: {written}) catch {{ _ => trap, }}; var h = xs.AsMutableSpan(); "
            + "let a = match h.GetMutChecked(0) { .Some(x) => x, .None => trap, }; "
            + "let put: func(take x: Box[i32]) = |take x| { a.B = take x; }; put(take t); "
            + "let b = match h.GetMutChecked(0) { .Some(x) => x, .None => trap, }; "
            + "let n0 = Box[i32].Create(2, in: storage) catch { _ => trap, }; let n1 = Box[i32].Create(2, in: storage) catch { _ => trap, }; "
            + "let n = Pair { A: 0, B: n0, I: Inner { C: n1 } }; let tb = b.Replace(take n); keep.AddReserved(take tb); } "
            + "let s = keep.AsSpan(); return s[0].B.Get() + 1; }"

        let root = Helpers.tempKernelSourcePackage source

        let exitCode, output, _ = boundedBuild root (TimeSpan.FromMinutes 2.0)

        if written = "temp" then
            Assert.True((exitCode <> 0), output)
            Assert.Contains("SEM329", output)
            // The superset join of BP-R238 may name a carrier path of 'keep' (`'keep.B'`).
            Assert.Contains("'temp' goes out of scope here while 'keep", output)
        else
            Assert.True((exitCode = 0), output)

    // BP-R238: the derived-write join was taken once per nested recovery, and every coarse
    // transfer starts one, so its body scan and walk repeated at every nesting level: fifteen
    // field stores through one token took over 300 s (main 7.4 s) and ten closures capturing
    // the token over 300 s, at 0.12 GB, below the memory bound. The join is now taken once per
    // query (and the function's joins are bounded by a located capacity refusal, below). Each row
    // is bounded well under a minute in both verification modes; the storage-backed form runs 42
    // and the temp-backed form is rejected at the scratch block's end.
    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "MemorySafety")>]
    [<InlineData("stores", 15, "storage")>]
    [<InlineData("stores", 15, "temp")>]
    [<InlineData("closures", 6, "storage")>]
    [<InlineData("closures", 6, "temp")>]
    member _.``derived-write joins stay bounded as writes through one token grow``
        (form: string, count: int, written: string)
        =
        let writes =
            [ for index in 1..count ->
                  let create =
                      $"let u{index} = Box[i32].Create({index}, in: {written}) catch {{ _ => trap, }}; "

                  if form = "stores" then
                      create + $"a.B = take u{index}; "
                  else
                      create
                      + $"let p{index}: func(take x: Box[i32]) = |take x| {{ a.B = take x; }}; p{index}(take u{index}); " ]
            |> String.concat ""

        let source =
            "module Main; struct Pair { A: i32; B: Box[i32]; } "
            + "export func Main(in storage: Allocator): i32 { var keep = List[Pair].Create(1, in: storage) catch { _ => trap, }; "
            + "scratch 256 as temp { var xs = List[Pair].Create(1, in: storage) catch { _ => trap, }; "
            + "xs.AddReserved(Pair { A: 0, B: Box[i32].Create(1, in: storage) catch { _ => trap, } }); "
            + "let t = Box[i32].Create(41, in: storage) catch { _ => trap, }; var hx = xs.AsMutableSpan(); "
            + "let a = match hx.GetMutChecked(0) { .Some(x) => x, .None => trap, }; "
            + writes
            + "a.B = take t; let b = match hx.GetMutChecked(0) { .Some(x) => x, .None => trap, }; "
            + "let n = Pair { A: 0, B: Box[i32].Create(2, in: storage) catch { _ => trap, } }; "
            + "let tb = b.Replace(take n); keep.AddReserved(take tb); } "
            + "let s = keep.AsSpan(); return s[0].B.Get() + 1; }"

        let root = Helpers.tempKernelSourcePackage source
        let exitCode, output, _ = boundedBuild root (TimeSpan.FromSeconds 60.0)

        if written = "temp" then
            Assert.True((exitCode <> 0), output)
            Assert.Contains("SEM329", output)
            Assert.Contains("'temp' goes out of scope here while 'keep", output)
        else
            Assert.True((exitCode = 0), output)

            let executable =
                Directory.GetFiles(Path.Combine(root, "out"), "*.exe") |> Array.exactlyOne

            Assert.Equal(42, Helpers.run executable)
