// What this file is:
// Native-domain executable Buk tests. `NativeCallableTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs plus published consumers.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories. Class-level Slice traits select product filters without replacing Category traits.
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

module private TypedEdgeCounter =
    let declarations =
        """export extern unsafe func Record(kind: i32, id: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func Read(kind: i32, id: i32): i32 [noalloc, no_panic, no_trap];
func Mark(kind: i32, id: i32) [noalloc, no_panic, no_trap] { unsafe "test records an observable event" { Record(kind, id); } }
func Count(kind: i32, id: i32): i32 [noalloc, no_panic, no_trap] { unsafe "test reads observable events" { return Read(kind, id); } }
"""

    let native =
        "static int events[4][8]; void Record(int kind,int id) { if (kind<0 || kind>=4 || id<0 || id>=8) __builtin_trap(); ++events[kind][id]; } int Read(int kind,int id) { return events[kind][id]; }"

    let run name imports source =
        RuntimeSupport.buildAndRunThreadWithNative
            name
            ("@link(test) module Main;" + imports + declarations + source)
            native
            (RuntimeSupport.expectExit 42)

[<Trait("Slice", "native")>]
type NativeCallableTests() =

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Callable");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``independent packages keep callable bodies adapters and cleanup local``(sourceFree: bool) =
        // Identical declaration order deliberately overlaps package-local IDs and helper
        // ordinals. Different body values and cleanup markers expose wrong dispatch.
        let owner moduleName answer =
            $"""module {moduleName};
enum E {{ Bad }}
@must_drop struct Resource {{
    Count: MutPtr[i32];
    Trace: MutPtr[i32];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{
        unsafe "the caller keeps two initialized counter cells live until Run returns" {{
            if self.Count.Read() == 0 {{ self.Count.Write(1); }} else {{ self.Count.Write(2); }}
            self.Trace.Write({answer});
        }}
    }}
}}
func Plain(): i32 [noalloc, no_panic, no_trap] {{ return {answer + 100}; }}
export func Function{moduleName}(): noalloc no_panic no_trap func(): i32 {{ return Plain; }}
func Consume(take value: Resource): i32 [noalloc, no_panic, no_trap] {{ value.Close(); return {answer}; }}
func RunOwner(count: MutPtr[i32], trace: MutPtr[i32], mode: i32): i32 fails E {{
    use resource = Resource {{ Count: count, Trace: trace }};
    use action: scoped must_drop noalloc no_panic no_trap func take(): i32 = || Consume(take resource);
    if mode == 0 {{ return action(); }}
    if mode == 2 {{ fail .Bad; }}
    return {answer};
}}
export unsafe func Run{moduleName}(count: MutPtr[i32], trace: MutPtr[i32], mode: i32): i32 {{
    let adapted: noalloc no_panic no_trap func(): i32 = Plain;
    let literal: scoped func(): i32 = || {answer};
    let result = RunOwner(count, trace, mode) catch {{ .Bad => {answer}, }};
    if adapted() != {answer + 100} or literal() != {answer} {{ return 0; }}
    return result;
}}
"""

        let consumer =
            (owner "Main" 14)
                .Replace(
                    "module Main;",
                    "module Main;\nimport Left.{RunLeft,FunctionLeft};\nimport Right.{RunRight,FunctionRight};"
                )
            + """
func Exercise(mode: i32): i32 {
    let leftFunction = FunctionLeft();
    let rightFunction = FunctionRight();
    let localFunction = FunctionMain();
    if leftFunction() != 111 or rightFunction() != 117 or localFunction() != 114 { return 7; }
    var left = [0,0];
    var right = [0,0];
    var local = [0,0];
    unsafe "each owner receives its own two live initialized counter cells" {
        let lp = left.AsMutableSpan().AsPointer();
        let rp = right.AsMutableSpan().AsPointer();
        let cp = local.AsMutableSpan().AsPointer();
        let a = RunLeft(lp, lp.Offset(1), mode);
        let b = RunRight(rp, rp.Offset(1), mode);
        let c = RunMain(cp, cp.Offset(1), mode);
        if a != 11 or b != 17 or c != 14 { return 1; }
        if left[0] != 1 or left[1] != 11 { return 2; }
        if right[0] != 1 or right[1] != 17 { return 3; }
        if local[0] != 1 or local[1] != 14 { return 4; }
        return a + b + c;
    }
}
export func Main(): i32 {
    // Invoke, abandon on return, and abandon on typed failure all discharge once.
    if Exercise(0) != 42 { return 5; }
    if Exercise(1) != 42 { return 6; }
    return Exercise(2);
}
"""

        let root = Helpers.tempSourcePackage consumer

        let libraries =
            [ for name, answer in [ "Left", 11; "Right", 17 ] do
                  let directory = Path.Combine(root, name)
                  Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore
                  let source = Path.Combine(directory, "src", "owner.buk")
                  File.WriteAllText(source, owner name answer)

                  File.WriteAllText(
                      Path.Combine(directory, "buk.toml"),
                      $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"src\"\n"
                  )

                  yield name, source ]

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nleft = { path = \"Left\" }\nright = { path = \"Right\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        if sourceFree then
            for _, source in libraries do
                File.Delete source
                Assert.False(File.Exists source)

            File.Delete(Path.Combine(root, "src", "main.buk"))

            let bundles =
                libraries
                |> List.map (fun (name, _) ->
                    StableKey.create name |> Helpers.get, Path.Combine(output, name + ".bki"), true)

            let compiled =
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes consumer)
                    bundles
                |> Helpers.get

            let imported = (Pipeline.value compiled.Mir).ImportedFunctions
            Assert.Equal(4, imported.Length)
            Assert.Equal(4, imported |> List.map _.LinkName |> List.distinct |> List.length)

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.Objects
                    []
                    (Path.Combine(root, "source-free"))

            Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free generic callable results keep borrowed capture backing``() =
        let consumer =
            "module Main; import Callable.Result.{Call,Id,Observe}; func Read(s: Span[i32]): i32 { unsafe \"test spans are nonempty\" { return s.AsPointer().Read(); } } export func Main(): i32 { var bytes = [11,31]; let answer = Id(Call(|| bytes.AsSpan())); let first = Read(answer); let second = Read(Id(Call(|| bytes.AsSpan()))); let observed = Observe(|| bytes.AsSpan()); bytes[0] = 42; if first != 11 or second != 11 or observed != 11 { return 1; } return bytes[0]; }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "callable")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "result.buk")

        File.WriteAllText(
            librarySource,
            "module Callable.Result; export func Call[T](f: scoped func(): T): T { return f(); } export func Id(s: Span[i32]): Span[i32] { return s; } export func Observe(f: scoped func(): Span[i32]): i32 { let s = f(); unsafe \"the caller supplies a nonempty test span\" { return s.AsPointer().Read(); } }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"callableresult\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\ncallable = { path = \"callable\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "callableresult" |> Helpers.get, Path.Combine(output, "callableresult.bki"), true ]

        let compile source =
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source: string))
                bundle

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflict =
            consumer.Replace("let first = Read(answer)", "bytes[0] = 7; let first = Read(answer)")

        match compile conflict with
        | Error(ConsumerDiagnostics diagnostics) -> Assert.Equal("SEM202", (Assert.Single diagnostics).Id)
        | other -> failwithf "expected live backing mutation rejection, got %A" other


    // A36: a generic function instance's closure environment is the instance's own, in a build and
    // in the test pipeline alike: both lower HIR through ConsumerBinding.lowerHir, whose completion
    // gives each application its own environment (a bare Hir.lower left the template's and MIR079
    // rejected the instance).
    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``a generic instance's closure environment agrees between a build and the test pipeline``() =
        let source =
            "module Main; func Drop(take w: func take(): i32): i32 { return 0; } func Hold[T](take t: T): i32 { return Drop([take t] || 1); } export func Main(): i32 { return Hold[i32](1) + 42; }"

        Helpers.codegenReadySource source |> ignore
        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``transferred callable captures preserve backing and cleanup once``() =
        TypedEdgeCounter.run
            "callable-result-backing-transfer"
            ""
            """
@must_drop struct Resource {
    Id: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { Mark(0, self.Id); }
}
func Consume(take value: Resource) [noalloc, no_panic, no_trap] { value.Close(); }
func Call[T](take f: scoped must_drop noalloc no_panic no_trap func take(): T): T { return f(); }
func Id(value: i32): i32 { return value; }
func ReadSpan(s: Span[i32]): i32 { unsafe "test result points to the nonempty caller array" { return s.AsPointer().Read(); } }
func Run(): i32 {
    var bytes = [11,31];
    let span = bytes.AsSpan();
    use resource = Resource { Id: 1 };
    if Count(0,1) != 0 { return 1; }
    let actual = Id(Call(take [take resource, take span] || { let value = ReadSpan(span); Consume(take resource); return value; }));
    if actual != 11 or Count(0,1) != 1 { return 2; }
    bytes[0] = 42;
    if Count(0,1) != 1 or bytes[1] != 31 { return 3; }
    return bytes[0];
}
export func Main(): i32 {
    let actual = Run();
    if Count(0,1) != 1 { return 4; }
    return actual;
}
"""

    [<Theory;
      InlineData("fail .Bad");
      InlineData("{ fail .Bad; }");
      InlineData("fail E.Bad");
      InlineData("{ fail E.Bad; }");
      InlineData("{ let inner: func(): i32 = || 0; return try Failing(); }");
      InlineData("try With(|| fail .Bad)");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``callback failure context is local beneath an outer catch``(body: string) =
        let source =
            $"module Main; union E {{ Bad }} func Failing(): i32 fails E {{ fail .Bad; }} func With(func action(): i32 fails E): i32 fails E {{ return try action(); }} export func Main(): i32 {{ return With(|| {body}) catch {{ .Bad => 42, }}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false, false, false);
      InlineData(false, true, false);
      InlineData(true, false, false);
      InlineData(true, true, false);
      InlineData(false, false, true);
      InlineData(true, true, true);
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``generic callback failure slots infer native errors before conversion``
        (wrapped: bool, block: bool, explicit: bool)
        =
        let expectedFailure = if wrapped then "Wrapped[E]" else "E"
        let nativeFailure = if wrapped then "Wrapped[i32]" else "i32"
        let failure = if wrapped then "Wrapped[i32].Error(42)" else "42"

        let recovery =
            if wrapped then
                ".Error(value) => value"
            else
                "value => value"

        let body =
            if block then
                "{ return try Failing(); }"
            else
                "try Failing()"

        let arguments = if explicit then "[i32]" else ""

        let source =
            $"module Main; union Wrapped[E] {{ Error(E) }} func Failing(): i32 fails {nativeFailure} {{ fail {failure}; }} func With[E](func action(): i32 fails {expectedFailure}): i32 fails {expectedFailure} {{ return try action(); }} export func Main(): i32 {{ return With{arguments}(|| {body}) catch {{ {recovery}, }}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("func With(value: i32, func action(i32): i32): i32 { return action(value); } export func Main(): i32 { let value = 1; let result = With(21, |value| { return With(value, |value| { return value + 21; }); }); if value != 1 { return 0; } return result; }");
      InlineData("func Dispatch(func take action(): i32 fails i32): i32 fails i32 { return try action(); } func Compose[T](value: T, func take action(T): i32 fails i32): i32 fails i32 { return try Dispatch(|| { return try action(value); }); } export func Main(): i32 { return Compose(42, |value| { return value; }) catch { error => error, }; }");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``block callbacks compose nested parameters and generic Take callables``(declarations: string) =
        let root = Helpers.tempSourcePackage ("module Main; " + declarations)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("return 21;");
      InlineData("try Fail(); return 0;");
      InlineData("let value = Fail() catch { error => error, }; return value;");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``block callbacks isolate outer Take owners on return and failure``(body: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take owner: Resource): i32 {{ let value = owner.Value; owner.Close(); return value; }} func Fail(): i32 fails i32 {{ fail 21; }} func With(func action(): i32 fails i32): i32 fails i32 {{ return try action(); }} func Run(take owner: Resource): i32 {{ use saved = take owner; let result = With(|| {{ {body} }}) catch {{ error => error, }}; return Consume(take saved) + result; }} export func Main(): i32 {{ use owner = Resource {{ Value: 21 }}; return Run(take owner); }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("var local = 20; while local < 22 { local = local + 1; } value = local; return value + 20;", 22);
      InlineData("defer { value = 42; } return 42;", 42);
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``block callbacks infer statement and defer authority``(body: string, changed: int) =
        let source =
            $"module Main; func Apply(func change action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ var value = 0; let result = Apply(|| {{ {body} }}); if value == {changed} {{ return result; }} return 0; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``scoped closure composition traverses callable invocation arguments``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; type Work = scoped func(): i32; type Runner = scoped func(Work): i32; func Value(): i32 { return 42; } func Apply(action: Work): i32 { return action(); } func Compose(action: Work, dispatch: Runner): i32 { return dispatch(|| action()); } export func Main(): i32 { return Compose(Value, Apply); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Callable");
      Trait("Category", "BorrowCore");
      Trait("Category", "Native")>]
    member _.``outer Change respects a live callable loan``(loan: bool) =
        let calls =
            if loan then
                "let result = Run(change action); return result + relay() - 42;"
            else
                "let first = relay(); let result = Run(change action); return first + result - 42;"

        let source =
            $"module Main; type Action = scoped func change(): i32; func Run(change action: Action): i32 {{ return action(); }} export func Main(): i32 {{ var state = 0; var action: Action = || {{ state = 42; return state; }}; var relay: Action = || action(); {calls} }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok artifact when not loan -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Ok _ -> failwith "outer Change bypassed a live callable loan"
        | Error(Helpers.Diagnosed diagnostics) when loan ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected callable loan result: %A" failure

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``scoped callbacks compose with principal Change captures``(generic: bool) =
        let parameters, payload = if generic then "[T]", "T" else "", "Cell"

        let source =
            $"module Main; struct Cell {{ Value: i32; }} func Add42(change value: Cell): i32 {{ value.Value = value.Value + 42; return value.Value; }} func Apply(func change work(): i32): i32 {{ return work(); }} func Mutate{parameters}(change value: {payload}, func action(change {payload}): i32): i32 {{ return Apply(|| action(change value)); }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; Mutate(change cell, |value| Add42(change value)); return cell.Value; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``left deep binary closure binds explains and executes``() =
        let declarations =
            [ 0..79 ]
            |> List.map (fun index -> $"let value{index} = {index + 1};")
            |> String.concat " "

        let expression =
            [ 0..79 ] |> List.map (fun index -> $"value{index}") |> String.concat " + "

        let root =
            Helpers.tempSourcePackage
                $"module Main; export func Main(): i32 {{ {declarations} let action: func(): i32 = || {expression}; if action() == 3240 {{ return 42; }} return 0; }}"

        let manifest = Path.Combine(root, "buk.toml")
        let report = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.Empty(report.Diagnostics)

        let captures =
            report.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Equal(80, captures.Length)
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``nested Copy capture stores a structural snapshot``() =
        let source =
            "module Main; struct Pair { Left: i32; Right: i32; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { var value = Pair { Left: 20, Right: 22 }; let action: func(): i32 = [copy value] || Apply([copy value] || value.Left + value.Right); value.Left = 99; return action(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Native")>]
    [<InlineData("")>]
    [<InlineData("change ")>]
    [<InlineData("take ")>]
    member _.``explicit Copy capture snapshots mutable storage``(invocation: string) =
        let invoke =
            if invocation = "take " then
                "action() + 21"
            else
                "action() + action()"

        let source =
            $"module Main; func Read(take value: i32): i32 {{ return value; }} export func Main(): i32 {{ var value = 21; var action: func {invocation}(): i32 = [copy value] || Read(take value); value = 99; if value != 99 {{ return 0; }} return {invoke}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "SemanticCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``contextual closure parameters execute through source free generic capsules``(block: bool) =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-closure-context-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for path in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(path, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "model.buk")
        let libraryManifest = Path.Combine(library, "buk.toml")
        File.WriteAllText(libraryManifest, "[package]\nname = \"closuremodel\"\nkind = \"library\"\nroot = \"src\"\n")

        let model =
            "module Closure.Model; export type Changing = scoped func change(): i32; export func RepeatChange(func change action(): i32): i32 { return action() + action(); } export func Set(change value: i32): i32 { value = 42; return value; } export func ApplyChange(func action(change i32): i32): i32 { var value = 0; return action(change value); } export interface Setter { func Set(change self): i32; } export struct Cell { Value: i32; func Set(change self): i32 { self.Value = 42; return self.Value; } } conform Cell to Setter; export func Mutate[T](change value: T): i32 requires T: Setter { var work: func change(): i32 = || value.Set(); return work(); } export func Snapshot[T](take value: T, seed: i32): T { var snapshot = seed; let read: func(): i32 = [copy snapshot] || snapshot; snapshot = 99; if read() != seed { panic; } return take value; } func ApplyNested(func change work(): i32): i32 { return work(); } export func Compose[T](change value: T, func action(change T): i32): i32 { return ApplyNested(|| action(change value)); } export func Through[T](take value: T): T { let work: func(take T): T = |item| take item; let result = work(take value); let send: func take(): T = || take result; return send(); }"

        let model =
            model
            + " func Seed[T](marker: T): i32 { return 42; } export func NestedCall[T](marker: T, func action(i32): i32): i32 { return action(Seed(marker)); } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Acquire[T](marker: T): Resource { return Resource { Value: 42 }; } export func ThroughUse[T](marker: T): i32 { use resource = Acquire(marker); return resource.Value; } export interface Maker { func Make(self): func take(): i32; } export struct MakerValue[T] { Tag: T; } func Right[T](marker: T): func take(): i32 { return || 31; } conform[T] MakerValue[T] to Maker { func Make(self): func take(): i32 { return || 11; } } export func ApplySelected(take work: scoped func take(): i32): i32 { return work(); } export func Selected[T](value: T, flag: bool): i32 requires T: Maker { return ApplySelected(match flag { true => value.Make(), false => Right(value), }); }"

        let model =
            if block then
                model
                    .Replace("|| value.Set()", "|| { return value.Set(); }")
                    .Replace("|| action(change value)", "|| { let result = action(change value); return result; }")
                    .Replace("|item| take item", "|item| { return take item; }")
                    .Replace("|| take result", "|| { return take result; }")
            else
                model

        File.WriteAllText(
            librarySource,
            model
                .Replace("|item|", "|take item|")
                .Replace("= || value.Set()", "= [change value] || value.Set()")
                .Replace("= || take result", "= [take result] || take result")
                .Replace("= || { return value.Set(); }", "= [change value] || { return value.Set(); }")
                .Replace("= || { return take result; }", "= [take result] || { return take result; }")
        )

        let explicitContract =
            Service.semanticExplanation "api" libraryManifest |> Helpers.get

        Assert.True(explicitContract.Diagnostics.IsEmpty, Service.renderSemanticExplanation false explicitContract)
        File.WriteAllText(librarySource, model)

        let inferredContract =
            Service.semanticExplanation "api" libraryManifest |> Helpers.get

        Assert.True(inferredContract.Diagnostics.IsEmpty, Service.renderSemanticExplanation false inferredContract)
        Assert.Equal(explicitContract.PublicContractHash, inferredContract.PublicContractHash)

        let source =
            "module Main; import Closure.Model.{Selected,MakerValue,ApplySelected,Set,ApplyChange,Through,Mutate,Cell,Snapshot,Compose,NestedCall,ThroughUse,Changing,RepeatChange}; export func Main(): i32 { let maker = MakerValue[u8] { Tag: 1 }; if Selected(maker, true) != 11 or Selected(maker, false) != 31 { return 1; } var count = 20; var action: Changing = || { count = count + 1; return count; }; if RepeatChange(change action) != 43 or count != 22 { return 0; } if NestedCall(true, |value| value) != 42 or NestedCall(7, |value| value) != 42 or ThroughUse(true) != 42 or ThroughUse(7) != 42 { return 0; } let seed = 20; let observe: func(): i32 = || seed; var state = Cell { Value: 0 }; Compose(change state, |value| Set(change value.Value)); if state.Value != 42 { return 0; } state.Value = 0; Mutate(change state); return state.Value + ApplyChange(|value| Set(change value)) + Through(Snapshot(0, 21)) + observe() - 62; }"

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"closureconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let host = Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "closuremodel" |> Helpers.get, Path.Combine(output, "closuremodel.bki"), true ]
            |> Helpers.get

        for rejectedSource, diagnosticId in
            [ source.Replace("RepeatChange(change action)", "RepeatChange(action)"), "SEM119"
              source.Replace("var action: Changing", "let action: Changing"), "SEM122"
              source.Replace("Selected(maker, true)", "Selected(7, true)"), "SEM095" ] do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create 2)
                    (Encoding.UTF8.GetBytes rejectedSource)
                    [ StableKey.create "closuremodel" |> Helpers.get, Path.Combine(output, "closuremodel.bki"), true ]
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
            | Error failure -> failwithf "unexpected source-free callable/generic rejection: %A" failure
            | Ok _ -> failwith "source-free callable/generic contract lost admission authority"

        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(output, "consumer-free" + extension)
        let objectPaths = NativeObjects.write objectPath compiled.Artifact.Objects
        let executable = Path.Combine(output, "consumer-free.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                host
                (Helpers.nativeLinker ())
                (objectPaths
                 @ [ yield! NativeSupport.packageObjects output "closuremodel" extension ])
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        let start = ProcessStartInfo(plan.LinkerPath)
        plan.Arguments |> List.iter start.ArgumentList.Add
        let link = ChildProcess.run (BuildRequest.ofProcess ()) start
        Assert.True(link.ExitCode = 0, link.StandardOutput + link.StandardError)
        Assert.Equal(42, Helpers.run executable)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Native")>]
    [<InlineData("var state = Outer { Inner: Inner { Value: 0 } }; Apply(|| Set(change state.Inner.Value)); return state.Inner.Value;")>]
    [<InlineData("var state = 0; let offset = 7; let result = Apply(|| Apply(|| Set(change state) + offset)); if result != 49 { return 0; } return state;")>]
    [<InlineData("var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => {{}}, }; var clear: func change() = || items.Clear(); clear(); if items.Count() == 0 { return 42; } return 0;")>]
    [<InlineData("let values: [i32; 2] = [20, 42]; let index: usize = 1; let read: func(): i32 = || values[index]; return read();")>]
    member _.``principal captures preserve nested field and collection backing``(body: string) =
        let root =
            Helpers.tempKernelSourcePackage
                $"module Main; import Std.Kernel.{{CapacityError, Rejected}}; struct Inner {{ Value: i32; }} struct Outer {{ Inner: Inner; }} func Set(change value: i32): i32 {{ value = 42; return value; }} func Apply(func change action(): i32): i32 {{ return action(); }}  export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value invokes a named function``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Set(change value: i32): i32 { value = 42; return value; } func Apply(func action(change i32): i32 [no_panic, no_trap]): i32 { var value = 0; return action(change value); } export func Main(): i32 { return Apply(Set); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``callable panic and trap ceilings are independent``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func PanicCeiling(): i32 [noalloc, no_panic] { if false { trap; } return 20; } func TrapCeiling(): i32 [noalloc, no_trap] { if false { panic; } return 22; } func Apply(func left(): i32 [no_panic], func right(): i32 [no_trap]): i32 { return left() + right(); } export func Main(): i32 { return Apply(PanicCeiling, TrapCeiling) + Apply(|| PanicCeiling(), || TrapCeiling()); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(84, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``suspending callable preserves explicit await``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Value(): i32 suspends { return 42; } func Apply(func action(): i32 suspends): i32 { return await action(); } export func Main(): i32 { return await Apply(Value); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    // A `change` pass lends a writable slot, which is invariant (language/callables.md):
    // widening the invocation through it is rejected (corpus
    // fail/borrow-fix-g1c2/change-invocation-widen.buk); a take pass still widens.
    member _.``callable invocation kinds widen monotonically``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Change(func change action(): i32): i32 { return action(); } func Take(func take action(): i32): i32 { return action(); } export func Main(): i32 { var first: scoped func change(): i32 = || 20; var second: scoped func change(): i32 = || 22; return Change(change first) + Take(take second); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value invokes a capturing closure``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Apply(func action(i32): i32 [no_panic, no_trap]): i32 { return action(2); } export func Main(): i32 { let answer = 42; return Apply([answer] |value| answer); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native"); Trait("Category", "Callable")>]
    member _.``implicit closure capture traverses an invoked callable``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Value(): i32 { return 42; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { let outer: scoped func(): i32 = Value; return Apply(|| outer()); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value preserves typed failure``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union E { Bad } func Fail(): i32 fails E { fail E.Bad; } func Apply(func action(): i32 fails E [no_panic, no_trap]): i32 fails E { return try action(); } export func Main(): i32 { return Apply(Fail) catch { .Bad => 42, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value preserves panic``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Boom(): i32 { panic; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { return Apply(Boom); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``func change callable mutates its environment``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Set(change value: i32): i32 { value = 42; return value; } func Apply(func change action(): i32 [no_panic, no_trap]): i32 { return action(); } export func Main(): i32 { var state = 0; var action: no_panic no_trap func change(): i32 = || Set(change state); Apply(change action); return state; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``func take callable consumes its environment``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Apply(func take action(): i32 [no_panic, no_trap]): i32 { return action(); } export func Main(): i32 { let answer = 42; return Apply(take [take answer] || answer); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "SemanticCore")>]
    member _.``whole call evidence preserves argument evaluation and capture snapshot order``(reversed: bool) =
        for explicit in [ false; true ] do
            let application = if explicit then "Use[Cell]" else "Use"

            let arguments, expected =
                if reversed then
                    "action: [copy trace] |item| item.Value + trace, value: Mark(change trace)", 42
                else
                    "value: Mark(change trace), action: [copy trace] |item| item.Value + trace", 43

            let source =
                $"""module Main;
struct Cell {{ Value: i32; }}
func Mark(change trace: i32): Cell {{ trace = trace + 1; return Cell {{ Value: 42 }}; }}
func Use[T](value: T, func action(T): i32): i32 {{ return action(value); }}
export func Main(): i32 {{
    var trace = 0;
    let result = {application}({arguments});
    if trace != 1 {{ return 1; }}
    if result != {expected} {{ return 2; }}
    return 42;
}}"""

            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "SemanticCore")>]
    member _.``ready callback chains infer expression and block outputs in either named order``(reversed: bool) =
        for explicit in [ false; true ] do
            for block in [ false; true ] do
                let first =
                    if block then
                        "|item| { return Cell { Value: item + 1 }; }"
                    else
                        "|item| Cell { Value: item + 1 }"

                let second = "|item| { return item.Value + 20; }"
                let application = if explicit then "Chain[i32,Cell,i32]" else "Chain"

                let arguments =
                    if reversed then
                        $"second: {second}, first: {first}, value: 21"
                    else
                        $"value: 21, first: {first}, second: {second}"

                let source =
                    $"module Main; struct Cell {{ Value: i32; }} func Chain[T,U,R](value: T, func first(T): U, func second(U): R): R {{ return second(first(value)); }} export func Main(): i32 {{ return {application}({arguments}); }}"

                let root = Helpers.tempSourcePackage source

                let artifact =
                    Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                    |> Helpers.get

                Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "SemanticCore")>]
    member _.``whole call callback failures retain native error beneath a distinct outer failure``(reversed: bool) =
        for explicit in [ false; true ] do
            let application = if explicit then "Apply[Cell,NativeError]" else "Apply"

            let callback =
                "|item| { defer { cleaned = not cleaned; } return try Reject(item); }"

            let arguments =
                if reversed then
                    $"action: {callback}, value: Cell {{ Value: 42 }}"
                else
                    $"value: Cell {{ Value: 42 }}, action: {callback}"

            let source =
                $"""module Main;
struct Cell {{ Value: i32; }}
union NativeError {{ Bad(i32) }}
union OuterError {{ Bad(bool) }}
func Reject(value: Cell): i32 fails NativeError {{ fail .Bad(value.Value); }}
func Apply[T,E](value: T, func change action(T): i32 fails E): i32 fails E {{ return try action(value); }}
func Run(): i32 fails OuterError {{
    var cleaned = false;
    let result = {application}({arguments}) catch {{ .Bad(value) => value, }};
    if not cleaned {{ return 1; }}
    return result;
}}
export func Main(): i32 {{ return Run() catch {{ .Bad(value) => 2, }}; }}"""

            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``ready callback inference instantiates unseen types after same process source deletion``(explicit: bool) =
        let consumer nominal value =
            let application =
                if explicit then
                    $"Transform[{nominal},i32]"
                else
                    "Transform"

            $"module Main; import Pipeline.{{Transform}}; struct First {{ Value: i32; }} struct Second {{ Value: i32; }} export func Main(): i32 {{ return {application}(action: |item| {{ return item.Value; }}, value: {nominal} {{ Value: {value} }}); }}"

        let root = Helpers.tempSourcePackage (consumer "First" 42)
        let library = Path.Combine(root, "pipeline")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "pipeline.buk")

        File.WriteAllText(
            librarySource,
            "module Pipeline; export func Transform[T,R](value: T, func action(T): R): R { return action(value); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"inference-pipeline\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\npipeline = { path = \"pipeline\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        // Second was not a producer specialization. This checks the exported
        // generic body capsule, rather than merely relinking the First instance.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer "Second" 42))
                [ StableKey.create "inference-pipeline" |> Helpers.get,
                  Path.Combine(output, "inference-pipeline.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact;
      Trait("Category", "Callable");
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``source-free callable consumer preserves borrowed environment result relation``() =
        let consumer =
            "module Main; import Environment.Model.{Borrow,Observe,Work}; export func Main(): i32 { var values = [42]; let span = values.AsSpan(); let count = Observe(|| span); let action: Work = || span; let borrowed = Borrow(action); if count == 1 and borrowed.Count() == 1 { return 42; } return 0; }"

        let root = Helpers.tempSourcePackage consumer

        let library = Path.Combine(root, "environment")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "environment.buk")
        let libraryManifest = Path.Combine(library, "buk.toml")

        File.WriteAllText(
            librarySource,
            "module Environment.Model; export type Work = func(): Span[i32] [relation result = .SharedFrom(self)]; export func Observe(work: Work): usize { let value = work(); return value.Count(); } export func Borrow(work: Work): Span[i32] [relation result = .SharedFrom(work)] { return work(); }"
        )

        File.WriteAllText(
            libraryManifest,
            "[package]\nname = \"environmentmodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nenvironment = { path = \"environment\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let consumerSource = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete consumerSource
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists consumerSource)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "environmentmodel" |> Helpers.get, Path.Combine(output, "environmentmodel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let conflict = consumer.Replace("if count == 1", "values[0] = 1; if count == 1")

        match
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 2)
                (Encoding.UTF8.GetBytes conflict)
                [ StableKey.create "environmentmodel" |> Helpers.get, Path.Combine(output, "environmentmodel.bki"), true ]
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected source-free callable environment failure: %A" failure
        | Ok _ -> failwith "source-free callable environment result lost its source loan"

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      InlineData(true, true);
      Trait("Category", "SemanticCore");
      Trait("Category", "Native")>]
    member _.``From preserves resource callback payloads and rejects scoped escape``
        (discard: bool, capturedPayload: bool)
        =
        let source =
            """module Main;
import Std.Kernel.{From};
import Counter.{Mark,GetCount,GetCode};
type Action = noalloc no_panic no_trap func(): i32;
@must_drop struct Resource {
    Code: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { Mark(self.Code); }
}
union Low { Error(Resource,Action) }
struct High { Payload: Low; }
conform High to From[Low] { func From(take value: Low): High { return High { Payload: take value }; } }
func Answer(): i32 { return 42; }
func Reject(): i32 fails Low { fail Low.Error(Resource { Code: 37 }, Answer); }
func Forward(): i32 fails High { return try Reject(); }
func Recover(take error: High): i32 {
    return RecoverPayload(take error.Payload);
}
func RecoverPayload(take error: Low): i32 {
    return match error { .Error(owner, callback) => RecoverParts(take owner, callback), };
}
func RecoverParts(take owner: Resource, callback: Action): i32 {
    let answer = callback();
    let premature = GetCount();
    owner.Close();
    if premature != 0 or GetCount() != 1 or GetCode() != 37 { return 1; }
    return answer;
}
export func Main(): i32 { return Forward() catch { HANDLER }; }
"""
            |> fun text ->
                text.Replace(
                    "HANDLER",
                    if discard then
                        "_ => 42,"
                    else
                        "error => Recover(take error),"
                )

        let source =
            if capturedPayload then
                """module Main;
import Std.Kernel.{From};
import Counter.{Mark,GetCount,GetCode};
type Action = scoped noalloc no_panic no_trap func take(): i32;
@must_drop struct Resource {
    Code: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { Mark(self.Code); }
}
struct Low { Callback: Action; }
struct High { Payload: Low; }
conform High to From[Low] {
    func From(take value: Low): High { return High { Payload: take value }; }
}
func Consume(take value: Resource): i32 [noalloc, no_panic, no_trap] {
    let code = value.Code;
    value.Close();
    return code;
}
func Reject(take value: Low): i32 fails Low { fail value; }
func Forward(take value: Low): i32 fails High { return Reject(take value); }
func Recover(take error: High): i32 {
    let premature = GetCount();
    let code = InvokePayload(take error.Payload);
    if premature != 0 or code != 37 or GetCount() != 1 or GetCode() != 37 { return 1; }
    return 42;
}
func InvokePayload(take value: Low): i32 { return InvokeCallback(take value.Callback); }
func InvokeCallback(take callback: Action): i32 { return callback(); }
export func Main(): i32 {
    use resource = Resource { Code: 37 };
    // Same principal Take capture and owned scoped callable binding as the
    // existing native closure-abandon fixtures; its body discharges the resource.
    let actionValue: Action = || Consume(take resource);
    use action = take actionValue;
    return Forward(Low { Callback: take action }) catch { HANDLER };
}
"""
                |> fun text ->
                    text.Replace(
                        "HANDLER",
                        if discard then
                            "_ => 42,"
                        else
                            "error => Recover(take error),"
                    )
            else
                source

        let root = Helpers.tempKernelSourcePackage source
        let counter = Path.Combine(root, "counter")
        Directory.CreateDirectory(Path.Combine(counter, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(counter, "vendor")) |> ignore
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let nativeSource = Path.Combine(counter, "vendor", "counter.c")
        let nativeObject = Path.Combine(counter, "vendor", "counter" + extension)

        File.WriteAllText(
            nativeSource,
            "static int count, code; void Record(int value) { ++count; code=value; } int Closes(void) { return count; } int Recorded(void) { return code; }"
        )

        let start =
            ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

        Helpers.nativeCCompileArguments nativeSource nativeObject
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let errors = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, errors)
        let target = Target.admittedHost () |> Helpers.get

        File.WriteAllText(
            Path.Combine(counter, "src", "counter.buk"),
            "@link(test) module Counter; export extern unsafe func Record(code: i32): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func Closes(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func Recorded(): i32 [noalloc, no_panic, no_trap]; export func Mark(code: i32) [noalloc, no_panic, no_trap] { unsafe \"test counter records cleanup\" { Record(code); } } export func GetCount(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes cleanup\" { return Closes(); } } export func GetCode(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes payload\" { return Recorded(); } }"
        )

        let counterManifest =
            $"""[package]
name = "s04-counter"
kind = "library"
root = "src"
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Counter"]
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "counter" }}]
[native.test.targets."{target.Triple}".inputs.counter]
kind = "object-file"
path = "vendor/counter{extension}"
"""

        File.WriteAllText(Path.Combine(counter, "buk.toml"), counterManifest)
        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "counter = { path = \"counter\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "s04-counter" ]
        |> Helpers.get
        |> ignore

        let result = Service.build manifest (Path.Combine(root, "out"))

        if capturedPayload then
            match result with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
            | value -> failwithf "expected scoped callback escape diagnostic, got %A" value
        elif discard then
            match result with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
            | value -> failwithf "expected resource discard diagnostic, got %A" value
        else
            let artifact = result |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)


    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 11; } } struct Owner { func Read(self): i32 { panic; } } conform Owner to Reader;",
                 "SEM191")>]
    [<InlineData("type Work = func(): i32 suspends; interface Reader { func Read(self, callback: Work): i32 { return 11; } } struct Owner { func Read(self, callback: Work): i32 { return await callback(); } } conform Owner to Reader;",
                 "SEM233")>]
    [<InlineData("interface Reader { func Read(self, other: Span[u8]): Span[u8] [relation result = .SharedFrom(self)] { panic; } } struct Owner { Bytes: [u8; 1]; func Read(self, other: Span[u8]): Span[u8] { return other; } } conform Owner to Reader;",
                 "SEM356")>]
    member _.``S04 incompatible settled callable contracts cannot fall back to defaults``
        (declarations: string, diagnostic: string)
        =
        let root =
            Helpers.tempSourcePackage ("module Main; " + declarations + " export func Main(): i32 { return 42; }")

        let result =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

        match result with
        | Error(Helpers.Diagnosed diagnostics) when diagnostic.StartsWith("SEM") ->
            Assert.Contains(diagnostics, fun problem -> problem.Id = diagnostic)
        | _ -> Assert.Contains(diagnostic, sprintf "%A" result)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free incomplete callable preserves exclusive result authority``() =
        let consumer =
            "module Main; import Callable.Model.{Buffer,MaybeTail,Pick,PickNested,PickTake,Reborrow,Rest,Same,Set,StatedReborrow,Tail,TailNested,View}; export func Main(): i32 { var buffer = Buffer { Bytes: [0; 4] }; let pick: Pick = Tail; let tail = pick(change buffer); var source = Buffer { Bytes: [7; 4] }; let action: PickTake = |value| value.Bytes.AsSpan(); let borrowed = action(source); var nestedSource = Buffer { Bytes: [1; 4] }; let nestedPick: PickNested = TailNested; let nested = nestedPick(nestedSource); let nestedCount = match nested { .Some(span) => span.Count(), .None => 0, }; var bytes: [u8; 4] = [0; 4]; let token = bytes.AsMutableSpan(); let reborrow: Reborrow = Rest; let rest = reborrow(token); unsafe \"index 0 is within the span\" { rest.AsPointer().Offset(0).Write(5); } let stated: StatedReborrow = Rest; let last = stated(token); unsafe \"index 2 is within the span\" { last.AsPointer().Offset(2).Write(6); } let same = Same(token); unsafe \"index 0 is within the span\" { same.AsPointer().Offset(0).Write(7); } var other = Buffer { Bytes: [2; 4] }; let looked = View(other); let seenCount = looked.Count(); Set(change other, 30); if tail.Count() == 4 and borrowed.Count() == 4 and nestedCount == 4 and bytes[0] == 7 and bytes[1] == 5 and bytes[3] == 6 and seenCount == 4 and other.Bytes[0] == 30 { return 42; } return 0; }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "callable")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Callable.Model; export struct Buffer { Bytes: [u8; 4]; } export union MaybeTail { None, Some(Span[u8]) } export type Pick = func(change Buffer): MutableSpan[u8]; export type PickNested = func(Buffer): MaybeTail; export type PickTake = scoped func take(Buffer): Span[u8]; export type Reborrow = func(MutableSpan[u8]): MutableSpan[u8]; export type StatedReborrow = func(token: MutableSpan[u8]): MutableSpan[u8] [relation result = .ExclusiveFrom(token)]; export type PickToken = func(change Buffer, MutableSpan[u8]): MutableSpan[u8]; export func Tail(change buffer: Buffer): MutableSpan[u8] { return buffer.Bytes.AsMutableSpan(); } export func TailNested(buffer: Buffer): MaybeTail { return .Some(buffer.Bytes.AsSpan()); } export func Rest(token: MutableSpan[u8]): MutableSpan[u8] [relation result = .ExclusiveFrom(token)] { let (head, rest) = token.SplitAtMut(1); return rest; } export func Same(t: MutableSpan[u8]): MutableSpan[u8] { let (first, rest) = t.SplitAtMut(1); return first; } export func Set(change buffer: Buffer, value: u8) { buffer.Bytes[0] = value; } export func Poke(change buffer: Buffer): usize { let alias = buffer.Bytes.AsMutableSpan(); return alias.Count(); } export func View(other: Buffer): Span[u8] { return other.Bytes.AsSpan(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"callablemodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "\n[dependencies]\ncallable = { path = \"callable\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "callablemodel" |> Helpers.get, Path.Combine(output, "callablemodel.bki"), true ]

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

        let conflicting =
            consumer.Replace(
                "if tail.Count() == 4",
                "let earlier = buffer.Bytes[0]; if earlier == 0 and tail.Count() == 4"
            )

        match
            Service.compilePublishedSourceFree host (SourceFileId.create 2) (Encoding.UTF8.GetBytes conflicting) bundle
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected source-free callable failure: %A" failure
        | Ok _ -> failwith "source-free incomplete callable lost its exclusive result loan"

        let takeConflict =
            consumer.Replace(
                "if tail.Count() == 4 and borrowed.Count() == 4",
                "source.Bytes[0] = 1; if tail.Count() == 4 and borrowed.Count() == 4"
            )

        match
            Service.compilePublishedSourceFree host (SourceFileId.create 3) (Encoding.UTF8.GetBytes takeConflict) bundle
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected source-free consuming callable failure: %A" failure
        | Ok _ -> failwith "source-free consuming callable lost its surviving argument loan"

        let nestedConflict =
            consumer.Replace(
                "let nestedCount = match nested",
                "nestedSource.Bytes[0] = 2; let nestedCount = match nested"
            )

        match
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 4)
                (Encoding.UTF8.GetBytes nestedConflict)
                bundle
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected source-free nested callable failure: %A" failure
        | Ok _ -> failwith "source-free nested callable lost its borrowed result loan"

        // A Look write token lends exclusive referent authority: the caller cannot touch
        // the referent while the result lives, and beside a Change parameter the
        // incomplete contract has two exclusive-capable sources (SEM357).
        let tokenCases =
            [ 5,
              consumer.Replace(
                  "let rest = reborrow(token); ",
                  "let rest = reborrow(token); let seen = token.AsSpan().Count(); "
              ),
              "SEM202"
              7,
              consumer.Replace(
                  "let same = Same(token); ",
                  "let same = Same(token); let seen = token.AsSpan().Count(); "
              ),
              "SEM202"
              // The imported Set's summary carries its element write: a Change
              // argument conflicts with the imported View's live loan.
              8,
              consumer.Replace(
                  "let seenCount = looked.Count(); Set(change other, 30);",
                  "Set(change other, 30); let seenCount = looked.Count();"
              ),
              "SEM202"
              // The imported Poke's summary records its exclusive view of the
              // Change parameter's field as a change of that field.
              9,
              consumer
                  .Replace("import Callable.Model.{", "import Callable.Model.{Poke,")
                  .Replace(
                      "let seenCount = looked.Count(); Set(change other, 30);",
                      "let poked = Poke(change other); let seenCount = looked.Count() + poked; Set(change other, 30);"
                  ),
              "SEM202"
              6,
              consumer
                  .Replace("import Callable.Model.{", "import Callable.Model.{PickToken,")
                  .Replace(
                      "export func Main(): i32 {",
                      "func Both(pick: PickToken, change buffer: Buffer, token: MutableSpan[u8]): usize { let tail = pick(change buffer, token); return tail.Count(); } export func Main(): i32 {"
                  ),
              "SEM357" ]

        for index, source, expected in tokenCases do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create index)
                    (Encoding.UTF8.GetBytes source)
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
            | Error failure -> failwithf "unexpected source-free write-token callable failure: %A" failure
            | Ok _ -> failwithf "source-free write-token callable case %d was admitted" index

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Projection")>]
    member _.``exclusive result slot cannot cross an erased interface boundary``() =
        // Each erased slot's exclusive result is rejected with one deterministic code.
        let rejected =
            [ "module Main; import Callable.Model.{Picker}; func Bad(value: erased Picker) { return; } export func Main(): i32 { return 42; }",
              "SEM193"
              "module Main; import Callable.Model.{ArgPicker}; func Bad(value: erased ArgPicker) { return; } export func Main(): i32 { return 42; }",
              "SEM193" ]

        let root =
            Helpers.tempSourcePackage
                "module Main; import Callable.Model.{ArgPicker,Buffer,Picker}; export func Main(): i32 { return 42; }"

        let library = Path.Combine(root, "callable")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Callable.Model; export struct Buffer { Bytes: [u8; 4]; } export interface Picker { func Pick(change self): MutableSpan[u8] [relation result = .ExclusiveFrom(self), pure, noalloc, no_panic, no_trap]; } export interface ArgPicker { func Pick(self, change buffer: Buffer): MutableSpan[u8] [relation result = .ExclusiveFrom(buffer), pure, noalloc, no_panic, no_trap]; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"callablemodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "\n[dependencies]\ncallable = { path = \"callable\" }\n")
        let output = Path.Combine(root, "out")
        let manifest = Path.Combine(root, "buk.toml")
        Service.build manifest output |> Helpers.get |> ignore

        for index, (source, expected) in rejected |> List.indexed do
            File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

            match Service.build manifest (Path.Combine(root, $"rejected-{index}")) with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(
                    diagnostics,
                    fun diagnostic ->
                        diagnostic.Id = expected
                        && diagnostic.Range.IsSome
                        && not (diagnostic.Message.Contains("internal compiler error"))
                        && not (diagnostic.Message.Contains("infrastructure:"))
                )
            | Error failure -> failwithf "unexpected source erased-slot failure %d: %A" index failure
            | Ok _ -> failwithf "exclusive result slot %d crossed a source erased interface boundary" index

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let bundle =
            [ StableKey.create "callablemodel" |> Helpers.get, Path.Combine(output, "callablemodel.bki"), true ]

        let host = Target.admittedHost () |> Helpers.get

        for index, (source, expected) in rejected |> List.indexed do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create (index + 2))
                    (Encoding.UTF8.GetBytes source)
                    bundle
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(
                    diagnostics,
                    fun diagnostic ->
                        diagnostic.Id = expected
                        && diagnostic.Range.IsSome
                        && not (diagnostic.Message.Contains("internal compiler error"))
                        && not (diagnostic.Message.Contains("infrastructure:"))
                )
            | Error failure -> failwithf "unexpected source-free erased callable failure %d: %A" index failure
            | Ok _ -> failwithf "exclusive result slot %d crossed a source-free erased interface boundary" index

    [<Theory;
      InlineData("local");
      InlineData("produced");
      InlineData("bounded");
      InlineData("catch");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``typed callable handoffs execute each selected callback exactly once``(shape: string) =
        let choose =
            match shape with
            | "local" ->
                "func Choose(flag: bool): i32 { let a: func take(): i32 = Left; let b: func take(): i32 = Right; return Apply(match flag { true => a, false => b, }); }"
            | "produced" ->
                "func Choose(flag: bool): i32 { return Apply(match flag { true => MakeLeft(), false => MakeRight(), }); }"
            | "bounded" ->
                "interface Maker { func Make(self): func take(): i32; } struct L { Tag: u8; } struct R { Tag: u8; } conform L to Maker { func Make(self): func take(): i32 { return MakeLeft(); } } conform R to Maker { func Make(self): func take(): i32 { return MakeRight(); } } func Through[T](value: T): i32 requires T: Maker { return Apply(value.Make()); } func Choose(flag: bool): i32 { return match flag { true => Through(L { Tag: 1 }), false => Through(R { Tag: 1 }), }; }"
            | _ ->
                "func Fallible(flag: bool): (func take(): i32) fails i32 { if flag { fail 7; } return MakeLeft(); } func Choose(flag: bool): i32 { return Apply(Fallible(not flag) catch { error => Recover(error), }); } func Recover(error: i32): func take(): i32 { if error != 7 { trap; } return MakeRight(); }"

        let produced = if shape = "local" then "0" else "1"

        let source =
            """func Left(): i32 { Mark(2, 1); return 11; }
func Right(): i32 { Mark(2, 2); return 31; }
func MakeLeft(): func take(): i32 { Mark(0, 1); return Left; }
func MakeRight(): func take(): i32 { Mark(0, 2); return Right; }
func Apply(take work: scoped func take(): i32): i32 { return work(); }
            """
            + choose
            + $"""
export func Main(): i32 {{
    let left = Choose(true); let right = Choose(false);
    if left != 11 or right != 31 {{ return 1; }}
    if Count(2, 1) != 1 or Count(2, 2) != 1 {{ return 2; }}
    if Count(0, 1) != {produced} or Count(0, 2) != {produced} {{ return 3; }}
    return left + right;
}}
"""

        TypedEdgeCounter.run ("typed-callable-" + shape) "" source

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      Trait("Category", "Iterator");
      Trait("Category", "Native")>]
    member _.``MapError preserves item ownership and converts only a real failure``(fallible: bool, empty: bool) =
        let failure = if fallible then " fails i32" else ""
        let exhausted = if fallible then "fail 17;" else "return .None;"
        let inputError = if fallible then "i32" else "Never"
        let converted = if fallible then "error + 5" else "99"

        let remaining =
            if empty then 0
            elif fallible then 1
            else 3

        let conversionCount = if fallible then 1 else 0

        let result =
            if fallible then
                "let value = await Run() catch { .X(error) => error, }; if value != 22 { return 4; }"
            else
                $"let value = await Run() catch {{ _ => 0, }}; if value != {remaining} {{ return 4; }}"

        let source =
            $"""union E {{ X(i32) }}
@must_drop struct Handle {{ Id: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ Mark(1, self.Id); }} }}
struct Gen {{ Remaining: i32;
    func Next(change self): Option[Handle]{failure} {{
        if self.Remaining == 0 {{ {exhausted} }}
        let id = self.Remaining; self.Remaining = self.Remaining - 1;
        Mark(0, id); return .Some(Handle {{ Id: id }});
    }}
}}
conform Gen to Iterator;
func Convert(take error: {inputError}): E {{ Mark(3, 0); return .X({converted}); }}
func Eat(take value: Handle): i32 {{ value.Close(); return 1; }}
func Run(): i32 fails E {{
    var source = Gen {{ Remaining: {remaining} }}; var adapter = source.MapError(Convert);
    var count = 0; var more = true;
    while more {{ let step = match try await adapter.Next() {{ .Some(item) => Eat(take item), .None => 0, }};
        if step == 0 {{ more = false; }} count = count + step;
    }}
    return count;
}}
export func Main(): i32 {{
    {result}
    if Count(3, 0) != {conversionCount} {{ return 5; }}
    var id = 1; while id <= 3 {{
        let expected = match id <= {remaining} {{ true => 1, false => 0, }};
        if Count(0, id) != expected or Count(1, id) != expected {{ return 6; }}
        id = id + 1;
    }}
    if Count(0, 0) != 0 or Count(1, 0) != 0 {{ return 7; }}
    return 42;
}}
"""

        TypedEdgeCounter.run $"typed-maperror-{fallible}-{empty}" "import Std.Kernel.{Iterator};" source

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Scope keeps concrete error context and terminal child cleanup``(fallible: bool) =
        let failure = if fallible then " fails Local" else ""

        let outcome =
            if fallible then
                "fail Local { Code: 23 };"
            else
                "return held.Value;"

        let observed = if fallible then 23 else 42

        let joined =
            if fallible then
                ".Failed(error) => error.Code, _ => trap,"
            else
                ".Completed(item) => item, _ => trap,"

        let source =
            $"""struct Local {{ Code: i32; }}
@must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ Mark(1, 1); }} }}
func Work(): i32{failure} {{ use held = Resource {{ Value: 42 }}; Mark(2, 1); {outcome} }}
func Config(): RuntimeConfig {{ return RuntimeConfig.Create(1, 8, 8, 4096) catch {{ _ => trap, }}; }}
func Serve[C](runtime: Runtime[C]): i32 fails i32 {{
    use scope = Scope[Local].Create(ScopePolicy.CollectAll, 1);
    let value = match scope.Spawn(|| Work()) {{
        .Started(child) => match await child.Join() {{ {joined} }},
        .Capacity(work) => trap,
    }};
    use drained = await scope.Finish(); let ignored = drained.Count();
    if value != {observed} or Count(2, 1) != 1 or Count(1, 1) != 1 {{ return 1; }}
    return 42;
}}
export func Main(in storage: Allocator): i32 {{ return RuntimeHost.Run(Config(), |runtime| try await Serve(runtime), in: storage) catch {{ _ => 0, }}; }}
"""

        TypedEdgeCounter.run
            $"typed-scope-{fallible}"
            "import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, Scope, ScopePolicy};"
            source

    // BORROW-CORE-001 T2.12b (BP-R105, BP-R111): the source-free consumer forms of the contract-backing
    // shapes (corpus tests/corpus/*/borrow-core-exits/t212b-*). The library publishes a callable type that
    // describes its result, a function to coerce to it, a slot that describes its result with a member that
    // transfers its Take input and a generic that forwards the slot, and a declaration that states its Take
    // transfer. Read from the published bki alone, a consumer that keeps a scratch-backed result past its
    // region is rejected (a04, a10, a12, a14, g6 and a13 with the honest contract, its List leaving the region:
    // SEM351),
    // its twins with outer storage or a region-local use build and run 42, and a library whose stated contract
    // omits the Take transfer is not published (SEM358).
    [<Fact;
      Trait("Category", "Callable");
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Category", "BorrowCore")>]
    member _.``source-free callable and slot contracts keep the allocation backing their implementations drop``() =
        let root = Helpers.testArtifactRoot "t212b-source-free"

        for package in [ "Std.Kernel"; "Std.Memory" ] do
            Helpers.copyStdPackage package (Path.Combine(root, package))

        let libraryText =
            "module Contracts;\n"
            + "export struct Pair[T] { A: Span[T]; L: List[T]; }\n"
            + "export type Mk = func(a: Span[u32]): Pair[u32] [relation result = .SharedFrom(a)];\n"
            + "export type MkTake = func(take l: List[u32], a: Span[u32]): Pair[u32] [relation result = .SharedFrom(a)];\n"
            + "export func Build(take l: List[u32], a: Span[u32]): Pair[u32] { return Pair[u32] { A: a, L: take l }; }\n"
            + "export interface Passer { func Pass(self, take l: List[u32], a: Span[u32]): Pair[u32] [relation result = .SharedFrom(a)]; }\n"
            + "export struct Plain { Value: i32; }\n"
            + "conform Plain to Passer { func Pass(self, take l: List[u32], a: Span[u32]): Pair[u32] { return Pair[u32] { A: a, L: take l }; } }\n"
            + "export func PassThrough[S](source: S, take l: List[u32], a: Span[u32]): Pair[u32] requires S: Passer { return source.Pass(take l, a); }\n"
            + "export func UseThrough[S](source: S, take l: List[u32], a: Span[u32]): u32 requires S: Passer { var p = source.Pass(take l, a); p.L.AddReserved(41); return Head(p.L.AsSpan()) + Head(p.A); }\n"
            + "export func Head(s: Span[u32]): u32 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }\n"
            + "export struct Holder { L: List[u32]; }\n"
            + "export func Keep(take h: Holder, in storage: Allocator): Holder [backed_by(result, h)] { return take h; }\n"

        let writeLibrary (name: string) (text: string) =
            let library = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
            File.WriteAllText(Path.Combine(library, "src", "contracts.buk"), text)

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                $"[package]\nname = \"{name.ToLowerInvariant()}\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n"
            )

        let writeConsumer (name: string) (library: string) (source: string) =
            let app = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore
            let appSource = Path.Combine(app, "src", "main.buk")
            File.WriteAllText(appSource, source)
            let manifest = Path.Combine(app, "buk.toml")
            let packageName = name.Replace("-", "")
            let alias = library.ToLowerInvariant()

            File.WriteAllText(
                manifest,
                $"[package]\nname = \"{packageName}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n{alias} = {{ path = \"../{library}\" }}\n"
            )

            Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
            |> Helpers.get
            |> ignore

            appSource, manifest

        let imports =
            "module Main; import Contracts.{Pair, Mk, MkTake, Build, Passer, Plain, PassThrough, UseThrough, Head, Holder, Keep};\n"

        let scratchReturn body =
            imports
            + "func Make(x: Span[u32], in storage: Allocator): Pair[u32] { scratch 128 as temp { "
            + body
            + " p.L.AddReserved(42); return take p; } }\n"
            + "export func Main(in storage: Allocator): i32 { let x: [u32; 1] = [1]; let p = Make(x.AsSpan()); return i32.Truncate(Head(p.L.AsSpan())); }"

        let closure allocator =
            scratchReturn (
                "let mk: Mk = |a| Pair[u32] { A: a, L: List[u32].Create(4, in: "
                + allocator
                + ") catch { _ => panic, } }; var p = mk(x);"
            )

        let coerced allocator =
            scratchReturn (
                "let mk: MkTake = Build; var l = List[u32].Create(4, in: "
                + allocator
                + ") catch { _ => panic, }; var p = mk(take l, x);"
            )

        let slotLocal =
            imports
            + "func Make(x: Span[u32]): u32 { scratch 128 as temp { var l = List[u32].Create(4, in: temp) catch { _ => panic, }; let plain = Plain { Value: 1 }; return UseThrough(plain, take l, x); } }\n"
            + "export func Main(): i32 { let x: [u32; 1] = [1]; return i32.Truncate(Make(x.AsSpan())); }"

        let slotEscape =
            scratchReturn
                "var l = List[u32].Create(4, in: temp) catch { _ => panic, }; let plain = Plain { Value: 1 }; var p = PassThrough(plain, take l, x);"

        // a14, g6, g7 (BP-R132): a slot that describes the result leaves its List path without BackedBy, so
        // the scratch List returned from the region escapes through a generic (direct slot call or forwarded).
        let undescribedPath call =
            imports
            + "func Escape[S](source: S, x: Span[u32]): List[u32] requires S: Passer { scratch 128 as temp { var l = List[u32].Create(4, in: temp) catch { _ => panic, }; l.AddReserved(41); let p = "
            + call
            + "; return p.L; } }
