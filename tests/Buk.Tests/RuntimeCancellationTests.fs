// What this file is:
// Std.Runtime cancellation cleanup tests. `RuntimeCancellationTests` is one xUnit collection in the runtime domain.
// What it does:
// Links C trace fixtures and checks exact cleanup order and counts for nested capacity failure,
// cancelled owners, child slot reuse, field-qualified rollback, post-resume Panic and Trap.
// Why and how:
// RuntimeSupport builds each program in a unique .buk artifact root; run/emit helpers delete that
// root afterwards. The class runs as its own parallel collection beside the other Runtime classes.
// Class-level Category and Slice traits keep the runtime filters that selected these cases.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type RuntimeCancellationTests() =
    static let replacementSource =
        """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_after(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func after_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "count semantic cleanup independently of backing release" { mark_cleanup(self.Value); }
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Make(tag: i32, in storage: Allocator): OwnedArray[i32] {
    unsafe "associate the next allocation with a distinct owner identity" { tag_next(tag); }
    return OwnedArray[i32].Create(2, |i| 42) catch { _ => trap, };
}
func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
func Swap[C](runtime: Runtime[C], change values: OwnedArray[i32], take incoming: OwnedArray[i32], in storage: Allocator): i32 {
    use resource = Resource { Value: 7 };
    values = Make(2, in: storage);
    let local = Make(4, in: storage);
    unsafe "prove replacement cleanup completed before the suspension" {
        if frees(1) != 1 or frees(2) != 0 { return 1; }
        mark_body();
    }
    await runtime.Yield();
    unsafe "prove the post-await continuation was or was not reached" { mark_after(); }
    return Head(incoming.AsSpan()) + Head(local.AsSpan());
}
func Serve[C](runtime: Runtime[C], in storage: Allocator): i32 fails i32 {
    var values = Make(1, in: storage);
    let incoming = Make(3, in: storage);
    let result = await Swap(runtime, change values, take incoming, in: storage);
    unsafe "the caller owns replacement backing after normal callee completion" {
        if result != 84 or frees(2) != 0 or frees(3) != 1 or frees(4) != 1 { return 2; }
    }
    return Head(values.AsSpan());
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, },
        _ => 0,
    };
}
export func Main(in storage: Allocator): i32 {
    let config = RuntimeConfig.Create(1, 8, FRAME_SLOTS, 4096) catch { _ => trap, };
    let result = RuntimeHost.Run[_,i32,i32](
        config,
        |runtime| try await Serve(runtime, in: storage),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
    unsafe "every allocation has exactly one release after terminal runtime drain" {
        if result != 42 { return 3; }
        if body_count() != 1 { return 4; }
        if after_count() != EXPECT_AFTER { return 5; }
        if cleanup_count() != 1 { return 6; }
        if duplicate_frees() != 0 { return 7; }
        if allocation_errors() != 0 { return 8; }
        return 42;
    }
}"""

    static let allocationOracle =
        """#ifdef _WIN32
__declspec(dllimport) void ExitProcess(unsigned int);
#endif
typedef unsigned long DWORD;
typedef unsigned long long SIZE_T;
__declspec(align(16)) static unsigned char backing[262144];
struct Allocation { void* address; int tag; int releases; };
static struct Allocation allocations[32];
static SIZE_T offset;
static int count, pending_tag, duplicates, unknowns, bodies, afters, cleanups;
void tag_next(int value) { pending_tag = value; }
void mark_body(void) { bodies += 1; }
void mark_after(void) { afters += 1; }
void mark_cleanup(int value) { if (value == 7) cleanups += 1; else cleanups += 100; }
int body_count(void) { return bodies; }
int after_count(void) { return afters; }
int cleanup_count(void) { return cleanups; }
int duplicate_frees(void) { return duplicates; }
int frees(int tag) {
    int result = 0;
    for (int i = 0; i < count; i++) if (allocations[i].tag == tag) result += allocations[i].releases;
    return result;
}
int allocation_errors(void) {
    int errors = unknowns;
    for (int i = 0; i < count; i++) if (allocations[i].releases != 1) errors += 1;
    for (int tag = 1; tag <= 4; tag++) {
        int matches = 0;
        for (int i = 0; i < count; i++) if (allocations[i].tag == tag) matches += 1;
        if (matches != 1) errors += 1;
    }
    return errors;
}
void* GetProcessHeap(void) { return (void*)1; }
void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) {
    (void)heap; (void)flags;
    SIZE_T size = (bytes + 15) & ~((SIZE_T)15);
    if (size == 0) size = 16;
    if (count == 32 || size > sizeof(backing) - offset) return (void*)0;
    void* result = backing + offset;
    offset += size;
    allocations[count].address = result;
    allocations[count].tag = pending_tag;
    pending_tag = 0;
    count += 1;
    return result;
}
void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) {
    (void)heap; (void)flags; (void)value; (void)bytes;
    return (void*)0;
}
int HeapFree(void* heap, DWORD flags, void* value) {
    (void)heap; (void)flags;
    for (int i = 0; i < count; i++) if (allocations[i].address == value) {
        if (allocations[i].releases != 0) {
            duplicates += 1;
#ifdef _WIN32
            ExitProcess(allocations[i].tag == 2 && bodies == 1 && afters == 0 && frees(1) == 1 ? 71 : 72);
#else
            __builtin_trap();
#endif
        }
        allocations[i].releases += 1;
        return 1;
    }
    unknowns += 1;
    return 1;
}"""

    static let suspendingCallableSource =
        """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_after(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func after_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "count the captured resource's cleanup" { mark_cleanup(self.Value); }
        return;
    }
}
type Work = must_drop func take(): i32 suspends;
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
INVOKE
func Serve[C](runtime: Runtime[C]): i32 {
    use resource = Resource { Value: 7 };
    CALL
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 21, _ => 0, },
        _ => 0,
    };
}
export func Main(in storage: Allocator): i32 {
    let config = RuntimeConfig.Create(1, 8, FRAME_SLOTS, 4096) catch { _ => trap, };
    let result = RuntimeHost.Run[_,i32,i32](
        config,
        |runtime| await Serve(runtime),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
    unsafe "the taken callable's environment is discharged exactly once on every path" {
        if result != EXPECT_RESULT { return 3; }
        if body_count() != EXPECT_BODY { return 4; }
        if after_count() != EXPECT_AFTER { return 5; }
        if cleanup_count() != 1 { return 6; }
        if duplicate_frees() != 0 { return 7; }
        if allocation_errors() != 0 { return 8; }
        return 42;
    }
}"""

    static let borrowedSource =
        """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
union Holder[T] { Full(T), Empty }
struct Nested { A: Holder[OwnedArray[i32]]; L: Holder[List[i32]]; }
func Head(values: Span[i32]): i32 { return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; }
func Observe[T](holder: Holder[T], read: func(T): i32, failHere: bool): i32 fails i32 {
    if holder is .Full(value) {
        let result = read(value);
        if failHere { fail result; }
        return result;
    }
    return 0;
}
func Read(in storage: Allocator): i32 {
    unsafe "tag the array holder backing" { tag_next(1); }
    let array = OwnedArray[i32].Create(2, |i| 42) catch { _ => trap, };
    unsafe "tag the list holder backing" { tag_next(2); }
    var list = List[i32].Create(2) catch { _ => trap, };
    list.AddReserved(42);
    let holder = Nested { A: .Full(array), L: .Full(list) };
    let a = Observe(holder.A, |values| Head(values.AsSpan()), FAIL_HERE) catch { result => result, };
    let l = Observe(holder.L, |values| Head(values.AsSpan()), FAIL_HERE) catch { result => result, };
    unsafe "observation aliases release no backing while the holder lives" {
        if a != 42 or l != 42 or frees(1) != 0 or frees(2) != 0 { return 1; }
    }
    return 42;
}
export func Main(in storage: Allocator): i32 {
    let result = Read(in: storage);
    unsafe "the holder reclaims both allocations once, without semantic cleanup" {
        if result != 42 { return 2; }
        if duplicate_frees() != 0 { return 3; }
        if allocation_errors() != 0 { return 4; }
        if cleanup_count() != 0 { return 5; }
        return 42;
    }
}"""

    // CALLABLE-ENV-DROP-001 oracle programs (spec "Exactly-once native oracles"). Tag 1 (and 2
    // for a second closure) marks each captured allocation; the oracle's every-allocation rule
    // also checks the closure environments' own blocks. A Panic row runs under `Guarded`, whose
    // must-drop guard checks the counts on the panic edge and exits 42 there (43 otherwise).
    static let environmentSource =
        """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func exit_if_released(tag: i32, expected: i32, cleanups: i32): C.Void [noalloc, no_panic, no_trap];
type Work = func take(): i32;
type Fallible = func take(): i32 fails E;
type Job = must_drop func take(): i32;
union E { Bad }
struct Holder { W: Work; Id: i32; }
union Slot { Empty, Full(Work) }
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "count semantic cleanup independently of backing release" { mark_cleanup(self.Value); }
        return;
    }
}
@must_drop struct Sentinel {
    Tag: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "the panic edge released the environment before this earlier-declared cleanup" { exit_if_released(self.Tag, 1, CLEANUPS); }
        return;
    }
}
func Flag(): bool { return true; }
func Big(): i32 { return 2147483647; }
func Sum(take xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); }
func Make(tag: i32, in storage: Allocator): List[i32] {
    unsafe "tag the captured storage" { tag_next(tag); }
    var xs = List[i32].Create(2) catch { _ => trap, };
    xs.AddReserved(1);
    xs.AddReserved(2);
    return xs;
}
func Release(take r: Resource, take xs: List[i32]): i32 { r.Close(); return Sum(take xs); }
func Pass(take w: Work): Work { return w; }
func Drop(take w: Work): i32 { return 0; }
func Invoke(take w: Work): i32 { return w(); }
func InvokeFallible(take w: Fallible): i32 fails E { return try w(); }
func Maybe(take w: Work, go: bool): i32 { if go { return w(); } return 0; }
func G[T](take t: T): i32 { return 0; }
func Fails(take w: Work): i32 fails E { use held = take w; fail E.Bad; }
func Next(): i32 fails E { fail E.Bad; }
func Two(take w: Work, n: i32): i32 { return w() + n; }
func Boom(take w: Work, n: i32): i32 { let y = n + 1; return w() + y; }
func Replace(change h: Holder, take w: Work) { h.W = w; }
func Pick(take s: Slot): i32 { return match s { .Full(w) => 0, .Empty => 0, }; }
func Keep(take job: Job): i32 { use held = take job; return 0; }
func Call(take job: Job): i32 { return job(); }
func ForwardOnce(take job: Job): i32 { return Keep(take job); }
func ForwardTwice(take job: Job): i32 { return ForwardOnce(take job); }
func Hold(take job: Job, n: i32): i32 { use held = take job; let y = n + 1; return held() + y; }
func Run(in storage: Allocator): i32 fails E {
    BODY
}
func Guarded(in storage: Allocator): i32 fails E {
    use guard = Sentinel { Tag: 1 };
    return try Run();
}
export func Main(in storage: Allocator): i32 {
    let result = ENTRY() catch { _ => 42, };
    unsafe "every captured allocation and environment is released exactly once" {
        if result != 42 { return 2; }
        if frees(1) != ONES or frees(2) != TWOS { return 3; }
        if allocation_errors() != 0 or duplicate_frees() != 0 { return 4; }
        if cleanup_count() != CLEANUPS { return 5; }
    }
    return result;
}"""

    static let environmentExitHook =
        "\nvoid exit_if_released(int tag, int expected, int expected_cleanups) {\n    int code = frees(tag) == expected && duplicates == 0 && cleanups == expected_cleanups ? 42 : 43;\n#ifdef _WIN32\n    ExitProcess((unsigned int)code);\n#else\n    extern void _exit(int);\n    _exit(code);\n#endif\n}\n"

    // Builds and runs one environment oracle row; `tags` is the oracle's distinct-tag count
    // (0 for a loop that allocates one tag repeatedly).
    static let runEnvironmentOracle name (body: string) (entry: string) (ones: int) (twos: int) (cleanups: int) =
        let tags =
            if ones > 1 then 0
            elif twos > 0 then 2
            else 1

        let source =
            environmentSource
                .Replace("BODY", body)
                .Replace("ENTRY", entry)
                .Replace("ONES", string ones)
                .Replace("TWOS", string twos)
                .Replace("CLEANUPS", string cleanups)

        RuntimeSupport.buildAndRunRuntimeWithNative
            name
            source
            (allocationOracle.Replace("tag <= 4", $"tag <= {tags}") + environmentExitHook)
            (RuntimeSupport.expectExit 42)

    // The async oracle: `Hold` keeps a closure across `await runtime.Yield()`; with FRAME_SLOTS 3
    // the runtime cancels the suspended frame (the continuation is never reached), with 8 it
    // completes. Either way every capture is released once and a `must_drop` local cleans once.
    static let asyncEnvironmentSource =
        """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_after(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func after_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
type Work = func take(): i32;
type Job = must_drop func take(): i32;
type Suspending = func take(): i32 suspends;
struct Holder { W: Work; Id: i32; }
union Slot { Empty, Full(Work) }
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "count semantic cleanup independently of backing release" { mark_cleanup(self.Value); }
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Sum(take xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); }
func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
func Make(tag: i32, in storage: Allocator): List[i32] {
    unsafe "tag the captured list storage" { tag_next(tag); }
    var xs = List[i32].Create(2) catch { _ => trap, };
    xs.AddReserved(1);
    xs.AddReserved(2);
    return xs;
}
func MakeArray(tag: i32, in storage: Allocator): OwnedArray[i32] {
    unsafe "tag the captured array storage" { tag_next(tag); }
    return OwnedArray[i32].Create(2, |i| 42) catch { _ => trap, };
}
func Release(take r: Resource, take values: OwnedArray[i32]): i32 { r.Close(); return Head(values.AsSpan()); }
func Pass(take w: Work): Work { return w; }
func Drain(take fs: List[Work]): i32 { var total = 0; for f in take fs { total = total + f(); } return total; }
func Hold[C](runtime: Runtime[C], in storage: Allocator): i32 {
    BODY
}
func Serve[C](runtime: Runtime[C], in storage: Allocator): i32 {
    let result = await Hold(runtime, in: storage);
    return result;
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, },
        _ => 0,
    };
}
export func Main(in storage: Allocator): i32 {
    let config = RuntimeConfig.Create(1, 8, FRAME_SLOTS, 4096) catch { _ => trap, };
    let result = RuntimeHost.Run[_,i32,i32](
        config,
        |runtime| try await Serve(runtime, in: storage),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
    unsafe "every captured allocation is released exactly once after terminal runtime drain" {
        if result != 42 { return 3; }
        if body_count() != 1 { return 4; }
        if after_count() != EXPECT_AFTER { return 5; }
        if cleanup_count() != CLEANUPS { return 6; }
        if frees(1) != 1 or duplicate_frees() != 0 { return 7; }
        if allocation_errors() != 0 { return 8; }
        return 42;
    }
}"""

    [<Theory>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``borrowed generic nested storage patterns keep one holder owner on return and failure``(failHere: bool) =
        let source =
            borrowedSource.Replace("FAIL_HERE", if failHere then "true" else "false")

        let native = allocationOracle.Replace("tag <= 4", "tag <= 2")

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"runtime-borrowed-pattern-{failHere}"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Theory>]
    [<InlineData(3, 0)>]
    [<InlineData(8, 1)>]
    member _.``Change replacement has one final caller owner on completion and cancellation``(slots: int, after: int) =
        let source =
            replacementSource.Replace("FRAME_SLOTS", string slots).Replace("EXPECT_AFTER", string after)

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"runtime-change-replacement-{slots}"
            source
            allocationOracle
            (RuntimeSupport.expectExit 42)

    // ERA1 A35 (K56) and A37 (decision EI-CANCEL-MUSTDROP): an awaited Take callable
    // invocation is a cancellation point whose rollback owns the taken callable, and a
    // suspension inside its body is a cancellation exit. The callable's environment owns a
    // Resource that its body registers with `use` before one suspension. Too few frame slots
    // for the callable's own frame: the caller's rollback discharges the taken callable, and
    // so its environment. One more: the suspension inside the body is refused, and the body's
    // registration closes the Resource. Eight: the body completes and its registration closes
    // it. The named-function rows are the control, with the Resource as a `take` argument.
    // Every path closes the Resource exactly once. Since CALLABLE-ENV-DROP-001 the callable
    // that took the Resource is `must_drop` (SEM418 otherwise), so its local is bound with
    // `use` (SEM166 for `let`): "local" invokes that registration directly, "use" moves it into
    // a second one, and "parameter" passes it on.
    [<Theory;
      InlineData("function", 2, 0, 0, 21);
      InlineData("function", 3, 1, 0, 21);
      InlineData("function", 8, 1, 1, 42);
      InlineData("local", 2, 0, 0, 21);
      InlineData("local", 3, 1, 0, 21);
      InlineData("local", 8, 1, 1, 42);
      InlineData("parameter", 3, 0, 0, 21);
      InlineData("parameter", 4, 1, 0, 21);
      InlineData("parameter", 8, 1, 1, 42);
      InlineData("use", 2, 0, 0, 21);
      InlineData("use", 3, 1, 0, 21);
      InlineData("use", 8, 1, 1, 42)>]
    member _.``an awaited Take callable is discharged once on completion and cancellation``
        (form: string, slots: int, body: int, after: int, result: int)
        =
        // The suspending body: the closure's in the callable forms, a named function's in the
        // control form.
        let suspendingBody =
            """{
        use held = take resource;
        unsafe "the body started" { mark_body(); }
        await runtime.Yield();
        unsafe "the body resumed" { mark_after(); }
        return 21;
    }"""

        let closure = $"use w: Work = [take resource, runtime] || {suspendingBody};"

        let invoke, call =
            match form with
            | "function" ->
                $"func Body[C](take resource: Resource, runtime: Runtime[C]): i32 {suspendingBody}",
                "let v = await Body(take resource, runtime); return v + 21;"
            | "local" -> "", $"{closure} return await w() + 21;"
            | "parameter" ->
                "func Await(take w: Work): i32 { return await w(); }",
                $"{closure} let v = await Await(take w); return v + 21;"
            | _ -> "", $"{closure} use held = take w; let v = await held(); return v + 21;"

        let source =
            suspendingCallableSource
                .Replace("INVOKE", invoke)
                .Replace("CALL", call)
                .Replace("FRAME_SLOTS", string slots)
                .Replace("EXPECT_RESULT", string result)
                .Replace("EXPECT_BODY", string body)
                .Replace("EXPECT_AFTER", string after)

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"runtime-awaited-take-callable-{form}-{slots}"
            source
            (allocationOracle.Replace("tag <= 4", "tag <= 0"))
            (RuntimeSupport.expectExit 42)

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``token join aliases preserve backing until its owners release it once``(flag: bool) =
        let source =
            """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
struct Holder { Left: MutableSpan[i32]; Right: MutableSpan[i32]; }
struct Storage { Values: OwnedArray[i32]; }
func Make(tag: i32, in storage: Allocator): OwnedArray[i32] {
    unsafe "tag each independently owned allocation" { tag_next(tag); }
    return OwnedArray[i32].Create(1, |i| 7) catch { _ => trap, };
}
func Owned(flag: bool, in storage: Allocator): Storage {
    return match flag { true => Storage { Values: Make(3) }, false => Storage { Values: Make(3) }, };
}
func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .Some(v) => v, .None => 0, }; }
func W(s: MutableSpan[i32], value: i32) { unsafe "index 0 is within the span" { s.AsPointer().Offset(0).Write(value); } }
func Run(flag: bool, in storage: Allocator): i32 {
    var a = Make(1);
    var b = Make(2);
    let control = Owned(flag);
    var h = Holder { Left: a.AsMutableSpan(), Right: b.AsMutableSpan() };
    { let selected = match flag { true => h.Left, false => h.Right, }; let alias = selected; W(alias, 42); }
    let other = match flag { true => Head(h.Right.AsSpan()), false => Head(h.Left.AsSpan()), };
    let actual = match flag { true => Head(h.Left.AsSpan()), false => Head(h.Right.AsSpan()), };
    W(h.Left, 11);
    unsafe "loans owe no final backing release while the owning arrays live" {
        if actual != 42 or other != 7 or Head(h.Left.AsSpan()) != 11 or Head(control.Values.AsSpan()) != 7 { return 1; }
        if frees(1) != 0 or frees(2) != 0 or frees(3) != 0 { return 2; }
    }
    return actual;
}
export func Main(in storage: Allocator): i32 {
    let actual = Run(FLAG);
    unsafe "borrowed aliases and the true owned result each leave one final owner" {
        if actual != 42 or duplicate_frees() != 0 or allocation_errors() != 0 { return 3; }
        if frees(1) != 1 or frees(2) != 1 or frees(3) != 1 { return 4; }
        if cleanup_count() != 0 { return 5; }
    }
    return actual;
}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"token-join-backing-{flag}"
            (source.Replace("FLAG", if flag then "true" else "false"))
            (allocationOracle.Replace("tag <= 4", "tag <= 3"))
            (RuntimeSupport.expectExit 42)


    [<Theory; InlineData(false, false); InlineData(false, true); InlineData(true, false); InlineData(true, true)>]
    member _.``consumed storage payload use discharges once on return and typed failure``
        (fromList: bool, failHere: bool)
        =
        let owner, initializer, make =
            if fromList then
                "List[Resource]",
                "OwnedArray[Resource].FromList(take incoming)",
                "use items = List[Resource].Create(1) catch { _ => trap, }; items.AddReserved(Resource { View: span }); return take items;"
            else
                "Box[Resource]",
                "incoming.IntoInner()",
                "return Box[Resource].Create(Resource { View: span }) catch { _ => trap, };"

        let source =
            $"""@link(test) module Main;
