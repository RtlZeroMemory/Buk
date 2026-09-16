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
    let build name (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot name

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\" }}\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    let buildAndRun name source =
        build name source |> Helpers.get |> _.ExecutablePath |> Helpers.run

    let emitLlvm name (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot name

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Service.grantResolvedAuthority manifest Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        Service.emitLlvm manifest |> Helpers.get

    let buildAndRunWithNative name (source: string) (nativeSource: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot name

        let sourceRoot = Path.Combine(root, "src")
        let vendor = Path.Combine(root, "vendor")
        let output = Path.Combine(root, "out")
        Directory.CreateDirectory sourceRoot |> ignore
        Directory.CreateDirectory vendor |> ignore

        let target = Target.admittedHost () |> Helpers.get

        let objectName =
            if OperatingSystem.IsWindows() then
                "runtime.obj"
            else
                "runtime.o"

        let cSource = Path.Combine(vendor, "runtime.c")
        let cObject = Path.Combine(vendor, objectName)

        let nativeSource =
            if
                OperatingSystem.IsLinux()
                && nativeSource.Contains("HeapAlloc(", StringComparison.Ordinal)
            then
                """#define align(value) aligned(value)
#define __declspec(attribute) __attribute__((attribute))
"""
                + nativeSource
                + """

__attribute__((visibility("hidden"))) void* malloc(unsigned long bytes) {
    return HeapAlloc(GetProcessHeap(), 0, (SIZE_T)bytes);
}

__attribute__((visibility("hidden"))) void* realloc(void* value, unsigned long bytes) {
    return HeapReAlloc(GetProcessHeap(), 0, value, (SIZE_T)bytes);
}

__attribute__((visibility("hidden"))) void free(void* value) {
    if (!HeapFree(GetProcessHeap(), 0, value)) __builtin_trap();
}
"""
            else
                nativeSource

        File.WriteAllText(cSource, nativeSource)

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath (if OperatingSystem.IsWindows() then "clang.exe" else "clang"),
                UseShellExecute = false,
                RedirectStandardError = true
            )

        for argument in [ $"--target={target.Triple}"; "-c"; cSource; "-o"; cObject ] do
            start.ArgumentList.Add argument

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        File.WriteAllText(Path.Combine(sourceRoot, "main.buk"), source)

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"""[package]
name = "{name}"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
kernel = {{ path = "{kernel}" }}
runtime = {{ path = "{runtime}" }}

[unsafe]
reasons = "strict"
raw_ffi = "audited"
raw_ffi_modules = ["Main"]

[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []

[native.test.targets."{target.Triple}"]
order = [{{ input = "runtime" }}]

[native.test.targets."{target.Triple}".inputs.runtime]
kind = "object-file"
path = "vendor/{objectName}"
"""
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) (name :: Helpers.runtimeAuthorityPackages)
        |> Helpers.get
        |> ignore

        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Helpers.run artifact.ExecutablePath

    [<Fact>]
    member _.``dead pre-await locals do not inflate runtime frames``() =
        let result =
            buildAndRun
                "runtime-frame-liveness"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 512) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 { let first: [u8; 128] = [1; 128]; let second: [u8; 128] = [2; 128]; let third: [u8; 128] = [3; 128]; let fourth: [u8; 128] = [4; 128]; let fifth: [u8; 128] = [5; 128]; let sixth: [u8; 128] = [6; 128]; let seventh: [u8; 128] = [7; 128]; let eighth: [u8; 128] = [8; 128]; let before = first[0] + second[0] + third[0] + fourth[0] + fifth[0] + sixth[0] + seventh[0] + eighth[0]; if before == 36 { } else { return 0; } await runtime.Yield(); return 42; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run[_,i32,i32](config, |runtime| await Body(runtime), in: storage) catch { _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Direct RuntimeHost specialization erases scheduler machinery``() =
        let source =
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { fail 7; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Body(value) => value + 35, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        let llvm = emitLlvm "runtime-host-direct-erasure" source

        Assert.DoesNotContain("runtime_scheduler", llvm)
        Assert.DoesNotContain("runtime_root_frame", llvm)
        Assert.Equal(42, buildAndRun "runtime-host-direct-failure" source)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``RuntimeHost and ordinary owners dispatch through the captured allocator provider``() =
        let llvm =
            emitLlvm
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
            buildAndRun
                "runtime-suspending-body-failure"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); fail 7; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Body(value) => value + 35, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``suspending RuntimeHost panic reaches Panicked``() =
        let result =
            buildAndRun
                "runtime-suspending-panic"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); panic; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Panicked(_) => 42, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``postcommit child frame exhaustion reaches Capacity``() =
        let result =
            buildAndRun
                "runtime-postcommit-frame-exhaustion"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 1, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); return 0; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, }, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``multiple independently invoked state machines progress through one RuntimeHost``() =
        let result =
            buildAndRunWithNative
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
            match build name source with
            | Error _ -> ()
            | Ok _ -> failwith $"private Runtime construction surface '{name}' was exported"

    [<Fact>]
    member _.``Deadline domain mismatch is rejected statically``() =
        match
            build
                "deadline-domain-mismatch"
                "module Main; import Std.Runtime.{Deadline, Runtime}; func Wrong[A,B](runtime: Runtime[A], deadline: Deadline[B]): bool { return runtime.DeadlineReached(deadline); } export func Main(): i32 { return 42; }"
        with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | result -> failwithf "cross-runtime deadline was admitted: %A" result

    [<Fact>]
    member _.``RuntimeConfig rejects unsupported worker topology``() =
        let result =
            buildAndRun
                "runtime-worker-bound"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(2, 4, 4, 4096); return 0; } export func Main(): i32 { return Check() catch { .UnsupportedWorkerCount => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects a ready queue smaller than its frame pool``() =
        let result =
            buildAndRun
                "runtime-queue-frame-bound"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 3, 4, 4096); return 0; } export func Main(): i32 { return Check() catch { .QueueBelowFrameCapacity => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects a frame stride that breaks pool alignment``() =
        let result =
            buildAndRun
                "runtime-frame-alignment"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 4, 4, 4097); return 0; } export func Main(): i32 { return Check() catch { .UnsupportedFrameBytes => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects capacities outside the admitted bounded domain``() =
        let result =
            buildAndRun
                "runtime-capacity-upper-bound"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1048577, 1, 16); return 0; } export func Main(): i32 { return Check() catch { .UnsupportedQueueCapacity => 42, _ => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeConfig rejects every zero and remaining upper bound``() =
        let result =
            buildAndRun
                "runtime-config-complete-bounds"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func ZeroWorkers(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(0, 1, 1, 16); return 0; } func ZeroQueue(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 0, 1, 16); return 0; } func ZeroFrames(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1, 0, 16); return 0; } func ZeroBytes(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1, 1, 0); return 0; } func TooManyFrames(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1048576, 1048577, 16); return 0; } func TooManyBytes(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 1, 1, 1048592); return 0; } export func Main(): i32 { let a = ZeroWorkers() catch { .ZeroWorkers => 1, _ => 0, }; let b = ZeroQueue() catch { .ZeroQueueCapacity => 2, _ => 0, }; let c = ZeroFrames() catch { .ZeroFrameCapacity => 4, _ => 0, }; let d = ZeroBytes() catch { .ZeroFrameBytes => 8, _ => 0, }; let e = TooManyFrames() catch { .UnsupportedFrameCapacity => 16, _ => 0, }; let f = TooManyBytes() catch { .UnsupportedFrameBytes => 32, _ => 0, }; return a + b + c + d + e + f; }"

        Assert.Equal(63, result)

    [<Fact>]
    member _.``RuntimeHost rejects an oversized root frame before allocation``() =
        let result =
            buildAndRun
                "runtime-root-frame-bound"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 1, 1, 16) catch { _ => trap, }; } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Capacity(capacity) => match capacity { .FrameTooLarge => 42, _ => 0, }, _ => 0, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { await runtime.Yield(); return 0; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Body(runtime), in: storage) catch { error => Recover(take error), }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``RuntimeHost maps allocator rejection to Start before body commit``() =
        let result =
            buildAndRunWithNative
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

        Assert.Equal(42, buildAndRunWithNative "runtime-body-discharge" source native)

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

        Assert.Equal(42, buildAndRunWithNative "runtime-nested-capacity-cancel" source native)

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

        Assert.Equal(42, buildAndRunWithNative "runtime-list-owner-cancel" source native)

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

        Assert.Equal(42, buildAndRunWithNative "runtime-cancel-after-child" source native)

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
            Assert.NotEqual(0, buildAndRunWithNative "runtime-trap-no-cleanup" source native)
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

        Assert.Equal(42, buildAndRunWithNative "runtime-field-qualified-rollback" source native)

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

        Assert.Equal(42, buildAndRunWithNative "runtime-checked-panic-cleanup" source native)

    [<Fact>]
    member _.``RuntimeHost traps when native backing release fails``() =
        let source =
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 { await runtime.Yield(); return 42; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run[_,i32,i32](config, |runtime| await Body(runtime), in: storage) catch { _ => 0, }; }"

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[32768]; void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 0; }"

        Assert.NotEqual(42, buildAndRunWithNative "runtime-free-failure" source native)
