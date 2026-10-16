// What this file is:
// Concurrency and lock-order executable tests. `NativeConcurrencyTests` is one xUnit collection in that domain.
// What it does:
// Exercises mutex/rwlock/once/atomic and projected lock-order capsules.
// Why and how:
// These tests spawn real threads or inspect lock graphs; unique artifact roots keep parallel runs isolated. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "concurrency")>]
type NativeConcurrencyTests() =

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sys Sync Mutex acquires and releases a real operating system mutex``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "sys-mutex"

        let mutex =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sys.Sync.Mutex")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"sys-mutex\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmutex = {{ path = \"{mutex}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sys.Sync.Mutex.{NativeMutex}; func Exercise(incoming: NativeMutex): i32 { var mutex = incoming; var result = 0; let acquired = match mutex.Lock() { .Acquired => true, .Abandoned => true, _ => false, }; if acquired { if mutex.Unlock() { result = 42; } } unsafe \"the low-level test owns the token returned by its unsafe creation call\" { mutex.CloseInPlace(); } return result; } export func Main(): i32 { let created = unsafe \"the test accepts ownership of one native mutex token\" { NativeMutex.Create() }; return match created { .Created(mutex) => Exercise(mutex), .Failed(error) => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel"; "Buk.Std.Sys.Sync.Mutex" ]
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // The Mutex is registered directly (`use mutex = take incoming`): the former `Keep(take incoming)` hand-back is
    // the pinned BB1 false rejection fail/control/fallible-take-use-handed-back-owner-mutex (soundness integration, BP-R87).
    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sync Mutex scopes mutable access over the native mutex``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "std-sync"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-sync\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; union Error { Bad } struct Cell { Value: i32; } func Write(value: MutView[Cell]): i32 { value.Value = 20; return value.Value; } func Set(change value: Cell): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { value.Value = 42; return value.Value; } func Use(take incoming: Mutex[Cell]): i32 fails Error { use mutex = take incoming; { use guard = mutex.Lock(); let first = Write(guard.Value()); } let result = try mutex.WithLock(Set); mutex.Release(); return result; } export func Main(): i32 { return match Mutex[Cell].Create(Cell { Value: 0 }) { .Created(mutex) => Use(take mutex) catch { .Bad => 0, }, .NotCreated(failure) => failure.Error, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    [<InlineData("{ use firstGuard = first.Lock(); use secondGuard = second.Lock(); }")>]
    [<InlineData("let held = if true { use firstGuard = first.Lock(); use secondGuard = second.Lock(); 1 } else { 0 }; _ = held;")>]
    member _.``concurrency map records nested canonical lock order``(acquire: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "lock-order"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-order\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            $"module Main; import Std.Sync.{{Mutex}}; struct Cell {{ Value: i32; }} func Ordered(change first: Mutex[Cell], change second: Mutex[Cell]) {{ {acquire} return; }} func Nested(change first: Mutex[Cell], change second: Mutex[Cell]) {{ Ordered(change first, change second); return; }} export func Main(): i32 {{ return 42; }}"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "2",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``lock-order summaries propagate through a long call chain``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "lock-chain"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-chain\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        let chain =
            [ for index in 0..127 ->
                  let target = if index = 127 then "Ordered" else $"Step{index + 1}"
                  $"func Step{index}(change first: Mutex[Cell], change second: Mutex[Cell]) {{ {target}(change first, change second); return; }}" ]
            |> String.concat " "

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            $"module Main; import Std.Sync.{{Mutex}}; struct Cell {{ Value: i32; }} func Ordered(change first: Mutex[Cell], change second: Mutex[Cell]) {{ {{ use firstGuard = first.Lock(); use secondGuard = second.Lock(); }} return; }} {chain} export func Main(): i32 {{ return 42; }}"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "129",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``nested explicit guard release retires the held lock``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "lock-release"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-release\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; struct Cell { Value: i32; } func Released(change first: Mutex[Cell], change second: Mutex[Cell]) { use firstGuard = first.Lock(); { firstGuard.Release(); } use secondGuard = second.Lock(); return; } export func Main(): i32 { return 0; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "0",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Projection")>]
    member _.``concurrency map composes authenticated source-free lock order``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "lock-order-source-free"

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        let sync =
            Path.GetRelativePath(library, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let toolSync =
            Path.GetRelativePath(tool, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        for directory in [ library; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            $"[package]\nname = \"lock-order-library\"\nversion = \"0.1.0\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(library, "src", "library.buk"),
            "module Lock.Order; import Std.Sync.{Mutex}; export struct Cell { Value: i32; } export func Ordered(change first: Mutex[Cell], change second: Mutex[Cell]) { { use firstGuard = first.Lock(); use secondGuard = second.Lock(); } return; }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            $"[package]\nname = \"lock-order-tool\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nordered = {{ path = \"../library\", version = \"0.1.0\" }}\nsync = {{ path = \"{toolSync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Lock.Order.{Cell, Ordered}; import Std.Sync.{Mutex}; func Probe(change first: Mutex[Cell], change second: Mutex[Cell]) { Ordered(change first, change second); return; } export func Main(): i32 { return 42; }"
        )

        Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(tool, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "1",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``definite recursive mutex acquisition is diagnosed``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "lock-recursion"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-recursion\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; struct Cell { Value: i32; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Run(take incoming: Mutex[Cell]): i32 { use mutex = Keep(take incoming); use first = mutex.Lock(); use second = mutex.Lock(); return 0; } export func Main(): i32 { return match Mutex[Cell].Create(Cell { Value: 0 }) { .Created(mutex) => Run(take mutex), .NotCreated(failure) => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM305")
        | other -> failwithf "expected definite lock recursion diagnostic, got %A" other

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Shared Atomic supports real interior synchronization``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "shared-atomic"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"shared-atomic\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{LoadOrder, StoreOrder}; struct State { Value: Atomic[i32]; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[State].Create(State { Value: Atomic[i32].Create(0) }); use other = owner.Retain(); owner.Get().Value.Store(42, order: StoreOrder.Release); let result = other.Get().Value.Load(order: LoadOrder.Acquire); owner.Release(); other.Release(); return result; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // Soundness integration (BP-R87, BP-R88). The caller constructs each Resources and passes it with
    // `take source`: the former constructor-result form (`use source = Resources.Create(take state)` inside a
    // fallible Take function) is the pinned BB1 false rejection fail/control/fallible-take-use-constructor-result-owner.
    // Each Resource that Next yields retains a claim of the iterator's Shared State, so Std.Kernel's CollectStep
    // stores one Change input's allocation backing into another: SEM351 under BA8 as ratified (census row
    // residual/CB1/g10b-collect-shared-claim-change-helper; pin fail/memory-safety/collect-claim-retaining-resources-discharge).
    // The program is sound (origin/main runs it, 42). This asserts today's rejection; restore the native discharge
    // assertion (build, run, 42) when CB1 lands (Sprint 4).
    [<Fact; Trait("Category", "Native"); Trait("Category", "StdCore")>]
    member _.``Iterator Collect over claim-retaining resources is rejected today (CB1)``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "iterator-collect-discharge"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"iterator-collect-discharge\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\", version = \"0.1.0\" }}\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            """module Main;
import Std.Kernel.{Discharge, From, Iterator};
import Std.Sync.{LoadOrder, RmwOrder};

struct State { Closed: Atomic[i32]; }

@must_drop struct Resource
{
    State: Shared[State];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap]
    {
        self.State.Get().Closed.FetchAdd(1, RmwOrder.SeqCst);
        self.State.Release();
        return;
    }
}

enum ResourcePolicy { Active }
conform ResourcePolicy to Discharge[Resource]
{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap]
    {
        value.Close();
        return;
    }
}

struct Resources
{
    Remaining: i32;
    State: Shared[State];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap]
    {
        self.State.Release();
        return;
    }

    func Create(take state: Shared[State]): Resources
    {
        return Resources { Remaining: 2, State: take state };
    }

    func Next(change self): Option[Resource]
    {
        if self.Remaining <= 0 { return .None; }
        self.Remaining = self.Remaining - 1;
        return .Some(Resource { State: self.State.Retain() });
    }
}
conform Resources to Iterator;

enum IterationError { Failed }
conform IterationError to From[AllocError]
{
    func From(take value: AllocError): IterationError { return .Failed; }
}

@must_drop struct FailingResources
{
    Remaining: i32;
    State: Shared[State];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap]
    {
        self.State.Release();
        return;
    }

    func Create(take state: Shared[State]): FailingResources
    {
        return FailingResources { Remaining: 1, State: take state };
    }

    func Next(change self): Option[Resource] fails IterationError
    {
        if self.Remaining <= 0 { fail .Failed; }
        self.Remaining = self.Remaining - 1;
        return .Some(Resource { State: self.State.Retain() });
    }
}
conform FailingResources to Iterator
{
    type Error = IterationError;
}

func Materialize(take source: Resources, using policy: ResourcePolicy, in storage: Allocator): i32 fails AllocError
{
    use owned = take source;
    use values = try await owned.Collect(in: storage);
    return 42;
}

func Run(using policy: ResourcePolicy, in storage: Allocator): i32 fails AllocError
{
    use state = try Shared[State].Create(State { Closed: Atomic[i32].Create(0) });
    let result = try await Materialize(take Resources.Create(take state.Retain()), in: storage);
    let closed = state.Get().Closed.Load(LoadOrder.SeqCst);
    if result == 42 and closed == 2 { return 42; }
    return 0;
}

func TryFailure(take source: FailingResources, using policy: ResourcePolicy, in storage: Allocator): i32 fails IterationError
{
    use owned = take source;
    use values = try owned.Collect(in: storage);
    return 0;
}

func RunFailure(using policy: ResourcePolicy, in storage: Allocator): i32 fails AllocError
{
    use state = try Shared[State].Create(State { Closed: Atomic[i32].Create(0) });
    let result = await TryFailure(take FailingResources.Create(take state.Retain()), in: storage) catch { .Failed => 7, };
    let closed = state.Get().Closed.Load(LoadOrder.SeqCst);
    if result == 7 and closed == 1 { return 42; }
    return 0;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourcePolicy.Active;
    let failure = await RunFailure(policy: policy) catch { _ => 0, };
    let success = await Run(policy: policy) catch { _ => 0, };
    if failure == 42 and success == 42 { return 42; }
    return 0;
}
"""
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM351" ], diagnostics |> List.map _.Id |> List.distinct)

            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Message.Contains("'Std.Kernel.CollectStep' stores a value", StringComparison.Ordinal)
            )
        | other -> failwithf "expected today's CB1 rejection (SEM351 in CollectStep), got %A" other

    // The RwLock is registered directly (`use lock = take incoming`): the former `Keep(take incoming)` hand-back is
    // the pinned BB1 false rejection fail/control/fallible-take-use-handed-back-owner (soundness integration, BP-R87).
    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sync RwLock scopes native shared and exclusive access``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "std-rwlock"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-rwlock\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{RwLock}; union Error { Bad } struct Cell { Value: i32; } func Write(value: MutView[Cell], replacement: i32): i32 { value.Value = replacement; return value.Value; } func Set(change value: Cell): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { value.Value = 42; return value.Value; } func Read(value: Cell): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { return value.Value; } func Use(take incoming: RwLock[Cell]): i32 fails Error { use lock = take incoming; { use readGuard = lock.ReadLock(); let first = readGuard.Value().Value; } { use writeGuard = lock.WriteLock(); let second = Write(writeGuard.Value(), 20); } let changed = try lock.WithWrite(Set); let observed = try lock.WithRead(Read); let inner = lock.IntoInner(); return match inner { .Healthy(value) => changed + observed + value.Value - 84, .Poisoned(value) => value.Value, }; } export func Main(): i32 { return match RwLock[Cell].Create(Cell { Value: 0 }) { .Created(lock) => Use(take lock) catch { .Bad => 1, }, .NotCreated(failure) => failure.Error, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sync Once retries typed failure then initializes exactly once``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "std-once"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-once\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Once}; union Error { Bad } struct Cell { Value: i32; } func FailFirst(): Cell fails Error { fail Error.Bad; } func First(): Cell fails Error { return Cell { Value: 21 }; } func Second(): Cell fails Error { return Cell { Value: 42 }; } func Run(): i32 fails Error { use once = Once[Cell].Create(); let first = once.GetOrInit(FailFirst) catch { .Bad => try once.GetOrInit(First), }; let snapshot = first.Value; let second = try once.GetOrInit(Second); let result = snapshot + second.Value; once.Release(); return result; } export func Main(): i32 { return Run() catch { .Bad => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Atomic operations preserve requested LLVM orders and execute natively``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "std-atomic"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-atomic\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{CompareExchange, CompareFailureOrder, LoadOrder, RmwOrder, StoreOrder, WeakCompareExchange}; export func Main(): i32 { if not Atomic[i32].IsAlwaysLockFree() { return 0; } let counter = Atomic[i32].Create(1); let first = counter.Load(LoadOrder.Acquire); counter.Store(20, StoreOrder.Release); let added = counter.FetchAdd(2, RmwOrder.AcqRel); let exchanged = counter.Exchange(40, RmwOrder.SeqCst); let strong = counter.CompareExchange(40, 42, RmwOrder.SeqCst, CompareFailureOrder.Acquire); let weak = counter.CompareExchangeWeak(99, 0, RmwOrder.Acquire, CompareFailureOrder.Acquire); let strongValue = match strong { .Exchanged(value) => value, .Mismatch(value) => 0, }; let weakValue = match weak { .Exchanged(value) => 0, .Mismatch(value) => value, .Spurious(value) => value, }; return first + added + exchanged + strongValue + weakValue + counter.Load(LoadOrder.SeqCst) - 125; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("load atomic i32", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("atomicrmw add", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("cmpxchg", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``Atomic compare exchange rejects an invalid failure order at binding``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "std-atomic-order"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-atomic-order\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{CompareExchange, CompareFailureOrder, RmwOrder}; export func Main(): i32 { let value = Atomic[i32].Create(1); let result = value.CompareExchange(1, 2, RmwOrder.Release, CompareFailureOrder.Acquire); return 0; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error problem -> Assert.Contains("SEM304", string problem)
        | Ok _ -> failwith "invalid compare-exchange order pair was admitted"