import Std.Kernel.{{Discharge}};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
union E {{ Bad }}
@must_drop struct Resource {{
    View: Span[u8];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{
        unsafe "count semantic cleanup separately from backing release" {{ mark_cleanup(7); }}
    }}
}}
enum ResourceDischarge {{ Value }}
conform ResourceDischarge to Discharge[Resource] {{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap] {{ value.Close(); }}
}}
func Head(s: Span[u8]): u8 {{ return match s.GetChecked(0) {{ .Some(value) => value, .None => 0, }}; }}
func Make(span: Span[u8], using policy: ResourceDischarge, in storage: Allocator): {owner} {{
    unsafe "tag the transferred carrier" {{ tag_next(2); }}
    {make}
}}
func Go(take incoming: {owner}, failHere: bool): i32 fails E {{
    use payload = {initializer};
    if failHere {{ fail E.Bad; }}
    return 42;
}}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 {{
    unsafe "tag the independently live referent" {{ tag_next(1); }}
    let values = OwnedArray[u8].Create(1, |i| 42) catch {{ _ => trap, }};
    let actual = Go(Make(values.AsSpan()), {if failHere then "true" else "false"}) catch {{ _ => 42, }};
    unsafe "the carrier and payload are discharged while the referent stays live" {{
        if actual != 42 or cleanup_count() != 1 or frees(2) != 1 or frees(1) != 0 {{ return 1; }}
    }}
    return i32.From(Head(values.AsSpan()));
}}
export func Main(in storage: Allocator): i32 {{
    let policy = ResourceDischarge.Value;
    let actual = Run(policy: policy);
    unsafe "every owner has one final release on both controlled exits" {{
        if actual != 42 or cleanup_count() != 1 or frees(1) != 1 or frees(2) != 1 {{ return 2; }}
        if duplicate_frees() != 0 or allocation_errors() != 0 {{ return 3; }}
    }}
    return actual;
}}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"use-consumed-storage-{fromList}-{failHere}"
            source
            (allocationOracle.Replace("tag <= 4", "tag <= 2"))
            (RuntimeSupport.expectExit 42)

    // Nested extraction in a loop: the first iteration returns and continues, the second
    // fails with a typed failure that the caller catches. Each iteration reads its payload
    // before the exit, discharges its payload exactly once and frees its own carrier
    // exactly once, while the referent stays live; no duplicate or unknown release.
    [<Theory; InlineData(false); InlineData(true)>]
    member _.``consumed storage extraction in a loop discharges each iteration once``(fromList: bool) =
        let owner, initializer, make =
            if fromList then
                "List[Resource]",
                "OwnedArray[Resource].FromList(take incoming)",
                "use items = List[Resource].Create(1) catch { _ => trap, }; items.AddReserved(Resource { View: span }); return take items;"
            else
                "Box[Resource]",
                "incoming.IntoInner()",
                "return Box[Resource].Create(Resource { View: span }) catch { _ => trap, };"

        let read =
            if fromList then
                "match payload.AsSpan().GetChecked(0) { .Some(item) => Head(item.View), .None => 0, }"
            else
                "Head(payload.View)"

        let source =
            $"""@link(test) module Main;
import Std.Kernel.{{Discharge}};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
union E {{ Bad }}
@must_drop struct Resource {{
    View: Span[u8];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{
        unsafe "count semantic cleanup separately from backing release" {{ mark_cleanup(7); }}
    }}
}}
enum ResourceDischarge {{ Value }}
conform ResourceDischarge to Discharge[Resource] {{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap] {{ value.Close(); }}
}}
func Head(s: Span[u8]): u8 {{ return match s.GetChecked(0) {{ .Some(value) => value, .None => 0, }}; }}
func Make(span: Span[u8], tag: i32, using policy: ResourceDischarge, in storage: Allocator): {owner} {{
    unsafe "tag this iteration's carrier" {{ tag_next(tag); }}
    {make}
}}
func Go(take incoming: {owner}, failHere: bool): i32 fails E {{
    use payload = {initializer};
    let seen = {read};
    if failHere {{ fail E.Bad; }}
    return i32.From(seen);
}}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 {{
    unsafe "tag the independently live referent" {{ tag_next(1); }}
    let values = OwnedArray[u8].Create(1, |i| 42) catch {{ _ => trap, }};
    var total: i32 = 0;
    var round: i32 = 0;
    while round < 2 {{
        let actual = Go(Make(values.AsSpan(), round + 2), round == 1) catch {{ _ => 0, }};
        total = total + actual;
        round = round + 1;
        unsafe "each finished iteration discharged and freed its own carrier once" {{
            if cleanup_count() != round or frees(round + 1) != 1 or frees(1) != 0 {{ return 1; }}
        }}
        if round == 1 {{ continue; }}
        total = total + 0;
    }}
    if total != 42 {{ return 4; }}
    return i32.From(Head(values.AsSpan()));
}}
export func Main(in storage: Allocator): i32 {{
    let policy = ResourceDischarge.Value;
    let actual = Run(policy: policy);
    unsafe "every owner has one final release on both iterations" {{
        if actual != 42 or cleanup_count() != 2 or frees(1) != 1 or frees(2) != 1 or frees(3) != 1 {{ return 2; }}
        if duplicate_frees() != 0 or allocation_errors() != 0 {{ return 3; }}
    }}
    return actual;
}}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"use-consumed-storage-loop-{fromList}"
            source
            (allocationOracle.Replace("tag <= 4", "tag <= 3"))
            (RuntimeSupport.expectExit 42)

    // A controlled Panic after the extraction: the runtime recovers it, the payload is
    // discharged exactly once, and the carrier and the referent are freed once each.
    [<Theory; InlineData(false); InlineData(true)>]
    member _.``consumed storage extraction discharges once on a controlled Panic``(fromList: bool) =
        let owner, initializer, make =
            if fromList then
                "List[Resource]",
                "OwnedArray[Resource].FromList(take incoming)",
                "use items = List[Resource].Create(1) catch { _ => trap, }; items.AddReserved(Resource { View: span }); return take items;"
            else
                "Box[Resource]",
                "incoming.IntoInner()",
                "return Box[Resource].Create(Resource { View: span }) catch { _ => trap, };"

        let source =
            $"""@link(test) module Main;
