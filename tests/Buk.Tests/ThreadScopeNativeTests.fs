// What this file is:
// Native Std.Thread Scope tests. `ThreadScopeNativeTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks ordered Scope events, joins before a failing body, capacity rejection and the explicit-capture
// half of the SplitAtMut sibling matrix, whose shared body lives in ThreadScopeSplitCase.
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

// One SplitAtMut sibling body for both halves of its theory. Rows with explicit (pinned)
// captures run in ThreadScopeNativeTests and rows with inferred captures in
// ThreadScopeCaptureNativeTests, so the two halves build in parallel collections.
module internal ThreadScopeSplitCase =
    let run (pinned: bool) (conflict: string) (block: bool) =
        let source =
            "module Main;  import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; struct Cell { Value: i32; } func Write(cell: MutView[Cell], value: i32) { cell.Value = value; return; }  func Touch(change span: MutableSpan[Cell], value: i32) { match span.GetMutChecked(0) { .None => {}, .Some(cell) => Write(cell, value), }; } func Consume(must_drop func take work() fails i32): i32 { work() catch { _ => {}, }; return 0; } func WriteHalves(change left: MutableSpan[Cell], change right: MutableSpan[Cell], change started: i32, change scope: ThreadScope[i32]) fails i32 { let first = match scope.Spawn([change left] || Touch(change left, 20)) { .Started => 1, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; let second = match scope.Spawn([change right] || Touch(change right, 22)) { .Started => 1, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; started = first + second; } func ConsumeOutcome(take outcome: ThreadScopeOutcome[i32]) { use events = outcome.IntoEvents(); return; } func Run(in storage: Allocator): i32 fails AllocError { var values: [Cell; 2] = [Cell { Value: 0 }, Cell { Value: 0 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(1); var started = 0; ConsumeOutcome(take try Scope(2, [change left, change right, change started] |change scope| try WriteHalves(change left, change right, change started, change scope), in: storage)); if started == 2 { if values[0].Value == 20 { if values[1].Value == 22 { return values[0].Value + values[1].Value; } } } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let source =
            if conflict = "same-half" then
                source.Replace("[change right] || Touch(change right, 22)", "[change left] || Touch(change left, 22)")
            elif conflict = "parent-write" then
                source.Replace(
                    "let second = match scope.Spawn",
                    "Touch(change left, 99); let second = match scope.Spawn"
                )
            else
                source

        let source =
            if block then
                let start = source.IndexOf("func WriteHalves(", StringComparison.Ordinal)
                let bodyStart = source.IndexOf('{', start)
                let finish = source.IndexOf("func ConsumeOutcome", start, StringComparison.Ordinal)
                let body = source.Substring(bodyStart, finish - bodyStart).Trim()

                source
                    .Remove(start, finish - start)
                    .Replace("try WriteHalves(change left, change right, change started, change scope)", body)
            else
                source

        let source =
            if pinned then
                source
            else
                source
                    .Replace("[change left] ||", "||")
                    .Replace("[change right] ||", "||")
                    .Replace("[change left, change right, change started] |change scope|", "|scope|")

        match RuntimeSupport.buildThread "thread-scope-split-siblings" source with
        // A helper (`WriteHalves`) whose children borrow its Change parameters is SEM351
        // since G1b, fail-closed: no boundary relation yet says the scope retains a helper's
        // parameter (backlog-borrow-fix-g1b). The block rows keep the sibling matrix.
        | Error(Helpers.Diagnosed diagnostics) when not block ->
            RuntimeSupport.expectUserRule "SEM351" "'WriteHalves'" diagnostics
        | Ok artifact when conflict = "none" -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error(Helpers.Diagnosed diagnostics) when conflict <> "none" ->
            // Inline, the child holds the reservation its start took; the report names that call
            // (DIAG-003 item 16, restored by BORROW-CLOSEOUT-002 C9 from the FN4 reservation's issue
            // point: census row diagnostic/thread-scope-spawn-loan-origin-unnamed).
            let holder =
                if block then
                    "'left' is changed here while the structured child started by the call to 'Spawn' still reserves it"
                else
                    "'WriteHalves'"

            RuntimeSupport.expectUserRule "SEM202" holder diagnostics
        | result -> failwithf "unexpected split child result: %A" result

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type ThreadScopeNativeTests() =

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope preallocates starts joins and returns ordered events``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-scope-native"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome};  func Child(): Unit fails i32 { return; } func Consume(must_drop func take work() fails i32) { work() catch { _ => {}, }; } func Body(change scope: ThreadScope[i32]) fails i32 { match scope.Spawn(|| try Child()) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; } func Count(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); if events.Count() == 2 { return 2; } return 0; } func Run(in storage: Allocator): i32 fails AllocError { return Count(take try Scope[i32](1, Body, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(2, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope joins two children before a failing body returns``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-scope-outcomes"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome};  func FailedChild(): Unit fails i32 { fail 7; } func PanicChild(): Unit fails i32 { panic; } func Consume(must_drop func take work() fails i32) { work() catch { _ => {}, }; } func Body(change scope: ThreadScope[i32]) fails i32 { match scope.Spawn(|| try FailedChild()) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; match scope.Spawn(|| try PanicChild()) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; fail 5; } func Count(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); if events.Count() == 3 { return 42; } return 0; } func Run(in storage: Allocator): i32 fails AllocError { return Count(take try Scope[i32](2, Body, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope capacity rejection returns work without an event``() =
        let artifact =
            RuntimeSupport.buildThread
                "thread-scope-capacity"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ScopedCapacityFailure, ScopedStartFailure, ThreadScope, ThreadScopeOutcome};  func Child(): Unit fails i32 { return; } func InvokeWork(must_drop func take work() fails i32): i32 { work() catch { _ => {}, }; return 41; } func Invoke(take failure: ScopedCapacityFailure[i32]): i32 { return InvokeWork(take failure.Work); } func Reject(take failure: ScopedStartFailure[i32]): i32 { return InvokeWork(take failure.Work); } func Body(change scope: ThreadScope[i32]) fails i32 { let value = match scope.Spawn(|| try Child()) { .Capacity(failure) => Invoke(take failure), .Started => 0, .NotStarted(failure) => Reject(take failure), }; if value != 41 { fail 90; } } func Count(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); if events.Count() == 1 { return 1; } return 0; } func Run(in storage: Allocator): i32 fails AllocError { return Count(take try Scope[i32](0, Body, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(1, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(true, "none", false);
      InlineData(true, "none", true);
      InlineData(true, "same-half", false);
      InlineData(true, "same-half", true);
      InlineData(true, "parent-write", false);
      InlineData(true, "parent-write", true);
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread Scope accepts SplitAtMut siblings``(pinned: bool, conflict: string, block: bool) =
        ThreadScopeSplitCase.run pinned conflict block
