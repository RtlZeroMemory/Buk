// What this file is:
// Native Std.Thread Spawn tests. `ThreadSpawnNativeTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks owned work transfer, generic/expected Spawn context, Copy snapshots and the direct-body
// half of the mixed Copy/Take capture matrix, whose shared body lives in ThreadMixedCaptureCase.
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

// One mixed Copy/Take capture body for both halves of its theory. Rows with the direct work
// body run in ThreadSpawnNativeTests and rows with the block form in
// ThreadCaptureCleanupNativeTests, so the two halves build in parallel collections.
module internal ThreadMixedCaptureCase =
    let run (exit: string) (block: bool) =
        let work, outcome =
            match exit with
            | "success" -> "resource.Close(); return seed;", ".Completed(value) => value"
            | "failure" -> "resource.Close(); fail seed;", ".Failed(error) => error"
            | "use-return" -> "use owned = take resource; return seed;", ".Completed(value) => value"
            | "use-failure" -> "use owned = take resource; fail seed;", ".Failed(error) => error"
            | "defer-return" -> "defer { resource.Close(); } return seed;", ".Completed(value) => value"
            | "defer-failure" -> "defer { resource.Close(); } fail seed;", ".Failed(error) => error"
            | _ -> "use owned = take resource; if seed == 21 { panic; } return 0;", ".Panicked(report) => 21"

        let work =
            if block then
                "return try Dispatch(|| { " + work + " });"
            else
                work

        let source =
            $"module Main; import Std.Sync.{{LoadOrder, RmwOrder}}; import Std.Thread.{{Spawn}}; import Std.Thread.{{ThreadStartFailure}}; struct State {{ Count: Atomic[i32]; }} @must_drop struct Resource {{ State: Shared[State]; func Create(state: Shared[State]): Resource {{ return Resource {{ State: state.Retain() }}; }} @cleanup func Close(take self) {{ let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; }} }} func Dispatch(must_drop func take action(): i32 fails i32): i32 fails i32 {{ return try action(); }} func Work(take resource: Resource, seed: i32): i32 fails i32 {{ {work} }} func Invoke(must_drop func take work(): i32 fails i32) {{ let ignored = work() catch {{ _ => 0, }}; return; }} func Recover(take failure: ThreadStartFailure[i32,i32]): i32 {{ Invoke(take failure.Work); return 0; }} func Start(take resource: Resource, in storage: Allocator): i32 {{ let seed = 21; return match Spawn([take resource, copy seed] || Work(take resource, seed), in: storage) {{ .Started(thread) => match thread.Join() {{ {outcome}, _ => 0, }}, .NotStarted(failure) => Recover(take failure), }}; }} func Run(in storage: Allocator): i32 fails AllocError {{ use state = try Shared[State].Create(State {{ Count: Atomic[i32].Create(0) }}); use resource = Resource.Create(state); let result = Start(take resource); let cleaned = state.Get().Count.Load(LoadOrder.SeqCst); if result == 21 {{ if cleaned == 1 {{ return 42; }} }} return 0; }} export func Main(in storage: Allocator): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact =
            RuntimeSupport.buildThread ("thread-mixed-copy-" + exit) source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type ThreadSpawnNativeTests() =

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Spawn transfers owned work into one joinable native handle``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-spawn"
                "module Main; import Std.Thread.{Spawn}; @move_only struct Work { Value: i32; } export func Main(in storage: Allocator): i32 { let work = Work { Value: 42 }; return match Spawn([take work] || work.Value, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData("Spawn[i64,Unit]")>]
    [<InlineData("Spawn[_,Unit]")>]
    [<InlineData("Spawn")>]
    member _.``Thread Spawn uses generic and expected context on the retained path``(call: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn,ThreadSpawn}}; func Check(value: i64): i32 {{ if value == 42 {{ return 42; }} return 0; }} func Finish(take result: ThreadSpawn[i64,Unit]): i32 {{ return match result {{ .Started(thread) => match thread.Join() {{ .Completed(value) => Check(value), _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} export func Main(in storage: Allocator): i32 {{ return Finish(take {call}(|| 42, in: storage)); }} func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact =
            RuntimeSupport.buildThread "thread-contextual-spawn" source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Spawn accepts an explicit Copy snapshot without retiring its source``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-copy-snapshot"
                "module Main; import Std.Thread.{Spawn}; struct Seed { Value: i32; } export func Main(in storage: Allocator): i32 { var seed = Seed { Value: 21 }; let result = match Spawn([copy seed] || seed.Value, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; seed.Value = seed.Value + 21; if seed.Value == 42 { return result + 21; } return 0; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("success", false);
      InlineData("failure", false);
      InlineData("use-return", false);
      InlineData("use-failure", false);
      InlineData("panic", false);
      InlineData("defer-return", false);
      InlineData("defer-failure", false);
      Trait("Category", "Callable");
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Native")>]
    member _.``Thread mixed Copy and Take captures preserve one resource cleanup``(exit: string, block: bool) =
        ThreadMixedCaptureCase.run exit block
