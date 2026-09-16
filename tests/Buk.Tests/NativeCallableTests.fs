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

[<Trait("Slice", "native")>]
type NativeCallableTests() =

    [<Theory;
      InlineData("fail .Bad");
      InlineData("{ fail .Bad; }");
      InlineData("fail E.Bad");
      InlineData("{ fail E.Bad; }");
      InlineData("{ let inner: func(): i32 = || 0; return Failing(); }");
      InlineData("With(|| fail .Bad)");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``callback failure context is local beneath an outer catch``(body: string) =
        let source =
            $"module Main; union E {{ Bad }} func Failing(): i32 fails E {{ fail .Bad; }} func With(func action(): i32 fails E): i32 fails E {{ return action(); }} export func Main(): i32 {{ return With(|| {body}) catch {{ .Bad => 42, }}; }}"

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

        let body = if block then "{ return Failing(); }" else "Failing()"
        let arguments = if explicit then "[i32]" else ""

        let source =
            $"module Main; union Wrapped[E] {{ Error(E) }} func Failing(): i32 fails {nativeFailure} {{ fail {failure}; }} func With[E](func action(): i32 fails {expectedFailure}): i32 fails {expectedFailure} {{ return action(); }} export func Main(): i32 {{ return With{arguments}(|| {body}) catch {{ {recovery}, }}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("func With(value: i32, func action(i32): i32): i32 { return action(value); } export func Main(): i32 { let value = 1; let result = With(21, |value| { return With(value, |value| { return value + 21; }); }); if value != 1 { return 0; } return result; }");
      InlineData("func Dispatch(func take action(): i32 fails i32): i32 fails i32 { return action(); } func Compose[T](value: T, func take action(T): i32 fails i32): i32 fails i32 { return Dispatch(|| { return action(value); }); } export func Main(): i32 { return Compose(42, |value| { return value; }) catch { error => error, }; }");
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
      InlineData("Fail(); return 0;");
      InlineData("let value = Fail() catch { error => error, }; return value;");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``block callbacks isolate outer Take owners on return and failure``(body: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take owner: Resource): i32 {{ let value = owner.Value; owner.Close(); return value; }} func Fail(): i32 fails i32 {{ fail 21; }} func With(func action(): i32 fails i32): i32 fails i32 {{ return action(); }} func Run(take owner: Resource): i32 {{ use saved = take owner; let result = With(|| {{ {body} }}) catch {{ error => error, }}; return Consume(take saved) + result; }} export func Main(): i32 {{ use owner = Resource {{ Value: 21 }}; return Run(take owner); }}"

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
        | Error(UserDiagnostics diagnostics) when loan ->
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
            + " func Seed[T](marker: T): i32 { return 42; } export func NestedCall[T](marker: T, func action(i32): i32): i32 { return action(Seed(marker)); } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Acquire[T](marker: T): Resource { return Resource { Value: 42 }; } export func ThroughUse[T](marker: T): i32 { use resource = Acquire(marker); return resource.Value; }"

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
            "module Main; import Closure.Model.{Set,ApplyChange,Through,Mutate,Cell,Snapshot,Compose,NestedCall,ThroughUse,Changing,RepeatChange}; export func Main(): i32 { var count = 20; var action: Changing = || { count = count + 1; return count; }; if RepeatChange(change action) != 43 or count != 22 { return 0; } if NestedCall(true, |value| value) != 42 or NestedCall(7, |value| value) != 42 or ThroughUse(true) != 42 or ThroughUse(7) != 42 { return 0; } let seed = 20; let observe: func(): i32 = || seed; var state = Cell { Value: 0 }; Compose(change state, |value| Set(change value.Value)); if state.Value != 42 { return 0; } state.Value = 0; Mutate(change state); return state.Value + ApplyChange(|value| Set(change value)) + Through(Snapshot(0, 21)) + observe() - 62; }"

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
                [ StableKey.create "closuremodel" |> Helpers.get,
                  Path.Combine(output, "closuremodel.bki"),
                  [ "Set"
                    "ApplyChange"
                    "Through"
                    "Mutate"
                    "Cell"
                    "Snapshot"
                    "Compose"
                    "NestedCall"
                    "ThroughUse"
                    "Changing"
                    "RepeatChange" ] ]
            |> Helpers.get

        for rejectedSource, diagnosticId in
            [ source.Replace("RepeatChange(change action)", "RepeatChange(action)"), "SEM119"
              source.Replace("var action: Changing", "let action: Changing"), "SEM122" ] do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create 2)
                    (Encoding.UTF8.GetBytes rejectedSource)
                    [ StableKey.create "closuremodel" |> Helpers.get,
                      Path.Combine(output, "closuremodel.bki"),
                      [ "Set"
                        "ApplyChange"
                        "Through"
                        "Mutate"
                        "Cell"
                        "Snapshot"
                        "Compose"
                        "NestedCall"
                        "ThroughUse"
                        "Changing"
                        "RepeatChange" ] ]
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
            | Error failure -> failwithf "unexpected source-free outer Change failure: %A" failure
            | Ok _ -> failwith "source-free callable contract lost outer Change authority"

        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(output, "consumer-free" + extension)
        File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)
        let executable = Path.Combine(output, "consumer-free.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                host
                (Helpers.nativeLinker ())
                [ objectPath; Path.Combine(output, "closuremodel" + extension) ]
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

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Native")>]
    [<InlineData("var state = Outer { Inner: Inner { Value: 0 } }; Apply(|| Set(change state.Inner.Value)); return state.Inner.Value;")>]
    [<InlineData("var state = 0; let offset = 7; let result = Apply(|| Apply(|| Set(change state) + offset)); if result != 49 { return 0; } return state;")>]
    [<InlineData("var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => Ignore(), }; var clear: func change() = || items.Clear(); clear(); if items.Count() == 0 { return 42; } return 0;")>]
    [<InlineData("let values: [i32; 2] = [20, 42]; let index: usize = 1; let read: func(): i32 = || values[index]; return read();")>]
    member _.``principal captures preserve nested field and collection backing``(body: string) =
        let root =
            Helpers.tempKernelSourcePackage
                $"module Main; import Std.Kernel.{{Option,CapacityError,Rejected}}; struct Inner {{ Value: i32; }} struct Outer {{ Inner: Inner; }} func Set(change value: i32): i32 {{ value = 42; return value; }} func Apply(func change action(): i32): i32 {{ return action(); }} func Ignore() {{ return; }} export func Main(): i32 {{ {body} }}"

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
    member _.``callable invocation kinds widen monotonically``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Change(func change action(): i32): i32 { return action(); } func Take(func take action(): i32): i32 { return action(); } export func Main(): i32 { var first: scoped func(): i32 = || 20; var second: scoped func change(): i32 = || 22; return Change(change first) + Take(take second); }"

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
                "module Main; union E { Bad } func Fail(): i32 fails E { fail E.Bad; } func Apply(func action(): i32 fails E [no_panic, no_trap]): i32 fails E { return action(); } export func Main(): i32 { return Apply(Fail) catch { .Bad => 42, }; }"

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
            let callback = "|item| { defer { cleaned = not cleaned; } return Reject(item); }"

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
func Apply[T,E](value: T, func change action(T): i32 fails E): i32 fails E {{ return action(value); }}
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
                  [ "Transform" ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact;
      Trait("Category", "Callable");
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``source-free callable consumer preserves borrowed environment result relation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; import Environment.Model.{Observe,Work}; export func Main(): i32 { var values = [42]; let span = values.AsSpan(); let count = Observe(|| span); if count == 1 { return 42; } return 0; }"

        let library = Path.Combine(root, "environment")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "environment.buk")
        let libraryManifest = Path.Combine(library, "buk.toml")

        File.WriteAllText(
            librarySource,
            "module Environment.Model; export type Work = func(): Span[i32] [relation result = .SharedFrom(self)]; export func Observe(work: Work): usize { let value = work(); return value.Count(); }"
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

        let consumer =
            "module Main; import Environment.Model.{Observe,Work}; export func Main(): i32 { var values = [42]; let span = values.AsSpan(); let count = Observe(|| span); if count == 1 { return 42; } return 0; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "environmentmodel" |> Helpers.get,
                  Path.Combine(output, "environmentmodel.bki"),
                  [ "Observe"; "Work" ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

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
func Forward(): i32 fails High { return Reject(); }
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
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
            | value -> failwithf "expected scoped callback escape diagnostic, got %A" value
        elif discard then
            match result with
            | Error(UserDiagnostics diagnostics) ->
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
    [<InlineData("interface Reader { func Read(self): Span[u8] { panic; } } struct Owner { Bytes: [u8; 1]; func Read(self): Span[u8] { return self.Bytes.AsSpan(); } } conform Owner to Reader;",
                 "HIR022 invalid interface or conformance identity")>]
    member _.``S04 incompatible settled callable contracts cannot fall back to defaults``
        (declarations: string, diagnostic: string)
        =
        let root =
            Helpers.tempSourcePackage ("module Main; " + declarations + " export func Main(): i32 { return 42; }")

        let result =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

        Assert.Contains(diagnostic, sprintf "%A" result)