import Std.Kernel.{{Discharge}};
import Std.Runtime.{{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError}};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {{
    View: Span[u8];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{
        unsafe "count semantic cleanup separately from backing release" {{ mark_cleanup(7); }}
    }}
}}
enum ResourceDischarge {{ Value }}
conform ResourceDischarge to Discharge[Resource] {{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap] {{ value.Close(); }}
}}
enum RejectedBodyDischarge {{ Value }}
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {{
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {{
        use owned = take rejected;
        return;
    }}
}}
func Config(): RuntimeConfig {{ return RuntimeConfig.Create(1, 4, 4, 4096) catch {{ _ => trap, }}; }}
func Make(span: Span[u8], using policy: ResourceDischarge, in storage: Allocator): {owner} {{
    unsafe "tag the transferred carrier" {{ tag_next(2); }}
    {make}
}}
func Go(take incoming: {owner}, index: usize): i32 {{
    use payload = {initializer};
    let values: [i32; 1] = [42];
    return values[index];
}}
func Body[C](index: usize, runtime: Runtime[C], using policy: ResourceDischarge, in storage: Allocator): i32 {{
    await runtime.Yield();
    unsafe "tag the referent that outlives the extraction" {{ tag_next(1); }}
    let values = OwnedArray[u8].Create(1, |i| 42) catch {{ _ => trap, }};
    return Go(Make(values.AsSpan()), index);
}}
func Recover(take error: RuntimeRunError[i32]): i32 {{
    return match error {{ .Panicked(_) => 1, _ => 0, }};
}}
export func Main(in storage: Allocator): i32 {{
    let policy = ResourceDischarge.Value;
    let index: usize = 2;
    let result = RuntimeHost.Run[_,i32,i32](
        Config(),
        [index, policy, storage] |runtime| await Body(index, runtime, policy: policy, in: storage),
        in: storage,
    ) catch {{ error => Recover(take error), }};
    unsafe "the Panic discharged the payload once and freed the carrier and the referent once" {{
        if result != 1 {{ return 1; }}
        if cleanup_count() != 1 or frees(2) != 1 or frees(1) != 1 {{ return 2; }}
        if duplicate_frees() != 0 {{ return 3; }}
    }}
    return 42;
}}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"use-consumed-storage-panic-{fromList}"
            source
            (allocationOracle.Replace("tag <= 4", "tag <= 2"))
            (RuntimeSupport.expectExit 42)

    // A callback stores a view of b (23) into its Change capture chosen, then completes
    // normally (0), with a propagated failure (1), with a caught failure (2) or with a
    // controlled Panic (3). The chosen source survives each completion it returns from,
    // a later replacement with the preallocated c (42) reads c, and each owner (a 11,
    // b 23, c 42) is freed exactly once on every path.
    [<Theory; InlineData(0, 42); InlineData(1, 11); InlineData(2, 42); InlineData(3, 1)>]
    member _.``callback stored view keeps its source through every completion and frees each owner once``
        (mode: int, expected: int)
        =
        let source =
            """@link(test) module Main;
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
enum Problem { Stop }
func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; }
func Make(tag: i32, value: i32, in storage: Allocator): OwnedArray[i32] {
    unsafe "tag the next owner" { tag_next(tag); }
    return OwnedArray[i32].Create(2, [value] |i| value) catch { _ => trap, };
}
func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 0, .Some(v) => v, }; }
func Choose(mode: i32, index: usize, in storage: Allocator): i32 fails Problem {
    let a = Make(1, 11, in: storage);
    let b = Make(2, 23, in: storage);
    let c = Make(3, 42, in: storage);
    var chosen = a.AsSpan();
    let before = Head(chosen);
    var pick: scoped func change(): i32 fails Problem = [change chosen, b, mode, index] || {
        chosen = b.AsSpan();
        if mode == 1 or mode == 2 { fail .Stop; }
        if mode == 3 { let values: [i32; 1] = [0]; return values[index]; }
        return 0;
    };
    var status: i32 = 0;
    if mode == 2 { status = pick() catch { _ => 5, }; } else { status = try pick(); }
    let after = Head(chosen);
    chosen = c.AsSpan();
    let replaced = Head(chosen);
    unsafe "no owner is released while the views live" {
        if frees(1) != 0 or frees(2) != 0 or frees(3) != 0 { return 1; }
    }
    if before != 11 or after != 23 or replaced != 42 { return 2; }
    if mode == 2 and status != 5 { return 6; }
    if mode != 2 and status != 0 { return 6; }
    return 42;
}
func Body[C](mode: i32, index: usize, runtime: Runtime[C], in storage: Allocator): i32 {
    await runtime.Yield();
    return Choose(mode, index, in: storage) catch { _ => 11, };
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error { .Panicked(_) => 1, _ => 0, };
}
export func Main(in storage: Allocator): i32 {
    let mode: i32 = MODE;
    let index: usize = 2;
    let result = RuntimeHost.Run[_,i32,i32](
        Config(),
        [mode, index, storage] |runtime| await Body(mode, index, runtime, in: storage),
        in: storage,
    ) catch { error => Recover(take error), };
    unsafe "every owner is freed exactly once on every completion" {
        if result != EXPECTED { return 3; }
        if frees(1) != 1 or frees(2) != 1 or frees(3) != 1 { return 4; }
        if duplicate_frees() != 0 or allocation_errors() != 0 { return 5; }
    }
    return 42;
}"""
                .Replace("MODE", string mode)
                .Replace("EXPECTED", string expected)

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"callback-stored-view-completion-{mode}"
            source
            (allocationOracle.Replace("tag <= 4", "tag <= 3"))
            (RuntimeSupport.expectExit 42)

    // FromList extraction boundaries: an empty and a two-element list discharge exactly
    // their elements once and free the carrier once.
    [<Theory; InlineData(0); InlineData(2)>]
    member _.``consumed storage FromList boundaries discharge every element once``(elements: int) =
        let adds = String.replicate elements "items.AddReserved(Resource { View: span }); "

        let source =
            $"""@link(test) module Main;
import Std.Kernel.{{Discharge}};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {{
    View: Span[u8];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{
        unsafe "count semantic cleanup separately from backing release" {{ mark_cleanup(7); }}
    }}
}}
enum ResourceDischarge {{ Value }}
conform ResourceDischarge to Discharge[Resource] {{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap] {{ value.Close(); }}
}}
func Head(s: Span[u8]): u8 {{ return match s.GetChecked(0) {{ .Some(value) => value, .None => 0, }}; }}
func Make(span: Span[u8], using policy: ResourceDischarge, in storage: Allocator): List[Resource] {{
    unsafe "tag the carrier" {{ tag_next(2); }}
    use items = List[Resource].Create(2) catch {{ _ => trap, }};
    {adds}return take items;
}}
func Go(take incoming: List[Resource]): i32 {{
    use payload = OwnedArray[Resource].FromList(take incoming);
    return i32.Truncate(payload.Count());
}}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 {{
    unsafe "tag the independently live referent" {{ tag_next(1); }}
    let values = OwnedArray[u8].Create(1, |i| 42) catch {{ _ => trap, }};
    let count = Go(Make(values.AsSpan()));
    unsafe "the carrier and its elements are discharged while the referent stays live" {{
        if count != {elements} or cleanup_count() != {elements} or frees(2) != 1 or frees(1) != 0 {{ return 1; }}
    }}
    return i32.From(Head(values.AsSpan()));
}}
export func Main(in storage: Allocator): i32 {{
    let policy = ResourceDischarge.Value;
    let actual = Run(policy: policy);
    unsafe "every owner has one final release" {{
        if actual != 42 or cleanup_count() != {elements} or frees(1) != 1 or frees(2) != 1 {{ return 2; }}
        if duplicate_frees() != 0 or allocation_errors() != 0 {{ return 3; }}
    }}
    return actual;
}}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"use-consumed-storage-fromlist-{elements}"
            source
            (allocationOracle.Replace("tag <= 4", "tag <= 2"))
            (RuntimeSupport.expectExit 42)

    [<Theory;
      InlineData(false, false);
      InlineData(false, true);
      InlineData(true, false);
      InlineData(true, true);
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``source free consumed storage helpers transport exact cleanup and execute both exits``
        (fromList: bool, failHere: bool)
        =
        Helpers.withArtifactRoot $"use-storage-import-{fromList}-{failHere}" (fun root ->
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory
            let target = Target.admittedHost () |> Helpers.get
            let library = Path.Combine(root, "carrier")

            for directory in
                [ Path.Combine(root, "src")
                  Path.Combine(library, "src")
                  Path.Combine(library, "vendor") ] do
                Directory.CreateDirectory directory |> ignore

            let producerPath = Path.Combine(library, "src", "carrier.buk")

            File.WriteAllText(
                producerPath,
                """@link(test) module Carrier;
import Std.Kernel.{Discharge};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export union E { Bad }
@must_drop export struct Resource {
    View: Span[u8];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "count semantic cleanup separately from backing release" { mark_cleanup(7); }
    }
}
export enum ResourceDischarge { Value }
conform ResourceDischarge to Discharge[Resource] {
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap] { value.Close(); }
}
export func Tag(value: i32) [noalloc, no_panic, no_trap] { unsafe "tag one test owner" { tag_next(value); } }
export func Frees(tag: i32): i32 [noalloc, no_panic, no_trap] { unsafe "observe backing release" { return frees(tag); } }
export func Cleanups(): i32 [noalloc, no_panic, no_trap] { unsafe "observe semantic discharge" { return cleanup_count(); } }
export func Errors(): i32 [noalloc, no_trap] { unsafe "observe allocation errors" { return allocation_errors() + duplicate_frees(); } }
export func MakeBox(span: Span[u8], in storage: Allocator): Box[Resource] {
    Tag(2);
    return Box[Resource].Create(Resource { View: span }) catch { _ => trap, };
}
export func MakeList(span: Span[u8], using policy: ResourceDischarge, in storage: Allocator): List[Resource] {
    Tag(2);
    use items = List[Resource].Create(1) catch { _ => trap, };
    items.AddReserved(Resource { View: span });
    return take items;
}
export func GoBox(take incoming: Box[Resource], failHere: bool): i32 fails E {
    use payload = incoming.IntoInner();
    if failHere { fail E.Bad; }
    return 42;
}
export func GoList(take incoming: List[Resource], failHere: bool): i32 fails E {
    use payload = OwnedArray[Resource].FromList(take incoming);
    if failHere { fail E.Bad; }
    return 42;
}
            """
            )

            let helper = if fromList then "GoList" else "GoBox"

            let make =
                if fromList then
                    "MakeList(values.AsSpan(), policy: policy)"
                else
                    "MakeBox(values.AsSpan())"

            let consumer =
                $"""module Main;
import Carrier.{{Resource,ResourceDischarge,MakeBox,MakeList,GoBox,GoList,Tag,Frees,Cleanups,Errors}};
func Head(s: Span[u8]): u8 {{ return match s.GetChecked(0) {{ .Some(value) => value, .None => 0, }}; }}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 {{
    Tag(1);
    let values = OwnedArray[u8].Create(1, |i| 42) catch {{ _ => trap, }};
    let actual = {helper}({make}, {if failHere then "true" else "false"}) catch {{ _ => 42, }};
    if actual != 42 or Cleanups() != 1 or Frees(2) != 1 or Frees(1) != 0 {{ return 1; }}
    return i32.From(Head(values.AsSpan()));
}}
export func Main(in storage: Allocator): i32 {{
    let policy = ResourceDischarge.Value;
    let actual = Run(policy: policy);
    if actual != 42 or Cleanups() != 1 or Frees(1) != 1 or Frees(2) != 1 or Errors() != 0 {{ return 2; }}
    return actual;
}}"""

            let consumerPath = Path.Combine(root, "src", "main.buk")
            File.WriteAllText(consumerPath, consumer)
            let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
            let nativeSource = Path.Combine(library, "vendor", "oracle.c")
            let nativeObject = Path.Combine(library, "vendor", "oracle" + extension)
            File.WriteAllText(nativeSource, allocationOracle.Replace("tag <= 4", "tag <= 2"))

            let start =
                ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

            Helpers.nativeCCompileArguments nativeSource nativeObject
            |> List.iter start.ArgumentList.Add

            use compiler = Process.Start start
            let error = compiler.StandardError.ReadToEnd()
            compiler.WaitForExit()
            Assert.True(compiler.ExitCode = 0, error)

            let kernelFrom directory =
                Path.GetRelativePath(directory, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                $"""[package]
name = "precision-carrier"
kind = "library"
root = "src"
[dependencies]
kernel = {{ path = "{kernelFrom library}" }}
[unsafe]
reasons = "strict"
raw_ffi = "audited"
raw_ffi_modules = ["Carrier"]
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "oracle" }}]
[native.test.targets."{target.Triple}".inputs.oracle]
kind = "object-file"
path = "vendor/oracle{extension}"
            """
            )

            let manifest = Path.Combine(root, "buk.toml")

            File.WriteAllText(
                manifest,
                $"""[package]
name = "precision-consumer"
kind = "executable"
root = "src"
entry = "src/main.buk"
[dependencies]
carrier = {{ path = "carrier" }}
kernel = {{ path = "{kernelFrom root}" }}
            """
            )

            Service.grantResolvedAuthority manifest [ "precision-carrier"; "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

            let output = Path.Combine(root, "out")
            let artifact = Service.build manifest output |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
            File.Delete producerPath
            File.Delete consumerPath
            Assert.False(File.Exists producerPath)
            Assert.False(File.Exists consumerPath)

            let compiled =
                Service.compilePublishedSourceFree
                    target
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes consumer)
                    [ StableKey.create "precision-carrier" |> Helpers.get,
                      Path.Combine(output, "precision-carrier.bki"),
                      true
                      StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                      Path.Combine(output, "Buk.Std.Kernel.bki"),
                      true ]
                |> Helpers.get

            for name in [ "GoBox"; "GoList" ] do
                let declaration = compiled.ProjectionDeclarations |> List.find (_.Name >> (=) name)

                let cleanupKey =
                    match declaration.Shape with
                    | FunctionDeclaration { TakeFailureDispositions = [ 0, [ DischargedContract key ] ] } -> key
                    | other -> failwithf "expected one transported discharge for %s, got %A" name other

                let imported =
                    compiled.ProjectionBound.ImportedFunctions
                    |> List.find (fun function' ->
                        function'.DeclarationKey = StableKey.value declaration.DeclarationKey)

                let cleanup =
                    match imported.TakeFailureDispositions with
                    | [ 0, [ Discharged cleanup ] ] -> cleanup
                    | other -> failwithf "expected one imported discharge for %s, got %A" name other

                let cleanupHeader =
                    compiled.ProjectionBound.ImportedFunctions
                    |> List.find (fun function' -> function'.FunctionId = cleanup)

                Assert.True cleanupHeader.IsCleanup
                Assert.Equal(StableKey.value cleanupKey, cleanupHeader.DeclarationKey)

                let hir =
                    (Hir.value compiled.Hir).ImportedFunctions
                    |> List.find (fun function' -> function'.FunctionId = imported.FunctionId)

                Assert.Equal<(int * TakeFailureDisposition list) list>(
                    imported.TakeFailureDispositions,
                    hir.TakeFailureDispositions
                )
                // MIR keeps reachable imports. Each theory row calls one helper;
                // both transported HIR contracts are checked above.
                if name = (if fromList then "GoList" else "GoBox") then
                    let mir =
                        (Pipeline.value compiled.Mir).ImportedFunctions
                        |> List.find (fun function' -> function'.FunctionId = imported.FunctionId)

                    Assert.Equal<(int * TakeFailureDisposition list) list>(
                        imported.TakeFailureDispositions,
                        mir.TakeFailureDispositions
                    )

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    [ nativeObject ]
                    (Path.Combine(root, "source-free"))

            Assert.Equal(42, Helpers.run executable))

    [<Theory;
      InlineData("box");
      InlineData("list");
      InlineData("fixed-box");
      InlineData("temporary-box");
      InlineData("temporary-array-box");
      InlineData("box-list");
      InlineData("nested-box");
      InlineData("generic-box");
      InlineData("field-box");
      InlineData("generic-field-box")>]
    member _.``result carrier identity preserves payload backing and exactly one final reclaim``(shape: string) =
        let carrier =
            match shape with
            | "box" ->
                "let call: func(take Box[Span[u8]]): Box[Span[u8]] = Identity; let box = Box[Span[u8]].Create(a.AsSpan()) catch { _ => trap, }; let result = call(take box); let read = i32.From(Head(result.IntoInner()));"
            | "list" ->
                "var items = List[MutableSpan[u8]].Create(1) catch { _ => trap, }; items.AddReserved(a.AsMutableSpan()); let result = Id(take items); var read: i32 = 0; for s in take result { read = read + i32.From(Head(s.AsSpan())); }"
            | "fixed-box" ->
                "let box = Box[Span[u8]].Create(a.AsSpan()) catch { _ => trap, }; let items: [Box[Span[u8]]; 1] = [take box]; let result = Id(take items); let payload: Span[u8] = result[0].Get(); let read = i32.From(Head(payload)); unsafe \"Box backing survives the non-consuming payload read\" { if frees(2) != 0 { return 4; } }"
            | "temporary-box" ->
                "let read = i32.From(Head(Make(a.AsSpan()).Get())); unsafe \"the temporary Box ends with its observing statement\" { if frees(2) != 1 { return 4; } }"
            | "temporary-array-box" ->
                "let read = i32.From(Head(MakeArray(a.AsSpan())[0].Get())); unsafe \"the temporary array reclaims its Box with the statement\" { if frees(2) != 1 { return 4; } }"
            | "box-list" ->
                "var items = List[Span[u8]].Create(1) catch { _ => trap, }; items.AddReserved(a.AsSpan()); unsafe \"tag the outer Box separately from its list payload\" { tag_next(3); } let box = Box[List[Span[u8]]].Create(take items) catch { _ => trap, }; let result = Id(take box); let payload = result.IntoInner(); let read = match payload.AsSpan().GetChecked(0) { .Some(s) => i32.From(Head(s)), .None => 0, };"
            | "nested-box" ->
                "let inner = Box[Span[u8]].Create(a.AsSpan()) catch { _ => trap, }; unsafe \"tag the outer Box separately from its Box payload\" { tag_next(3); } let box = Box[Box[Span[u8]]].Create(take inner) catch { _ => trap, }; let result = box.IntoInner(); let read = i32.From(Head(result.IntoInner()));"
            | "generic-box" ->
                "let box = Box[Span[u8]].Create(a.AsSpan()) catch { _ => trap, }; let result = Id[Box[Span[u8]]](take box); let read = i32.From(Head(result.IntoInner()));"
            | "field-box" ->
                "let box = Box[Span[u8]].Create(a.AsSpan()) catch { _ => trap, }; let holder = Holder { Value: take box }; let result = Id(take holder); let read = i32.From(Head(result.Value.Get()));"
            | "generic-field-box" ->
                "let box = Box[Span[u8]].Create(a.AsSpan()) catch { _ => trap, }; let holder = Wrapper[Box[Span[u8]]] { Value: take box }; let result = Id(take holder); let read = i32.From(Head(result.Value.Get()));"
            | other -> failwithf "unknown carrier fixture %s" other

        let source =
            """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
