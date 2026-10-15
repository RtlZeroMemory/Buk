// What this file is:
// Native Std.Thread capture cleanup tests. `ThreadCaptureCleanupNativeTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks the block-body half of the mixed Copy/Take capture matrix, joined payload transfer, owned
// capture cleanup on typed failure and Panic, and that Trap stays process fatal.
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
type ThreadCaptureCleanupNativeTests() =

    [<Theory;
      InlineData("success", true);
      InlineData("failure", true);
      InlineData("use-return", true);
      InlineData("use-failure", true);
      InlineData("panic", true);
      InlineData("defer-return", true);
      InlineData("defer-failure", true);
      Trait("Category", "Callable");
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Native")>]
    member _.``Thread mixed Copy and Take captures preserve one resource cleanup``(exit: string, block: bool) =
        ThreadMixedCaptureCase.run exit block

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``joining ThreadHandle transfers a completed payload exactly once``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-drop-payload"
                "module Main; import Std.Sync.{LoadOrder, RmwOrder}; import Std.Thread.{Spawn}; struct State { Count: Atomic[i32]; } @must_drop struct Resource { State: Shared[State]; func Create(state: Shared[State]): Resource { return Resource { State: state.Retain() }; } @cleanup func Close(take self) { let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; } } func Consume(take resource: Resource): i32 { resource.Close(); return 0; } func Run(in storage: Allocator): i32 fails AllocError { use state = try Shared[State].Create(State { Count: Atomic[i32].Create(0) }); use resource = Resource.Create(state); let joined = match Spawn([take resource] || take resource, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => Consume(take value), .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; if state.Get().Count.Load(LoadOrder.SeqCst) == 1 { return 42; } return joined; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; } func Discard[T,E](must_drop func take work(): T fails E): i32 requires T: MustDrop { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread owned capture cleans up exactly once on typed failure``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-owned-failure-panic"
                "module Main; import Std.Sync.{LoadOrder, RmwOrder}; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; struct State { Count: Atomic[i32]; } @must_drop struct Resource { State: Shared[State]; func Create(state: Shared[State]): Resource { return Resource { State: state.Retain() }; } @cleanup func Close(take self) { let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; } } func FailWork(take resource: Resource): i32 fails i32 { resource.Close(); fail 7; } func Invoke(must_drop func take work(): i32 fails i32) { let ignored = work() catch { _ => 0, }; return; } func Recover(take failure: ThreadStartFailure[i32,i32]): i32 { Invoke(take failure.Work); return 0; } func Failed(take resource: Resource, in storage: Allocator): i32 { return match Spawn(|| FailWork(take resource), in: storage) { .Started(thread) => match thread.Join() { .Failed(error) => 1, _ => 0, }, .NotStarted(failure) => Recover(take failure), }; } func Run(in storage: Allocator): i32 fails AllocError { use state = try Shared[State].Create(State { Count: Atomic[i32].Create(0) }); use resource = Resource.Create(state); let outcome = Failed(take resource, in: storage); let cleaned = state.Get().Count.Load(LoadOrder.SeqCst); if outcome == 1 { if cleaned == 1 { return 42; } } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread owned capture cleans up exactly once on Panic``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-owned-panic"
                "module Main; import Std.Sync.{LoadOrder, RmwOrder}; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; struct State { Count: Atomic[i32]; } @must_drop struct Resource { State: Shared[State]; func Create(state: Shared[State]): Resource { return Resource { State: state.Retain() }; } @cleanup func Close(take self) { let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; } } func PanicWork(take resource: Resource): i32 { use owned = take resource; panic; } func Invoke(must_drop func take work(): i32 fails Unit) { let ignored = work() catch { _ => 0, }; return; } func Recover(take failure: ThreadStartFailure[i32,Unit]): i32 { Invoke(take failure.Work); return 0; } func Panicked(take resource: Resource, in storage: Allocator): i32 { return match Spawn(|| PanicWork(take resource), in: storage) { .Started(thread) => match thread.Join() { .Panicked(report) => 1, _ => 0, }, .NotStarted(failure) => Recover(take failure), }; } func Run(in storage: Allocator): i32 fails AllocError { use state = try Shared[State].Create(State { Count: Atomic[i32].Create(0) }); use resource = Resource.Create(state); let outcome = Panicked(take resource, in: storage); let cleaned = state.Get().Count.Load(LoadOrder.SeqCst); if outcome == 1 { if cleaned == 1 { return 42; } } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Trap remains process fatal and never becomes Panicked``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-trap-fatal"
                "module Main; import Std.Thread.{Spawn}; func Work(): i32 fails i32 { trap; } export func Main(in storage: Allocator): i32 { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Panicked(report) => 42, _ => 41, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 40; }"
            |> Helpers.get

        let exitCode = Helpers.run artifact.ExecutablePath
        Assert.NotEqual(42, exitCode)
        Assert.NotEqual(41, exitCode)
        Assert.NotEqual(40, exitCode)
