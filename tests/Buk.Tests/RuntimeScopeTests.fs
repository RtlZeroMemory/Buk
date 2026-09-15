// What this file is:
// Runtime host, scope and operation tests. `RuntimeScopeTests` is one xUnit collection in that domain.
// What it does:
// Builds Std.Runtime programs and checks Direct/suspending behavior.
// Why and how:
// Helpers copy Std into a unique .buk artifact root so worktrees cannot collide. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type RuntimeScopeTests() =
    let buildThread (name: string) (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot name

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        let thread =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Thread")).Replace('\\', '/')

        let scheduling =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sys.Scheduling")).Replace('\\', '/')

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let memory =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Memory")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\", version = \"0.1.0\" }}\nthread = {{ path = \"{thread}\", version = \"0.1.0\" }}\nmemory = {{ path = \"{memory}\", version = \"0.1.0\" }}\nscheduling = {{ path = \"{scheduling}\", version = \"0.1.0\" }}\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\nruntime = {{ path = \"{runtime}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.threadAuthorityPackages
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``Runtime Scope rejects suspending work until scheduled children are implemented``() =
        match
            buildThread
                "runtime-scope-suspending-work"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, Scope, ScopePolicy}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Work[C](runtime: Runtime[C]): i32 { await runtime.Yield(); return 42; } func Serve[C](runtime: Runtime[C]): i32 fails i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| await Work(runtime)) { .Started(child) => match await child.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Serve(runtime), in: storage) catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("HIR058", message)
        | result -> failwithf "expected suspending Scope work rejection, got %A" result

    [<Theory;
      InlineData("return Seed { Value: 42 };", "", "SEM297");
      InlineData("return span.Count();", "let values = [42]; let span = values.AsSpan();", "SEM227");
      Trait("Category", "Callable")>]
    member _.``Thread inferred block results preserve crossing restrictions``
        (body: string, setup: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; @no_send struct Seed {{ Value: i32; }} export func Main(in storage: Allocator): i32 {{ {setup} return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => 42, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match buildThread "thread-block-crossing" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun value -> value.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Theory;
      InlineData("if true { return 42; }", "SEM030");
      InlineData("if true { return 42; } else { return false; }", "SEM026");
      InlineData("if true { return false; } else { return 42; }", "SEM026");
      InlineData("if true { return; } else { return 42; }", "SEM026");
      InlineData("panic;", "SEM227");
      InlineData("return panic;", "SEM227");
      InlineData("return 42; return false;", "SEM026");
      InlineData("fail 42;", "SEM227");
      Trait("Category", "Callable")>]
    member _.``Thread block result inference rejects missing or conflicting witnesses``
        (body: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in storage: Allocator): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => 42, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match buildThread "thread-block-result-rejection" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency")>]
    [<InlineData("Spawn[i32,Unit]", "|| value")>]
    [<InlineData("Spawn[bool,Unit]", "|| 42")>]
    member _.``Thread Spawn explicit arguments preserve crossing and result checks``(call: string, work: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in storage: Allocator): i32 {{ let value = 42; use result = {call}({work}, in: storage); return 0; }}"

        match buildThread "thread-explicit-spawn-rejection" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "retained capture or callback result was incorrectly admitted"
        | Error failure -> failwithf "unexpected retained callback failure: %A" failure

    [<Theory;
      InlineData("", "", "seed.Value", "SEM227");
      InlineData("", "[seed]", "seed.Value", "SEM227");
      InlineData("", "[change seed]", "Change(change seed)", "SEM227");
      InlineData("@move_only", "[copy seed]", "seed.Value", "SEM227");
      InlineData("@no_send", "[copy seed]", "seed.Value", "SEM297");
      Trait("Category", "Callable");
      Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Copy does not grant borrowed or NoSend authority``
        (attribute: string, capture: string, expression: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; {attribute} struct Seed {{ Value: i32; }} func Change(change seed: Seed): i32 {{ seed.Value = seed.Value + 1; return seed.Value; }} export func Main(in storage: Allocator): i32 {{ var seed = Seed {{ Value: 42 }}; return match Spawn({capture} || {expression}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => value, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match buildThread "thread-copy-authority" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Fact; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Copy cannot detach a borrowed span from its backing``() =
        let source =
            "module Main; import Std.Thread.{Spawn}; export func Main(in storage: Allocator): i32 { let values = [42]; let span = values.AsSpan(); return match Spawn([copy span] || span.Count(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 42, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"

        match buildThread "thread-copy-borrowed-span" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected borrowed crossing rejection, got %A" result

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR")>]
    member _.``later argument failure rejects an unprotected block capture``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Dispatch(func take action(): i32 fails i32, seed: i32): i32 fails i32 { return action(); } func Fail(): i32 fails i32 { fail 21; } func Work(take owner: Resource): i32 fails i32 { return Dispatch(|| { owner.Close(); return 42; }, Fail()); } export func Main(): i32 { return Work(Resource { Value: 42 }) catch { error => error, }; }"

        let bound = Helpers.bind source |> Helpers.get

        Buk.Semantics.Hir.lower bound
        |> Buk.Semantics.Hir.verify (Helpers.builtins bound.Module.Context)
        |> Helpers.get
        |> ignore

        match buildThread "block-before-entry" source with
        | Error(Buk.Compiler.InfrastructureFailure message) ->
            Assert.Contains("MIR057 fallible Take owner escapes failure", message)
        | result -> failwithf "expected pre-entry ownership rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Architecture")>]
    member _.``recursive Box source is rejected before Thread crossing classification``() =
        match
            buildThread
                "thread-recursive-box-crossing"
                "module Main; import Std.Thread.{Spawn}; @move_only struct Node { Next: Box[Node]; } func Spawn(take node: Node, in storage: Allocator): i32 { return match Spawn([take node] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(): i32 { return 42; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM150")
        | result -> failwithf "expected recursive Box storage rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects raw-pointer capture without crossing treaty``() =
        match
            buildThread
                "thread-spawn-raw-pointer"
                "module Main; import Std.Thread.{Spawn}; export unsafe func Main(in storage: Allocator): i32 { unsafe \"the raw pointer is deliberately unauthenticated crossing evidence\" { let raw = NullableMutPtr[C.Void].Null(); return match Spawn([take raw] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected crossing rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects a NoSend lock guard``() =
        match
            buildThread
                "thread-spawn-lock-guard"
                "module Main; import Std.Sync.{Mutex}; import Std.Thread.{Spawn}; struct Cell { Value: i32; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Run(take incoming: Mutex[Cell], in storage: Allocator): i32 { use mutex = Keep(take incoming); use guard = mutex.Lock(); return match Spawn([take guard] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in storage: Allocator): i32 { return match Mutex[Cell].Create(Cell { Value: 42 }) { .Created(mutex) => Run(take mutex), .NotCreated(failure) => 0, }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected NoSend guard rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``thread boundaries reject NoSend result and failure payloads``() =
        let sources =
            [ "thread-nosend-result",
              "module Main; import Std.Thread.{Spawn}; @no_send struct Payload { Value: i32; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(in storage: Allocator): i32 { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value.Value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
              "thread-nosend-failure",
              "module Main; import Std.Thread.{Spawn}; @no_send struct Fault { Value: i32; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(in storage: Allocator): i32 fails Fault { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Failed(error) => error.Value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in storage: Allocator): i32 { return Run() catch { error => error.Value, }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
              "scope-nosend-result",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Payload { Value: i32; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(): i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Completed(value) => value.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; }"
              "scope-nosend-failure",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Fault { Value: i32; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(): i32 fails Fault { use scope = Scope[Fault].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Failed(error) => error.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; } export func Main(): i32 { return (await Run()) catch { error => error.Value, }; }" ]

        for name, source in sources do
            match buildThread name source with
            | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
            | result -> failwithf "expected NoSend outcome rejection for '%s', got %A" name result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard live across await is rejected``() =
        match
            buildThread
                "lock-guard-await"
                "module Main; import Std.Runtime.{Operation}; import Std.Sync.{MutexGuard}; struct Cell { Value: i32; } func Cross(take guard: MutexGuard[Cell], take operation: Operation[i32]): i32 { let marker = await operation.Await(); guard.Release(); return 42 + marker; } export func Main(): i32 { return 42; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR052", message)
        | result -> failwithf "expected NoSuspend guard rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard views cannot escape or alias the protected owner``() =
        let sources =
            [ "lock-guard-escape",
              "module Main; import Std.Sync.{Mutex}; struct Cell { Value: i32; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Escape(take incoming: Mutex[Cell]): MutView[Cell] { use mutex = Keep(take incoming); use guard = mutex.Lock(); return guard.Value(); } export func Main(): i32 { return 42; }"
              "lock-guard-owner-alias",
              "module Main; import Std.Sync.{Mutex}; union Error { Bad } struct Cell { Value: i32; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Read(change value: Cell): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { return value.Value; } func Alias(take incoming: Mutex[Cell]): i32 fails Error { use mutex = Keep(take incoming); use guard = mutex.Lock(); let value = mutex.WithLock(Read); return value; } export func Main(): i32 { return 42; }" ]

        for name, source in sources do
            match buildThread name source with
            | Error _ -> ()
            | Ok _ -> failwith $"guard adversary '{name}' was admitted"

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``dropping an unjoined ThreadHandle is ownership rejected``() =
        match
            buildThread
                "thread-drop-rejected"
                "module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadHandle}; func Keep(take handle: ThreadHandle[i32,Unit]): ThreadHandle[i32,Unit] { return take handle; } func Drop(take handle: ThreadHandle[i32,Unit]): i32 { use owned = Keep(take handle); return 42; } export func Main(in storage: Allocator): i32 { return match Spawn(|| 42, in: storage) { .Started(thread) => Drop(take thread), .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("HIR046", message)
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM165")
        | result -> failwithf "expected unjoined ThreadHandle rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects parent mutation while a mutable child is live``() =
        match
            buildThread
                "thread-scope-overlap"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Set(change value: i32) { value = 42; } func Ignore() { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func ConsumeOutcome(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); return 0; } func Body(change value: i32, change scope: ThreadScope[i32]) fails i32 { match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; Set(change value); } func Run(in storage: Allocator): i32 fails AllocError { var value = 0; return ConsumeOutcome(take Scope[i32](1, |scope| Body(change value, change scope), in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR061", message)
        | result -> failwithf "expected live scoped mutation rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects overlapping mutable siblings``() =
        match
            buildThread
                "thread-scope-overlapping-siblings"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Set(change value: i32) { value = 42; } func Ignore() { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func ConsumeOutcome(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); return 0; } func Body(change value: i32, change scope: ThreadScope[i32]) fails i32 { match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; } func Run(in storage: Allocator): i32 fails AllocError { var value = 0; return ConsumeOutcome(take Scope[i32](2, |scope| Body(change value, change scope), in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR061", message)
        | result -> failwithf "expected overlapping scoped siblings rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects mutation while a shared child is live``() =
        match
            buildThread
                "thread-scope-look-conflict"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Read(value: i32) { let observed = value; return; } func Set(change value: i32) { value = 42; } func Ignore() { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func ConsumeOutcome(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); return 0; } func Body(change value: i32, change scope: ThreadScope[i32]) fails i32 { match scope.Spawn([value] || Read(value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; Set(change value); } func Run(in storage: Allocator): i32 fails AllocError { var value = 0; return ConsumeOutcome(take Scope[i32](1, |scope| Body(change value, change scope), in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR", message)
        | result -> failwithf "expected shared scoped mutation rejection, got %A" result

    [<Fact; Trait("Category", "Backend")>]
    member _.``native structured physical plans authenticate carriers and zero length alignment``() =
        let source =
            "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Ignore() { return; } func Child(): Unit fails i32 { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func Body(change scope: ThreadScope[i32]) fails i32 { match scope.Spawn(|| Child()) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; } func Count(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); if events.Count() == 2 { return 2; } return 0; } func Run(in storage: Allocator): i32 fails AllocError { return Count(take Scope[i32](1, Body, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact = buildThread "structured-plan-authentication" source |> Helpers.get
        let output = Path.GetDirectoryName artifact.ExecutablePath

        // Reuse the build's authenticated interfaces through the existing source-free
        // compiler. A raw session query does not import these package declarations.
        let packages =
            [ "Buk.Std.Kernel", [ "Option" ]
              "Buk.Std.Sys.Threading", []
              "Buk.Std.Sys.Sync.Mutex", []
              "Buk.Std.Sys.Sync.RwLock", []
              "Buk.Std.Sync", []
              "Buk.Std.Memory", []
              "Buk.Std.Sys.Time", []
              "Buk.Std.Sys.Scheduling", []
              "Buk.Std.Runtime", []
              "Buk.Std.Thread", [ "Scope"; "ThreadScope"; "ThreadScopeOutcome" ] ]
            |> List.map (fun (package, names) ->
                Buk.Semantics.StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let consumer =
            Buk.Compiler.Service.compilePublishedSourceFree
                Helpers.target
                (Buk.Base.SourceFileId.create 1)
                (System.Text.Encoding.UTF8.GetBytes source)
                packages
            |> Helpers.get

        let unit = Buk.Codegen.Abi.plan Helpers.target consumer.Mir |> Helpers.get

        Assert.True(Buk.Codegen.Abi.verify unit)

        let rejectRuntime runtime =
            Assert.False(Buk.Codegen.Abi.verify { unit with Runtime = runtime })

        Assert.NotEmpty unit.Runtime.StructuredSlots
        let scope, slot = unit.Runtime.StructuredSlots |> Map.toList |> List.head
        let nativePlan = unit.Abi.NativeThread.Value

        let rejectSlot slot =
            rejectRuntime
                { unit.Runtime with
                    StructuredSlots = Map.add scope slot unit.Runtime.StructuredSlots }

        Assert.Equal(0, slot.SlotFields[2].Size)
        Assert.Equal(slot.SlotAlignment, slot.HeaderAlignment)
        Assert.Equal(0, slot.HeaderFields[1].Size)
        Assert.Equal(slot.SlotAlignment, slot.HeaderFields[1].Alignment)

        for wrong in
            [ { slot with
                  SlotSize = slot.SlotSize + 1 }
              { slot with HeaderAlignment = 1 }
              { slot with
                  CaptureBytes = slot.CaptureBytes + 1 }
              { slot with
                  StateIndex = slot.NativeIndex }
              { slot with
                  EnvironmentIndex = slot.CaptureIndex }
              { slot with
                  HeaderSlotsIndex = slot.HeaderEventsIndex }
              { slot with
                  Environment = Buk.Codegen.RuntimeArray(Buk.Codegen.RuntimeI64, -1) }
              { slot with
                  Slot = Buk.Codegen.RuntimeArray(Buk.Codegen.RuntimeI64, System.Int32.MaxValue) }
              { slot with HeaderFields = [] }
              { slot with WorkType = None } ] do
            rejectSlot wrong

        let rejectNative nativePlan =
            Assert.False(
                Buk.Codegen.Abi.verify
                    { unit with
                        Abi =
                            { unit.Abi with
                                NativeThread = Some nativePlan } }
            )

        Assert.Equal((unit.Layout.Target.Triple = "x86_64-pc-windows-msvc"), nativePlan.CallbackReturnsI32)

        let wrongCallback =
            { nativePlan with
                CallbackReturnsI32 = not nativePlan.CallbackReturnsI32 }

        rejectNative wrongCallback

        let forgedCallback =
            { unit with
                Abi =
                    { unit.Abi with
                        NativeThread = Some wrongCallback } }

        Assert.True(Buk.Codegen.Abi.admit forgedCallback |> Option.isNone)

        match Buk.Backend.Llvm.Backend.render forgedCallback with
        | Error message -> Assert.StartsWith("LLVM001", message)
        | Ok _ -> failwith "forged callback result reached LLVM emission"

        let shape = nativePlan.StructuredScopeOwners[scope]

        rejectNative
            { nativePlan with
                StructuredScopeOwners =
                    Map.add
                        scope
                        { shape with
                            ScopeCapacityField = shape.ScopeAcceptedField }
                        nativePlan.StructuredScopeOwners }

        rejectNative
            { nativePlan with
                StructuredScopeOwners =
                    Map.add
                        scope
                        { shape with
                            Outcome =
                                { shape.Outcome with
                                    CompletedCase = shape.Outcome.FailedCase } }
                        nativePlan.StructuredScopeOwners }

        rejectNative
            { nativePlan with
                StructuredChildren = Map.empty }

        rejectNative
            { nativePlan with
                StructuredWork = Map.empty }

        rejectNative
            { nativePlan with
                StructuredBodies = Map.empty }