func Id[T](take value: T): T { return value; }
struct Holder { Value: Box[Span[u8]]; }
struct Wrapper[T] { Value: T; }
func Identity(take value: Box[Span[u8]]): Box[Span[u8]] { return value; }
func Make(s: Span[u8], in storage: Allocator): Box[Span[u8]] { return Box[Span[u8]].Create(s) catch { _ => trap, }; }
func MakeArray(s: Span[u8], in storage: Allocator): [Box[Span[u8]]; 1] { return [Make(s)]; }
func Head(s: Span[u8]): u8 { return match s.GetChecked(0) { .Some(v) => v, .None => 0, }; }
func Run(in storage: Allocator): i32 {
    unsafe "tag the referent allocation" { tag_next(1); }
    var a = OwnedArray[u8].Create(1, |i| 42) catch { _ => trap, };
    unsafe "tag the carrier allocation" { tag_next(2); }
    CARRIER
    unsafe "the transferred descriptor reads live original backing" {
        if read != 42 or frees(1) != 0 or duplicate_frees() != 0 { return 1; }
    }
    return read;
}
export func Main(in storage: Allocator): i32 {
    let result = Run();
    unsafe "the referent and transferred carrier reclaim exactly once" {
        if result != 42 or frees(1) != 1 or frees(2) != 1 { return 2; }
        if allocation_errors() != 0 or duplicate_frees() != 0 or cleanup_count() != 0 { return 3; }
    }
    return result;
}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"relation-carrier-{shape}"
            (source
                .Replace("CARRIER", carrier)
                .Replace(
                    "if allocation_errors() != 0 or duplicate_frees() != 0 or cleanup_count() != 0",
                    (if shape = "box-list" || shape = "nested-box" then
                         "if frees(3) != 1 or allocation_errors() != 0 or duplicate_frees() != 0 or cleanup_count() != 0"
                     else
                         "if allocation_errors() != 0 or duplicate_frees() != 0 or cleanup_count() != 0")
                ))
            (allocationOracle.Replace(
                "tag <= 4",
                (if shape = "box-list" || shape = "nested-box" then
                     "tag <= 3"
                 else
                     "tag <= 2")
            ))
            (RuntimeSupport.expectExit 42)

    // PR69 review A1/A2/A9 (EDGE-RECLAIM-001, BP-NESTED-STORAGE): storage bound per loop
    // iteration, a statement temporary in a loop, and IntoInner on a computed receiver each
    // reclaim every allocation exactly once. Tag 2 marks the payload allocations and tag 3
    // the Box allocations; `twos`/`threes` are their expected release counts.
    [<Theory;
      InlineData("while-let-array", 3, 0);
      InlineData("for-let-array", 3, 0);
      InlineData("temporary-array", 3, 0);
      InlineData("boxed-array", 3, 3);
      InlineData("catch-into-inner", 1, 1);
      InlineData("reentry-into-inner", 1, 1)>]
    member _.``loop storage and computed IntoInner receivers reclaim each allocation once``
        (shape: string, twos: int, threes: int)
        =
        let body =
            match shape with
            | "while-let-array" ->
                "var i = 0; while i < 3 { unsafe \"tag the row\" { tag_next(2); } let row = OwnedArray[u8].Create(4, |j| 1) catch { _ => trap, }; if row.Count() == 4 { total = total + 14; } i = i + 1; }"
            | "for-let-array" ->
                "for i in 0..3 { unsafe \"tag the row\" { tag_next(2); } let row = OwnedArray[u8].Create(4, |j| 1) catch { _ => trap, }; if row.Count() == 4 { total = total + 14; } }"
            | "temporary-array" ->
                "var i = 0; while i < 3 { unsafe \"tag the temporary\" { tag_next(2); } if (OwnedArray[u8].Create(1, |j| 42) catch { _ => trap, }).Count() == 1 { total = total + 14; } i = i + 1; }"
            | "boxed-array" ->
                "var i = 0; while i < 3 { unsafe \"tag the payload\" { tag_next(2); } let array = OwnedArray[u8].Create(2, |j| 1) catch { _ => trap, }; unsafe \"tag the Box\" { tag_next(3); } let boxed = Box[OwnedArray[u8]].Create(take array) catch { _ => trap, }; if boxed.Get().Count() == 2 { total = total + 14; } i = i + 1; }"
            | "catch-into-inner" ->
                "unsafe \"tag the payload\" { tag_next(2); } let array = OwnedArray[u8].Create(2, |j| 1) catch { _ => trap, }; unsafe \"tag the Box\" { tag_next(3); } let inner = (Box[OwnedArray[u8]].Create(take array) catch { _ => trap, }).IntoInner(); unsafe \"IntoInner reclaims the Box at once\" { if frees(3) != 1 or frees(2) != 0 { return 1; } } if inner.Count() == 2 { total = 42; }"
            | "reentry-into-inner" ->
                "unsafe \"tag the payload\" { tag_next(2); } let array = OwnedArray[u8].Create(2, |j| 1) catch { _ => trap, }; unsafe \"tag the Box\" { tag_next(3); } let held: Result[Box[OwnedArray[u8]], AllocError] = attempt Box[OwnedArray[u8]].Create(take array); let inner = (try held).IntoInner(); unsafe \"IntoInner reclaims the Box at once\" { if frees(3) != 1 or frees(2) != 0 { return 1; } } if inner.Count() == 2 { total = 42; }"
            | other -> failwithf "unknown storage fixture %s" other

        let source =
            """@link(test) module Main;
import Std.Kernel.{Result};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
func Run(in storage: Allocator): i32 fails AllocError {
    var total = 0;
    BODY
    return total;
}
export func Main(in storage: Allocator): i32 {
    let result = Run() catch { _ => 5, };
    unsafe "every allocation is reclaimed exactly once" {
        if result != 42 or frees(2) != TWOS or frees(3) != THREES { return 2; }
        if allocation_errors() != 0 or duplicate_frees() != 0 { return 3; }
    }
    return result;
}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"loop-storage-{shape}"
            (source.Replace("BODY", body).Replace("TWOS", string twos).Replace("THREES", string threes))
            // Tags repeat per iteration: check release counts, not one allocation per tag.
            (allocationOracle.Replace("tag <= 4", "tag <= 0"))
            (RuntimeSupport.expectExit 42)

    // Retires the G10R2 SEM150 declaration oracles (tests/corpus/fail/borrow-fix-g10r2):
    // a Box whose payload owns storage reclaims the payload's storage and the Box once,
    // on scope exit and through Take transfers, generic bodies and interface defaults.
    [<Theory;
      InlineData("ownedarray-drop");
      InlineData("ownedarray-identity");
      InlineData("struct-payload");
      InlineData("array-payload");
      InlineData("box-in-box");
      InlineData("generic-body");
      InlineData("interface-default");
      InlineData("smalllist-payload");
      InlineData("temporary-receiver");
      InlineData("nested-if-let")>]
    member _.``Box payload storage owners reclaim payload and Box exactly once``(shape: string) =
        let body =
            match shape with
            | "ownedarray-drop" -> "{ let b = Box[OwnedArray[u8]].Create(take a) catch { _ => trap, }; } let read = 42;"
            | "ownedarray-identity" ->
                "let b = Box[OwnedArray[u8]].Create(take a) catch { _ => trap, }; let inner = Identity(take b).IntoInner(); let read = i32.From(Head(inner.AsSpan()));"
            | "struct-payload" ->
                "let b = Box[Payload].Create(Payload { Values: take a }) catch { _ => trap, }; let moved = Pass(take b); let inner = moved.IntoInner(); let read = i32.From(Head(inner.Values.AsSpan()));"
            | "array-payload" ->
                "let items: [OwnedArray[u8]; 1] = [take a]; let b = Box[[OwnedArray[u8]; 1]].Create(take items) catch { _ => trap, }; let inner = b.IntoInner(); let read = i32.From(Head(inner[0].AsSpan()));"
            | "box-in-box" ->
                "let b = Box[Box[OwnedArray[u8]]].Create(Box[OwnedArray[u8]].Create(take a) catch { _ => trap, }) catch { _ => trap, }; let read = 42;"
            | "generic-body" -> "let read = Hold(take a);"
            | "interface-default" ->
                "let b = Box[OwnedArray[u8]].Create(take a) catch { _ => trap, }; let p = P { Tag: 1 }; let moved = p.Make(take b); let inner = moved.IntoInner(); let read = i32.From(Head(inner.AsSpan()));"
            | "smalllist-payload" ->
                "let empty = SmallList[OwnedArray[u8], 2].Create(); let b = Box[SmallList[OwnedArray[u8], 2]].Create(take empty) catch { _ => trap, }; let read = i32.From(Head(a.AsSpan()));"
            // IntoInner on a temporary Box (fail/box-take/temporary-receiver retired):
            // the call result is owned, so the Box is reclaimed once and the payload moves out.
            | "temporary-receiver" ->
                "let inner = Inner(take a).IntoInner(); let read = i32.From(Head(inner.AsSpan()));"
            // A storage let in a nested control scope (SEM151 retired by EDGE-RECLAIM-001
            // in PR69) is reclaimed once at that scope's end.
            | "nested-if-let" ->
                "if a.Count() == 1 { let b = Box[OwnedArray[u8]].Create(take a) catch { _ => trap, }; } let read = 42;"
            | other -> failwithf "unknown Box payload fixture %s" other

        // box-in-box tags the inner Box 2 and the outer Box 3 (argument evaluation order).
        let boxes = if shape = "box-in-box" then 3 else 2

        let source =
            """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
struct Payload { Values: OwnedArray[u8]; }
interface Wrap { func Make(self, take value: Box[OwnedArray[u8]]): Box[OwnedArray[u8]] { return value; } }
struct P { Tag: u8; }
conform P to Wrap {}
func Identity(take value: Box[OwnedArray[u8]]): Box[OwnedArray[u8]] { return value; }
func Pass(take value: Box[Payload]): Box[Payload] { return value; }
func Head(s: Span[u8]): u8 { return match s.GetChecked(0) { .Some(v) => v, .None => 0, }; }
func Hold[T](take value: T, in storage: Allocator): i32 {
    unsafe "tag the generic Box" { tag_next(2); }
    let b = Box[T].Create(take value) catch { _ => trap, };
    return 42;
}
func Run(in storage: Allocator): i32 {
    unsafe "tag the payload storage" { tag_next(1); }
    let a = OwnedArray[u8].Create(1, |i| 42) catch { _ => trap, };
    unsafe "tag the Box" { tag_next(2); }
    BODY
    unsafe "the payload storage is live while it is read" {
        if read != 42 or duplicate_frees() != 0 { return 1; }
    }
    return read;
}
export func Main(in storage: Allocator): i32 {
    let result = Run();
    unsafe "payload storage and every Box reclaim exactly once, without semantic cleanup" {
        if result != 42 { return 2; }
        if frees(1) != 1 or frees(2) != 1 or (BOXES == 3 and frees(3) != 1) { return 3; }
        if allocation_errors() != 0 or duplicate_frees() != 0 or cleanup_count() != 0 { return 4; }
    }
    return result;
}"""

        let body =
            if shape = "box-in-box" then
                body.Replace(
                    "Box[Box[OwnedArray[u8]]].Create(Box[OwnedArray[u8]].Create(take a) catch { _ => trap, })",
                    "Box[Box[OwnedArray[u8]]].Create(Inner(take a))"
                )
            else
                body

        let source =
            source
                .Replace("BODY", body)
                .Replace("BOXES", string boxes)
                .Replace(
                    "func Run(",
                    "func Inner(take a: OwnedArray[u8], in storage: Allocator): Box[OwnedArray[u8]] { let inner = Box[OwnedArray[u8]].Create(take a) catch { _ => trap, }; unsafe \"tag the outer Box\" { tag_next(3); } return inner; }
func Run("
                )

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"box-payload-storage-{shape}"
            source
            (allocationOracle.Replace("tag <= 4", $"tag <= {boxes}"))
            (RuntimeSupport.expectExit 42)

    // PR69 review A9 (EDGE-RECLAIM-001, BP-NESTED-STORAGE): a Box whose payload owns storage
    // (OwnedArray or List) reclaims payload and Box exactly once on a typed failure exit, a
    // Panic exit, break and continue, and as a field of a user struct or a union payload,
    // including the old Box when the field or the union value is overwritten. Tags 1/2 mark the
    // first payload and Box, 3/4 a replacement. A Panic cell runs the body under a caller that
    // holds a must-drop guard: the guard's cleanup on the caller's panic edge sees the body's
    // completed panic exit, checks the counts and exits 42 there (43 when they differ).
    [<Theory;
      InlineData("array-failure", 1, 1, 0, 0);
      InlineData("list-failure", 1, 1, 0, 0);
      InlineData("array-break", 1, 1, 0, 0);
      InlineData("list-break", 1, 1, 0, 0);
      InlineData("array-continue", 3, 3, 0, 0);
      InlineData("list-continue", 3, 3, 0, 0);
      InlineData("array-panic", 1, 1, 0, 0);
      InlineData("list-panic", 1, 1, 0, 0);
      InlineData("struct-field-drop", 1, 1, 0, 0);
      InlineData("struct-field-overwrite", 1, 1, 1, 1);
      InlineData("union-payload-drop", 1, 1, 0, 0);
      InlineData("union-payload-overwrite", 1, 1, 1, 1)>]
    member _.``Box storage reclaims once on failure panic and loop exits and in user values``
        (shape: string, ones: int, twos: int, threes: int, fours: int)
        =
        let body =
            match shape with
            | "array-failure" -> "let b = Boxed(); if b.Get().Count() == 2 { fail Stop.Now; } return 0;"
            | "list-failure" -> "let b = BoxedList(); if b.Get().AsSpan().Count() == 1 { fail Stop.Now; } return 0;"
            | "array-break" -> "while true { let b = Boxed(); if b.Get().Count() == 2 { break; } } return 42;"
            | "list-break" ->
                "while true { let b = BoxedList(); if b.Get().AsSpan().Count() == 1 { break; } } return 42;"
            | "array-continue" ->
                "var i = 0; while i < 3 { i = i + 1; let b = Boxed(); if b.Get().Count() == 2 { continue; } return 0; } return 42;"
            | "list-continue" ->
                "var i = 0; while i < 3 { i = i + 1; let b = BoxedList(); if b.Get().AsSpan().Count() == 1 { continue; } return 0; } return 42;"
            | "array-panic" -> "let b = Boxed(); if b.Get().Count() == 2 { panic; } return 0;"
            | "list-panic" -> "let b = BoxedList(); if b.Get().AsSpan().Count() == 1 { panic; } return 0;"
            | "struct-field-drop" -> "if Flag() { let h = H { B: Boxed(), Tag: 1 }; } return 42;"
            | "struct-field-overwrite" ->
                "var h = H { B: Boxed(), Tag: 1 }; h.B = Replacement(); unsafe Q_overwriteQ { if frees(1) != 1 or frees(2) != 1 or frees(3) != 0 or frees(4) != 0 { return 1; } } if h.B.Get().Count() == 2 { return 42; } return 0;"
            | "union-payload-drop" -> "if Flag() { let u = U.Full(Boxed()); } return 42;"
            | "union-payload-overwrite" ->
                "var u = U.Full(Boxed()); u = U.Full(Replacement()); unsafe Q_overwriteQ { if frees(1) != 1 or frees(2) != 1 or frees(3) != 0 or frees(4) != 0 { return 1; } } if u is .Full(b) { return 42; } return 0;"
            | other -> failwithf "unknown Box exit fixture %s" other

        let source =
            """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func exit_if_reclaimed(payloads: i32, boxes: i32): C.Void [noalloc, no_panic, no_trap];
