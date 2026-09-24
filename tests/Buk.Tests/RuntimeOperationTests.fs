// What this file is:
// Std.Runtime host operation tests. `RuntimeOperationTests` is one xUnit collection in the runtime domain.
// What it does:
// Builds RuntimeHost programs and checks frame liveness, Direct scheduler erasure, allocator provider
// dispatch, Body/Panicked/Capacity outcomes, multi-machine progress and producer-private primitives.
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
type RuntimeOperationTests() =

    [<Fact>]
    member _.``dead pre-await locals do not inflate runtime frames``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-frame-liveness"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 512) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 { let first: [u8; 128] = [1; 128]; let second: [u8; 128] = [2; 128]; let third: [u8; 128] = [3; 128]; let fourth: [u8; 128] = [4; 128]; let fifth: [u8; 128] = [5; 128]; let sixth: [u8; 128] = [6; 128]; let seventh: [u8; 128] = [7; 128]; let eighth: [u8; 128] = [8; 128]; let before = first[0] + second[0] + third[0] + fourth[0] + fifth[0] + sixth[0] + seventh[0] + eighth[0]; if before == 36 { } else { return 0; } await runtime.Yield(); return 42; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run[_,i32,i32](config, |runtime| await Body(runtime), in: storage) catch { _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Direct RuntimeHost specialization erases scheduler machinery``() =
        let source =
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { fail 7; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Body(value) => value + 35, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        let llvm = RuntimeSupport.emitRuntimeLlvm "runtime-host-direct-erasure" source

        Assert.DoesNotContain("runtime_scheduler", llvm)
        Assert.DoesNotContain("runtime_root_frame", llvm)
        Assert.Equal(42, RuntimeSupport.buildAndRunRuntime "runtime-host-direct-failure" source)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``RuntimeHost and ordinary owners dispatch through the captured allocator provider``() =
        let llvm =
            RuntimeSupport.emitRuntimeLlvm
                "runtime-host-provider-dispatch"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Allocate(in storage: Allocator): i32 fails AllocError { var values = List[i32].Create(1); values.AddReserved(42); return 42; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); return 42; } export func Main(in storage: Allocator): i32 { let allocated = Allocate(in: storage) catch { _ => 0, }; let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { _ => allocated, }; }"

        for operation in [ "runtime_program"; "allocate"; "reclaim" ] do
            Assert.Contains($"{operation}_allocator_provider_present", llvm)
            Assert.Contains($"{operation}_allocator_context_valid", llvm)
            Assert.Contains($"{operation}_allocator_abi_matches", llvm)
            Assert.Contains($"{operation}_allocator_operation", llvm)

        Assert.DoesNotContain("allocator_provider_valid", llvm)

    [<Fact>]
    member _.``suspending RuntimeHost body failure reaches Body``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-suspending-body-failure"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); fail 7; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Body(value) => value + 35, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``suspending RuntimeHost panic reaches Panicked``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-suspending-panic"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); panic; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Panicked(_) => 42, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``postcommit child frame exhaustion reaches Capacity``() =
        let result =
            RuntimeSupport.buildAndRunRuntime
                "runtime-postcommit-frame-exhaustion"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 1, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); return 0; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, }, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``multiple independently invoked state machines progress through one RuntimeHost``() =
        let result =
            RuntimeSupport.buildAndRunRuntimeWithNative
                "runtime-scope-concurrent-progress"
                """@link(test) module Main;
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost};
export extern unsafe func mark_progress(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func progress_count(): i32 [noalloc, no_panic, no_trap];
func Config(): RuntimeConfig {
    return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, };
}
func Step[C](runtime: Runtime[C]) {
    await runtime.Yield();
    unsafe "the linked counter proves each separately invoked state machine resumed" { mark_progress(); }
    return;
}
func Serve[C](runtime: Runtime[C]): i32 {
    await Step(runtime);
    await Step(runtime);
    let count = unsafe "the host resumed both independently lowered state-machine invocations" { progress_count() };
    if count == 2 { return 42; }
    return 0;
}
export func Main(in storage: Allocator): i32 {
    let config = Config();
    return RuntimeHost.Run[_,i32,i32](config, |runtime| await Serve(runtime), in: storage) catch { _ => 0, };
}"""
                "static int progress; void mark_progress(void) { progress += 1; } int progress_count(void) { return progress; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Runtime construction and suspension primitives stay producer-private``() =
        let sources =
            [ "operation-private-constructor",
              "module Main; import Std.Runtime.{Operation}; export func Main(): i32 { use operation = Operation[i32].Completed(42); return await operation.Await(); }"
              "child-private-constructor",
              "module Main; import Std.Runtime.{Child}; export func Main(): i32 { use child = Child[i32,i32].Completed(42); return 0; }"
              "runtime-private-suspension",
              "module Main; import Std.Runtime.{SuspendExecutionOnce}; export func Main(): i32 { return await SuspendExecutionOnce(42); }" ]

        for name, source in sources do
            match RuntimeSupport.buildRuntime name source with
            | Error _ -> ()
            | Ok _ -> failwith $"private Runtime construction surface '{name}' was exported"
