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
open Buk.Compiler
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type RuntimeCancellationTests() =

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
    use values = List[Resource].Create(1);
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
    use values = Make(policy: policy, in: storage);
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
        [take resource] |runtime| await Body(take resource, runtime),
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
        [take resource] |runtime| await Body(take resource, runtime),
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
    member _.``field-qualified child rollback cleans exactly once before and after commit``() =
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
func Child[C](take resource: Resource, runtime: Runtime[C]): i32 fails i32 {
    use owned = take resource;
    await runtime.Yield();
    return owned.Value;
}
func Body[C](take holder: Holder, runtime: Runtime[C]): i32 fails i32 {
    use owned = take holder;
    return await Child(take owned.First, runtime);
}
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error {
        .Capacity(capacity) => match capacity {
            .FrameTooLarge => 1,
            .FrameSlotsExhausted => 2,
            _ => 0,
        },
        _ => 0,
    };
}
func RunOne(config: RuntimeConfig, take holder: Holder, in storage: Allocator): i32 {
    return RuntimeHost.Run[_,i32,i32](
        config,
        [take holder] |runtime| await Body(take holder, runtime),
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
