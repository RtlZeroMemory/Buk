// What this file is:
// Native Std.Thread Scope capture tests. `ThreadScopeCaptureNativeTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks mutable and shared state lent to Scope children, nested closure receiver captures and the
// inferred-capture half of the SplitAtMut sibling matrix.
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
type ThreadScopeCaptureNativeTests() =

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope lends mutable state until every child is joined``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-scope-change-capture"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScopeOutcome}; func Set(change value: i32) { value = 41; } func Ignore() { return; } func Consume(take outcome: ThreadScopeOutcome[i32]) { use events = outcome.IntoEvents(); return; } func Run(in storage: Allocator): i32 fails AllocError { var value = 0; Consume(take Scope[i32](1, |scope| match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Discard(take failure.Work), .Capacity(failure) => Discard(take failure.Work), }, in: storage)); value = value + 1; return value; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; } func Discard[T,E](func take work(): T fails E) { use rejected = take work; return; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData("", true)>]
    [<InlineData("[change scope, change value]", true)>]
    [<InlineData("[scope, change value]", false)>]
    member _.``nested closure captures the mutable Thread Scope receiver``(captures: string, admitted: bool) =
        let result =
            RuntimeSupport.buildThread
                "thread-scope-captured-receiver"
                $"module Main; import Std.Thread.{{Scope}}; import Std.Thread.{{ThreadScopeOutcome}}; func Set(change value: i32) {{ value = 41; }} func Ignore() {{ return; }} func Within(func change action() fails i32) fails i32 {{ action(); }} func Consume(take outcome: ThreadScopeOutcome[i32]) {{ use events = outcome.IntoEvents(); return; }} func Run(in storage: Allocator): i32 fails AllocError {{ var value = 0; Consume(take Scope[i32](1, |scope| Within({captures} || match scope.Spawn(|| Set(change value)) {{ .Started => Ignore(), .NotStarted(failure) => Discard(take failure.Work), .Capacity(failure) => Discard(take failure.Work), }}), in: storage)); return value + 1; }} export func Main(in storage: Allocator): i32 {{ return Run() catch {{ _ => 0, }}; }} func Discard[T,E](func take work(): T fails E) {{ use rejected = take work; return; }}"

        match result with
        // A closure that spawns on a scope it captured (not received as a Scope body) is
        // SEM351 since G1b, fail-closed even when the borrowed place outlives the join
        // (backlog-borrow-fix-g1b; g1b/rv-lost-apply-closure-run-local).
        | Error(Buk.Compiler.UserDiagnostics diagnostics) when admitted ->
            Assert.Contains(diagnostics, fun value -> value.Id = "SEM351")
        | Error(Buk.Compiler.UserDiagnostics diagnostics) when not admitted ->
            Assert.Contains(diagnostics, fun value -> value.Id = "SEM202")
        | result -> failwithf "unexpected scoped receiver capture result: %A" result

    [<Theory;
      InlineData(false, "none", false);
      InlineData(false, "none", true);
      InlineData(false, "same-half", false);
      InlineData(false, "same-half", true);
      InlineData(false, "parent-write", false);
      InlineData(false, "parent-write", true);
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread Scope accepts SplitAtMut siblings``(pinned: bool, conflict: string, block: bool) =
        ThreadScopeSplitCase.run pinned conflict block

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope lends shared state through join``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-scope-look-capture"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScopeOutcome}; func Read(value: i32) { let observed = value; return; } func Ignore() { return; } func Consume(take outcome: ThreadScopeOutcome[i32]) { use events = outcome.IntoEvents(); return; } func Run(in storage: Allocator): i32 fails AllocError { var value = 41; Consume(take Scope[i32](1, [value] |change scope| match scope.Spawn([value] || Read(value)) { .Started => Ignore(), .NotStarted(failure) => Discard(take failure.Work), .Capacity(failure) => Discard(take failure.Work), }, in: storage)); value = value + 1; return value; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; } func Discard[T,E](func take work(): T fails E) { use rejected = take work; return; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
