// What this file is:
// Native-domain executable Buk tests. `NativeExecutionTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs and published consumers: native handles, child processes,
// owning pattern joins, allocator specialization, CLI/inspection output and nominal inference.
// Why and how:
// Each test writes its packages into a unique .buk artifact root, so this class runs as its own
// parallel collection beside the other native classes without sharing directories.
// The class-level Slice trait selects product filters without replacing method Category traits.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Xunit

[<Trait("Slice", "native")>]
type NativeExecutionTests() =

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``published native handle callers preserve unsafe exclusive authority``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "published-handles"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { return 42; }")
        let manifest = Path.Combine(root, "buk.toml")

        let platform =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"published-handles\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{platform}\" }}\n"
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete(Path.Combine(root, "src", "main.buk"))
        let target = Target.admittedHost () |> Helpers.get

        for package, operation, handle in
            [ "Files", "CloseFile", "NativeFileHandle"
              "Files", "CloseFind", "NativeFindHandle"
              "Process", "CloseProcess", "NativeProcessHandle"
              if OperatingSystem.IsLinux() then
                  "Process", "WaitProcess", "NativeProcessHandle" ] do
            for mode, unsafeCall, expected in
                [ "change ", false, Some "SEM240"
                  "", true, Some "SEM122"
                  "change ", true, None ] do
                let call = operation + "(change handle);"

                let body =
                    if unsafeCall then
                        "unsafe \"final exclusive native access\" { " + call + " }"
                    else
                        call

                let source =
                    $"module Main; import Std.Sys.{package}.{{{operation},{handle}}}; func Probe({mode}handle: {handle}) {{ {body} }} export func Main(): i32 {{ return 42; }}"

                match
                    Service.compilePublishedSourceFree
                        target
                        (SourceFileId.create 1)
                        (Encoding.UTF8.GetBytes source)
                        [ StableKey.create ("Buk.Std.Sys." + package) |> Helpers.get,
                          Path.Combine(output, "Buk.Std.Sys." + package + ".bki"),
                          [ operation; handle ] ],
                    expected
                with
                | Error(ConsumerDiagnostics diagnostics), Some id ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = id && diagnostic.Stage = "binding")
                | Ok compiled, None -> Assert.NotEmpty compiled.Artifact.ObjectBytes
                | result, _ -> failwithf "imported %s expected %A, got %A" operation expected result

    [<Theory;
      InlineData("wait");
      InlineData("failure");
      InlineData("abandon");
      InlineData("panic");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``Windows ChildProcess releases handles independently of wait completion``(scenario: string) =
        if OperatingSystem.IsWindows() then
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            let root = Helpers.testArtifactRoot "process-close"

            let probe = Path.Combine(root, "probe")

            for directory in
                [ Path.Combine(root, "src")
                  Path.Combine(probe, "src")
                  Path.Combine(probe, "vendor") ] do
                Directory.CreateDirectory directory |> ignore

            let mode =
                match scenario with
                | "wait" -> 0
                | "failure" -> 1
                | "panic" -> 3
                | _ -> 2

            let native =
                $"""
__declspec(dllimport) void* __stdcall GetModuleHandleA(const char*);
__declspec(dllimport) void* __stdcall GetProcAddress(void*, const char*);
__declspec(dllimport) int __stdcall GetProcessHandleCount(void*, unsigned*);
__declspec(dllimport) void __stdcall SetLastError(unsigned);
__declspec(dllimport) int __stdcall TerminateProcess(void*, unsigned);
__declspec(dllimport) void* __stdcall GetStdHandle(unsigned);
__declspec(dllimport) int __stdcall WriteFile(void*, const void*, unsigned, unsigned*, void*);
__declspec(dllimport) void* __stdcall GetProcessHeap(void);
__declspec(dllimport) void* __stdcall HeapAlloc(void*, unsigned, unsigned long long);
__declspec(dllimport) int __stdcall HeapFree(void*, unsigned, void*);
typedef struct {{ void* process; void* thread; unsigned processId; unsigned threadId; }} ProcessInformation;
typedef int (__stdcall *NativeCreate)(void*, void*, void*, void*, int, unsigned, void*, void*, void*, ProcessInformation*);
typedef int (__stdcall *NativeClose)(void*);
typedef unsigned (__stdcall *NativeWait)(void*, unsigned);
static void* owned;
static unsigned created, closed, waits, duplicate, initialHandles;
static int live, timedOut;
static void marker(char code) {{ char text[3] = {{'[', code, ']'}}; unsigned written; WriteFile(GetStdHandle((unsigned)-12), text, 3, &written, 0); }}
static void count(unsigned value) {{ if (value >= 10) count(value / 10); marker('0' + value %% 10); }}
int __stdcall CreateProcessW(void* application, void* command, void* processAttributes, void* threadAttributes, int inherit, unsigned flags, void* environment, void* directory, void* startup, ProcessInformation* information) {{
    NativeCreate original = (NativeCreate)GetProcAddress(GetModuleHandleA("kernel32.dll"), "CreateProcessW");
    if (!original) return 0;
    if (!created) {{
        NativeWait wait = (NativeWait)GetProcAddress(GetModuleHandleA("kernel32.dll"), "WaitForSingleObject");
        NativeClose close = (NativeClose)GetProcAddress(GetModuleHandleA("kernel32.dll"), "CloseHandle");
        if (!wait || !close) return 0;
        unsigned short* units = (unsigned short*)command;
        unsigned length = 0;
        while (units[length]) length++;
        unsigned short* copy = (unsigned short*)HeapAlloc(GetProcessHeap(), 0, ((unsigned long long)length + 1) * sizeof(unsigned short));
        if (!copy) return 0;
        for (unsigned index = 0; index <= length; index++) copy[index] = units[index];
        int started = original(application, copy, processAttributes, threadAttributes, inherit, flags, environment, directory, startup, information);
        int freed = HeapFree(GetProcessHeap(), 0, copy);
        if (!started) return 0;
        int completed = wait(information->process, 5000) == 0;
        if (!completed) {{ TerminateProcess(information->process, 90); wait(information->process, 5000); }}
        int threadClosed = close(information->thread);
        int processClosed = close(information->process);
        marker('Q');
        if (!completed || !threadClosed || !processClosed || !freed || !GetProcessHandleCount((void*)-1, &initialHandles)) return 0;
    }}
    int result = original(application, command, processAttributes, threadAttributes, inherit, flags, environment, directory, startup, information);
    if (result) {{ owned = information->process; live = 1; created++; }}
    return result;
}}
unsigned __stdcall WaitForSingleObject(void* handle, unsigned duration) {{
    if (handle == owned) {{ waits++; marker({mode} == 1 ? 'F' : 'W'); }}
    if ({mode} == 1 && handle == owned) {{ SetLastError(1234); return (unsigned)-1; }}
    NativeWait original = (NativeWait)GetProcAddress(GetModuleHandleA("kernel32.dll"), "WaitForSingleObject");
    return original ? original(handle, duration) : (unsigned)-1;
}}
int __stdcall CloseHandle(void* handle) {{
    if (handle == owned && live && {mode} != 0) {{
        NativeWait wait = (NativeWait)GetProcAddress(GetModuleHandleA("kernel32.dll"), "WaitForSingleObject");
        if (!wait || wait(handle, 5000) != 0) {{ timedOut = 1; marker('T'); TerminateProcess(handle, 90); if (wait) wait(handle, 5000); }}
    }}
    NativeClose original = (NativeClose)GetProcAddress(GetModuleHandleA("kernel32.dll"), "CloseHandle");
    int result = original ? original(handle) : 0;
    if (handle == owned) {{
        if (!live) {{ duplicate++; marker('D'); }}
        if (result) {{ live = 0; closed++; marker('P'); }}
        else marker('X');
    }}
    return result;
}}
int ProcessProbeFinish(void) {{
    unsigned handles;
    if (!GetProcessHandleCount((void*)-1, &handles)) return 1;
    if (created != 8 || closed != created || duplicate || live || timedOut) return 2;
    if (waits != ({mode} == 2 ? 0 : created)) return 3;
    if (handles != initialHandles) {{ marker('B'); count(initialHandles); marker('A'); count(handles); return 4; }}
    marker('K');
    return 42;
}}
"""

            let target = Target.admittedHost () |> Helpers.get

            let nativeObject, _ =
                NativeSupport.compileWindowsProbe target.Triple (Path.Combine(probe, "vendor")) native

            let probeSource = Path.Combine(probe, "src", "probe.buk")

            File.WriteAllText(
                probeSource,
                "@link(probe) module Process.Probe; export extern unsafe func ProcessProbeFinish(): i32; export func VerifyProcessHandles(): i32 { unsafe \"the native probe only reads its own counters and process handle count\" { return ProcessProbeFinish(); } }"
            )

            File.WriteAllText(
                Path.Combine(probe, "buk.toml"),
                $"""[package]
name = "process-probe"
kind = "library"
root = "src"
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Process.Probe"]
[native.probe]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.probe.targets."{target.Triple}"]
order = [{{ input = "probe" }}]
[native.probe.targets."{target.Triple}".inputs.probe]
kind = "static-archive"
path = "vendor/probe.lib"
"""
            )

            let action =
                match scenario with
                | "wait" ->
                    "let first = child.Wait(); let cached = child.Wait(); if first != 42 or cached != 42 { return 0; }"
                | "failure" ->
                    "let code = child.Wait() catch { .Native(value) => value, .Allocation(_) => 0, }; if code != 1234 { return 0; }"
                | "panic" -> "panic;"
                | _ -> ""

            let source =
                $"""module Main;
import Std.Platform.{{Args,Process,ProcessError}};
import Process.Probe.{{VerifyProcessHandles}};
func Run(in storage: Allocator): i32 fails ProcessError {{
    let arguments = Args.Current();
    let path = match arguments.GetPath(1) {{ .None => fail ProcessError.Native(87), .Some(value) => value, }};
    var index: usize = 0;
    while index < 8 {{
        var command = Process.Command(path);
        use child = command.Spawn();
        {action}
        index = index + 1;
    }}
    return 42;
}}
export func Main(in storage: Allocator): i32 {{
    let result = Run() catch {{ _ => 0, }};
    if result != 42 {{ return result; }}
    return VerifyProcessHandles();
}}"""

            let sourcePath = Path.Combine(root, "src", "main.buk")
            File.WriteAllText(sourcePath, source)

            let platform =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

            let manifest = Path.Combine(root, "buk.toml")

            File.WriteAllText(
                manifest,
                $"[package]\nname = \"process-close\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{platform}\" }}\nprobe = {{ path = \"probe\" }}\n"
            )

            File.AppendAllText(
                manifest,
                $"""
[native.interception]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.interception.targets."{target.Triple}"]
order = [{{ input = "probe" }}]
[native.interception.targets."{target.Triple}".inputs.probe]
kind = "static-archive"
path = "probe/vendor/probe.lib"
"""
            )

            Service.grantResolvedAuthority manifest (Helpers.platformAuthorityPackages @ [ "process-probe" ])
            |> Helpers.get
            |> ignore

            let helperRoot =
                Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 42; }"

            let helper =
                Service.build (Path.Combine(helperRoot, "buk.toml")) (Path.Combine(root, "helper"))
                |> Helpers.get

            let output = Path.Combine(root, "out")
            let artifact = Service.build manifest output |> Helpers.get

            let run executable =
                let start =
                    ProcessStartInfo(executable, UseShellExecute = false, RedirectStandardError = true)

                start.ArgumentList.Add helper.ExecutablePath
                use launched = Process.Start start
                let reading = launched.StandardError.ReadToEndAsync()

                if not (launched.WaitForExit(30000)) then
                    launched.Kill(true)
                    launched.WaitForExit()
                    failwith "process-handle probe exceeded 30 seconds"

                let markers = reading.GetAwaiter().GetResult()
                let expectedExit = if scenario = "panic" then 101 else 42
                Assert.True(launched.ExitCode = expectedExit, $"exit {launched.ExitCode}: {markers}")

                let step =
                    match scenario with
                    | "wait" -> "[W][P]"
                    | "failure" -> "[F][P]"
                    | _ -> "[P]"

                let expectedMarkers =
                    if scenario = "panic" then
                        "[Q][P]"
                    else
                        "[Q]" + String.replicate 8 step + "[K]"

                Assert.Equal(expectedMarkers, markers)

            run artifact.ExecutablePath
            File.Delete sourcePath
            File.Delete probeSource
            Assert.False(File.Exists sourcePath)
            Assert.False(File.Exists probeSource)

            let compiled =
                Service.compilePublishedSourceFree
                    target
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes source)
                    [ StableKey.create "Buk.Std.Platform" |> Helpers.get,
                      Path.Combine(output, "Buk.Std.Platform.bki"),
                      [ "Args"; "Process"; "ProcessError" ]
                      StableKey.create "process-probe" |> Helpers.get,
                      Path.Combine(output, "process-probe.bki"),
                      [ "VerifyProcessHandles" ] ]
                |> Helpers.get

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    [ nativeObject ]
                    (Path.Combine(root, "source-free"))

            run executable

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("Wrap.Have(R { Value: 42 })", false)>]
    [<InlineData("Wrap.None", false)>]
    [<InlineData("Wrap.Other", false)>]
    [<InlineData("Wrap.Have(R { Value: 42 })", true)>]
    [<InlineData("Wrap.None", true)>]
    [<InlineData("Wrap.Other", true)>]
    member _.``owning pattern joins preserve multiple empty cases``(value: string, condition: bool) =
        let body =
            if condition then
                "if Make() is .Have(resource) { resource.Close(); } return 42;"
            else
                "return match Make() { .Have(resource) => Consume(take resource), .None => 42, .Other => 42, };"

        let source =
            $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None, Other }} func Make(): Wrap {{ return {value}; }} func Consume(take value: R): i32 {{ let result = value.Value; value.Close(); return result; }} export func Main(): i32 {{ {body} }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``empty case field update transfers one resource payload``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } union State { Empty, Ready(Resource) } struct Holder { State: State; @cleanup func Close(take self) { Consume(take self.State); return; } } func Consume(take state: State): i32 { return match state { .Empty => 0, .Ready(value) => Read(take value), }; } func Read(take value: Resource): i32 { let result = value.Value; value.Close(); return result; } func Roundtrip(take value: Resource): Resource { return take value; } func Restore(change value: Resource) { value = Roundtrip(take value); return; } func Fill(change holder: Holder, take value: Resource) { if holder.State is .Empty { holder.State = State.Ready(take value); } else { value.Close(); } return; } export func Main(): i32 { use holder = Holder { State: State.Empty }; use value = Resource { Value: 42 }; Restore(change value); Fill(change holder, take value); return Consume(take holder.State); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``locked build leaves the verified lock file untouched``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        Service.resolvePackages manifest |> Helpers.get |> ignore
        let lockPath = Path.Combine(root, "buk.lock")
        let unchanged = DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc)
        File.SetLastWriteTimeUtc(lockPath, unchanged)

        Service.buildLocked manifest (Path.Combine(root, "out"))
        |> Helpers.get
        |> ignore

        Assert.Equal(unchanged, File.GetLastWriteTimeUtc lockPath)

        let bytes = File.ReadAllBytes lockPath
        File.AppendAllText(Path.Combine(root, "src", "main.buk"), "\n// stale")

        match Service.buildLocked manifest (Path.Combine(root, "stale-out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "PRJ024")
        | result -> failwithf "expected stale locked build rejection, got %A" result

        Assert.Equal<byte>(bytes, File.ReadAllBytes lockPath)
        Assert.Equal(unchanged, File.GetLastWriteTimeUtc lockPath)
        Assert.Empty(Directory.GetFiles(root, "buk.lock.*.tmp"))

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``generic StorageDestination specializes from authenticated Allocator constraint``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Build[A](in storage: A): i32 fails AllocError requires A: Allocator { let values = List[i32].Create(1); return 42; } export func Main(in storage: Allocator): i32 { return Build[Allocator]() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``opaque custom Allocator implementation specializes statically``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; opaque CustomAllocator: Allocator; func Build[A](in storage: A): i32 fails AllocError requires A: Allocator { let values = List[i32].Create(1); return 42; } export func Main(in storage: Allocator): i32 { return Build[CustomAllocator]() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``generic StorageDestination without Allocator proof is rejected``() =
        let source =
            "module Main; func Build[A](in storage: A): i32 { return 42; } export func Main(): i32 { return 0; }"

        match source |> Helpers.parse |> Binding.bindModule (Helpers.semanticContext ()) with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM148")
        | Ok _ -> failwith "unconstrained generic StorageDestination was admitted"

    [<Fact;
      Trait("Category", "Native");
      HostileTestId("ASYNC-ORDINARY-SUSPEND-LOOKALIKE");
      PrimitiveEvidence("suspend-execution",
                        "ordinary-lookalike-denial",
                        "ASYNC-ORDINARY-SUSPEND-LOOKALIKE",
                        "buk.trusted/suspend-execution")>]
    member _.``untrusted function with trusted primitive spelling stays ordinary Buk``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func WriteStandardOutputBytes(value: i32): i32 { return value; } export func Main(): i32 { return WriteStandardOutputBytes(42); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "AdvancedConcurrency")>]
    member _.``Std Sys Threading starts and joins an operating system thread``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "buk-threading"

        let tool = Path.Combine(root, "tool")
        Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore

        let threadingPath =
            Path.GetRelativePath(tool, Path.Combine(repository, "lib", "Std.Sys.Threading"))

        let source =
            if OperatingSystem.IsWindows() then
                """module Main;
import Std.Sys.Threading.{CurrentThreadId, JoinThread, NativeThreadHandle, NativeThreadStart, StartThread};
@callconv(.WinApi) @export(.C) export func Worker(context: NullableMutPtr[C.Void]): u32 [noalloc, no_panic, no_trap] { return 42; }
func Joined(take handle: NativeThreadHandle): i32 { if JoinThread(take handle) { return 42; } return 0; }
export func Main(): i32
{
    if CurrentThreadId() == 0 { return 1; }
    unsafe "the exported callback and null context remain valid until the joined thread returns"
    {
        return match StartThread(Worker, NullableMutPtr[C.Void].Null())
        {
            .Failed(error) => 0,
            .Started(handle) => Joined(take handle),
        };
    }
}
"""
            else
                """module Main;
import Std.Sys.Threading.{CurrentThreadId, JoinThread, NativeThreadHandle, NativeThreadStart, StartThread};
@export(.C) export func Worker(context: NullableMutPtr[C.Void]): NullableMutPtr[C.Void] [noalloc, no_panic, no_trap] { return NullableMutPtr[C.Void].Null(); }
func Joined(take handle: NativeThreadHandle): i32 { if JoinThread(take handle) { return 42; } return 0; }
export func Main(): i32
{
    if CurrentThreadId() == 0 { return 1; }
    unsafe "the exported callback and null context remain valid until the joined thread returns"
    {
        return match StartThread(Worker, NullableMutPtr[C.Void].Null())
        {
            .Failed(error) => 0,
            .Started(handle) => Joined(take handle),
        };
    }
}
"""

        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            $"[package]\nname = \"threading-test\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nthreading = {{ path = \"{threadingPath.Replace('\\', '/')}\", version = \"0.1.0\" }}\n"
        )

        Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) [ "Buk.Std.Kernel"; "Buk.Std.Sys.Threading" ]
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``static inherent factory executes through the ordinary call path``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { Value: i32; export func Create(value: i32): Cell { return Cell { Value: value }; } } export func Main(): i32 { let cell = Cell.Create(42); return cell.Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``concurrency map separates proven dynamic and unknown classifications``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "lock-classification"

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let scheduling =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sys.Scheduling")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-classification\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\nscheduling = {{ path = \"{scheduling}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; struct Cell { Value: i32; } func Dynamic(change first: Mutex[Cell], change second: Mutex[Cell]) { { use a = first.Lock(); use b = second.Lock(); } { use b = second.Lock(); use a = first.Lock(); } return; } func Keep(take value: Mutex[Cell]): Mutex[Cell] { return take value; } func Proven(take firstIncoming: Mutex[Cell], take secondIncoming: Mutex[Cell]) { use first = Keep(take firstIncoming); use second = Keep(take secondIncoming); { use a = first.Lock(); use b = second.Lock(); } { use b = second.Lock(); use a = first.Lock(); } first.Release(); second.Release(); return; } func Unknown(change value: Mutex[Cell], func callback(): Unit) { use guard = value.Lock(); callback(); return; } export func Main(): i32 { return 0; }"
        )

        Service.grantResolvedAuthority
            (Path.Combine(root, "buk.toml"))
            (Helpers.syncAuthorityPackages @ [ "Buk.Std.Sys.Scheduling" ])
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let classifications =
            report.Facts
            |> List.filter (fun fact -> fact.Kind = "lock-order")
            |> List.choose (fun fact ->
                fact.Properties
                |> List.tryPick (fun (name, value) -> if name = "classification" then Some value else None))
            |> Set.ofList

        Assert.Contains("proven-cycle", classifications)
        Assert.Contains("potential-dynamic-identity-cycle", classifications)
        Assert.Contains("unknown", classifications)

    [<Fact; Trait("Category", "Dogfood")>]
    member _.``every checked-in dogfood package has registered black-box coverage``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let discovered =
            Directory.GetFiles(Path.Combine(repository, "dogfood"), "buk.toml", SearchOption.AllDirectories)
            |> Array.map (Path.GetDirectoryName >> Path.GetFileName)
            |> Set.ofArray

        Assert.Equal<Set<string>>(Set.ofList [ "Rift"; "Weave" ], discovered)

    [<Fact; Trait("Category", "Native")>]
    member _.``Phase 5 integer widths use the ordinary native pipeline``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func I64(left: i64, right: i64): bool { return left + right == 42; } func U16(left: u16, right: u16): bool { return left + right == 42; } func U32(left: u32, right: u32): bool { return left + right == 42; } export func Main(): i32 { if I64(20, 22) { if U16(20, 22) { if U32(20, 22) { return 42; } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``nested indexing retains noncopy array views``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Cell { Value: i32; } export func Main(): i32 { let values: [[Cell; 1]; 1] = [[Cell { Value: 42 }]]; return values[0][0].Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``direct consuming List iteration transfers each element``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var values = List[i32].Create(2); values.AddReserved(20); values.AddReserved(22); var total = 0; for value in take values { total = total + value; } return total; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``tuple storage fields reclaim on ordinary scope exit``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Run(in storage: Allocator): i32 fails AllocError { let inner = List[i32].Create(1); let pair: (List[i32], i32) = (take inner, 0); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(0)>]
    [<InlineData(7)>]
    [<InlineData(42)>]
    member _.``source literal controls native process exit``(value: int) =
        let root = Helpers.tempPackage value

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.True(File.Exists artifact.ObjectPath)
        Assert.True(File.Exists artifact.ExecutablePath)
        Assert.Equal(value, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``semantic failure emits no object or executable``() =
        let root = Helpers.tempPackage 42
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; func Main(): i32 { return 42; }")
        let output = Path.Combine(root, "out")
        Assert.True(Service.build (Path.Combine(root, "buk.toml")) output |> Result.isError)
        Assert.False(Directory.Exists output)

        match Service.build (Path.Combine(root, "buk.toml")) output with
        | Error(UserDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM002", diagnostic.Id)
            Assert.Equal(Semantic, diagnostic.Category)
            Assert.Equal("entry-point", diagnostic.Stage)
            Assert.True(diagnostic.Range.IsSome)
        | result -> failwithf "expected one structured semantic diagnostic, got %A" result

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``CLI renders source diagnostics and exits nonzero``() =
        let root = Helpers.tempPackage 42
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; func Main(): i32 { return 42; }")

        let compiler =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                "src",
                "Buk.Compiler",
                "bin",
                "Release",
                "net10.0",
                (if OperatingSystem.IsWindows() then
                     "win-x64"
                 else
                     "linux-x64"),
                (if OperatingSystem.IsWindows() then "bukc.exe" else "bukc")
            )

        let start =
            ProcessStartInfo(compiler, UseShellExecute = false, RedirectStandardError = true)

        start.ArgumentList.Add "build"
        start.ArgumentList.Add(Path.Combine(root, "buk.toml"))
        start.ArgumentList.Add "--out"
        start.ArgumentList.Add(Path.Combine(root, "out"))
        use childProcess = Process.Start start
        let error = childProcess.StandardError.ReadToEnd()
        childProcess.WaitForExit()
        Assert.Equal(1, childProcess.ExitCode)
        Assert.Contains("SEM002 [entry-point]", error)
        Assert.DoesNotContain("Exception", error)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``HIR MIR and LLVM inspection are byte stable``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        Assert.Equal(Service.emitHir manifest |> Helpers.get, Service.emitHir manifest |> Helpers.get)
        Assert.Equal(Service.emitMir manifest |> Helpers.get, Service.emitMir manifest |> Helpers.get)
        Assert.Equal(Service.emitLlvm manifest |> Helpers.get, Service.emitLlvm manifest |> Helpers.get)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``const dependent arrays specialize with sources present and deleted in the same process``
        (returnedArray: bool)
        =
        let declaration, presentBody, deletedBody, importedName =
            if returnedArray then
                "export func Make[const N: usize](): [i32; N + 1] { return [42; N + 1]; }",
                "let values = Make[1](); return values[1];",
                "let values = Make[3](); return values[3];",
                "Make"
            else
                "export func Answer[const N: usize](): i32 { let values: [i32; N + 1] = [42; N + 1]; return values[N]; }",
                "return Answer[1]();",
                "return Answer[3]();",
                "Answer"

        let consumer body =
            $"module Main; import Numbers.{{{importedName}}}; export func Main(): i32 {{ {body} }}"

        let root = Helpers.tempSourcePackage (consumer presentBody)
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")
        File.WriteAllText(librarySource, $"module Numbers; {declaration}")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"const-dependent-arrays\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        // Same-process source-deleted evidence: N = 3 was not instantiated by
        // the producer build. Answer's array is absent from its signature, so
        // consumer reconstruction must discover the private body shape.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer deletedBody))
                [ StableKey.create "const-dependent-arrays" |> Helpers.get,
                  Path.Combine(output, "const-dependent-arrays.bki"),
                  [ importedName ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("Set(change Borrow(change holder)[0].Value);")>]
    [<InlineData("let borrowed = Borrow(change holder); Set(change borrowed[0].Value);")>]
    member _.``indexed mutable view field suffix retains Change authority``(operation: string) =
        let source =
            $"module Main; @move_only struct Cell {{ Value: i32; }} struct Holder {{ Values: [Cell; 1]; }} func Borrow(change holder: Holder): MutView[[Cell; 1]] {{ return holder.Values; }} func Set(change value: i32) {{ value = 42; }} export func Main(): i32 {{ var holder = Holder {{ Values: [Cell {{ Value: 0 }}] }}; {operation} return holder.Values[0].Value; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
    // These members belong to NativeTests and reuse its published-consumer linker.
    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``nominal field inference preserves source order before layout``(explicit: bool) =
        let owner = if explicit then "Pair[i32,i32]" else "Pair"

        let source =
            $"module Main; struct Pair[T,U] {{ First: T; Second: U; }} func Mark(change trace: i32, digit: i32): i32 {{ trace = trace * 10 + digit; return digit; }} export func Main(): i32 {{ var trace = 0; let value = {owner} {{ Second: Mark(change trace, 2), First: Mark(change trace, 1) }}; if trace != 21 {{ return 1; }} if value.First != 1 {{ return 2; }} if value.Second != 2 {{ return 3; }} return 42; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``selected nominal inference and match anchors execute only the selected branch``(anchorFirst: bool) =
        for explicit in [ false; true ] do
            for selected in [ false; true ] do
                let product = if explicit then "Pair[i32,i32]" else "Pair"
                let case = if explicit then "Choice[i32].Some" else "Choice.Some"

                let arms =
                    if anchorFirst then
                        $"true => Choice[i32].Some(Mark(change trace, 1)), false => .Some(Mark(change trace, 2)),"
                    else
                        $"false => .Some(Mark(change trace, 2)), true => Choice[i32].Some(Mark(change trace, 1)),"

                let condition = if selected then "true" else "false"
                let expected = if selected then 1 else 2

                let source =
                    $"""module Main;
struct Pair[T,U] {{ Left: T; Right: U; }}
union Choice[T] {{ Some(T), None }}
func Mark(change trace: i32, value: i32): i32 {{ trace = trace * 10 + value; return value; }}
export func Main(): i32 {{
    let pair = {product} {{ Left: 20, Right: 22 }};
    let payload = {case}(pair.Left + pair.Right);
    var trace = 0;
    let result = match {condition} {{ {arms} }};
    if trace != {expected} {{ return 1; }}
    let marker = match result {{ .Some(value) => value, .None => 0, }};
    if marker != {expected} {{ return 2; }}
    return match payload {{ .Some(value) => value, .None => 0, }};
}}"""

                let root = Helpers.tempSourcePackage source

                let artifact =
                    Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                    |> Helpers.get

                Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Callable");
      Trait("Category", "MIR");
      Trait("Category", "SemanticCore")>]
    member _.``whole call inference preserves unprotected MustDrop pre entry rejection``(explicit: bool) =
        let application = if explicit then "Dispatch[Cell]" else "Dispatch"

        let source =
            $"""module Main;
struct Cell {{ Value: i32; }}
@must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }}
func Dispatch[T](func take action(T): i32 fails i32, value: T): i32 fails i32 {{ return action(value); }}
func FailCell(): Cell fails i32 {{ fail 21; }}
func Work(take owner: Resource): i32 fails i32 {{
    return {application}(action: |item| {{ owner.Close(); return item.Value; }}, value: FailCell());
}}
export func Main(): i32 {{ return Work(Resource {{ Value: 42 }}) catch {{ error => error, }}; }}"""

        let bound = Helpers.bind source |> Helpers.get

        Hir.lower bound
        |> Hir.verify (Helpers.builtins bound.Module.Context)
        |> Helpers.get
        |> ignore

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(CompilerInvariantFailure message) ->
            Assert.Contains("MIR057 fallible Take owner escapes failure", message)
        | result -> failwithf "expected unprotected pre-entry ownership rejection, got %A" result

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``selected nominal inference reconstructs unseen product case and factory after source deletion``
        (explicit: bool)
        =
        let consumer payload =
            let pair = if explicit then $"Pair[{payload},i32]" else "Pair"
            let choice = if explicit then $"Choice[{payload}]" else "Choice"
            let crate = if explicit then $"Crate[{payload}]" else "Crate"

            $"""module Main;
import Shapes.{{Pair,Choice,Crate}};
struct First {{ Value: i32; }}
struct Second {{ Value: i32; }}
export func Main(): i32 {{
    let pair = {pair} {{ Left: {payload} {{ Value: 20 }}, Right: 22 }};
    let crate: Crate[{payload}] = {crate}.Create(pair.Left);
    if not {crate}.IsReady(pair.Left) {{ return 0; }}
    let choice = {choice}.Some(crate.Value);
    let extracted = match choice {{ .None => {payload} {{ Value: 0 }}, .Some(value) => value, }};
    let anchored = match false {{
        false => .Some(extracted),
        true => Choice[{payload}].Some({payload} {{ Value: 1 }}),
    }};
    return match anchored {{ .None => 0, .Some(value) => value.Value + pair.Right, }};
}}"""

        let root = Helpers.tempSourcePackage (consumer "First")
        let library = Path.Combine(root, "shapes")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "shapes.buk")

        File.WriteAllText(
            librarySource,
            "module Shapes; export struct Pair[A,B] { Left: A; Right: B; } export union Choice[T] { None, Some(T) } export struct Crate[T] { Value: T; export func Create(value: T): Crate[T] { return Crate[T] { Value: value }; } export func IsReady(value: T): bool { return true; } }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"inference-shapes\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nshapes = { path = \"shapes\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        // The source-present build only specializes these owners with First.
        // Second requires fresh layouts and the factory body from the capsule.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer "Second"))
                [ StableKey.create "inference-shapes" |> Helpers.get,
                  Path.Combine(output, "inference-shapes.bki"),
                  [ "Pair"; "Choice"; "Crate" ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)
