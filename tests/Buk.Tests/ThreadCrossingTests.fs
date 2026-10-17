// What this file is:
// Thread capture crossing admission tests. `ThreadCrossingTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks that explicit Spawn arguments, Copy captures, later argument failures, recursive Box sources,
// raw pointers and lock guards cannot carry borrowed or NoSend authority across a thread boundary.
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
type ThreadCrossingTests() =

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency")>]
    [<InlineData("Spawn[i32,Unit]", "|| value")>]
    [<InlineData("Spawn[bool,Unit]", "|| 42")>]
    member _.``Thread Spawn explicit arguments preserve crossing and result checks``(call: string, work: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in storage: Allocator): i32 {{ let value = 42; use result = {call}({work}, in: storage); return 0; }}"

        match RuntimeSupport.buildThread "thread-explicit-spawn-rejection" source with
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
            $"module Main; import Std.Thread.{{Spawn}}; {attribute} struct Seed {{ Value: i32; }} func Change(change seed: Seed): i32 {{ seed.Value = seed.Value + 1; return seed.Value; }} export func Main(in storage: Allocator): i32 {{ var seed = Seed {{ Value: 42 }}; return match Spawn({capture} || {expression}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => value, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match RuntimeSupport.buildThread "thread-copy-authority" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Fact; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Copy cannot detach a borrowed span from its backing``() =
        let source =
            "module Main; import Std.Thread.{Spawn}; export func Main(in storage: Allocator): i32 { let values = [42]; let span = values.AsSpan(); return match Spawn([copy span] || span.Count(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 42, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"

        match RuntimeSupport.buildThread "thread-copy-borrowed-span" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected borrowed crossing rejection, got %A" result

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR")>]
    member _.``later argument failure rejects an unprotected block capture``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Dispatch(must_drop func take action(): i32 fails i32, seed: i32): i32 fails i32 { return try action(); } func Fail(): i32 fails i32 { fail 21; } func Work(take owner: Resource): i32 fails i32 { return try Dispatch(|| { owner.Close(); return 42; }, try Fail()); } export func Main(): i32 { return Work(Resource { Value: 42 }) catch { error => error, }; }"

        // The `must_drop` block owns `owner` (CALLABLE-ENV-DROP-001), so its transfer before
        // the failing argument is the binder's SEM173 at the call; the MIR SEM352 (MIR057)
        // tripwire behind it is no longer reachable from source.
        match Helpers.bind source with
        | Error diagnostics ->
            let problem = diagnostics |> List.find (fun problem -> problem.Id = "SEM173")

            Assert.Equal(
                "Dispatch(|| { owner.Close(); return 42; }, try Fail())",
                source.Substring(problem.Range.Value.Start, problem.Range.Value.Length)
            )
        | Ok _ -> failwith "expected pre-entry ownership rejection"

    // RS3 (RECURSIVE-STORAGE-001): a node that can only hold another node has no finite value,
    // so it is SEM417 at its declaration before any Thread crossing classification; it carries
    // no obligation, so it is not SEM150.
    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Architecture")>]
    member _.``uninhabited recursive Box node is rejected before Thread crossing classification``() =
        match
            RuntimeSupport.buildThread
                "thread-recursive-box-crossing"
                "module Main; import Std.Thread.{Spawn}; @move_only struct Node { Next: Box[Node]; } func Launch(take node: Node, in storage: Allocator): i32 { return match Spawn([take node] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(): i32 { return 42; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM417")
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Id = "SEM150")
        | result -> failwithf "expected the uninhabited recursive node rejection, got %A" result

    // RS1/RS4 (RECURSIVE-STORAGE-001, evidence item 7): an inhabited recursive node moves into
    // a spawned thread's closure, is summed there and reclaimed when the closure ends.
    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``inhabited recursive Box node crosses into Spawn and runs``() =
        match
            RuntimeSupport.buildThread
                "thread-recursive-node-crossing"
                "module Main; import Std.Thread.{Spawn}; @move_only struct Node { Value: i32; Next: Option[Box[Node]]; } func Sum(node: Node): i32 { return match node.Next { .Some(next) => node.Value + Sum(next.Get()), .None => node.Value, }; } func Launch(take node: Node, in storage: Allocator): i32 { return match Spawn([take node] || Sum(node), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in storage: Allocator): i32 { let tail = Box[Node].Create(Node { Value: 20, Next: .None }) catch { _ => panic, }; return Launch(Node { Value: 22, Next: .Some(take tail) }); } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | result -> failwithf "expected the recursive node to cross into Spawn, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects raw-pointer capture without crossing treaty``() =
        match
            RuntimeSupport.buildThread
                "thread-spawn-raw-pointer"
                "module Main; import Std.Thread.{Spawn}; export unsafe func Main(in storage: Allocator): i32 { unsafe \"the raw pointer is deliberately unauthenticated crossing evidence\" { let raw = NullableMutPtr[C.Void].Null(); return match Spawn([take raw] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected crossing rejection, got %A" result

    // The work releases the guard it took: a body that held it would be SEM170 at the body
    // first (ERA1 A34), before the crossing check.
    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects a NoSend lock guard``() =
        match
            RuntimeSupport.buildThread
                "thread-spawn-lock-guard"
                "module Main; import Std.Sync.{Mutex}; import Std.Thread.{Spawn}; struct Cell { Value: i32; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Run(take incoming: Mutex[Cell], in storage: Allocator): i32 { use mutex = Keep(take incoming); use guard = mutex.Lock(); return match Spawn([take guard] || { guard.Release(); return 42; }, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in storage: Allocator): i32 { return match Mutex[Cell].Create(Cell { Value: 42 }) { .Created(mutex) => Run(take mutex), .NotCreated(failure) => 0, }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected NoSend guard rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard live across await is rejected``() =
        let source =
            "module Main; import Std.Runtime.{Operation}; import Std.Sync.{MutexGuard}; struct Cell { Value: i32; } func Cross(take guard: MutexGuard[Cell], take operation: Operation[i32]): i32 { let marker = await operation.Await(); guard.Release(); return 42 + marker; } export func Main(): i32 { return 42; }"

        match RuntimeSupport.buildThread "lock-guard-await" source with
        | Error(Buk.Compiler.UserDiagnostics [ diagnostic ]) ->
            // The suspending statement is the primary span; the guard is named and its
            // declaration labelled. No MIR identity reaches the message.
            Assert.Equal("SEM349", diagnostic.Id)
            Assert.Equal("borrow", diagnostic.Stage)
            Assert.True(diagnostic.Range.IsSome)
            Assert.StartsWith("'guard' cannot stay live across this await", diagnostic.Message)
            // The declaration and the nearest later use that keeps the guard live across the
            // await are labelled (BORROW-WITNESS-001 T3.2).
            let related =
                diagnostic.Related
                |> List.map (fun related -> related.Label, source.Substring(related.Span.Start, related.Span.Length))

            Assert.Equal<(string * string) list>(
                [ "'guard' is used here, after the await, so it is live across it", "guard.Release();"
                  "'guard' is declared here", "take guard: MutexGuard[Cell]" ],
                related
            )

            Assert.Equal<string list>(
                [ "help: release 'guard' before the await, or acquire it after the await" ],
                diagnostic.Notes
            )

            Assert.DoesNotContain("#", diagnostic.Message)
            Assert.DoesNotContain("MIR", diagnostic.Message)
        | result -> failwithf "expected NoSuspend guard rejection, got %A" result

    // A guard bound with `use` is named by its binding: the name is the first identifier
    // token of the declaration, never the `use` keyword that starts it.
    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard bound with use across await names the binding``() =
        match
            RuntimeSupport.buildThread
                "lock-guard-use-await"
                "module Main; import Std.Runtime.{Operation}; import Std.Sync.{MutexGuard}; struct Cell { Value: i32; } func Pass(take guard: MutexGuard[Cell]): MutexGuard[Cell] { return take guard; } func Cross(take guard: MutexGuard[Cell], take operation: Operation[i32]): i32 { use held = Pass(take guard); let marker = await operation.Await(); return 42 + marker; } export func Main(): i32 { return 42; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "SEM349")

            Assert.StartsWith("'held' cannot stay live across this await", diagnostic.Message)
            Assert.Equal("'held' is declared here", (Assert.Single diagnostic.Related).Label)

            Assert.Equal<string list>(
                [ "help: release 'held' before the await, or acquire it after the await" ],
                diagnostic.Notes
            )
        | result -> failwithf "expected NoSuspend guard rejection, got %A" result
