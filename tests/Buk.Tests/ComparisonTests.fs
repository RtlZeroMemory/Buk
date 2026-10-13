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
    // Links the source-free consumer against the published Kernel and model objects
    // and runs it (the producer sources are already deleted).
    let runSourceFree (consumer: string) (output: string) (model: string) =
        let packages =
            [ "Buk.Std.Kernel", true; model, true ]
            |> List.map (fun (package, direct) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), direct)

        let host = Buk.Project.Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) packages
            |> Helpers.get

        let consumerObject = Path.Combine(output, "source-free.obj")

        let consumerObjects =
            NativeSupport.writeObjects consumerObject compiled.Artifact.Objects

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
                (consumerObjects
                 @ NativeSupport.packageObjects output "Buk.Std.Kernel" extension
                 @ NativeSupport.packageObjects output model extension)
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
        Helpers.run executable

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
    var first = try Box[Key].Create(Key { Value: 42, Ignored: 1 });
    var second = try Box[Key].Create(Key { Value: 42, Ignored: 2 });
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
            [ modelSource; Path.Combine(app, "src", "main.buk") ]
            @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
            File.Delete path
            Assert.False(File.Exists path)

        Assert.Equal(42, runSourceFree consumer output "comparisonmodel")

    // C13 (ERROR-COMPOSE-001): a fieldless struct's derived Eq/Hash/Ord are published and
    // execute from the .bki with the producer's sources deleted.
    [<Fact; Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``fieldless derived Eq Hash and Ord execute with producer source deleted``() =
        let consumer =
            "module Main; import Std.Kernel.{Eq, Hash, HashState, Ord, Ordering}; import Fieldless.Model.{Marker, Same}; export func Main(): i32 { let left = Marker {}; let right = Marker {}; if left != right or left < right or not Same(left, right) { return 1; } _ = left.Hash(HashState.Seed(5)); return match left.Compare(right) { .Equal => 42, .Less => 3, .Greater => 4, }; }"

        let app = Helpers.tempKernelSourcePackage consumer
        let root = Directory.GetParent(app).FullName
        let model = Path.Combine(root, "Model")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        let modelSource = Path.Combine(model, "src", "model.buk")

        File.WriteAllText(
            modelSource,
            "module Fieldless.Model; import Std.Kernel.{Eq, Hash, HashState, Ord, Ordering}; @derive(Eq, Hash, Ord) export struct Marker {} export func Same[T](left: T, right: T): bool requires T: Ord { return left <= right and left >= right; }"
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"fieldlessmodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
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
            [ modelSource; Path.Combine(app, "src", "main.buk") ]
            @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
            File.Delete path

        Assert.Equal(42, runSourceFree consumer output "fieldlessmodel")

    // FR1 S4: a derived union Eq/Ord compares the case tags, then matches one same-case
    // pair, so the generated match arms grow linearly with the case count (one inner match
    // with a right arm per left case gave N*N before).
    [<Fact>]
    member _.``derived union equality and ordering grow linearly with the case count``() =
        let caseCount = 48

        let cases = [ for index in 1..caseCount -> $"C{index}(i32)" ] |> String.concat ", "

        let tree =
            Helpers.parse
                $"module Main; import Std.Kernel.{{Eq, Ord}}; @derive(Eq, Ord) union Wide {{ {cases} }} export func Main(): i32 {{ return 42; }}"

        let expansion = CompilerDerivation.expand tree
        Assert.Empty expansion.Problems

        let rec expressionArms value =
            let own =
                match value with
                | Buk.SourceSyntax.MatchExpression(_, arms, _) -> arms.Length
                | _ -> 0

            own + (Buk.SourceSyntax.SyntaxParts.expression value |> List.sumBy partArms)

        and partArms part =
            match part with
            | Buk.SourceSyntax.SyntaxPart.Expression value -> expressionArms value
            | Buk.SourceSyntax.SyntaxPart.Statement value ->
                Buk.SourceSyntax.SyntaxParts.statement value |> List.sumBy partArms

        let methods = expansion.Tree.Conformances |> List.collect _.Methods
        Assert.Equal(2, methods.Length)

        let arms =
            methods
            |> List.collect _.Body
            |> List.sumBy (fun statement -> Buk.SourceSyntax.SyntaxParts.statement statement |> List.sumBy partArms)

        Assert.True(arms <= 12 * caseCount, $"the derived Eq and Ord of {caseCount} cases have {arms} match arms")

    // FR1 S8: two derived From cases with overlapping payload types are one SEM383 that
    // names both cases (DERIVE-001), not one report from each side of the pair.
    [<Fact>]
    member _.``overlapping derived From cases give one error naming both cases``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; import Std.Kernel.{From}; type Number = i32; @derive(From) union Error { First(i32), Second(Number), Third(bool) } export func Main(): i32 { return 42; }"

        let report: SemanticReportV1 =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let problem =
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "SEM383")
            |> Assert.Single

        Assert.Equal("From derive cases 'First' and 'Second' have overlapping payload types", problem.Message)

    // FR1 E1 (DERIVE-001 "explain output lists the generated conformances"): the api
    // explanation of a library lists a derived conformance like a hand-written one, with
    // its selected member.
    [<Fact; Trait("Category", "Projection")>]
    member _.``explain lists a derived conformance like a hand-written one``() =
        let explained =
            Helpers.tempNamedSourcePackage
                "Buk.Std.Kernel"
                "module Std.Kernel; export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } export struct Manual { Id: i32; } @derive(Eq) export struct Key { Inner: Manual; } conform Manual to Eq { func Equals(self, other: Manual): bool { return self.Id == other.Id; } }"

        let manifest = Path.Combine(explained, "buk.toml")
        File.WriteAllText(manifest, "[package]\nname = \"Buk.Std.Kernel\"\nkind = \"library\"\nroot = \"src\"\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let explanation = Service.semanticExplanation "api" manifest |> Helpers.get
        Assert.True(explanation.Diagnostics.IsEmpty, Service.renderSemanticExplanation false explanation)

        let conformances =
            explanation.Explanations
            |> List.filter (fun explanation -> explanation.Name.StartsWith "conformance ")
            |> List.map _.Name

        Assert.Contains(conformances, fun name -> name.Contains "Key" && name.EndsWith "Eq")
        Assert.Contains(conformances, fun name -> name.Contains "Manual" && name.EndsWith "Eq")

        let derived =
            explanation.Explanations
            |> List.find (fun explanation ->
                explanation.Name.StartsWith "conformance " && explanation.Name.Contains "Key")

        Assert.Contains(
            derived.Truth |> List.collect _.Properties,
            fun (name, value) -> name.Contains "Equals" && value.Contains "Equals"
        )

    [<Fact>]
    member _.``vacuous derive selectors get one diagnostic each and a selector-removal fix``() =
        let check source =
            let root = Helpers.tempKernelSourcePackage source

            let report: SemanticReportV1 =
                Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

            File.ReadAllText(Path.Combine(root, "src", "main.buk")), report

        let repair (source: string) (fixes: SemanticFixV1 list) =
            let fix = fixes |> List.filter (fun fix -> fix.Id = "CAN014") |> Assert.Single

            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        // D15: every selector on a zero-case union is vacuous; the fix removes the attribute.
        let zeroCase =
            "module Main; import Std.Kernel.{Eq, From, Hash, Ord}; @derive(Eq, Hash, Ord, From) union Nothing {} export func Main(): i32 { return 42; }"

        let zeroCase, report = check zeroCase

        Assert.Equal(
            4,
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "SEM382")
            |> List.length
        )

        let repaired = repair zeroCase report.Fixes
        Assert.DoesNotContain("@derive", repaired)
        Assert.Contains("union Nothing {}", repaired)

        Assert.Empty(
            (snd (check repaired)).Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id.StartsWith "SEM")
        )

        // EC1: a mixed list keeps every meaningful selector and removes only From.
        let mixed =
            "module Main; import Std.Kernel.{Eq, From}; @derive(Eq, From) union Tags { First, Second(i32, bool) } export func Main(): i32 { return 42; }"

        let mixed, report = check mixed

        Assert.Single(report.Diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM382"))
        |> ignore

        let repaired = repair mixed report.Fixes
        Assert.Contains("@derive(Eq) union Tags", repaired)

        Assert.Empty(
            (snd (check repaired)).Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id.StartsWith "SEM")
        )

        // An eligible generic producer is not vacuous, whatever an instance later supplies.
        let generic =
            "module Main; import Std.Kernel.{From}; @derive(From) union Wrap[T] { Value(T) } export func Main(): i32 { return 42; }"

        Assert.Empty(
            (snd (check generic)).Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id.StartsWith "SEM")
        )

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``published Kernel Box and List comparisons execute with all sources deleted``() =
        // D17 (Kernel placement amendment): the consumer reaches the published
        // Box/List Eq/Hash/Ord conformances only through Buk.Std.Kernel's bundle.
        let consumer =
            """module Main;
import Std.Kernel.{Eq, Hash, HashState, Ord, Ordering};

@derive(Ord)
enum Tag { First, Second, Third }

// Non-Copy element: comparison must observe through Look, never copy or consume.
@move_only @derive(Eq, Ord)
struct Key { Tag: Tag; }

func HashOf[T](value: T, seed: u32): HashState requires T: Hash
{
    return value.Hash(HashState.Seed(seed));
}

func Keys(tags: [Tag; 3], count: usize, capacity: usize, in storage: Allocator): List[Key] fails AllocError
{
    var keys = try List[Key].Create(capacity);
    var index: usize = 0;
    while index < count
    {
        try keys.Reserve(1);
        keys.AddReserved(Key { Tag: tags[index] });
        index = index + 1;
    }
    return take keys;
}

func Run(in storage: Allocator): i32 fails AllocError
{
    let abc = [Tag.First, Tag.Second, Tag.Third];
    let abb = [Tag.First, Tag.Second, Tag.Second];
    // Same contents in independent allocations with different capacities.
    let left = try Keys(abc, 3, 3);
    let same = try Keys(abc, 3, 64);
    let lower = try Keys(abb, 3, 3);
    let prefix = try Keys(abc, 2, 8);
    let empty = try Keys(abc, 0, 0);
    if left != same { return 1; }
    if left == lower or not (lower < left) { return 2; }
    if not (prefix < left) or not (empty < prefix) or empty != try Keys(abb, 0, 16) { return 3; }
    if left.Compare(same) != Ordering.Equal or left.Compare(prefix) != Ordering.Greater { return 4; }
    // The owners stay usable after every comparison.
    if left.Count() != 3 or same.Count() != 3 { return 5; }

    let boxed = try Box[Key].Create(Key { Tag: Tag.Second });
    let boxedSame = try Box[Key].Create(Key { Tag: Tag.Second });
    let boxedHigher = try Box[Key].Create(Key { Tag: Tag.Third });
    if boxed != boxedSame or not (boxed < boxedHigher) { return 6; }
    if boxed.Get().Tag != Tag.Second { return 7; }

    var tags = try List[Tag].Create(2);
    tags.AddReserved(Tag.First);
    tags.AddReserved(Tag.Third);
    let listHash = HashOf(tags, 7);

    // Copy elements read by value through the same generic Look path.
    var small = try List[i32].Create(4);
    var large = try List[i32].Create(32);
    var index: i32 = 0;
    while index < 3
    {
        try small.Reserve(1);
        small.AddReserved(index * 10);
        try large.Reserve(1);
        large.AddReserved(index * 10);
        index = index + 1;
    }
    if small != large { return 8; }
    try large.Reserve(1);
    large.AddReserved(5);
    if not (small < large) or small == large { return 9; }
    var other = try List[i32].Create(3);
    try other.Reserve(1);
    other.AddReserved(0);
    try other.Reserve(1);
    other.AddReserved(11);
    // [0, 10, 20] < [0, 11]: the second element decides before the length.
    if not (small < other) { return 10; }

    let boxHash = (try Box[Tag].Create(Tag.Second)).Hash(HashState.Seed(7));
    return 42;
}

export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
}
"""

        let app = Helpers.tempKernelSourcePackage consumer
        let root = Directory.GetParent(app).FullName
        let manifest = Path.Combine(app, "buk.toml")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in
            Path.Combine(app, "src", "main.buk")
            :: Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
            File.Delete path
            Assert.False(File.Exists path)

        let packages =
            [ StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let host = Buk.Project.Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) packages
            |> Helpers.get

        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let consumerObject = Path.Combine(output, "containers-source-free" + extension)

        let consumerObjects =
            NativeSupport.writeObjects consumerObject compiled.Artifact.Objects

        let executable = Path.Combine(output, "containers-source-free.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                host
                (Helpers.nativeLinker ())
                (consumerObjects @ NativeSupport.packageObjects output "Buk.Std.Kernel" extension)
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

    // RECURSIVE-STORAGE-001 evidence item 3: recursive storage and the Kernel's derived
    // Option/Result comparisons work from published interfaces with the producer's sources
    // deleted.
    // - generic-producer: the producer's derived Eq, Hash and Ord Chain[T] is instantiated at
    //   the producer's Tag, compared, hashed to completion (hash values wait for HASH-001) and
    //   reclaimed by the consumer.
    // - two-package-crossing: Nodes the producer builds are compared and reclaimed by the
    //   consumer, and a Node the consumer builds is consumed and reclaimed by the producer.
    // - consumer-obligation: a consumer's own Tree[Handle] over an imported template is SEM150
    //   at the consumer's syntax.
    // - option-result: Option[i32], Option[Key] (the producer's derived Key) and
    //   Result[i32, bool] compare through the Kernel's derived conformances, directly and
    //   through an imported generic Ord function.
    // The balanced deep oracle stays in RuntimeCancellationTests, in source (amendment).
    [<Theory;
      Trait("Category", "Projection");
      Trait("Category", "Native");
      InlineData("generic-producer");
      InlineData("two-package-crossing");
      InlineData("consumer-obligation");
      InlineData("option-result")>]
    member _.``recursive storage and derived Option comparisons work with producer source deleted``(case: string) =
        let modelSource, consumer =
            match case with
            | "generic-producer" ->
                "module Recursive.Model; import Std.Kernel.{Eq, Hash, HashState, Ord, Ordering}; @derive(Ord) export enum Tag { A, B } @derive(Eq, Hash, Ord) export union Chain[T] { End, Cons(T, Box[Chain[T]]) } export func Pair[T](first: T, second: T, in storage: Allocator): Chain[T] requires T: Copy { let end = Box[Chain[T]].Create(.End) catch { _ => trap, }; let tail = Box[Chain[T]].Create(.Cons(second, take end)) catch { _ => trap, }; return .Cons(first, take tail); }",
                "module Main; import Std.Kernel.{Eq, Hash, HashState, Ord, Ordering}; import Recursive.Model.{Chain, Pair, Tag}; export func Main(in storage: Allocator): i32 { let low = Pair(Tag.A, Tag.B); let same = Pair(Tag.A, Tag.B); let high = Pair(Tag.B, Tag.A); let end = Box[Chain[Tag]].Create(.End) catch { _ => trap, }; let short: Chain[Tag] = .Cons(Tag.A, take end); if low != same or not (low < high) or low == high or not (short < low) { return 1; } _ = low.Hash(HashState.Seed(7)); _ = high.Hash(HashState.Seed(7)); return match high.Compare(low) { .Greater => 42, _ => 2, }; }"
            | "two-package-crossing" ->
                "module Recursive.Model; import Std.Kernel.{Eq, Ord, Ordering}; @derive(Eq, Ord) export struct Node { Value: i32; Next: Option[Box[Node]]; } export func Build(count: i32, in storage: Allocator): Option[Box[Node]] { var head: Option[Box[Node]] = .None; var i = 0; while i < count { let node = Box[Node].Create(Node { Value: i, Next: take head }) catch { _ => trap, }; head = .Some(take node); i = i + 1; } return head; } func Sum(node: Node): i32 { if node.Next is .Some(next) { return node.Value + Sum(next.Get()); } return node.Value; } export func Total(take node: Node): i32 { return Sum(node); }",
                "module Main; import Std.Kernel.{Eq, Ord, Ordering}; import Recursive.Model.{Node, Build, Total}; export func Main(in storage: Allocator): i32 { let left = Node { Value: 7, Next: Build(100) }; let same = Node { Value: 7, Next: Build(100) }; let longer = Node { Value: 7, Next: Build(101) }; if left != same or not (left < longer) { return 1; } var local: Option[Box[Node]] = Build(3); local = Build(1000); var head: Option[Box[Node]] = .None; var i = 0; while i < 50 { let node = Box[Node].Create(Node { Value: 1, Next: take head }) catch { _ => trap, }; head = .Some(take node); i = i + 1; } if Total(Node { Value: 1, Next: take head }) != 51 { return 2; } return 42; }"
            | "consumer-obligation" ->
                "module Recursive.Model; export union Tree[T] { Leaf(T), Branch(Box[Tree[T]]) }",
                "module Main; import Recursive.Model.{Tree}; @must_drop struct Handle { Id: i32; @cleanup func Close(take self) { return; } } func Plant(take tree: Tree[Handle]): i32 { return 0; } export func Main(): i32 { return 42; }"
            | "option-result" ->
                "module Recursive.Model; import Std.Kernel.{Eq, Ord, Ordering}; @derive(Eq, Ord) export struct Key { Id: i32; } export func Smaller[T](left: T, right: T): bool requires T: Ord { return match left.Compare(right) { .Less => true, _ => false, }; }",
                "module Main; import Std.Kernel.{Eq, Ord, Ordering}; import Recursive.Model.{Key, Smaller}; export func Main(): i32 { let none: Option[i32] = .None; let one: Option[i32] = .Some(1); let ok: Result[i32, bool] = .Ok(5); let err: Result[i32, bool] = .Err(false); if not Smaller(none, one) or Smaller(one, none) or not Smaller(ok, err) { return 1; } if one != Option[i32].Some(1) or not (ok < err) { return 2; } let noKey: Option[Key] = .None; let small: Option[Key] = .Some(Key { Id: 1 }); let big: Option[Key] = .Some(Key { Id: 2 }); if not Smaller(noKey, small) or not Smaller(small, big) or not (small < big) or small == big or small != Option[Key].Some(Key { Id: 1 }) { return 3; } return 42; }"
            | other -> failwithf "unknown source-free case %s" other

        let app = Helpers.tempKernelSourcePackage consumer
        let root = Directory.GetParent(app).FullName
        let model = Path.Combine(root, "Model")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        let modelPath = Path.Combine(model, "src", "model.buk")
        File.WriteAllText(modelPath, modelSource)

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"recursivemodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(app, "buk.toml")
        File.AppendAllText(manifest, "model = { path = \"../Model\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")

        if case = "consumer-obligation" then
            // Publish the producer alone, then compile the consumer source-free against it.
            let consumerSource = Path.Combine(app, "src", "main.buk")

            File.WriteAllText(
                consumerSource,
                "module Main; import Recursive.Model.{Tree}; export func Main(): i32 { return 42; }"
            )

            let artifact = Service.build manifest output |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            for path in
                [ modelPath; consumerSource ]
                @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
                File.Delete path

            let packages =
                [ "Buk.Std.Kernel"; "recursivemodel" ]
                |> List.map (fun package ->
                    StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), true)

            let host = Buk.Project.Target.admittedHost () |> Helpers.get

            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes consumer)
                    packages
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                let reported =
                    diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM150")

                // Exactly one report, at the consumer's `Tree[Handle]`, never at the producer's
                // template declaration (whose synthetic origin has no consumer range).
                let request = consumer.IndexOf("Tree[Handle]", StringComparison.Ordinal)

                Assert.Equal<int option list>(
                    [ Some request ],
                    reported |> List.map (fun value -> value.Range |> Option.map _.Start)
                )
            | other ->
                failwithf "a consumer's obligation-carrying recursive application was admitted source-free: %A" other
        else
            let artifact = Service.build manifest output |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            for path in
                [ modelPath; Path.Combine(app, "src", "main.buk") ]
                @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
                File.Delete path

            Assert.Equal(42, runSourceFree consumer output "recursivemodel")