enum Stop { Now }
struct H { B: Box[OwnedArray[u8]]; Tag: i32; }
union U { Empty, Full(Box[OwnedArray[u8]]) }
@must_drop struct Sentinel {
    Tag: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "the panic edge reclaimed the Box before this earlier-declared cleanup" { exit_if_reclaimed(self.Tag, self.Tag); }
        return;
    }
}
func Flag(): bool { return true; }
func Boxed(in storage: Allocator): Box[OwnedArray[u8]] {
    unsafe "tag the payload" { tag_next(1); }
    let a = OwnedArray[u8].Create(2, |i| 21) catch { _ => trap, };
    unsafe "tag the Box" { tag_next(2); }
    return Box[OwnedArray[u8]].Create(take a) catch { _ => trap, };
}
func Replacement(in storage: Allocator): Box[OwnedArray[u8]] {
    unsafe "tag the replacement payload" { tag_next(3); }
    let a = OwnedArray[u8].Create(2, |i| 21) catch { _ => trap, };
    unsafe "tag the replacement Box" { tag_next(4); }
    return Box[OwnedArray[u8]].Create(take a) catch { _ => trap, };
}
func BoxedList(in storage: Allocator): Box[List[u8]] {
    unsafe "tag the list storage" { tag_next(1); }
    var l = List[u8].Create(2) catch { _ => trap, };
    l.AddReserved(21);
    unsafe "tag the Box" { tag_next(2); }
    return Box[List[u8]].Create(take l) catch { _ => trap, };
}
func Run(in storage: Allocator): i32 fails Stop {
    BODY
}
func Guarded(in storage: Allocator): i32 fails Stop {
    use guard = Sentinel { Tag: 1 };
    return try Run();
}
export func Main(in storage: Allocator): i32 {
    let result = ENTRY() catch { _ => 42, };
    unsafe "every payload and Box is reclaimed exactly once" {
        if result != 42 or frees(1) != ONES or frees(2) != TWOS or frees(3) != THREES or frees(4) != FOURS { return 2; }
        if allocation_errors() != 0 or duplicate_frees() != 0 { return 3; }
    }
    return result;
}"""

        let exitHook =
            "\nvoid exit_if_reclaimed(int payloads, int boxes) {\n    int code = frees(1) == payloads && frees(2) == boxes && duplicates == 0 ? 42 : 43;\n#ifdef _WIN32\n    ExitProcess((unsigned int)code);\n#else\n    extern void _exit(int);\n    _exit(code);\n#endif\n}\n"

        // Loop cells allocate each tag three times; the others allocate each tag at most once.
        let repeated = shape.EndsWith "-continue"
        let tags = if threes = 0 then 2 else 4

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"box-exit-{shape}"
            (source
                .Replace(
                    "BODY",
                    body.Replace("Q_overwriteQ", "\"the old Box and payload are reclaimed at the overwrite\"")
                )
                .Replace("ENTRY", (if shape.EndsWith "-panic" then "Guarded" else "Run"))
                .Replace("ONES", string ones)
                .Replace("TWOS", string twos)
                .Replace("THREES", string threes)
                .Replace("FOURS", string fours))
            ((allocationOracle.Replace("tag <= 4", (if repeated then "tag <= 0" else $"tag <= {tags}")))
             + exitHook)
            (RuntimeSupport.expectExit 42)

    // PR69 review A9 and K35 A16 (EDGE-RECLAIM-001): storage bound by a pattern arm. An arm
    // over a borrowed scrutinee (a Look parameter, a field of a live local) binds a view and
    // reclaims nothing; the scrutinee's owner reclaims once. An arm over an owned scrutinee
    // (match on a moved local, a catch binding) reclaims the payload once, also on return,
    // break and continue out of the arm. Tag 1 marks each payload allocation.
    [<Theory;
      InlineData("borrowed-match", 1);
      InlineData("borrowed-is", 1);
      InlineData("borrowed-list", 1);
      InlineData("borrowed-field", 1);
      InlineData("owned-match", 1);
      InlineData("owned-arm-return", 1);
      InlineData("owned-arm-break", 1);
      InlineData("owned-arm-continue", 3);
      InlineData("owned-is-return", 1);
      InlineData("catch-arm", 1);
      InlineData("catch-arm-return", 1)>]
    member _.``pattern-bound storage reclaims once in owned arms and never in borrowed arms``
        (shape: string, ones: int)
        =
        let body =
            match shape with
            | "borrowed-match" ->
                "let c = Make(); let n = Length(c); unsafe Q_borrowedQ { if frees(1) != 0 { return 1; } } return n + 41;"
            | "borrowed-is" ->
                "let c = Make(); let n = IsCons(c); unsafe Q_borrowedQ { if frees(1) != 0 { return 1; } } return n + 41;"
            | "borrowed-list" ->
                "let b = MakeBag(); let n = Count(b); unsafe Q_borrowedQ { if frees(1) != 0 { return 1; } } return n + 41;"
            | "borrowed-field" ->
                "let w = Wrap { C: Make() }; let n = match w.C { .Nil => 0, .Cons(k, rest) => k, }; unsafe Q_borrowedQ { if frees(1) != 0 { return 1; } } return n + Length(w.C) + 38;"
            | "owned-match" ->
                "let c = Make(); let n = match c { .Nil => 0, .Cons(k, rest) => k, }; unsafe Q_ownedQ { if frees(1) != 1 { return 1; } } return n + 39;"
            | "owned-arm-return" ->
                "let c = Make(); match c { .Nil => {}, .Cons(k, rest) => { if k == 3 { return 42; } }, }; return 0;"
            | "owned-arm-break" ->
                "while true { let c = Make(); match c { .Nil => {}, .Cons(k, rest) => { if k == 3 { break; } }, }; } return 42;"
            | "owned-arm-continue" ->
                "var i = 0; while i < 3 { i = i + 1; let c = Make(); match c { .Nil => {}, .Cons(k, rest) => { if k == 3 { continue; } }, }; return 0; } return 42;"
            | "owned-is-return" -> "let c = Make(); if c is .Cons(k, rest) { if k == 3 { return 42; } } return 0;"
            | "catch-arm" -> "let n = Fail() catch { problem => Read(problem.B.Get()) + 38, }; return n;"
            | "catch-arm-return" ->
                "let n = Fail() catch { problem => { if Read(problem.B.Get()) == 4 { return 42; } 0 }, }; return n;"
            | other -> failwithf "unknown pattern storage fixture %s" other

        let source =
            """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