"
            + "export func Main(): i32 { let x: [u32; 1] = [1]; let l = Escape(Plain { Value: 1 }, x.AsSpan()); return i32.Truncate(Head(l.AsSpan()) + 1); }"

        let keep allocator =
            imports
            + "func Make(in storage: Allocator): Holder { scratch 128 as temp { var l = List[u32].Create(4, in: "
            + allocator
            + ") catch { _ => panic, }; var h = Keep(take Holder { L: take l }); h.L.AddReserved(42); return take h; } }\n"
            + "export func Main(in storage: Allocator): i32 { let h = Make(); return i32.Truncate(Head(h.L.AsSpan())); }"

        writeLibrary "Contracts" libraryText
        let appSource, manifest = writeConsumer "app" "Contracts" (closure "storage")
        let output = Path.Combine(root, "out")
        let published = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run published.ExecutablePath)

        // A stated contract that omits the Take transfer is not published.
        writeLibrary
            "Omitted"
            (libraryText
                .Replace("[backed_by(result, h)]", "[backed_by(result, storage)]")
                .Replace("module Contracts;", "module Omitted;"))

        let _, omittedManifest =
            writeConsumer
                "omitted-app"
                "Omitted"
                "module Main; import Omitted.{Head}; export func Main(): i32 { let x: [u32; 1] = [42]; return i32.Truncate(Head(x.AsSpan())); }"

        match Service.build omittedManifest (Path.Combine(root, "omitted-out")) with
        | Error(PackageDiagnostics(_, diagnostics)) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM358")
        | other -> failwithf "expected the omitted Take transfer to be rejected with SEM358, got %A" other

        for path in
            [ appSource ]
            @ Helpers.packageSourceFiles (Path.Combine(root, "Contracts"))
            @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel"))
            @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Memory")) do
            File.Delete path
            Assert.False(File.Exists path)

        let bundles =
            [ "Buk.Std.Kernel"; "Buk.Std.Memory"; "contracts" ]
            |> List.map (fun package ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), true)

        let host = Target.admittedHost () |> Helpers.get

        let compile (source: string) =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) bundles

        for name, source in
            [ "a04-outer", closure "storage"
              "a10-outer", coerced "storage"
              "a12-local", slotLocal
              "a13-outer", keep "storage" ] do
            let compiled =
                match compile source with
                | Ok compiled -> compiled
                | Error failure -> failwithf "%s: expected the sound twin to be accepted, got %A" name failure

            let executable =
                NativeSupport.linkPublishedConsumer
                    published
                    compiled.Artifact.Objects
                    []
                    (Path.Combine(root, "source-free-" + name))

            Assert.Equal(42, Helpers.run executable)

        for name, source, code in
            [ "a04", closure "temp", "SEM351"
              "a10", coerced "temp", "SEM351"
              "a12", slotEscape, "SEM351"
              "a13", keep "temp", "SEM351"
              "a14", undescribedPath "source.Pass(take l, x)", "SEM351"
              "g6", undescribedPath "PassThrough(source, take l, x)", "SEM351" ] do
            match compile source with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.True(
                    diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = code),
                    sprintf "%s: expected %s, got %A" name code diagnostics
                )
            | other -> failwithf "%s: expected the scratch-backed escape to be rejected, got %A" name other
