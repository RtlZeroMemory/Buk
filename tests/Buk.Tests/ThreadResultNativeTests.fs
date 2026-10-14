// What this file is:
// Native Std.Thread join-outcome tests. `ThreadResultNativeTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks nested and failing block results, capture cleanup on each controlled exit, nested handle
// receivers (including a source-free relink), typed Join failures, Panic reports and outcome identity.
// Why and how:
// RuntimeSupport writes each program into a unique .buk artifact root, so this class runs as its
// own parallel collection beside the other Thread classes without sharing directories.
// Class-level Category and Slice traits keep the runtime filters that selected these cases.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Base
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type ThreadResultNativeTests() =

    [<Theory;
      InlineData("return true;", "match value { true => 42, false => 0, }");
      InlineData("return Identity(42);", "value");
      InlineData("if false { return fail 21; } return 42;", "value");
      InlineData("if true { return fail 42; } return 0;", "value");
      InlineData("if false { return match true { true => panic, false => panic, }; } return 42;", "value");
      InlineData("let inner = Bool(|| { return true; }); if inner { return 42; } return 0;", "value");
      InlineData("var count = 41; return Increment(change count);", "value");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread block result inference isolates nested and failure results``(body: string, completed: string) =
        let outcome =
            if body = "if true { return fail 42; } return 0;" then
                ".Failed(error) => error, .Completed(value) => 0"
            else
                ".Completed(value) => " + completed + ", .Failed(error) => 0"

        let source =
            $"module Main; import Std.Thread.{{Spawn}}; func Identity[T](value: T): T requires T: Copy {{ return value; }} func Bool(func action(): bool): bool {{ return action(); }} func Increment(change count: i32): i32 {{ count = count + 1; return count; }} export func Main(in storage: Allocator): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ {outcome}, .Panicked(report) => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact =
            RuntimeSupport.buildThread "thread-block-result-neighbors" source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("return 21;");
      InlineData("fail 21;");
      InlineData("panic;");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread inferred block capture cleans once on each controlled exit``(ending: string) =
        let outcome =
            match ending with
            | "return 21;" -> ".Completed(value) => value"
            | "fail 21;" -> ".Failed(error) => error"
            | _ -> ".Panicked(report) => 21"

        let source =
            $"module Main; import Std.Sync.{{LoadOrder, RmwOrder}}; import Std.Thread.{{Spawn}}; func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }} struct State {{ Count: Atomic[i32]; }} @must_drop struct Resource {{ State: Shared[State]; func Create(state: Shared[State]): Resource {{ return Resource {{ State: state.Retain() }}; }} @cleanup func Close(take self) {{ let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; }} }} func Check(): i32 fails i32 {{ {ending} }} func Run(in storage: Allocator): i32 fails AllocError {{ use state = try Shared[State].Create(State {{ Count: Atomic[i32].Create(0) }}); use resource = Resource.Create(state); let joined = match Spawn(|| {{ use owned = take resource; return try Check(); }}, in: storage) {{ .Started(thread) => match thread.Join() {{ {outcome}, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; if joined == 21 {{ if state.Get().Count.Load(LoadOrder.SeqCst) == 1 {{ return 42; }} }} return 0; }} export func Main(in storage: Allocator): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact =
            RuntimeSupport.buildThread "thread-block-capture-cleanup" source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Native")>]
    [<InlineData("Pass(take thread)")>]
    [<InlineData("(match true { true => Pass(take thread), false => Pass(take thread), })")>]
    [<InlineData("((match Check() { _ => Pass(take thread), }) catch { _ => Pass(take thread), })")>]
    member _.``Thread general method receiver consumes nested handle once``(receiver: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; import Std.Thread.{{ThreadHandle}}; func Pass[T,E](take handle: ThreadHandle[T,E]): ThreadHandle[T,E] {{ return take handle; }} func Check(): i32 fails i32 {{ return 42; }} export func Main(in storage: Allocator): i32 {{ return match Spawn(|| 42, in: storage) {{ .Started(thread) => match {receiver}.Join() {{ .Completed(value) => value, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact =
            RuntimeSupport.buildThread "thread-nested-receiver" source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        if receiver = "Pass(take thread)" then
            // Recompile from published contracts and objects in a directory with no sources.
            // This API receives no manifest or source resolver for the producer packages.
            let published = Path.GetDirectoryName artifact.ExecutablePath
            let isolated = Path.Combine(published, "source-free")
            Directory.CreateDirectory isolated |> ignore

            let packages =
                [ "Buk.Std.Kernel"
                  "Buk.Std.Memory"
                  "Buk.Std.Sys.Scheduling"
                  "Buk.Std.Sys.Time"
                  "Buk.Std.Sys.Sync.Mutex"
                  "Buk.Std.Sys.Sync.RwLock"
                  "Buk.Std.Sys.Threading"
                  "Buk.Std.Sync"
                  "Buk.Std.Runtime"
                  "Buk.Std.Thread" ]

            let objectExtension = if OperatingSystem.IsWindows() then ".obj" else ".o"

            for package in packages do
                let bundle = package + ".bki"
                File.Copy(Path.Combine(published, bundle), Path.Combine(isolated, bundle))
                let objects = NativeSupport.packageObjects published package objectExtension
                Assert.NotEmpty objects

                for object in objects do
                    File.Copy(object, Path.Combine(isolated, Path.GetFileName object))

            Assert.Empty(Directory.EnumerateFiles(isolated, "*.buk", SearchOption.AllDirectories))
            let target = Target.admittedHost () |> Helpers.get

            let compilation =
                Buk.Compiler.Service.compilePublishedSourceFree
                    target
                    (Buk.Base.SourceFileId.create 906)
                    (System.Text.Encoding.UTF8.GetBytes source)
                    (packages
                     |> List.map (fun package ->
                         Buk.Semantics.StableKey.create package |> Helpers.get,
                         Path.Combine(isolated, package + ".bki"),
                         package = "Buk.Std.Thread"))
                |> Helpers.get

            let consumerObject = Path.Combine(isolated, "consumer.obj")
            let executable = Path.Combine(isolated, "consumer.exe")

            let consumerObjects =
                Buk.Codegen.NativeObjects.write consumerObject compilation.Artifact.Objects

            let plan =
                Buk.Compiler.Service.createLinkPlanMany
                    target
                    (Helpers.nativeLinker ())
                    (consumerObjects
                     @ (packages
                        |> List.collect (fun package -> NativeSupport.packageObjects isolated package objectExtension)))
                    executable
                |> Buk.Compiler.Service.verifyLinkPlan
                |> Helpers.get
                |> Buk.Codegen.LinkPlan.value

            let start =
                ProcessStartInfo(
                    plan.LinkerPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            plan.Arguments |> List.iter start.ArgumentList.Add
            use link = Process.Start start
            let output = link.StandardOutput.ReadToEndAsync()
            let errors = link.StandardError.ReadToEndAsync()

            if not (link.WaitForExit(30000)) then
                link.Kill(true)
                failwith "source-free receiver link timed out"

            Assert.True(link.ExitCode = 0, output.Result + errors.Result)
            Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Join returns the worker typed failure``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-typed-failure"
                "module Main; import Std.Thread.{Spawn}; struct Fault { Code: i32; } func Fail(): i32 fails Fault { fail Fault { Code: 42 }; } func Run(in storage: Allocator): i32 fails Fault { return match Spawn(|| Fail(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, .Failed(error) => error.Code, .Panicked(report) => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in storage: Allocator): i32 { return Run() catch { error => error.Code, }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread root contains Panic as the canonical PanicReport``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-panic-report"
                "module Main; import Std.Thread.{Spawn}; export func Main(in storage: Allocator): i32 { return match Spawn(|| panic, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 42, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread outcome identity ignores structural decoys``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-outcome-decoy"
                "module Main; import Std.Thread.{Spawn}; union DecoyOutcome[T,E] { Completed(T), Failed(E), Panicked(i32), } func Seed(): DecoyOutcome[i32,Unit] { return DecoyOutcome[i32,Unit].Completed(1); } export func Main(in storage: Allocator): i32 { let seed = match Seed() { .Completed(value) => value, _ => 0, }; return match Spawn(|| 41, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value + seed, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
