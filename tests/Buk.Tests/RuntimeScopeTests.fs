namespace Buk.Tests

open System
open System.IO
open Xunit

[<Trait("Category", "Async")>]
type RuntimeScopeTests() =
    let buildAndRun (name: string) (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", name + "-" + Guid.NewGuid().ToString("N"))

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let memory =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Memory")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmemory = {{ path = \"{memory}\", version = \"0.1.0\" }}\nruntime = {{ path = \"{runtime}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
        |> Helpers.get
        |> _.ExecutablePath
        |> Helpers.run

    let buildThread (name: string) (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", name + "-" + Guid.NewGuid().ToString("N"))

        let thread =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Thread")).Replace('\\', '/')

        let scheduling =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sys.Scheduling")).Replace('\\', '/')

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nthread = {{ path = \"{thread}\", version = \"0.1.0\" }}\nscheduling = {{ path = \"{scheduling}\", version = \"0.1.0\" }}\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\nruntime = {{ path = \"{runtime}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.threadAuthorityPackages
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    [<Fact>]
    member _.``Scope capacity returns the unstarted work branch``() =
        let result =
            buildAndRun
                "scope-capacity"
                "module Main; import Std.Runtime.{Scope, ScopePolicy}; export func Main(): i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 0); let result = match scope.Spawn(|| 41) { .Started(child) => match await child.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 41, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; }"

        Assert.Equal(41, result)

    [<Fact>]
    member _.``Scope contains child Panic as terminal data``() =
        let result =
            buildAndRun
                "scope-panic"
                "module Main; import Std.Runtime.{ChildOutcome, Scope, ScopePolicy}; func Blow(): i32 { return panic; } export func Main(): i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Blow()) { .Started(child) => match await child.Join() { .Panicked(report) => 42, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Scope preserves child typed failure as terminal data``() =
        let result =
            buildAndRun
                "scope-failure"
                "module Main; import Std.Runtime.{Scope, ScopePolicy}; func Blow(): i32 fails i32 { fail 7; } func Run(): i32 fails i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Blow()) { .Started(child) => match await child.Join() { .Failed(error) => error + 35, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; } export func Main(): i32 { return (await Run()) catch { error => error, }; }"

        Assert.Equal(42, result)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Runtime mutex semaphore and manual reset signal use native synchronization``() =
        let result =
            buildAndRun
                "runtime-sync"
                "module Main; import Std.Runtime.{ManualResetSignal, Mutex, Semaphore}; union Error { Bad } struct Cell { i32 Value; } func Open(): Mutex[Cell,i32] { return match Mutex[Cell,i32].Create(Cell { Value: 0 }) { .Created(value) => value, .NotCreated(failure) => panic, }; } func Set(change Cell value): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { value.Value = 40; return value.Value; } func Run(in: Allocator storage): i32 fails AllocError { use mutex = Open(); let protected = (await mutex.WithLock(Set)) catch { .Bad => 0, }; use semaphore = Semaphore[i32].Create(1, 1); { use permit = await semaphore.Acquire(); } use signal = ManualResetSignal[i32].Create(true); await signal.Wait(); signal.Reset(); signal.Set(); await signal.Wait(); return protected + 2; } export func Main(in: Allocator storage): i32 { return (await Run()) catch { _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``bounded Channel preserves FIFO full rejection and last sender close``() =
        let result =
            buildAndRun
                "runtime-channel"
                "module Main; import Std.Memory.{Discharge}; import Std.Runtime.{Channel, ChannelEndpoints, Receiver, Sender}; enum I32Discharge { Value } conform I32Discharge to Discharge[i32] { func Discharge(take i32 value) [noalloc, no_panic, no_trap] { } } func Exercise(take Sender[i32,i32] sender, take Receiver[i32,i32] receiver): i32 { let first = match sender.TrySend(20) { .Sent => 1, _ => 0, }; let second = match sender.TrySend(22) { .Sent => 1, _ => 0, }; let full = match sender.TrySend(9) { .Full(value) => value, _ => 0, }; let left = match receiver.TryReceive() { .Item(value) => value, _ => 0, }; let right = match receiver.TryReceive() { .Item(value) => value, _ => 0, }; sender.Release(); let closed = match receiver.TryReceive() { .Closed => 1, _ => 0, }; receiver.Finish(); return first + second + full + left + right + closed - 12; } func ExerciseEndpoints(take ChannelEndpoints[i32,i32] endpoints): i32 { return match endpoints { ChannelEndpoints { Sender: sender, Receiver: receiver } => Exercise(take sender, take receiver), }; } func Run(in: Allocator storage): i32 fails AllocError { let discharge = I32Discharge.Value; return ExerciseEndpoints(take Channel.Create(2, messageDischarge: discharge)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Thread scope contains native child completion failure and Panic``() =
        let artifact =
            buildThread
                "thread-scope"
                "module Main; import Std.Thread.{Scope}; func Fail(): i32 fails i32 { fail 7; } func Panic(): i32 { return panic; } func Run(): i32 fails i32 { use scope = Scope[i32].Create(3); let completed = match scope.Spawn(|| 20) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 0, }; let failed = match scope.Spawn(|| Fail()) { .Started(thread) => match thread.Join() { .Failed(error) => error, _ => 0, }, .Capacity(work) => 0, }; let panicked = match scope.Spawn(|| Panic()) { .Started(thread) => match thread.Join() { .Panicked(report) => 15, _ => 0, }, .Capacity(work) => 0, }; use outcome = scope.Finish(); if outcome.Count() != 3 { return 0; } return completed + failed + panicked; } export func Main(): i32 { return Run() catch { error => error, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Spawn transfers owned work into one joinable native handle``() =
        let artifact =
            buildThread
                "thread-spawn"
                "module Main; import Std.Thread.{Thread}; @move_only struct Work { i32 Value; } export func Main(): i32 { let work = Work { Value: 42 }; return match Thread.Spawn([take work] || work.Value) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread outcome identity ignores structural decoys``() =
        let artifact =
            buildThread
                "thread-outcome-decoy"
                "module Main; import Std.Thread.{Thread}; union DecoyOutcome[T,E] { Completed(T), Failed(E), Panicked(i32), } func Seed(): DecoyOutcome[i32,Unit] { return DecoyOutcome[i32,Unit].Completed(1); } export func Main(): i32 { let seed = match Seed() { .Completed(value) => value, _ => 0, }; return match Thread.Spawn(|| 41) { .Started(thread) => match thread.Join() { .Completed(value) => value + seed, _ => 0, }, .NotStarted(failure) => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects raw-pointer capture without crossing treaty``() =
        match
            buildThread
                "thread-spawn-raw-pointer"
                "module Main; import Std.Thread.{Thread}; export unsafe func Main(): i32 { unsafe \"the raw pointer is deliberately unauthenticated crossing evidence\" { let raw = NullableMutPtr[C.Void].Null(); return match Thread.Spawn([take raw] || 42) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => 0, }; } }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected crossing rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects a NoSend lock guard``() =
        match
            buildThread
                "thread-spawn-lock-guard"
                "module Main; import Std.Sync.{Mutex}; import Std.Thread.{Thread}; struct Cell { i32 Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Run(take Mutex[Cell] incoming): i32 { use mutex = Keep(take incoming); use guard = mutex.Lock(); return match Thread.Spawn([take guard] || 42) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => 0, }; } export func Main(): i32 { return match Mutex[Cell].Create(Cell { Value: 42 }) { .Created(mutex) => Run(take mutex), .NotCreated(failure) => 0, }; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected NoSend guard rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``thread boundaries reject NoSend result and failure payloads``() =
        let sources =
            [ "thread-nosend-result",
              "module Main; import Std.Thread.{Thread}; @no_send struct Payload { i32 Value; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(): i32 { return match Thread.Spawn(|| Work()) { .Started(thread) => match thread.Join() { .Completed(value) => value.Value, _ => 0, }, .NotStarted(failure) => 0, }; }"
              "thread-nosend-failure",
              "module Main; import Std.Thread.{Thread}; @no_send struct Fault { i32 Value; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(): i32 fails Fault { return match Thread.Spawn(|| Work()) { .Started(thread) => match thread.Join() { .Failed(error) => error.Value, _ => 0, }, .NotStarted(failure) => 0, }; } export func Main(): i32 { return Run() catch { error => error.Value, }; }"
              "scope-nosend-result",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Payload { i32 Value; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(): i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Completed(value) => value.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; }"
              "scope-nosend-failure",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Fault { i32 Value; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(): i32 fails Fault { use scope = Scope[Fault].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Failed(error) => error.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; } export func Main(): i32 { return (await Run()) catch { error => error.Value, }; }" ]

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
                "module Main; import Std.Runtime.{Operation}; import Std.Sync.{MutexGuard}; struct Cell { i32 Value; } func Cross(take MutexGuard[Cell] guard, take Operation[i32] operation): i32 { let marker = await operation.Await(); guard.Release(); return 42 + marker; } export func Main(): i32 { return 42; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR052", message)
        | result -> failwithf "expected NoSuspend guard rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard views cannot escape or alias the protected owner``() =
        let sources =
            [ "lock-guard-escape",
              "module Main; import Std.Sync.{Mutex}; struct Cell { i32 Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Escape(take Mutex[Cell] incoming): MutView[Cell] { use mutex = Keep(take incoming); use guard = mutex.Lock(); return guard.Value(); } export func Main(): i32 { return 42; }"
              "lock-guard-owner-alias",
              "module Main; import Std.Sync.{Mutex}; union Error { Bad } struct Cell { i32 Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Read(change Cell value): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { return value.Value; } func Alias(take Mutex[Cell] incoming): i32 fails Error { use mutex = Keep(take incoming); use guard = mutex.Lock(); let value = mutex.WithLock(Read); return value; } export func Main(): i32 { return 42; }" ]

        for name, source in sources do
            match buildThread name source with
            | Error _ -> ()
            | Ok _ -> failwith $"guard adversary '{name}' was admitted"

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``dropping ThreadHandle joins instead of detaching``() =
        let artifact =
            buildThread
                "thread-drop-joins"
                "module Main; import Std.Sys.Scheduling.{SleepMilliseconds}; import Std.Thread.{Thread, ThreadHandle}; func Work(): i32 { SleepMilliseconds(150); return 42; } func Keep(take ThreadHandle[i32,Unit] handle): ThreadHandle[i32,Unit] { return take handle; } func Drop(take ThreadHandle[i32,Unit] handle): i32 { use owned = Keep(take handle); return 42; } export func Main(): i32 { return match Thread.Spawn(|| Work()) { .Started(thread) => Drop(take thread), .NotStarted(failure) => 0, }; }"
            |> Helpers.get

        let timer = Diagnostics.Stopwatch.StartNew()
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.True(
            timer.ElapsedMilliseconds >= 100L,
            $"ThreadHandle cleanup returned after {timer.ElapsedMilliseconds} ms"
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``dropping ThreadHandle discharges a completed payload exactly once``() =
        let artifact =
            buildThread
                "thread-drop-payload"
                "module Main; import Std.Sync.{LoadOrder, RmwOrder}; import Std.Thread.{Thread, ThreadHandle}; struct State { Atomic[i32] Count; } @must_drop struct Resource { Shared[State] State; func Create(Shared[State] state): Resource { return Resource { State: state.Retain() }; } @cleanup func Close(take self) { let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; } } func Move(take Resource resource): Resource { return take resource; } func Keep[T,E](take ThreadHandle[T,E] handle): ThreadHandle[T,E] { return take handle; } func Drop[T,E](take ThreadHandle[T,E] handle): i32 { use owned = Keep[T,E](take handle); return 0; } func Run(in: Allocator storage): i32 fails AllocError { use state = Shared[State].Create(State { Count: Atomic[i32].Create(0) }); use resource = Resource.Create(state); let dropped = match Thread.Spawn([take resource] || Move(take resource)) { .Started(thread) => Drop(take thread), .NotStarted(failure) => 0, }; if state.Get().Count.Load(LoadOrder.SeqCst) == 1 { return 42; } return dropped; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
