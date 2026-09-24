// What this file is:
// Std.Runtime configuration and host admission tests. `RuntimeConfigTests` is one xUnit collection in the runtime domain.
// What it does:
// Checks static Deadline domains, every RuntimeConfig rejection bound, root-frame and allocator
// rejection, rejected/committed body discharge and the Trap on failed native backing release.
// Why and how:
// RuntimeSupport builds each program in a unique .buk artifact root; run/emit helpers delete that
// root afterwards. The class runs as its own parallel collection beside the other Runtime classes.
// Class-level Category and Slice traits keep the runtime filters that selected these cases.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Compiler
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type RuntimeConfigTests() =

    [<Fact>]
    member _.``Deadline domain mismatch is rejected statically``() =
        match
            RuntimeSupport.buildRuntime
                "deadline-domain-mismatch"
                "module Main; import Std.Runtime.{Deadline, Runtime}; func Wrong[A,B](runtime: Runtime[A], deadline: Deadline[B]): bool { return runtime.DeadlineReached(deadline); } export func Main(): i32 { return 42; }"
        with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | result -> failwithf "cross-runtime deadline was admitted: %A" result

    [<Fact>]
    member _.``RuntimeConfig rejects unsupported worker topology``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-worker-bound"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(2, 4, 4, 4096); return 0; } export func Main(): i32 { return Check() catch { .UnsupportedWorkerCount => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects a ready queue smaller than its frame pool``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-queue-frame-bound"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 3, 4, 4096); return 0; } export func Main(): i32 { return Check() catch { .QueueBelowFrameCapacity => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects a frame stride that breaks pool alignment``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-frame-alignment"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 4, 4, 4097); return 0; } export func Main(): i32 { return Check() catch { .UnsupportedFrameBytes => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects capacities outside the admitted bounded domain``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-capacity-upper-bound"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1048577, 1, 16); return 0; } export func Main(): i32 { return Check() catch { .UnsupportedQueueCapacity => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects every zero and remaining upper bound``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-config-complete-bounds"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func ZeroWorkers(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(0, 1, 1, 16); return 0; } func ZeroQueue(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 0, 1, 16); return 0; } func ZeroFrames(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1, 0, 16); return 0; } func ZeroBytes(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1, 1, 0); return 0; } func TooManyFrames(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1048576, 1048577, 16); return 0; } func TooManyBytes(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1, 1, 1048592); return 0; } export func Main(): i32 { let a = ZeroWorkers() catch { .ZeroWorkers => 1, _ => 0, }; let b = ZeroQueue() catch { .ZeroQueueCapacity => 2, _ => 0, }; let c = ZeroFrames() catch { .ZeroFrameCapacity => 4, _ => 0, }; let d = ZeroBytes() catch { .ZeroFrameBytes => 8, _ => 0, }; let e = TooManyFrames() catch { .UnsupportedFrameCapacity => 16, _ => 0, }; let f = TooManyBytes() catch { .UnsupportedFrameBytes => 32, _ => 0, }; return a + b + c + d + e + f; }"

        Assert.Equal(63, result)

    [<Fact>]
    member _.``RuntimeHost rejects an oversized root frame before allocation``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-root-frame-bound"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 1, 1, 16) catch { _ => trap, }; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Capacity(capacity) => match capacity { .FrameTooLarge => 42, _ => 0, }, _ => 0, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); return 0; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeHost maps allocator rejection to Start before body commit``() =
        let result =
            RuntimeSupport.buildAndRunRuntimeWithNative
                "runtime-start-allocation-rejected"
                "@link(test) module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap]; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { unsafe \"the counter proves the body was committed\" { mark_body(); } await runtime.Yield(); return 0; } func Rejected(): i32 { let count = unsafe \"the counter proves allocation rejection precedes body commit\" { body_count() }; if count == 0 { return 42; } return 0; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Start(_) => Rejected(), _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int bodies; void mark_body(void) { bodies += 1; } int body_count(void) { return bodies; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; (void)bytes; return (void*)0; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeHost discharges rejected bodies once and transfers committed bodies``() =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
export extern unsafe func set_allocation_failure(enabled: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_body(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_cleanup(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func allocation_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "the native counter observes exact callable-environment discharge" { mark_cleanup(); }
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
func Config(frameCapacity: usize, frameBytes: usize): RuntimeConfig {
    return RuntimeConfig.Create(1, 4, frameCapacity, frameBytes) catch { _ => trap, };
}
func Body[C](take resource: Resource, runtime: Runtime[C]): i32 fails i32 {
    use owned = take resource;
    unsafe "the native counter distinguishes invocation from precommit rejection" { mark_body(); }
    await runtime.Yield();
    if owned.Value == 20 { fail 7; }
    if owned.Value == 21 { panic; }
    return owned.Value;
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Start(_) => 1,
        .Capacity(capacity) => match capacity {
            .FrameTooLarge => 2,
            .FrameSlotsExhausted => 5,
            _ => 0,
        },
        .Body(value) => value - 4,
        .Panicked(_) => 4,
        _ => 0,
    };
}
func RunOne(
    config: RuntimeConfig,
    take resource: Resource,
    in storage: Allocator,
): i32 {
    return RuntimeHost.Run(
        config,
        [take resource] |runtime| await Body(take resource, runtime),
        bodyDischarge: RejectedBodyDischarge.Value,
        in: storage,
    ) catch { error => Recover(take error), };
}
export func Main(in storage: Allocator): i32 {
    unsafe "frame rejection happens before the allocator is called" { set_allocation_failure(0); }
    let undersized = Config(4, 16);
    use oversized = Resource { Value: 19 };
    let frameTooLarge = RunOne(
        undersized,
        take oversized,
        in: storage,
    );
    let cleanAfterFrameTooLarge = unsafe "observe cleanup after frame-size rejection" { cleanup_count() };
    unsafe "the linked allocator deterministically injects one precommit failure" { set_allocation_failure(1); }
    let failing = Config(4, 4096);
    use rejected = Resource { Value: 20 };
    let allocationFailed = RunOne(
        failing,
        take rejected,
        in: storage,
    );
    let cleanAfterAllocationFailure = unsafe "observe cleanup after allocator rejection" { cleanup_count() };
    unsafe "the final run commits its body into the scheduler" { set_allocation_failure(0); }
    let working = Config(4, 4096);
    use committed = Resource { Value: 22 };
    let completed = RunOne(
        working,
        take committed,
        in: storage,
    );
    let cleanAfterCompletion = unsafe "observe cleanup after body completion" { cleanup_count() };
    let failureConfig = Config(4, 4096);
    use failingBody = Resource { Value: 20 };
    let bodyFailed = RunOne(
        failureConfig,
        take failingBody,
        in: storage,
    );
    let cleanAfterFailure = unsafe "observe cleanup after typed body failure" { cleanup_count() };
    let panicConfig = Config(4, 4096);
    use panickingBody = Resource { Value: 21 };
    let bodyPanicked = RunOne(
        panicConfig,
        take panickingBody,
        in: storage,
    );
    let cleanAfterPanic = unsafe "observe cleanup after body panic" { cleanup_count() };
    let exhaustedConfig = Config(1, 4096);
    use exhaustedBody = Resource { Value: 23 };
    let capacityFailed = RunOne(
        exhaustedConfig,
        take exhaustedBody,
        in: storage,
    );
    let cleanAfterCapacity = unsafe "observe cleanup after postcommit capacity failure" { cleanup_count() };
    unsafe "all ownership and backing counters are terminal before observation" {
        if frameTooLarge != 2 { return 11; }
        if cleanAfterFrameTooLarge != 1 { return 21; }
        if allocationFailed != 1 { return 12; }
        if cleanAfterAllocationFailure != 2 { return 22; }
        if completed != 22 { return 13; }
        if cleanAfterCompletion != 3 { return 23; }
        if bodyFailed != 3 { return 14; }
        if cleanAfterFailure != 4 { return 24; }
        if bodyPanicked != 4 { return 15; }
        if cleanAfterPanic != 5 { return 25; }
        if capacityFailed != 5 { return 16; }
        if cleanAfterCapacity != 6 { return 26; }
        if allocation_count() != 5 { return 17; }
        if body_count() != 3 { return 18; }
        if cleanup_count() != 6 { return 19; }
        if free_count() != 4 { return 20; }
        return 42;
    }
}"""

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[32768]; static int fail_allocation; static int allocations; static int bodies; static int cleanups; static int frees; void set_allocation_failure(int enabled) { fail_allocation = enabled; } void mark_body(void) { bodies += 1; } void mark_cleanup(void) { cleanups += 1; } int allocation_count(void) { return allocations; } int body_count(void) { return bodies; } int cleanup_count(void) { return cleanups; } int free_count(void) { return frees; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; allocations += 1; if (fail_allocation || bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; if (value == backing) frees += 1; return 1; }"

        Assert.Equal(42, RuntimeSupport.buildAndRunRuntimeWithNative "runtime-body-discharge" source native)

    [<Fact>]
    member _.``RuntimeHost traps when native backing release fails``() =
        let source =
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 { await runtime.Yield(); return 42; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run[_,i32,i32](config, |runtime| await Body(runtime), in: storage) catch { _ => 0, }; }"

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[32768]; void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 0; }"

        Assert.NotEqual(42, RuntimeSupport.buildAndRunRuntimeWithNative "runtime-free-failure" source native)
