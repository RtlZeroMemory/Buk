// What this file is:
// Thread boundary and Scope borrow tests. `ThreadBoundaryTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks NoSend result/failure payload rejection, lock guard view escapes, unjoined handle drops,
// Scope parent/sibling borrow conflicts and authenticated structured physical plans.
// Why and how:
// RuntimeSupport.buildThread writes each package into a unique .buk artifact root, so this class
// runs as its own parallel collection beside the other Thread classes without sharing directories.
// Class-level Category and Slice traits keep the runtime filters that selected these cases.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type ThreadBoundaryTests() =

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``thread boundaries reject NoSend result and failure payloads``() =
        let sources =
            [ "thread-nosend-result",
              "module Main; import Std.Thread.{Spawn}; @no_send struct Payload { Value: i32; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(in storage: Allocator): i32 { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value.Value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
              "thread-nosend-failure",
              "module Main; import Std.Thread.{Spawn}; @no_send struct Fault { Value: i32; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(in storage: Allocator): i32 fails Fault { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Failed(error) => error.Value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in storage: Allocator): i32 { return Run() catch { error => error.Value, }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
              "scope-nosend-result",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Payload { Value: i32; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(): i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Completed(value) => value.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; }"
              "scope-nosend-failure",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Fault { Value: i32; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(): i32 fails Fault { use scope = Scope[Fault].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Failed(error) => error.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; } export func Main(): i32 { return (await Run()) catch { error => error.Value, }; }" ]

        for name, source in sources do
            match RuntimeSupport.buildThread name source with
            | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
            | result -> failwithf "expected NoSend outcome rejection for '%s', got %A" name result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard views cannot escape or alias the protected owner``() =
        let sources =
            [ "lock-guard-escape",
              "module Main; import Std.Sync.{Mutex}; struct Cell { Value: i32; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Escape(take incoming: Mutex[Cell]): MutView[Cell] { use mutex = Keep(take incoming); use guard = mutex.Lock(); return guard.Value(); } export func Main(): i32 { return 42; }"
              "lock-guard-owner-alias",
              "module Main; import Std.Sync.{Mutex}; union Error { Bad } struct Cell { Value: i32; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Read(change value: Cell): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { return value.Value; } func Alias(take incoming: Mutex[Cell]): i32 fails Error { use mutex = Keep(take incoming); use guard = mutex.Lock(); let value = try mutex.WithLock(Read); return value; } export func Main(): i32 { return 42; }" ]

        for name, source in sources do
            match RuntimeSupport.buildThread name source with
            | Error _ -> ()
            | Ok _ -> failwith $"guard adversary '{name}' was admitted"

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``dropping an unjoined ThreadHandle is ownership rejected``() =
        match
            RuntimeSupport.buildThread
                "thread-drop-rejected"
                "module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadHandle}; func Keep(take handle: ThreadHandle[i32,Unit]): ThreadHandle[i32,Unit] { return take handle; } func Drop(take handle: ThreadHandle[i32,Unit]): i32 { use owned = Keep(take handle); return 42; } export func Main(in storage: Allocator): i32 { return match Spawn(|| 42, in: storage) { .Started(thread) => Drop(take thread), .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("HIR046", message)
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM165")
        | result -> failwithf "expected unjoined ThreadHandle rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects parent mutation while a mutable child is live``() =
        match
            RuntimeSupport.buildThread
                "thread-scope-overlap"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Set(change value: i32) { value = 42; }  func Consume(must_drop func take work() fails i32) { work() catch { _ => {}, }; } func ConsumeOutcome(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); return 0; } func Run(in storage: Allocator): i32 fails AllocError { var value = 0; return ConsumeOutcome(take try Scope[i32](1, |scope| { match scope.Spawn(|| Set(change value)) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; Set(change value); }, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        with
        // The scope body itself spawns: a helper receiving the scope and `change value` is
        // SEM351 since G1b (fail-closed; tests/corpus/fail/memory-safety/g1b-rr09b-*). The child's
        // Change reservation of the capture is a witnessed conflict (BORROW-WITNESS-001 T3.1,
        // BP-R98). A capture parameter has no declaration of its own, so the place is not named
        // yet (naming the captured `value` is DIAG-003 item 16).
        | Error(Buk.Compiler.UserDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM202", diagnostic.Id)
            Assert.True(diagnostic.Range.IsSome)

            Assert.Equal(
                "the borrowed place is changed here while a structured child's reservation of it is still live",
                diagnostic.Message
            )
        | result -> failwithf "expected live scoped mutation rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects overlapping mutable siblings``() =
        match
            RuntimeSupport.buildThread
                "thread-scope-overlapping-siblings"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Set(change value: i32) { value = 42; }  func Consume(must_drop func take work() fails i32) { work() catch { _ => {}, }; } func ConsumeOutcome(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); return 0; } func Run(in storage: Allocator): i32 fails AllocError { var value = 0; return ConsumeOutcome(take try Scope[i32](2, |scope| { match scope.Spawn(|| Set(change value)) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; match scope.Spawn(|| Set(change value)) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; }, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        with
        // The scope body itself spawns (a helper receiving the scope is SEM351 since G1b). The
        // second sibling's change meets the first child's reservation (T3.1, BP-R98); the capture
        // is not named yet (DIAG-003 item 16).
        | Error(Buk.Compiler.UserDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM202", diagnostic.Id)
            Assert.True(diagnostic.Range.IsSome)

            Assert.Equal(
                "the borrowed place is changed here while a structured child's reservation of it is still live",
                diagnostic.Message
            )
        | result -> failwithf "expected overlapping scoped siblings rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects mutation while a shared child is live``() =
        match
            RuntimeSupport.buildThread
                "thread-scope-look-conflict"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Read(value: i32) { let observed = value; return; } func Set(change value: i32) { value = 42; }  func Consume(must_drop func take work() fails i32) { work() catch { _ => {}, }; } func ConsumeOutcome(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); return 0; } func Run(in storage: Allocator): i32 fails AllocError { var value = 0; return ConsumeOutcome(take try Scope[i32](1, |scope| { match scope.Spawn([value] || Read(value)) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; Set(change value); }, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.UserDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM202", diagnostic.Id)

            // The capture parameter has no declaration of its own: the place is no longer misnamed
            // after the scope parameter ('scope'), and naming the captured `value` is DIAG-003
            // item 16 (BORROW-WITNESS-001 T3.2).
            Assert.Equal("the borrowed place is changed here while a borrow of it is still live", diagnostic.Message)
        | result -> failwithf "expected shared scoped mutation rejection, got %A" result

    [<Fact; Trait("Category", "Backend")>]
    member _.``native structured physical plans authenticate carriers and zero length alignment``() =
        let source =
            "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome};  func Child(): Unit fails i32 { return; } func Consume(must_drop func take work() fails i32) { work() catch { _ => {}, }; } func Body(change scope: ThreadScope[i32]) fails i32 { match scope.Spawn(|| try Child()) { .Started => {}, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; } func Count(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); if events.Count() == 2 { return 2; } return 0; } func Run(in storage: Allocator): i32 fails AllocError { return Count(take try Scope[i32](1, Body, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            RuntimeSupport.buildThread "structured-plan-authentication" source
            |> Helpers.get

        let output = Path.GetDirectoryName artifact.ExecutablePath

        // Reuse the build's authenticated interfaces through the existing source-free
        // compiler. A raw session query does not import these package declarations.
        let packages =
            [ "Buk.Std.Kernel", true
              "Buk.Std.Sys.Threading", false
              "Buk.Std.Sys.Sync.Mutex", false
              "Buk.Std.Sys.Sync.RwLock", false
              "Buk.Std.Sync", false
              "Buk.Std.Memory", false
              "Buk.Std.Sys.Time", false
              "Buk.Std.Sys.Scheduling", false
              "Buk.Std.Runtime", false
              "Buk.Std.Thread", true ]
            |> List.map (fun (package, direct) ->
                Buk.Semantics.StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), direct)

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

        match
            Buk.Backend.Llvm.Backend.render
                Buk.Base.WorkerBudget.shared
                1
                System.Threading.CancellationToken.None
                forgedCallback
        with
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
