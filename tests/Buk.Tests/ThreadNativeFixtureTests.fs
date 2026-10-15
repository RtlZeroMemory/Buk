// What this file is:
// Native Std.Thread tests with linked C fixtures. `ThreadNativeFixtureTests` is one xUnit collection in the runtime domain.
// What it does:
// Links allocator, thread-start and trace fixtures to force Scope allocation/start rejection, Spawn
// allocation/platform rejection, rejected Work cleanup and exact pattern/loop cleanup traces.
// Why and how:
// RuntimeSupport.buildAndRunThreadWithNative owns each root through Helpers.withArtifactRoot, checks
// the exit code inside it and deletes it after a passing run, so this class runs as its own parallel
// collection without leaving outputs while a failing run keeps its package for diagnosis.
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
type ThreadNativeFixtureTests() =

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope allocation failure discharges the uninvoked body``() =
        RuntimeSupport.buildAndRunThreadWithNative
            "thread-scope-allocation-rejected"
            "@link(test) module Main; import Std.Kernel.{Discharge}; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func mark_body(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func mark_cleanup(): i32 [noalloc, no_panic, no_trap]; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { let marked = unsafe \"observe rejected body cleanup\" { mark_cleanup() }; return; } } enum BodyDischarge { Value } conform BodyDischarge to Discharge[scoped must_drop func take(change ThreadScope[i32]) fails i32] { func Discharge(take body: (scoped must_drop func take(change ThreadScope[i32]) fails i32)) [noalloc, no_panic, no_trap] { use rejected = take body; return; } } func Body(take resource: Resource) fails i32 { let marked = unsafe \"observe body invocation\" { mark_body() }; resource.Close(); } func Consume(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); return 0; } func Counts(): i32 { let body = unsafe \"observe body invocation\" { body_count() }; let cleanup = unsafe \"observe body discharge\" { cleanup_count() }; return body * 10 + cleanup; } func Run(in storage: Allocator): i32 fails AllocError { let policy = BodyDischarge.Value; use resource = Resource { Value: 0 }; return Consume(take try Scope[i32](1, [take resource] |change scope| try Body(take resource), bodyDischarge: policy, in: storage)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => Counts(), }; }"
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int bodies; static int cleanups; int body_count(void) { return bodies; } int cleanup_count(void) { return cleanups; } int mark_body(void) { bodies += 1; return bodies; } int mark_cleanup(void) { cleanups += 1; return cleanups; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; (void)bytes; return (void*)0; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; }"
            (RuntimeSupport.expectExit 1)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope start rejection returns work and records one ordered event``() =
        let native =
            if OperatingSystem.IsWindows() then
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char first[16384]; __declspec(align(16)) static unsigned char second[16384]; static int allocations; static int starts; static int frees; static int works; int start_count(void) { return starts; } int free_count(void) { return frees; } int work_count(void) { return works; } int mark_work(void) { works += 1; return works; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(first)) return (void*)0; allocations += 1; return allocations == 1 ? first : second; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; } void* CreateThread(void* attributes, SIZE_T stack, void* entry, void* context, DWORD flags, DWORD* id) { (void)attributes; (void)stack; (void)entry; (void)context; (void)flags; (void)id; starts += 1; return (void*)0; } DWORD GetLastError(void) { return 1234; }"
            else
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char first[16384]; __declspec(align(16)) static unsigned char second[16384]; static int allocations; static int starts; static int frees; static int works; int start_count(void) { return starts; } int free_count(void) { return frees; } int work_count(void) { return works; } int mark_work(void) { works += 1; return works; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(first)) return (void*)0; allocations += 1; return allocations == 1 ? first : second; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; } int pthread_create(unsigned long* thread, const void* attributes, void* (*entry)(void*), void* context) { (void)thread; (void)attributes; (void)entry; (void)context; starts += 1; return 77; }"

        RuntimeSupport.buildAndRunThreadWithNative
            "thread-scope-start-rejected"
            "@link(test) module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; export extern unsafe func start_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func work_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func mark_work(): i32 [noalloc, no_panic, no_trap];  func Child(): Unit fails i32 { let marked = unsafe \"observe returned work\" { mark_work() }; return; } func Invoke(must_drop func take work() fails i32) { work() catch { _ => {}, }; } func Body(change scope: ThreadScope[i32]) fails i32 { match scope.Spawn(|| try Child()) { .Started => {}, .NotStarted(failure) => Invoke(take failure.Work), .Capacity(failure) => Invoke(take failure.Work), }; } func Consume(take outcome: ThreadScopeOutcome[i32]): i32 { use events = outcome.IntoEvents(); if events.Count() == 2 { return 2; } return 0; } func Run(in storage: Allocator): i32 fails AllocError { return Consume(take try Scope[i32](1, Body, in: storage)); } export func Main(in storage: Allocator): i32 { let events = Run() catch { _ => 0, }; let starts = unsafe \"observe rejected start\" { start_count() }; let frees = unsafe \"observe scope storage reclaim\" { free_count() }; let works = unsafe \"observe returned work invocation\" { work_count() }; return events * 1000 + starts * 100 + frees * 10 + works; }"
            native
            (RuntimeSupport.expectExit (if OperatingSystem.IsWindows() then 2121 else 73))

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread allocation rejection returns invokable Work without starting a child``(snapshot: bool) =
        let source =
            "@link(test) module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartError, ThreadStartFailure}; export extern unsafe func allocation_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; @move_only struct Work { Value: i32; } func Run(take work: Work): i32 { return work.Value; } func Invoke(must_drop func take work(): i32 fails Unit): i32 fails Unit { return try work(); } func Recover(take failure: ThreadStartFailure[i32,Unit]): i32 { let allocation = match failure.Error { .Allocation(error) => 1, .Platform(error) => 0, }; let value = Invoke(take failure.Work) catch { _ => 0, }; let allocations = unsafe \"observe the selected allocator rejection\" { allocation_count() }; let frees = unsafe \"no backing existed to reclaim\" { free_count() }; if allocation == 1 { if allocations == 1 { if frees == 0 { return value; } } } return 0; } export func Main(in storage: Allocator): i32 { let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Recover(take failure), }; }"

        let source =
            if snapshot then
                source
                    .Replace(
                        "let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage)",
                        "var seed = 21; let work = Work { Value: 21 }; return match Spawn([take work, copy seed] || Run(take work) + seed, in: storage)"
                    )
                    .Replace(
                        "func Recover(take failure: ThreadStartFailure",
                        "func Recover(change seed: i32, take failure: ThreadStartFailure"
                    )
                    .Replace("Unit]): i32 { let", "Unit]): i32 { seed = 99; let")
                    .Replace("Recover(take failure)", "Recover(change seed, take failure)")
            else
                source

        RuntimeSupport.buildAndRunThreadWithNative
            "thread-allocation-rejected"
            source
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int allocations; static int frees; int allocation_count(void) { return allocations; } int free_count(void) { return frees; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; (void)bytes; allocations += 1; return (void*)0; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; }"
            (RuntimeSupport.expectExit 42)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread platform rejection returns Work and reclaims caller storage``(snapshot: bool) =
        let native =
            if OperatingSystem.IsWindows() then
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[4096]; static int starts; static int frees; int start_count(void) { return starts; } int free_count(void) { return frees; } int expected_error(void) { return 1234; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; if (value == backing) frees += 1; return 1; } void* CreateThread(void* attributes, SIZE_T stack, void* entry, void* context, DWORD flags, DWORD* id) { (void)attributes; (void)stack; (void)entry; (void)context; (void)flags; (void)id; starts += 1; return (void*)0; } DWORD GetLastError(void) { return 1234; }"
            else
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[4096]; static int starts; static int frees; int start_count(void) { return starts; } int free_count(void) { return frees; } int expected_error(void) { return 77; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; if (value == backing) frees += 1; return 1; } int pthread_create(unsigned long* thread, const void* attributes, void* (*entry)(void*), void* context) { (void)thread; (void)attributes; (void)entry; (void)context; starts += 1; return 77; }"

        let source =
            "@link(test) module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; export extern unsafe func start_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func expected_error(): i32 [noalloc, no_panic, no_trap]; @move_only struct Work { Value: i32; } func Run(take work: Work): i32 { return work.Value; } func Invoke(must_drop func take work(): i32 fails Unit): i32 fails Unit { return try work(); } func Same(left: i32, right: i32): i32 { if left == right { return 1; } return 0; } func Recover(take failure: ThreadStartFailure[i32,Unit]): i32 { let expected = unsafe \"read the platform fixture status\" { expected_error() }; let platform = match failure.Error { .Allocation(error) => 0, .Platform(error) => Same(error, expected), }; let value = Invoke(take failure.Work) catch { _ => 0, }; let starts = unsafe \"one native start was attempted\" { start_count() }; let frees = unsafe \"the rejected control block was reclaimed\" { free_count() }; if platform == 1 { if starts == 1 { if frees == 1 { return value; } } } return 0; } export func Main(in storage: Allocator): i32 { let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Recover(take failure), }; }"

        let source =
            if snapshot then
                source
                    .Replace(
                        "let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage)",
                        "var seed = 21; let work = Work { Value: 21 }; return match Spawn([take work, copy seed] || Run(take work) + seed, in: storage)"
                    )
                    .Replace(
                        "func Recover(take failure: ThreadStartFailure",
                        "func Recover(change seed: i32, take failure: ThreadStartFailure"
                    )
                    .Replace("Unit]): i32 { let", "Unit]): i32 { seed = 99; let")
                    .Replace("Recover(take failure)", "Recover(change seed, take failure)")
            else
                source

        RuntimeSupport.buildAndRunThreadWithNative
            "thread-platform-rejected"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("match", 1)>]
    [<InlineData("match", 0)>]
    [<InlineData("match", 2)>]
    [<InlineData("if", 1)>]
    [<InlineData("if", 0)>]
    [<InlineData("if", 2)>]
    [<InlineData("break", 1)>]
    [<InlineData("continue", 1)>]
    member _.``pattern branch and loop cleanup has an exact native trace``(control: string, choice: int) =
        let body =
            match control with
            | "match" -> "return match Make() { .Have(value) => Consume(take value), .None => 42, .Other => 42, };"
            | "if" -> "if Make() is .Have(value) { use owned = take value; return owned.Value; } return 42;"
            | exit ->
                $"while Make() is .Have(value) {{ use owned = take value; if owned.Value != 42 {{ return 0; }} {exit}; }} return 42;"

        let source =
            $"@link(test) module Main; export extern unsafe func cleaned(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func next_case(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func result(): i32 [noalloc, no_panic, no_trap]; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ let marked = unsafe \"record pattern cleanup\" {{ cleaned() }}; return; }} }} union Wrap {{ Have(R), None, Other }} func Make(): Wrap {{ let choice = unsafe \"select the finite pattern path\" {{ next_case() }}; if choice == 1 {{ return Wrap.Have(R {{ Value: 42 }}); }} if choice == 0 {{ return Wrap.None; }} return Wrap.Other; }} func Consume(take value: R): i32 {{ use owned = take value; return owned.Value; }} func Run(): i32 {{ {body} }} export func Main(): i32 {{ let value = Run(); if value != 42 {{ return 0; }} return unsafe \"check cleanup after the control scope\" {{ result() }}; }}"

        let expectedCalls = if control = "continue" then 2 else 1
        let expectedCleanups = if choice = 1 then 1 else 0

        let native =
            $"typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int calls, cleans, bad_order; int cleaned(void) {{ cleans += 1; return 0; }} int next_case(void) {{ calls += 1; if (calls > 1 && cleans != 1) bad_order = 1; return calls == 1 ? {choice} : 0; }} int result(void) {{ return cleans == {expectedCleanups} && calls == {expectedCalls} && !bad_order ? 42 : 0; }} void* GetProcessHeap(void) {{ return (void*)1; }} void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) {{ return (void*)0; }} void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) {{ return (void*)0; }} int HeapFree(void* heap, DWORD flags, void* value) {{ return 1; }}"

        RuntimeSupport.buildAndRunThreadWithNative
            "pattern-control-cleanup"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread rejected Work cleans captured resource without invoking body``(platform: bool) =
        let source =
            "@link(test) module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; export extern unsafe func cleaned(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func invoked(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func result(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func recovered(): i32 [noalloc, no_panic, no_trap]; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { let marked = unsafe \"record capture cleanup\" { cleaned() }; return; } } func Run(take resource: Resource): i32 { use owned = take resource; let marked = unsafe \"record unexpected body invocation\" { invoked() }; panic; } func Recover(take failure: ThreadStartFailure[i32,Unit]): i32 { let observed = unsafe \"observe returned capture before disposal\" { recovered() }; use rejected = take failure.Work; return 0; } export func Main(in storage: Allocator): i32 { use resource = Resource { Value: 42 }; let ignored = match Spawn(|| Run(take resource), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Recover(take failure), }; return unsafe \"observe rejected work lifetime\" { result() }; }"

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[4096]; static int cleans, bodies, allocations, starts, frees, returned_live; int recovered(void) { returned_live = cleans == 0 && bodies == 0; return 0; } int cleaned(void) { cleans += 1; return 0; } int invoked(void) { bodies += 1; return 0; } void* GetProcessHeap(void) { return (void*)1; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { if (value == backing) frees += 1; return 1; } void* CreateThread(void* attributes, SIZE_T stack, void* entry, void* context, DWORD flags, DWORD* id) { starts += 1; return (void*)0; } DWORD GetLastError(void) { return 1234; } int pthread_create(unsigned long* thread, const void* attributes, void* (*entry)(void*), void* context) { starts += 1; return 77; }"
            + (if platform then
                   "void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { allocations += 1; return bytes <= sizeof(backing) ? backing : (void*)0; } int result(void) { return returned_live && cleans == 1 && bodies == 0 && allocations == 1 && starts == 1 && frees == 1 ? 42 : 0; }"
               else
                   "void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { allocations += 1; return (void*)0; } int result(void) { return returned_live && cleans == 1 && bodies == 0 && allocations == 1 && starts == 0 && frees == 0 ? 42 : 0; }")

        RuntimeSupport.buildAndRunThreadWithNative
            "thread-rejected-capture-cleanup"
            source
            native
            (RuntimeSupport.expectExit 42)
