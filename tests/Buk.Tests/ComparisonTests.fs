namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics")>]
type ComparisonTests() =
    let declarations =
        """module Main;
import Std.Kernel.{Eq, Ord, Ordering};
struct Key
{
    Value: i32;
    Ignored: i32;
    func Equals(self, other: Key): bool { return self.Value == other.Value; }
    func Compare(self, other: Key): Ordering
    {
        if self.Value < other.Value { return Ordering.Less; }
        if self.Value > other.Value { return Ordering.Greater; }
        return Ordering.Equal;
    }
}
conform Key to Eq;
conform Key to Ord;
"""

    let build source =
        let root = Helpers.tempKernelSourcePackage source
        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    [<Fact; Trait("Category", "Native")>]
    member _.``nominal comparisons use canonical Eq and Ord``() =
        let artifact =
            build (
                declarations
                + """export func Main(): i32
{
    let first = Key { Value: 41, Ignored: 1 };
    let same = Key { Value: 41, Ignored: 2 };
    let last = Key { Value: 42, Ignored: 1 };
    if not (first == same) or first != same { return 1; }
    if first == last or not (first != last) { return 2; }
    if not (first < last) or first > last { return 3; }
    if not (last > first) or last < first { return 4; }
    if not (first <= same) or not (first >= same) { return 5; }
    if last <= first or first >= last { return 6; }
    return 42;
}
"""
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``generic nominal comparisons preserve Look ownership``(moveOnly: bool) =
        let declarations =
            if moveOnly then
                declarations.Replace("struct Key", "@move_only struct Key")
            else
                declarations

        let artifact =
            build (
                declarations
                + """
func Same[T](left: T, right: T): bool requires T: Eq { return left == right; }
func Ordered[T](left: T, right: T): bool requires T: Ord { return left < right or left == right; }
func Both[T](left: T, right: T): bool requires T: Eq, T: Ord { return left == right and left <= right; }
export func Main(): i32
{
    let first = Key { Value: 42, Ignored: 1 };
    let second = Key { Value: 42, Ignored: 2 };
    if not Same(first, second) or not Ordered(first, second) or not Both(first, second) { return 1; }
    return first.Value;
}
"""
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``nominal comparison operands execute once in source order``() =
        let artifact =
            build (
                declarations
                + """
func Mark(change calls: i32): Key { calls = calls + 1; return Key { Value: calls, Ignored: 0 }; }
export func Main(): i32
{
    var calls = 0;
    if not (Mark(change calls) < Mark(change calls)) { return 1; }
    if calls != 2 { return 2; }
    if Mark(change calls) == Mark(change calls) { return 3; }
    if calls != 4 { return 4; }
    return 42;
}
"""
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``nominal comparisons observe Copy views``() =
        let artifact =
            build (
                declarations
                + """
func Run(in storage: Allocator): i32 fails AllocError
{
    var first = Box[Key].Create(Key { Value: 42, Ignored: 1 });
    var second = Box[Key].Create(Key { Value: 42, Ignored: 2 });
    if first.Get() == second.Get() and first.Get() <= second.Get() { return 42; }
    return 1;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }
"""
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(true, "==", 1)>]
    [<InlineData(false, "==", 2)>]
    [<InlineData(true, "<", 1)>]
    [<InlineData(false, "<", 2)>]
    member _.``nominal comparison operands stop at typed failure``
        (failFirst: bool, operation: string, expectedCalls: int)
        =
        let failFirst = if failFirst then "true" else "false"

        let artifact =
            build (
                declarations
                + $"union Error {{ Bad }} func Read(change calls: i32, stop: bool): Key fails Error {{ calls = calls + 1; if stop {{ fail Error.Bad; }} return Key {{ Value: calls, Ignored: 0 }}; }} export func Main(): i32 {{ var calls = 0; let result = (Read(change calls, {failFirst}) {operation} Read(change calls, true)) catch {{ .Bad => false, }}; if result or calls != {expectedCalls} {{ return 1; }} return 42; }}"
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``nullary cases use only the contextual sum type``() =
        let artifact =
            build
                "module Main; import Std.Kernel.{Ordering}; union Maybe { None, Some(i32) } func Equal(): Ordering { return .Equal; } func Empty(): Maybe { return .None; } export func Main(): i32 { let order: Ordering = .Equal; if order is .Equal and Equal() is .Equal and Empty() is .None { return 42; } return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Boolean ordering uses false before true``() =
        let artifact =
            build
                "module Main; export func Main(): i32 { if not (false < true) or not (true > false) { return 1; } if false > true or true < false { return 2; } if not (false <= false) or not (true >= true) { return 3; } if true <= false or false >= true { return 4; } return 42; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let value = .Equal;", "SEM055")>]
    [<InlineData("let value: Ordering = .Missing;", "SEM056")>]
    [<InlineData("let value: Maybe = .Some;", "SEM060")>]
    [<InlineData("let value: i32 = .Equal;", "SEM055")>]
    [<InlineData("let value: Ordering = .;", "SYN020")>]
    [<InlineData("let value: Ordering = match .Equal { .Equal => .Less, _ => .Greater, };", "SEM055")>]
    [<InlineData("let value: Ordering = .Equal.Missing;", "SEM055")>]
    member _.``nullary cases reject missing context and malformed cases``(body: string, diagnosticId: string) =
        match
            Helpers.bind
                $"module Main; enum Ordering {{ Less, Equal, Greater }} union Maybe {{ None, Some(i32) }} export func Main(): i32 {{ {body} return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
        | Ok _ -> failwith "invalid nullary case was accepted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("==")>]
    [<InlineData("<")>]
    member _.``comparison rejects inherent methods without nominal conformance``(operation: string) =
        let source =
            declarations.Replace("conform Key to Eq;", "").Replace("conform Key to Ord;", "")

        match
            build (
                source
                + $"export func Main(): i32 {{ let first = Key {{ Value: 1, Ignored: 0 }}; if first {operation} first {{ return 42; }} return 0; }}"
            )
        with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM105")
        | result -> failwithf "expected missing nominal comparison evidence, got %A" result

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("i32", "41", "42")>]
    [<InlineData("i64", "41", "42")>]
    [<InlineData("u8", "41", "42")>]
    [<InlineData("u16", "41", "42")>]
    [<InlineData("u32", "41", "42")>]
    [<InlineData("usize", "41", "42")>]
    [<InlineData("bool", "false", "true")>]
    member _.``admitted primitives satisfy canonical comparison constraints``
        (typeName: string, first: string, second: string)
        =
        let artifact =
            build
                $"module Main; import Std.Kernel.{{Eq, Ord}}; func Same[T](left: T, right: T): bool requires T: Eq {{ return left == right; }} func Before[T](left: T, right: T): bool requires T: Ord {{ return left < right; }} export func Main(): i32 {{ let first: {typeName} = {first}; let second: {typeName} = {second}; if Same(first, first) and not Same(first, second) and Before(first, second) {{ return 42; }} return 0; }}"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("opaque Hidden: Key; func Same(left: Hidden, right: Hidden): bool { return left == right; }")>]
    [<InlineData("interface A requires Self: B { } interface B requires Self: A { } func Same[T](left: T, right: T): bool requires T: A { return left == right; }")>]
    member _.``comparison rejects unproven opaque and cyclic prerequisite evidence``(extra: string) =
        match build (declarations + extra + "export func Main(): i32 { return 42; }") with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM105")
        | result -> failwithf "unproven comparison evidence escaped rejection: %A" result

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``canonical Ord requires the nominal Eq conformance``() =
        match
            build (
                declarations.Replace("conform Key to Eq;", "")
                + "export func Main(): i32 { return 42; }"
            )
        with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM187")
        | result -> failwithf "Ord omitted its nominal Eq prerequisite: %A" result

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Eq { func Equals(self, other: Self): bool; }", "conform Key to Eq;", "==")>]
    [<InlineData("interface Ord { func Compare(self, other: Self): i32; }", "conform Key to Ord;", "<")>]
    member _.``same named interfaces cannot authorize comparison``
        (contract: string, conformance: string, operation: string)
        =
        match
            Helpers.bind
                $"module Main; {contract} struct Key {{ Value: i32; func Equals(self, other: Key): bool {{ return true; }} func Compare(self, other: Key): i32 {{ return 0; }} }} {conformance} export func Main(): i32 {{ let value = Key {{ Value: 42 }}; if value {operation} value {{ return 42; }} return 0; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM105")
        | Ok _ -> failwith "unrelated interface authorized a nominal operator"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("export interface Eq { func Equals(self, other: Self): bool; }", "==")>]
    [<InlineData("export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } export interface Ord { func Compare(self, other: Self): Ordering [pure, noalloc]; }",
                 "<")>]
    member _.``comparison rejects malformed canonical protocol contracts``(contract: string, operation: string) =
        let context = Helpers.semanticContext ()

        let conformance =
            if operation = "==" then
                "conform Key to Eq;"
            else
                "conform Key to Eq; conform Key to Ord;"

        match
            Helpers.bindKernelFixture
                context
                $"module Main; export enum Ordering {{ Less, Equal, Greater }} {contract} struct Key {{ Value: i32; func Equals(self, other: Key): bool {{ return true; }} func Compare(self, other: Key): Ordering {{ return Ordering.Equal; }} }} {conformance} export func Main(): i32 {{ let value = Key {{ Value: 42 }}; if value {operation} value {{ return 42; }} return 0; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM013")
        | Ok _ -> failwith "malformed canonical protocol authorized comparison"

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``nominal comparison contracts execute with producer source deleted``() =
        let consumer =
            "module Main; import Std.Kernel.{Eq, Ord, Ordering}; import Comparison.Model.{Key, Same, Ordered}; export func Main(): i32 { let first = Key { Value: 42, Ignored: 1 }; let second = Key { Value: 42, Ignored: 2 }; if not Same(first, second) or not Ordered(first, second) or not Same(42, 42) or not Ordered(42, 42) { return 1; } if first != second or first > second { return 2; } return first.Value; }"

        let app = Helpers.tempKernelSourcePackage consumer
        let root = Directory.GetParent(app).FullName
        let model = Path.Combine(root, "Model")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        let modelSource = Path.Combine(model, "src", "model.buk")

        File.WriteAllText(
            modelSource,
            declarations.Replace("module Main;", "module Comparison.Model;").Replace("struct Key", "export struct Key")
            + "export func Same[T](left: T, right: T): bool requires T: Eq { return left == right; } export func Ordered[T](left: T, right: T): bool requires T: Ord { return left <= right and left == right; }"
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"comparisonmodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(app, "buk.toml")
        File.AppendAllText(manifest, "model = { path = \"../Model\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in
            [ modelSource
              Path.Combine(root, "Std.Kernel", "src", "kernel.buk")
              Path.Combine(app, "src", "main.buk") ] do
            File.Delete path
            Assert.False(File.Exists path)

        let packages =
            [ "Buk.Std.Kernel", [ "Eq"; "Ord"; "Ordering" ]
              "comparisonmodel", [ "Key"; "Same"; "Ordered" ] ]
            |> List.map (fun (package, names) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let host = Buk.Project.Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) packages
            |> Helpers.get

        let consumerObject = Path.Combine(output, "source-free.obj")
        File.WriteAllBytes(consumerObject, compiled.Artifact.ObjectBytes)
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"

        let linker =
            Helpers.executableOnPath (
                if OperatingSystem.IsWindows() then
                    "lld-link.exe"
                else
                    "clang"
            )

        let executable = Path.Combine(output, "source-free.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                host
                linker
                [ consumerObject
                  Path.Combine(output, "Buk.Std.Kernel" + extension)
                  Path.Combine(output, "comparisonmodel" + extension) ]
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        let start =
            ProcessStartInfo(
                plan.LinkerPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        plan.Arguments |> List.iter start.ArgumentList.Add
        use link = Process.Start start
        link.WaitForExit()
        Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())
        Assert.Equal(42, Helpers.run executable)