union Chain { Nil, Cons(i32, Box[i32]) }
union Bag { Empty, Items(List[i32]) }
struct Wrap { C: Chain; }
struct Problem { B: Box[i32]; }
func Read(value: i32): i32 { return value; }
func Make(in storage: Allocator): Chain {
    unsafe "tag the Box" { tag_next(1); }
    return Chain.Cons(3, Box[i32].Create(4) catch { _ => trap, });
}
func MakeBag(in storage: Allocator): Bag {
    unsafe "tag the list storage" { tag_next(1); }
    var items = List[i32].Create(2) catch { _ => trap, };
    items.AddReserved(1);
    return Bag.Items(take items);
}
func Length(chain: Chain): i32 { return match chain { .Nil => 0, .Cons(_, rest) => 1, }; }
func IsCons(chain: Chain): i32 { if chain is .Cons(_, rest) { return 1; } return 0; }
func Count(bag: Bag): i32 { return match bag { .Empty => 0, .Items(items) => i32.Truncate(items.AsSpan().Count()), }; }
func Fail(in storage: Allocator): i32 fails Problem {
    unsafe "tag the failure's Box" { tag_next(1); }
    fail Problem { B: Box[i32].Create(4) catch { _ => trap, } };
}
func Run(in storage: Allocator): i32 {
    BODY
}
export func Main(in storage: Allocator): i32 {
    let result = Run();
    unsafe "every payload is reclaimed exactly once, by its owner" {
        if result != 42 or frees(1) != ONES { return 2; }
        if allocation_errors() != 0 or duplicate_frees() != 0 { return 3; }
    }
    return result;
}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"pattern-storage-{shape}"
            (source
                .Replace(
                    "BODY",
                    body
                        .Replace("Q_borrowedQ", "\"the borrowed arm reclaims nothing\"")
                        .Replace("Q_ownedQ", "\"the owned arm reclaims its payload once\"")
                )
                .Replace("ONES", string ones))
            (allocationOracle.Replace("tag <= 4", (if ones = 1 then "tag <= 1" else "tag <= 0")))
            (RuntimeSupport.expectExit 42)

    // K35 A17 (ERROR-COMPOSE-001): a fallible constructor inside a take argument of List.Add
    // (`take Leaf { Value: 10, Children: try List[i32].Create(1) }`) was MIR046: the reserve
    // runs between the constructor and the append. Every path reclaims each allocation once:
    // the built tree, an inner Create that fails (its AllocError reaches the Add's catch), and
    // a reserve that fails (the oracle refuses every resize, so a full capacity-0 list cannot
    // grow; the Rejected member of the caught failure set hands the Leaf, and its children,
    // back to the catch arm, which drops them). Tag 1 marks the outer list, tag 2 the
    // children. The reserve-fails cell also pins failure-set reclaim: native cleanup used to
    // skip the set's member payloads, leaking the children (exit 103).
    [<Theory; InlineData("built", 1, 1); InlineData("inner-create-fails", 1, 0); InlineData("reserve-fails", 1, 1)>]
    member _.``a fallible constructor inside a List.Add argument reclaims every path once``
        (shape: string, ones: int, twos: int)
        =
        let body =
            match shape with
            | "built" ->
                "var list = Outer(1); Insert(change list) catch { _ => { failed = 1; }, }; if failed == 0 and list.AsSpan().Count() == 1 { return 42; } return 0;"
            | "inner-create-fails" ->
                "var list = Outer(1); unsafe Q_failQ { fail_after(1); } Insert(change list) catch { _ => { failed = 1; }, }; if failed == 1 and list.AsSpan().Count() == 0 { return 42; } return 0;"
            | "reserve-fails" ->
                "var list = Outer(0); Insert(change list) catch { _ => { failed = 1; }, }; if failed == 1 and list.AsSpan().Count() == 0 { return 42; } return 0;"
            | other -> failwithf "unknown List.Add argument fixture %s" other

        let source =
            """@link(test) module Main;
import Std.Kernel.{Rejected};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func fail_after(count: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
struct Leaf { Value: i32; Children: List[i32]; }
func Outer(capacity: usize, in storage: Allocator): List[Leaf] {
    unsafe "tag the outer list" { tag_next(1); }
    return List[Leaf].Create(capacity) catch { _ => trap, };
}
func Insert(change list: List[Leaf], in storage: Allocator) fails AllocError | Rejected[Leaf, AllocError] {
    unsafe "tag the children" { tag_next(2); }
    try list.Add(take Leaf { Value: 10, Children: try List[i32].Create(1) });
}
func Run(in storage: Allocator): i32 {
    var failed = 0;
    BODY
}
export func Main(in storage: Allocator): i32 {
    let result = Run();
    unsafe "every allocation is reclaimed exactly once" {
        if result != 42 or frees(1) != ONES or frees(2) != TWOS { return 2; }
        if duplicate_frees() != 0 { return 3; }
    }
    return result;
}"""

        let native =
            allocationOracle
                .Replace("tag <= 4", "tag <= 0")
                .Replace(
                    "    if (count == 32 || size > sizeof(backing) - offset) return (void*)0;",
                    "    if (fail_pending > 0) { fail_pending -= 1; if (fail_pending == 0) { pending_tag = 0; return (void*)0; } }\n    if (count == 32 || size > sizeof(backing) - offset) return (void*)0;"
                )
                .Replace(
                    "void tag_next(int value)",
                    "static int fail_pending;\nvoid fail_after(int value) { fail_pending = value; }\nvoid tag_next(int value)"
                )

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"list-add-fallible-argument-{shape}"
            (source
                .Replace("BODY", body.Replace("Q_failQ", "\"the children allocation fails\""))
                .Replace("ONES", string ones)
                .Replace("TWOS", string twos))
            native
            (RuntimeSupport.expectExit 42)

    // FR1 C4 (final review s4-F2): the SmallList sibling of the A17 row above. A fallible
    // constructor inside SmallList.Add's take argument was MIR046 (the A17 temporary skipped
    // SmallList); MirLowering.containerOperand now moves the owned result into a temporary
    // for every container terminator. Every path reclaims each children list once: the
    // built element, an inner Create that fails, and an Add on a full list, whose Rejected
    // member hands the Leaf (and its children) back to the catch arm, which drops it. The
    // SmallList is inline storage; tag 2 marks each children list.
    [<Theory; InlineData("built", 1); InlineData("inner-create-fails", 0); InlineData("full", 2)>]
    member _.``a fallible constructor inside a SmallList.Add argument reclaims every path once``
        (shape: string, twos: int)
        =
        let body =
            match shape with
            | "built" ->
                "var list = SmallList[Leaf, 1].Create(); Insert(change list) catch { _ => { failed = 1; }, }; if failed == 0 and list.AsSpan().Count() == 1 { return 42; } return 0;"
            | "inner-create-fails" ->
                "var list = SmallList[Leaf, 1].Create(); unsafe Q_failQ { fail_after(1); } Insert(change list) catch { _ => { failed = 1; }, }; if failed == 1 and list.AsSpan().Count() == 0 { return 42; } return 0;"
            | "full" ->
                "var list = SmallList[Leaf, 1].Create(); Insert(change list) catch { _ => { failed = 2; }, }; Insert(change list) catch { _ => { failed = 1; }, }; if failed == 1 and list.AsSpan().Count() == 1 { return 42; } return 0;"
            | other -> failwithf "unknown SmallList.Add argument fixture %s" other

        let source =
            """@link(test) module Main;
import Std.Kernel.{CapacityError, Rejected};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func fail_after(count: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
struct Leaf { Value: i32; Children: List[i32]; }
func Insert(change list: SmallList[Leaf, 1], in storage: Allocator) fails AllocError | Rejected[Leaf, CapacityError] {
    unsafe "tag the children" { tag_next(2); }
    try list.Add(take Leaf { Value: 10, Children: try List[i32].Create(1) });
}
func Run(in storage: Allocator): i32 {
    var failed = 0;
    BODY
}
export func Main(in storage: Allocator): i32 {
    let result = Run();
    unsafe "every allocation is reclaimed exactly once" {
        if result != 42 or frees(2) != TWOS { return 2; }
        if duplicate_frees() != 0 { return 3; }
    }
    return result;
}"""

        let native =
            allocationOracle
                .Replace("tag <= 4", "tag <= 0")
                .Replace(
                    "    if (count == 32 || size > sizeof(backing) - offset) return (void*)0;",
                    "    if (fail_pending > 0) { fail_pending -= 1; if (fail_pending == 0) { pending_tag = 0; return (void*)0; } }\n    if (count == 32 || size > sizeof(backing) - offset) return (void*)0;"
                )
                .Replace(
                    "void tag_next(int value)",
                    "static int fail_pending;\nvoid fail_after(int value) { fail_pending = value; }\nvoid tag_next(int value)"
                )

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"smalllist-add-fallible-argument-{shape}"
            (source
                .Replace("BODY", body.Replace("Q_failQ", "\"the children allocation fails\""))
                .Replace("TWOS", string twos))
            native
            (RuntimeSupport.expectExit 42)

    [<Fact>]
    member _.``nested capacity failure cancels active owners in exact reverse order``() =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_after(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func after_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_trace(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "record exact cancellation cleanup order" { mark_cleanup(self.Value); }
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Body[C](take first: Resource, take second: Resource, runtime: Runtime[C]): i32 {
    use ownedFirst = take first;
    use ownedSecond = take second;
    unsafe "prove the body committed before nested allocation failure" { mark_body(); }
    await runtime.Yield();
    unsafe "cancelled code must never resume after the await" { mark_after(); }
    return 0;
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, },
        _ => 0,
    };
}
func Config(): RuntimeConfig {
    return RuntimeConfig.Create(1, 4, 2, 4096) catch { _ => trap, };
}
export func Main(in storage: Allocator): i32 {
    let config = Config();
    use first = Resource { Value: 1 };
    use second = Resource { Value: 2 };
    let result = RuntimeHost.Run[_,i32,i32](
        config,
        [take first, take second] |runtime| await Body(take first, take second, runtime),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
    unsafe "all cancellation effects are terminal before observation" {
        if result != 42 { return 1; }
        if body_count() != 1 { return 2; }
        if after_count() != 0 { return 3; }
        if cleanup_count() != 2 { return 4; }
        if cleanup_trace() != 21 { return 5; }
        return 42;
    }
}"""

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[32768]; static int bodies; static int afters; static int cleanups; static int trace; void mark_body(void) { bodies += 1; } void mark_after(void) { afters += 1; } void mark_cleanup(int value) { cleanups += 1; trace = trace * 10 + value; } int body_count(void) { return bodies; } int after_count(void) { return afters; } int cleanup_count(void) { return cleanups; } int cleanup_trace(void) { return trace; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; }"

        RuntimeSupport.buildAndRunRuntimeWithNative
            "runtime-nested-capacity-cancel"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Fact>]
    member _.``cancellation reclaims resource-bearing list owners``() =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_after(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func after_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "record list-owner cancellation cleanup" { mark_cleanup(self.Value); }
        return;
    }
}
enum ResourceDischarge { Value }
conform ResourceDischarge to Discharge[Resource] {
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap] {
        value.Close();
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Make(using policy: ResourceDischarge, in storage: Allocator): List[Resource] fails AllocError {
    use values = try List[Resource].Create(1);
    values.AddReserved(Resource { Value: 7 });
    return take values;
}
func Body[C](take values: List[Resource], runtime: Runtime[C]): i32 {
    use owned = take values;
    unsafe "prove the body committed before cancellation" { mark_body(); }
    await runtime.Yield();
    unsafe "cancelled code must never resume" { mark_after(); }
    return 0;
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, },
        _ => 0,
    };
}
func Config(): RuntimeConfig {
    return RuntimeConfig.Create(1, 4, 2, 4096) catch { _ => trap, };
}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError {
    let config = Config();
    use values = try Make(policy: policy, in: storage);
    return RuntimeHost.Run[_,i32,i32](
        config,
        [take values] |runtime| await Body(take values, runtime),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
}
export func Main(in storage: Allocator): i32 {
    let policy = ResourceDischarge.Value;
    let result = Run(policy: policy, in: storage) catch { _ => 0, };
    unsafe "all list-owner cancellation effects are terminal before observation" {
        if result != 42 { return 1; }
        if body_count() != 1 { return 2; }
        if after_count() != 0 { return 3; }
        if cleanup_count() != 1 { return 4; }
        return 42;
    }
}"""

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[32768]; static SIZE_T next_offset; static int bodies; static int afters; static int cleanups; void mark_body(void) { bodies += 1; } void mark_after(void) { afters += 1; } void mark_cleanup(int value) { cleanups += 1; } int body_count(void) { return bodies; } int after_count(void) { return afters; } int cleanup_count(void) { return cleanups; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; SIZE_T aligned = (bytes + 15) & ~((SIZE_T)15); if (aligned > sizeof(backing) - next_offset) return (void*)0; void* result = backing + next_offset; next_offset += aligned; return result; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; }"

        RuntimeSupport.buildAndRunRuntimeWithNative
            "runtime-list-owner-cancel"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Fact>]
    member _.``cancellation after a completed child reuses its slot and cleans once``() =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func mark_first(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_after(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func first_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func after_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "observe exact post-child cancellation cleanup" { mark_cleanup(); }
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func First[C](runtime: Runtime[C]): i32 {
    await runtime.Yield();
    unsafe "the first child reached terminal completion" { mark_first(); }
    return 1;
}
func Deeper[C](runtime: Runtime[C]): i32 { await runtime.Yield(); return 2; }
func Deep[C](runtime: Runtime[C]): i32 { return await Deeper(runtime); }
func Second[C](runtime: Runtime[C]): i32 {
    let value = await Deep(runtime);
    unsafe "capacity cancellation must not resume this path" { mark_after(); }
    return value;
}
func Body[C](take resource: Resource, runtime: Runtime[C]): i32 {
    use owned = take resource;
    let first = await First(runtime);
    return first + await Second(runtime);
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, },
        _ => 0,
    };
}
func Config(): RuntimeConfig {
    return RuntimeConfig.Create(1, 8, 6, 4096) catch { _ => trap, };
}
export func Main(in storage: Allocator): i32 {
    let config = Config();
    use resource = Resource { Value: 42 };
    let result = RuntimeHost.Run[_,i32,i32](
        config,
        [take resource] |runtime| try await Body(take resource, runtime),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
    unsafe "the completed child and cancellation counters are terminal" {
        if result != 42 { return 1; }
        if first_count() != 1 { return 2; }
        if after_count() != 0 { return 3; }
        if cleanup_count() != 1 { return 4; }
        return 42;
    }
}"""

        let native =
            "static int firsts; static int afters; static int cleanups; void mark_first(void) { firsts += 1; } void mark_after(void) { afters += 1; } void mark_cleanup(void) { cleanups += 1; } int first_count(void) { return firsts; } int after_count(void) { return afters; } int cleanup_count(void) { return cleanups; }"

        RuntimeSupport.buildAndRunRuntimeWithNative
            "runtime-cancel-after-child"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Fact>]
    member _.``Trap does not run controlled async cleanup``() =
        let marker =
            Path.Combine(Path.GetTempPath(), "buk-trap-cleanup-" + Guid.NewGuid().ToString("N"))

        let markerForC = marker.Replace('\\', '/').Replace("\"", "\\\"")

        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody};
export extern unsafe func mark_cleanup(): C.Void [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "a controlled exit would create the marker" { mark_cleanup(); }
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Body[C](take resource: Resource, runtime: Runtime[C]): i32 {
    use owned = take resource;
    await runtime.Yield();
    trap;
}
func Config(): RuntimeConfig {
    return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, };
}
export func Main(in storage: Allocator): i32 {
    let config = Config();
    use resource = Resource { Value: 42 };
    return RuntimeHost.Run[_,i32,i32](
        config,
        [take resource] |runtime| try await Body(take resource, runtime),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { _ => 0, };
}"""

        let native =
            if OperatingSystem.IsWindows() then
                $"typedef unsigned long DWORD; __declspec(dllimport) void* CreateFileA(const char*, DWORD, DWORD, void*, DWORD, DWORD, void*); __declspec(dllimport) int WriteFile(void*, const void*, DWORD, DWORD*, void*); __declspec(dllimport) int CloseHandle(void*); void mark_cleanup(void) {{ DWORD written = 0; char byte = 1; void* file = CreateFileA(\"{markerForC}\", 0x40000000UL, 0, (void*)0, 2, 0x80UL, (void*)0); if (file != (void*)(-1)) {{ WriteFile(file, &byte, 1, &written, (void*)0); CloseHandle(file); }} }}"
            else
                $"extern int open(const char*, int, int); extern long write(int, const void*, unsigned long); extern int close(int); void mark_cleanup(void) {{ char byte = 1; int file = open(\"{markerForC}\", 577, 0600); if (file >= 0) {{ write(file, &byte, 1); close(file); }} }}"

        try
            RuntimeSupport.buildAndRunRuntimeWithNative "runtime-trap-no-cleanup" source native (fun exitCode ->
                Assert.NotEqual(0, exitCode))

            Assert.False(File.Exists marker)
        finally
            if File.Exists marker then
                File.Delete marker

    [<Fact>]
    member _.``whole-owner child rollback cleans exactly once before and after commit``() =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_trace(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "record exact field rollback discharge" { mark_cleanup(self.Value); }
        return;
    }
}
@must_drop struct Holder {
    First: Resource;
    Tag: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        self.First.Close();
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Config(queueCapacity: usize, frameCapacity: usize, frameBytes: usize): RuntimeConfig {
    return RuntimeConfig.Create(1, queueCapacity, frameCapacity, frameBytes) catch { _ => trap, };
}
func Child[C](take holder: Holder, runtime: Runtime[C]): i32 fails i32 {
    use owned = take holder;
    await runtime.Yield();
    return owned.First.Value;
}
func Body[C](take holder: Holder, runtime: Runtime[C]): i32 fails i32 {
    use owned = take holder;
    return try await Child(take owned, runtime);
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity {
            .FrameTooLarge => 1,
            .FrameSlotsExhausted => 2,
        },
        _ => 0,
    };
}
func RunOne(config: RuntimeConfig, take holder: Holder, in storage: Allocator): i32 {
    return RuntimeHost.Run[_,i32,i32](
        config,
        [take holder] |runtime| try await Body(take holder, runtime),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
}
export func Main(in storage: Allocator): i32 {
    let undersized = Config(4, 2, 16);
    use first = Holder { First: Resource { Value: 1 }, Tag: 10 };
    let frameTooLarge = RunOne(undersized, take first, in: storage);
    let afterFrameTooLarge = unsafe "frame rejection discharged the aggregate once" { cleanup_count() };

    let exhausted = Config(4, 1, 4096);
    use second = Holder { First: Resource { Value: 2 }, Tag: 20 };
    let slotsExhausted = RunOne(exhausted, take second, in: storage);
    let afterExhaustion = unsafe "child precommit rollback discharged the field once" { cleanup_count() };

    let working = Config(8, 8, 4096);
    use third = Holder { First: Resource { Value: 3 }, Tag: 30 };
    let completed = RunOne(working, take third, in: storage);
    let afterCommit = unsafe "committed child discharged its owner once" { cleanup_count() };

    unsafe "all three rollback and commit outcomes are terminal" {
        if frameTooLarge != 1 { return 11; }
        if afterFrameTooLarge != 1 { return 12; }
        if slotsExhausted != 2 { return 13; }
        if afterExhaustion != 2 { return 14; }
        if completed != 3 { return 15; }
        if afterCommit != 3 { return 16; }
        if cleanup_trace() != 123 { return 17; }
        return 42;
    }
}"""

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[32864]; static int cleanups; static int trace; void mark_cleanup(int value) { cleanups += 1; trace = trace * 10 + value; } int cleanup_count(void) { return cleanups; } int cleanup_trace(void) { return trace; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; }"

        RuntimeSupport.buildAndRunRuntimeWithNative
            "runtime-field-qualified-rollback"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Fact>]
    member _.``post-resume checked bounds Panic cleans owned state exactly once``() =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func mark_cleanup(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "observe exact checked-panic cleanup" { mark_cleanup(); }
        return;
    }
}
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Config(): RuntimeConfig {
    return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, };
}
func Body[C](fixed: bool, index: usize, runtime: Runtime[C]): i32 {
    await runtime.Yield();
    use owned = Resource { Value: 1 };
    let values: [i32; 1] = [42];
    if fixed {
        let ignored = values[index];
        return ignored;
    }
    let span = values.AsSpan();
    let ignored = span.Prefix(index);
    return 0;
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error { .Panicked(_) => 1, _ => 0, };
}
func RunOne(fixed: bool, index: usize, in storage: Allocator): i32 {
    let config = Config();
    return RuntimeHost.Run[_,i32,i32](
        config,
        [fixed, index] |runtime| await Body(fixed, index, runtime),
        in: storage,
    ) catch { error => Recover(take error), };
}
export func Main(in storage: Allocator): i32 {
    let fixed = RunOne(true, 2, in: storage);
    let afterFixed = unsafe "observe first terminal cleanup" { cleanup_count() };
    let prefix = RunOne(false, 2, in: storage);
    let afterPrefix = unsafe "observe second terminal cleanup" { cleanup_count() };
    if fixed != 1 { return 1; }
    if afterFixed != 1 { return 2; }
    if prefix != 1 { return 3; }
    if afterPrefix != 2 { return 4; }
    return 42;
}"""

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[32768]; static int cleanups; void mark_cleanup(void) { cleanups += 1; } int cleanup_count(void) { return cleanups; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; }"

        RuntimeSupport.buildAndRunRuntimeWithNative
            "runtime-checked-panic-cleanup"
            source
            native
            (RuntimeSupport.expectExit 42)

    // RECURSIVE-STORAGE-001 evidence item 2 (RS4): every exit reclaims a recursive structure
    // through the one reclaim routine exactly once. Four shapes (a linked list through
    // Option[Box], a List tree, a mutual forest, a generic union through Box), each built
    // with its first allocation tagged 1, leave the scope normally, by a typed failure, by a
    // controlled Panic (a caller's must-drop guard checks the counts on its panic edge), by
    // break and by continue (three iterations). Every allocation is released exactly once.
    [<Theory;
      InlineData("list", "normal");
      InlineData("list", "failure");
      InlineData("list", "panic");
      InlineData("list", "break");
      InlineData("list", "continue");
      InlineData("tree", "normal");
      InlineData("tree", "failure");
      InlineData("tree", "panic");
      InlineData("tree", "break");
      InlineData("tree", "continue");
      InlineData("mutual", "normal");
      InlineData("mutual", "failure");
      InlineData("mutual", "panic");
      InlineData("mutual", "break");
      InlineData("mutual", "continue");
      InlineData("generic", "normal");
      InlineData("generic", "failure");
      InlineData("generic", "panic");
      InlineData("generic", "break");
      InlineData("generic", "continue")>]
    member _.``recursive structures reclaim every allocation exactly once on every exit``(shape: string, exit: string) =
        let declarations =
            match shape with
            | "list" ->
                """struct Node { Value: i32; Next: Option[Box[Node]]; }
func Make(in storage: Allocator): Node {
    unsafe "tag the deepest Box" { tag_next(1); }
    let third = Box[Node].Create(Node { Value: 3, Next: .None }) catch { _ => trap, };
    let second = Box[Node].Create(Node { Value: 2, Next: .Some(take third) }) catch { _ => trap, };
    return Node { Value: 1, Next: .Some(take second) };
}
func Check(value: Node): bool { if value.Next is .Some(next) { return next.Get().Value == 2; } return false; }"""
            | "tree" ->
                """struct Tree { Label: i32; Children: List[Tree]; }
func Leaf(label: i32, in storage: Allocator): Tree { return Tree { Label: label, Children: List[Tree].Create(1) catch { _ => trap, } }; }
func Make(in storage: Allocator): Tree {
    unsafe "tag the root's children" { tag_next(1); }
    let children = List[Tree].Create(2) catch { _ => trap, };
    var root = Tree { Label: 1, Children: take children };
    root.Children.AddReserved(Leaf(2));
    root.Children.AddReserved(Leaf(3));
    return root;
}
func Check(value: Tree): bool { return value.Children.Count() == 2; }"""
            | "mutual" ->
                """struct Forest { Trees: List[Tree]; }
struct Tree { Label: i32; Sub: Option[Box[Forest]]; }
func Single(take tree: Tree, in storage: Allocator): Forest {
    var forest = Forest { Trees: List[Tree].Create(1) catch { _ => trap, } };
    forest.Trees.AddReserved(take tree);
    return forest;
}
func Make(in storage: Allocator): Forest {
    unsafe "tag the inner forest's trees" { tag_next(1); }
    let inner = Single(Tree { Label: 2, Sub: .None });
    let boxed = Box[Forest].Create(take inner) catch { _ => trap, };
    return Single(Tree { Label: 1, Sub: .Some(take boxed) });
}
func Check(value: Forest): bool { return value.Trees.Count() == 1; }"""
            | "generic" ->
                """union Tree[T] { Leaf(T), Branch(Box[Tree[T]]) }
func Make(in storage: Allocator): Tree[i32] {
    unsafe "tag the inner Box" { tag_next(1); }
    let inner = Box[Tree[i32]].Create(Tree[i32].Leaf(7)) catch { _ => trap, };
    let outer = Box[Tree[i32]].Create(Tree[i32].Branch(take inner)) catch { _ => trap, };
    return .Branch(take outer);
}
func Check(value: Tree[i32]): bool { return value is .Branch(_); }"""
            | other -> failwithf "unknown recursive shape %s" other

        let body =
            match exit with
            | "normal" -> "let v = Make(); if not Check(v) { return 0; } return 42;"
            | "failure" -> "let v = Make(); if Check(v) { fail Stop.Now; } return 0;"
            | "panic" -> "let v = Make(); if Check(v) { panic; } return 0;"
            | "break" -> "while true { let v = Make(); if Check(v) { break; } } return 42;"
            | "continue" ->
                "var i = 0; while i < 3 { i = i + 1; let v = Make(); if Check(v) { continue; } return 0; } return 42;"
            | other -> failwithf "unknown exit %s" other

        let source =
            """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func exit_if_balanced(): C.Void [noalloc, no_panic, no_trap];
enum Stop { Now }
@must_drop struct Sentinel {
    Tag: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "the panic edge reclaimed the structure before this earlier-declared cleanup" { exit_if_balanced(); }
        return;
    }
}
DECLARATIONS
func Run(in storage: Allocator): i32 fails Stop {
    BODY
}
func Guarded(in storage: Allocator): i32 fails Stop {
    use guard = Sentinel { Tag: 1 };
    return try Run();
}
export func Main(in storage: Allocator): i32 {
    let result = ENTRY() catch { _ => 42, };
    unsafe "every allocation of the structure is reclaimed exactly once" {
        if result != 42 or frees(1) != ONES { return 2; }
        if allocation_errors() != 0 or duplicate_frees() != 0 { return 3; }
    }
    return result;
}"""

        let exitHook =
            "\nvoid exit_if_balanced(void) {\n    int code = frees(1) == 1 && allocation_errors() == 0 && duplicates == 0 ? 42 : 43;\n#ifdef _WIN32\n    ExitProcess((unsigned int)code);\n#else\n    extern void _exit(int);\n    _exit(code);\n#endif\n}\n"

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"recursive-exit-{shape}-{exit}"
            (source
                .Replace("DECLARATIONS", declarations)
                .Replace("BODY", body)
                .Replace("ENTRY", (if exit = "panic" then "Guarded" else "Run"))
                .Replace("ONES", (if exit = "continue" then "3" else "1")))
            (allocationOracle.Replace("tag <= 4", "tag <= 0") + exitHook)
            (RuntimeSupport.expectExit 42)

    // RECURSIVE-STORAGE-001 evidence item 2 (RS4 stack model, deep counting oracle): a
    // 1,000,000-node list and a 1,000,000-level left chain are reclaimed on the 1 MiB main
    // thread in constant stack, and the counting allocator sees every allocation released
    // exactly once (the corpus stack-model cells only detect a leak or an overflow).
    [<Theory; InlineData("list"); InlineData("left-chain")>]
    member _.``deep recursive structures release every allocation exactly once in constant stack``(shape: string) =
        let build =
            match shape with
            | "list" ->
                """struct Node { Value: i32; Next: Option[Box[Node]]; }
func Build(in storage: Allocator) {
    var head: Option[Box[Node]] = .None;
    var i = 0;
    while i < 1000000 {
        let node = Box[Node].Create(Node { Value: i, Next: take head }) catch { _ => panic, };
        head = .Some(take node);
        i = i + 1;
    }
}"""
            | "left-chain" ->
                """struct Node { Value: i32; Left: Option[Box[Node]]; Right: Option[Box[Node]]; }
func Build(in storage: Allocator) {
    var root: Option[Box[Node]] = .None;
    var i = 0;
    while i < 1000000 {
        let node = Box[Node].Create(Node { Value: i, Left: take root, Right: .None }) catch { _ => panic, };
        root = .Some(take node);
        i = i + 1;
    }
}"""
            | other -> failwithf "unknown deep shape %s" other

        let source =
            """@link(test) module Main;
export extern unsafe func allocations(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func releases(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func faults(): i32 [noalloc, no_panic, no_trap];
BUILD
export func Main(in storage: Allocator): i32 {
    let made = unsafe "allocations before the structure" { allocations() };
    let freed = unsafe "releases before the structure" { releases() };
    Build();
    unsafe "every node allocation is released exactly once" {
        if allocations() - made != 1000000 { return 1; }
        if releases() - freed != 1000000 { return 2; }
        if faults() != 0 { return 3; }
    }
    return 42;
}"""

        // A bump allocator with a 16-byte header per block: 1 while live, 2 once released.
        let native =
            """typedef unsigned long DWORD;
typedef unsigned long long SIZE_T;
#define CAPACITY (1000000ULL * 96ULL + 65536ULL)
__declspec(align(16)) static unsigned char backing[CAPACITY];
static SIZE_T offset;
static int made, released, bad;
int allocations(void) { return made; }
int releases(void) { return released; }
int faults(void) { return bad; }
void* GetProcessHeap(void) { return (void*)1; }
void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) {
    (void)heap; (void)flags;
    SIZE_T size = ((bytes + 15) & ~((SIZE_T)15)) + 16;
    if (size > CAPACITY - offset) return (void*)0;
    unsigned char* block = backing + offset;
    offset += size;
    *(int*)block = 1;
    made += 1;
    return block + 16;
}
void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) {
    (void)heap; (void)flags; (void)value; (void)bytes;
    return (void*)0;
}
int HeapFree(void* heap, DWORD flags, void* value) {
    (void)heap; (void)flags;
    unsigned char* block = (unsigned char*)value - 16;
    if (block < backing || block >= backing + offset || *(int*)block != 1) { bad += 1; return 1; }
    *(int*)block = 2;
    released += 1;
    return 1;
}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"recursive-deep-oracle-{shape}"
            (source.Replace("BUILD", build))
            native
            (RuntimeSupport.expectExit 42)

    // RECURSIVE-STORAGE-001 evidence item 2 (the cut callers and RS7): every reclaim path
    // that can meet a recursive structure reaches the one routine and releases each
    // allocation exactly once. Tag 1 marks one recursive node allocation; tag 9 makes an
    // allocation fail. Rows: a Box allocation failure with a recursive payload, an OwnedArray
    // backing failure, an OwnedArray initializer that panics after two recursive elements
    // (an initializer cannot fail: SEM127), the last Shared release, MutView.Set and
    // MutView.Replace over a recursive element, and the RS7 rows (a List consumed past its
    // first element and then discharged, AddReserved past capacity under a controlled Panic).
    [<Theory;
      InlineData("box-allocation-failure");
      InlineData("ownedarray-allocation-failure");
      InlineData("ownedarray-partial-panic");
      InlineData("shared-last-release");
      InlineData("mutview-set");
      InlineData("mutview-replace");
      InlineData("partial-list");
      InlineData("add-overflow-panic")>]
    member _.``recursive structures reclaim exactly once through every cut caller``(row: string) =
        let body, entry, ones =
            match row with
            | "box-allocation-failure" ->
                "let n = Leaf(0); unsafe \"fail the outer Box\" { tag_next(9); } let outer = Box[Node].Create(take n) catch { _ => { return 42; }, }; return 0;",
                "Run",
                1
            | "ownedarray-allocation-failure" ->
                "unsafe \"fail the backing\" { tag_next(9); } let nodes = OwnedArray[Node].Create(2, |i| Leaf(i)) catch { _ => { return 42; }, }; return 0;",
                "Run",
                0
            | "ownedarray-partial-panic" ->
                "let nodes = OwnedArray[Node].Create(3, |i| PanicAt(i)) catch { _ => trap, }; return 0;", "Guarded", 1
            | "shared-last-release" ->
                "{ use s = Shared[Node].Create(Leaf(0)) catch { _ => trap, }; { use t = s.Retain(); } unsafe \"the remaining claim keeps the node\" { if frees(1) != 0 { return 1; } } } unsafe \"the last release reclaims it\" { if frees(1) != 1 { return 2; } } return 42;",
                "Run",
                1
            | "mutview-set" ->
                "var nodes = OwnedArray[Node].Create(1, |i| Leaf(i)) catch { _ => trap, }; let slot = match nodes.GetMutChecked(0) { .Some(value) => value, .None => panic, }; slot.Set(Leaf(5)); unsafe \"Set reclaims the old subtree\" { if frees(1) != 1 { return 1; } } return 42;",
                "Run",
                1
            | "mutview-replace" ->
                "var nodes = OwnedArray[Node].Create(1, |i| Leaf(i)) catch { _ => trap, }; let slot = match nodes.GetMutChecked(0) { .Some(value) => value, .None => panic, }; { let old = slot.Replace(Leaf(5)); unsafe \"Replace hands the old subtree out\" { if frees(1) != 0 { return 1; } } } unsafe \"the old subtree is reclaimed at its scope end\" { if frees(1) != 1 { return 2; } } return 42;",
                "Run",
                1
            | "partial-list" ->
                "var outer = List[List[u8]].Create(3) catch { _ => trap, }; unsafe \"tag the second element\" { tag_next(1); } outer.AddReserved(List[u8].Create(4) catch { _ => trap, }); outer.AddReserved(List[u8].Create(8) catch { _ => trap, }); outer.AddReserved(List[u8].Create(16) catch { _ => trap, }); var it = outer.IntoIter(); var first: usize = 0; if it.Next() is .Some(take list) { first = list.Capacity(); } it.DischargeRemaining(); if first != 4 { return 1; } return 42;",
                "Run",
                1
            | "add-overflow-panic" ->
                "var outer = List[List[u8]].Create(1) catch { _ => trap, }; unsafe \"tag the first element\" { tag_next(1); } outer.AddReserved(List[u8].Create(4) catch { _ => trap, }); outer.AddReserved(List[u8].Create(8) catch { _ => trap, }); return 0;",
                "Guarded",
                1
            | other -> failwithf "unknown cut caller %s" other

        let source =
            """@link(test) module Main;
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func exit_if_balanced(): C.Void [noalloc, no_panic, no_trap];
@must_drop struct Sentinel {
    Tag: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "the panic edge reclaimed every owner before this earlier-declared cleanup" { exit_if_balanced(); }
        return;
    }
}
struct Node { Value: i32; Next: Option[Box[Node]]; }
func Leaf(i: usize, in storage: Allocator): Node {
    if i == 0 { unsafe "tag the first node's Box" { tag_next(1); } }
    let inner = Box[Node].Create(Node { Value: 2, Next: .None }) catch { _ => trap, };
    return Node { Value: 1, Next: .Some(take inner) };
}
func PanicAt(i: usize, in storage: Allocator): Node {
    if i == 2 { panic; }
    return Leaf(i);
}
func Run(in storage: Allocator): i32 {
    BODY
}
func Guarded(in storage: Allocator): i32 {
    use guard = Sentinel { Tag: 1 };
    return Run();
}
export func Main(in storage: Allocator): i32 {
    let result = ENTRY();
    unsafe "every allocation is reclaimed exactly once" {
        if result != 42 or frees(1) != ONES { return 3; }
        if allocation_errors() != 0 or duplicate_frees() != 0 { return 4; }
    }
    return result;
}"""

        let exitHook =
            "\nvoid exit_if_balanced(void) {\n    int code = frees(1) == ONES && allocation_errors() == 0 && duplicates == 0 ? 42 : 43;\n#ifdef _WIN32\n    ExitProcess((unsigned int)code);\n#else\n    extern void _exit(int);\n    _exit(code);\n#endif\n}\n"

        // Tag 9 makes the next allocation fail without recording it.
        let failing =
            allocationOracle
                .Replace("tag <= 4", "tag <= 0")
                .Replace(
                    "    SIZE_T size = (bytes + 15) & ~((SIZE_T)15);",
                    "    if (pending_tag == 9) { pending_tag = 0; return (void*)0; }\n    SIZE_T size = (bytes + 15) & ~((SIZE_T)15);"
                )

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"recursive-cut-caller-{row}"
            (source.Replace("BODY", body).Replace("ENTRY", entry).Replace("ONES", string ones))
            (failing + exitHook.Replace("ONES", string ones))
            (RuntimeSupport.expectExit 42)

    // RECURSIVE-STORAGE-001 evidence item 2 (async frames): a recursive structure held across
    // an await in a frame is reclaimed exactly once when the frame completes normally, when it
    // fails after resuming, and when the runtime cancels it at its suspension point (the
    // cancellation snapshot reclaims the frame's owners through the routine).
    [<Theory; InlineData("normal"); InlineData("failure"); InlineData("cancel")>]
    member _.``recursive structures held across an await reclaim once on every frame exit``(exit: string) =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_after(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func after_count(): i32 [noalloc, no_panic, no_trap];
struct Node { Value: i32; Next: Option[Box[Node]]; }
func Leaf(in storage: Allocator): Node {
    unsafe "tag the inner Box" { tag_next(1); }
    let inner = Box[Node].Create(Node { Value: 2, Next: .None }) catch { _ => trap, };
    return Node { Value: 1, Next: .Some(take inner) };
}
func Count(node: Node): i32 { if node.Next is .Some(next) { return 1 + Count(next.Get()); } return 1; }
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Body[C](runtime: Runtime[C], in storage: Allocator): i32 fails i32 {
    let owned = Leaf();
    unsafe "the body committed before its suspension" { mark_body(); }
    await runtime.Yield();
    unsafe "the body resumed" { mark_after(); }
    if FAILS { fail 7; }
    return Count(owned) + 40;
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Body(code) => if code == 7 { 42 } else { 0 },
        .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, },
        _ => 0,
    };
}
func Run(in storage: Allocator): i32 {
    let config = RuntimeConfig.Create(1, QUEUE, FRAMES, 4096) catch { _ => trap, };
    return RuntimeHost.Run[_,i32,i32](
        config,
        |runtime| try await Body(runtime, in: storage),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
}
export func Main(in storage: Allocator): i32 {
    let result = Run();
    unsafe "the frame's recursive owner is reclaimed exactly once" {
        if result != 42 { return 1; }
        if body_count() != 1 or after_count() != AFTERS { return 2; }
        if frees(1) != 1 or allocation_errors() != 0 or duplicate_frees() != 0 { return 3; }
    }
    return 42;
}"""

        let queue, frames, afters =
            match exit with
            | "cancel" -> "4", "2", "0"
            | _ -> "8", "8", "1"

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"recursive-async-frame-{exit}"
            (source
                .Replace("FAILS", (if exit = "failure" then "true" else "false"))
                .Replace("QUEUE", queue)
                .Replace("FRAMES", frames)
                .Replace("AFTERS", afters))
            (allocationOracle.Replace("tag <= 4", "tag <= 0"))
            (RuntimeSupport.expectExit 42)

    // CALLABLE-ENV-DROP-001 (CE1; oracle rows O1-O10 and O15-O18): an unmarked `func take`
    // value whose environment took storage releases that storage exactly once on every exit,
    // with no semantic cleanup. O19 (`h.W()` beside a storage sibling) is not a run: moving `h.W`
    // out of the Holder is the located SEM124 rejection `fail/callable-env-drop/invoke-field-sibling`.
    [<Theory;
      InlineData("O1-param-drop", 1, 0);
      InlineData("O2-param-invoke", 1, 0);
      InlineData("O3-conditional-true", 1, 0);
      InlineData("O3-conditional-false", 1, 0);
      InlineData("O4-var-overwrite", 1, 1);
      InlineData("O5-struct-field", 1, 0);
      InlineData("O5-union-payload", 1, 0);
      InlineData("O5-box", 1, 0);
      InlineData("O5-list", 1, 0);
      InlineData("O6-nested-drop", 1, 0);
      InlineData("O6-nested-invoke", 1, 0);
      InlineData("O7-generic-drop", 1, 0);
      InlineData("O8-failure-edge-use", 1, 0);
      InlineData("O8-failure-before-entry", 1, 0);
      InlineData("O9-callee-panic", 1, 0);
      InlineData("O10-break", 1, 0);
      InlineData("O10-continue", 3, 0);
      InlineData("O15-body-fails", 1, 0);
      InlineData("O15-body-panics", 1, 0);
      InlineData("O16-caller-panic", 1, 0);
      InlineData("O17-mutview-replace", 1, 1);
      InlineData("O17-field-overwrite", 1, 1);
      InlineData("O18-match-arm", 1, 0);
      InlineData("O18-tuple", 1, 0)>]
    member _.``callable environments reclaim their storage exactly once on every exit``
        (shape: string, ones: int, twos: int)
        =
        let closure = "[take xs] || Sum(take xs)"

        let body =
            match shape with
            | "O1-param-drop" -> $"let xs = Make(1); return Drop({closure}) + 42;"
            | "O2-param-invoke" -> $"let xs = Make(1); return Invoke({closure}) + 40;"
            | "O3-conditional-true" -> $"let xs = Make(1); return Maybe({closure}, true) + 40;"
            | "O3-conditional-false" -> $"let xs = Make(1); return Maybe({closure}, false) + 42;"
            | "O4-var-overwrite" ->
                """let a = Make(1); let b = Make(2); var w = Pass([take a] || Sum(take a)); w = Pass([take b] || Sum(take b)); unsafe "the overwrite released the old environment only" { if frees(1) != 1 or frees(2) != 0 { return 1; } } return 40 + w();"""
            | "O5-struct-field" -> $"let xs = Make(1); let h = Holder {{ W: {closure}, Id: 1 }}; return 41 + h.Id;"
            | "O5-union-payload" -> $"let xs = Make(1); let s = Slot.Full({closure}); return 42;"
            | "O5-box" ->
                $"let xs = Make(1); let boxed = Box[Work].Create({closure}) catch {{ _ => trap, }}; return 42;"
            | "O5-list" ->
                $"let xs = Make(1); var works = List[Work].Create(1) catch {{ _ => trap, }}; works.AddReserved({closure}); return 42;"
            | "O6-nested-drop" ->
                $"let xs = Make(1); let inner: Work = {closure}; return Drop([take inner] || inner() + 1) + 42;"
            | "O6-nested-invoke" ->
                $"let xs = Make(1); let inner: Work = {closure}; return Invoke([take inner] || inner() + 38) + 2;"
            | "O7-generic-drop" -> $"let xs = Make(1); return G[Work]({closure}) + 42;"
            | "O8-failure-edge-use" -> $"let xs = Make(1); return try Fails({closure});"
            | "O8-failure-before-entry" -> $"let xs = Make(1); return Two({closure}, try Next());"
            | "O9-callee-panic" -> $"let xs = Make(1); return Boom({closure}, Big());"
            | "O10-break" ->
                $"while true {{ let xs = Make(1); let w = Pass({closure}); if Flag() {{ break; }} }} return 42;"
            | "O10-continue" ->
                $"var i = 0; while i < 3 {{ i = i + 1; let xs = Make(1); let w = Pass({closure}); if Flag() {{ continue; }} return 0; }} return 42;"
            | "O15-body-fails" ->
                "let xs = Make(1); return try InvokeFallible([take xs] || { let n = Sum(take xs); if n == 2 { fail E.Bad; } return n; });"
            | "O15-body-panics" ->
                "let xs = Make(1); return Invoke([take xs] || { let n = Sum(take xs); if n == 2 { panic; } return n; });"
            | "O16-caller-panic" ->
                $"let xs = Make(1); let w = Pass({closure}); let n = Big(); let y = n + 1; return w() + y;"
            | "O17-mutview-replace" ->
                """let a = Make(1); let b = Make(2); let initial: Work = [take a] || Sum(take a); var slots: [Work; 1] = [initial]; var span = slots.AsMutableSpan(); let cell = match span.GetMutChecked(0) { .Some(item) => item, .None => trap, }; let old = cell.Replace([take b] || Sum(take b)); unsafe "the replaced value is live until it is dropped" { if frees(1) != 0 or frees(2) != 0 { return 1; } } let dropped = Drop(take old); unsafe "the dropped old value released its environment only" { if frees(1) != 1 or frees(2) != 0 { return 1; } } return 42 + dropped;"""
            | "O17-field-overwrite" ->
                """let a = Make(1); let b = Make(2); var h = Holder { W: [take a] || Sum(take a), Id: 1 }; Replace(change h, Pass([take b] || Sum(take b))); unsafe "the field store released the old environment only" { if frees(1) != 1 or frees(2) != 0 { return 1; } } return h.Id + 41;"""
            | "O18-match-arm" -> $"let xs = Make(1); return Pick(Slot.Full({closure})) + 42;"
            | "O18-tuple" -> $"let xs = Make(1); let t: (Work, i32) = ({closure}, 42); let (w, n) = t; return n;"
            | other -> failwithf "unknown callable environment exit %s" other

        let entry =
            if shape.EndsWith "-panic" || shape.EndsWith "-panics" then
                "Guarded"
            else
                "Run"

        runEnvironmentOracle $"callable-env-{shape}" body entry ones twos 0

    // CALLABLE-ENV-DROP-001 (CE2; oracle rows O11-O14): a `must_drop` callable whose environment
    // took a Resource and a List cleans the Resource exactly once and releases the List once,
    // whether `use` cleans it un-invoked (O11), the body runs (O12), it is forwarded twice and
    // then `use`d (O13), or a `use`-covered parameter meets a controlled Panic (O14).
    [<Theory;
      InlineData("O11-use-in-callee");
      InlineData("O12-invoked");
      InlineData("O13-forwarded-twice");
      InlineData("O14-use-across-panic")>]
    member _.``must_drop callable environments clean up exactly once``(shape: string) =
        let closure = "[take r, take xs] || Release(take r, take xs)"
        let prefix = "use r = Resource { Value: 7 }; let xs = Make(1); "

        let body =
            match shape with
            | "O11-use-in-callee" -> prefix + $"return Keep({closure}) + 42;"
            | "O12-invoked" -> prefix + $"return Call({closure}) + 40;"
            | "O13-forwarded-twice" -> prefix + $"return ForwardTwice({closure}) + 42;"
            | "O14-use-across-panic" -> prefix + $"let n = Big(); return Hold({closure}, n);"
            | other -> failwithf "unknown must_drop callable exit %s" other

        let entry = if shape.EndsWith "-panic" then "Guarded" else "Run"
        runEnvironmentOracle $"callable-env-{shape}" body entry 1 0 1

    // CALLABLE-ENV-DROP-001 (CE5; oracle row O20): `Thread.Scope` with a List-owning body and the
    // default `bodyDischarge`. A capacity whose backing the oracle refuses rejects the body before
    // entry, and the default witness releases its List exactly once; the admitted row invokes
    // the body, which releases it.
    [<Theory; InlineData(1000000, 0); InlineData(1, 1)>]
    member _.``thread scope default discharge releases a rejected body's storage once``(capacity: int, bodies: int) =
        let source =
            """@link(test) module Main;
import Std.Thread.{Scope, ThreadScopeOutcome};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
func Sum(take xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); }
func Make(tag: i32, in storage: Allocator): List[i32] {
    unsafe "tag the body's captured storage" { tag_next(tag); }
    var xs = List[i32].Create(2) catch { _ => trap, };
    xs.AddReserved(1);
    xs.AddReserved(2);
    return xs;
}
func Consume(take outcome: ThreadScopeOutcome[i32]) { use events = outcome.IntoEvents(); return; }
func Run(in storage: Allocator): i32 fails AllocError {
    let xs = Make(1);
    Consume(take try Scope[i32](CAPACITY, [take xs] |scope| {
        unsafe "observe the body invocation" { mark_body(); }
        let n = Sum(take xs);
    }, in: storage));
    return 42;
}
export func Main(in storage: Allocator): i32 {
    let result = Run() catch { _ => 42, };
    unsafe "the body's List is released exactly once, invoked or rejected" {
        if result != 42 { return 2; }
        if body_count() != BODIES { return 3; }
        if frees(1) != 1 or allocation_errors() != 0 or duplicate_frees() != 0 { return 4; }
        if cleanup_count() != 0 { return 5; }
    }
    return result;
}"""

        RuntimeSupport.buildAndRunThreadWithNative
            $"callable-env-scope-default-{capacity}"
            (source.Replace("CAPACITY", string capacity).Replace("BODIES", string bodies))
            (allocationOracle.Replace("tag <= 4", "tag <= 1"))
            (RuntimeSupport.expectExit 42)

    // CALLABLE-ENV-DROP-001 (oracle row O21): closures held across `await`. The four placement
    // shapes (field, union, List, call result) and an unmarked local that took an OwnedArray
    // release their capture once on completion (FRAME_SLOTS 8) and on cancellation while
    // suspended (FRAME_SLOTS 3, the continuation never runs); a `must_drop` local bound by `use`
    // also cleans its Resource once. The loop shape is the located rejection
    // `fail/callable-env-drop/async-loop-*`. O22 (K57 addendum, after ERA1 A35): an awaited
    // invocation of a suspending Take callable whose environment took an OwnedArray releases it
    // once when the body completes (FRAME_SLOTS 8), when the runtime cancels the suspension inside
    // the body (FRAME_SLOTS 4: the invocation's own frame is the fourth), and when the invocation's
    // frame is refused before entry (FRAME_SLOTS 3: the caller's rollback owns the taken callable,
    // A35); the storage is reclaimed with the frame or the callable, never by a cleanup.
    [<Theory;
      InlineData("field", 8, 1, 0);
      InlineData("field", 3, 0, 0);
      InlineData("union", 8, 1, 0);
      InlineData("union", 3, 0, 0);
      InlineData("list", 8, 1, 0);
      InlineData("list", 3, 0, 0);
      InlineData("call-result", 8, 1, 0);
      InlineData("call-result", 3, 0, 0);
      InlineData("local", 8, 1, 0);
      InlineData("local", 3, 0, 0);
      InlineData("must-drop-local", 8, 1, 1);
      InlineData("must-drop-local", 3, 0, 1);
      InlineData("O22-awaited-invocation", 8, 1, 0);
      InlineData("O22-awaited-invocation", 4, 0, 0);
      InlineData("O22-rollback-before-entry", 3, 0, 0)>]
    member _.``callable environments held across await release once on completion and cancellation``
        (shape: string, slots: int, after: int, cleanups: int)
        =
        let suspend =
            """unsafe "the closure is live before the suspension" { mark_body(); } await runtime.Yield(); unsafe "the continuation resumed" { mark_after(); }"""

        let body =
            match shape with
            | "field" ->
                $"let xs = Make(1); let h = Holder {{ W: [take xs] || Sum(take xs), Id: 1 }}; {suspend} let f = h.W; return f() + 40;"
            | "union" ->
                $"let xs = Make(1); let s = Slot.Full([take xs] || Sum(take xs)); {suspend} return match s {{ .Full(f) => f() + 40, .Empty => 0, }};"
            | "list" ->
                $"let xs = Make(1); var fs = List[Work].Create(1) catch {{ _ => trap, }}; fs.AddReserved([take xs] || Sum(take xs)); {suspend} return Drain(take fs) + 40;"
            | "call-result" -> $"let xs = Make(1); let w = Pass([take xs] || Sum(take xs)); {suspend} return w() + 40;"
            | "local" -> $"let a = MakeArray(1); let w: Work = [take a] || Head(a.AsSpan()); {suspend} return w();"
            | "must-drop-local" ->
                $"use r = Resource {{ Value: 7 }}; let a = MakeArray(1); use w: Job = [take r, take a] || Release(take r, take a); {suspend} return w();"
            | "O22-awaited-invocation" ->
                $"let a = MakeArray(1); let w: Suspending = [take a, runtime] || {{ {suspend} return Head(a.AsSpan()); }}; return await w();"
            | "O22-rollback-before-entry" ->
                """let a = MakeArray(1); unsafe "the callable is live before its invocation" { mark_body(); } let w: Suspending = [take a, runtime] || { await runtime.Yield(); unsafe "the body resumed" { mark_after(); } return Head(a.AsSpan()); }; return await w();"""
            | other -> failwithf "unknown async callable placement %s" other

        let source =
            asyncEnvironmentSource
                .Replace("BODY", body)
                .Replace("FRAME_SLOTS", string slots)
                .Replace("EXPECT_AFTER", string after)
                .Replace("CLEANUPS", string cleanups)

        RuntimeSupport.buildAndRunRuntimeWithNative
            $"callable-env-async-{shape}-{slots}"
            source
            (allocationOracle.Replace("tag <= 4", "tag <= 1"))
            (RuntimeSupport.expectExit 42)

    // CALLABLE-ENV-DROP-001 (CE7; oracle row O23): `Thread.Spawn` of a storage-owning closure,
    // joined, releases its List once inside the thread's invocation; a resource-owning closure
    // also cleans its Resource exactly once.
    [<Theory; InlineData("storage", 0); InlineData("resource", 1)>]
    member _.``thread spawn work releases its environment exactly once``(shape: string, cleanups: int) =
        let locals, work =
            if shape = "resource" then
                "use r = Resource { Value: 7 }; let xs = Make(1);", "[take r, take xs] || Release(take r, take xs) + 40"
            else
                "let xs = Make(1);", "[take xs] || Sum(take xs) + 40"

        let source =
            """@link(test) module Main;
import Std.Thread.{Spawn};
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "count semantic cleanup independently of backing release" { mark_cleanup(self.Value); }
        return;
    }
}
func Sum(take xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); }
func Make(tag: i32, in storage: Allocator): List[i32] {
    unsafe "tag the work's captured storage" { tag_next(tag); }
    var xs = List[i32].Create(2) catch { _ => trap, };
    xs.AddReserved(1);
    xs.AddReserved(2);
    return xs;
}
func Release(take r: Resource, take xs: List[i32]): i32 { r.Close(); return Sum(take xs); }
func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }
func Run(in storage: Allocator): i32 {
    LOCALS
    return match Spawn(WORK, in: storage) {
        .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, },
        .NotStarted(failure) => Discard(take failure.Work),
    };
}
export func Main(in storage: Allocator): i32 {
    let result = Run();
    unsafe "the joined work released its environment exactly once" {
        if result != 42 { return 2; }
        if frees(1) != 1 or allocation_errors() != 0 or duplicate_frees() != 0 { return 3; }
        if cleanup_count() != CLEANUPS { return 4; }
    }
    return result;
}"""

        RuntimeSupport.buildAndRunThreadWithNative
            $"callable-env-thread-spawn-{shape}"
            (source.Replace("LOCALS", locals).Replace("WORK", work).Replace("CLEANUPS", string cleanups))
            (allocationOracle.Replace("tag <= 4", "tag <= 1"))
            (RuntimeSupport.expectExit 42)
