// What this file is:
// Native-domain executable Buk tests. `NativeExecutionTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs plus published consumers.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories. Class-level Slice traits select product filters without replacing Category traits.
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

    [<Theory;
      InlineData("borrow");
      InlineData("snapshot");
      InlineData("escape");
      Trait("Category", "Native");
      Trait("Category", "StdCore")>]
    member _.``startup argument views respect startup and snapshot lifetimes``(scenario: string) =
        let source =
            """module Main;
import Std.Kernel.{Option};
import Std.Platform.{Args,OsStringView};
func First(): Option[OsStringView] [noalloc] {
    let arguments = Args.Current();
    return arguments.Get(0);
}
export func Main(): i32 {
    let first = First();
    let arguments = Args.Current();
    if arguments.Count() == 0 { return 1; }
    let length: usize = match first { .None => 0, .Some(value) => value.CodeUnitCount(), };
    if length == 0 { return 2; } return 42;
}"""

        let source =
            match scenario with
            | "snapshot" ->
                """module Main;
import Std.Kernel.{Option};
import Std.Platform.{Args,OwnedArgs,OsStringView};
func Snapshot(in storage: Allocator): OwnedArgs fails AllocError {
    let arguments = Args.Current();
    return arguments.ToOwned();
}
func Run(in storage: Allocator): i32 fails AllocError {
    let snapshot = Snapshot();
    let arguments = Args.Current();
    if snapshot.Count() != arguments.Count() { return 1; }
    var argument: usize = 0;
    while argument < arguments.Count() {
        let original = match arguments.Get(argument) { .None => trap, .Some(value) => value, };
        let copied = match snapshot.Get(argument) { .None => trap, .Some(value) => value, };
        if copied.CodeUnitCount() != original.CodeUnitCount() { return 2; }
        var index: usize = 0;
        while index < original.CodeUnitCount() {
            if original.CodeUnit(index) != copied.CodeUnit(index) { return 3; }
            index = index + 1;
        }
        argument = argument + 1;
    }
    return 42;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 4, }; }
"""
            | "escape" ->
                """module Main;
import Std.Kernel.{Option};
import Std.Platform.{Args,OsStringView};
func Bad(in storage: Allocator): Option[OsStringView] fails AllocError {
    let arguments = Args.Current();
    let snapshot = arguments.ToOwned();
    return snapshot.Get(0);
}
export func Main(): i32 { return 42; }
"""
            | _ -> source

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "startup-args"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        let platform =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"startup-args\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{platform}\" }}\n"
        )

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        File.AppendAllText(manifest, $"kernel = {{ path = \"{kernel}\" }}\n")

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        match scenario, Service.build manifest (Path.Combine(root, "out")) with
        | "escape", Error problem ->
            let message = sprintf "%A" problem
            Assert.True(message.Contains "MIR062 invalid inferred relation summary", message)
        | "escape", Ok _ -> failwith "a view escaped its local owned snapshot"
        | _, Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | _, Error problem -> failwithf "%A" problem

    [<Fact; Trait("Category", "Native"); Trait("Category", "StdCore")>]
    member _.``startup argument consumer uses successful rejected and early-exit pattern inputs``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "startup-argument-patterns"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let source =
            "module Main; import Std.Platform.{Args}; func Select(arguments: Args, index: usize): i32 { if arguments.Get(index) is not .Some(value) { return 7; } let length = value.CodeUnitCount(); if length == 0 { return 28; } return 28; } export func Main(): i32 { let arguments = Args.Current(); let successful = Select(arguments, 0); let rejected = Select(arguments, arguments.Count()); let earlyExit = Select(arguments, arguments.Count() + 1); return successful + rejected + earlyExit; }"

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)

        let platform =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"startup-argument-patterns\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{platform}\" }}\n"
        )

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        File.AppendAllText(manifest, $"kernel = {{ path = \"{kernel}\" }}\n")

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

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

    [<Theory;
      InlineData("errors");
      InlineData("bytes");
      InlineData("unused");
      InlineData("recursive");
      InlineData("implied");
      Trait("Category", "SemanticCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``generic inherent Reader adapter preserves distinct errors through published IO``(scenario: string) =
        let source =
            """module Main;
import Std.IO.{Reader,ReadUpTo};
union LeftError { Bad(usize) }
union RightError { Bad(usize) }
struct Left { Failed: bool;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails LeftError {
        if self.Failed { fail LeftError.Bad(17); } self.Failed = true; return 0;
    }
}
struct Right { Failed: bool;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails RightError {
        if self.Failed { fail RightError.Bad(25); } self.Failed = true; return 0;
    }
}
conform Left to Reader { type Error = LeftError; }
conform Right to Reader { type Error = RightError; }
struct Adapter[R] { Inner: R;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails R.Error requires R: Reader {
        return self.Inner.Read(change buffer);
    }
}
conform[R] Adapter[R] to Reader requires R: Reader { type Error = R.Error; }
export func Main(): i32 {
    var bytes: [u8; 2] = [13, 29]; var buffer = bytes.AsMutableSpan();
    var left = Adapter[Left] { Inner: Left { Failed: false } };
    var right = Adapter[Right] { Inner: Right { Failed: false } };
    let first = left.Read(change buffer) catch { _ => 99, };
    let second = ReadUpTo(change right, change buffer) catch { _ => 99, };
    if first != 0 { return 1; }
    if second != 0 { return 2; }
    let a = ReadUpTo(change left, change buffer) catch { .Bad(value) => value, };
    let b = right.Read(change buffer) catch { .Bad(value) => value, };
    if a != 17 or b != 25 { return 3; }
    if bytes[0] != 13 or bytes[1] != 29 { return 4; }
    return 42;
}"""

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "reader-adapter"

        let library = Path.Combine(root, "model")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let adapterStart = source.IndexOf("struct Adapter[R]", StringComparison.Ordinal)
        let adapterEnd = source.IndexOf("export func Main", StringComparison.Ordinal)
        let adapter = source.Substring(adapterStart, adapterEnd - adapterStart)
        let librarySource = Path.Combine(library, "src", "adapter.buk")

        let libraryText =
            if scenario = "implied" then
                "module Reader.Model; export interface Gate {} export interface Strong requires Self: Gate {} export interface Readable { func Read(self): i32; } export struct Token { Flag: bool; } conform Token to Gate; conform Token to Strong; export struct Adapter[T] { Value: i32; export func Read(self): i32 requires T: Gate { return self.Value; } } conform[T] Adapter[T] to Readable requires T: Strong;"
            elif scenario = "recursive" then
                "module Reader.Model; export interface Gate {} export interface Ready {} export interface Readable { func Read(self): i32; } export struct Token { Flag: bool; } conform Token to Gate; export struct Wrapped[T] { Value: T; } conform[T] Wrapped[T] to Ready requires T: Gate; export struct Adapter[T] { Value: i32; export func Read(self): i32 requires Wrapped[T]: Ready { return self.Value; } } conform[T] Adapter[T] to Readable requires T: Gate;"
            elif scenario = "unused" then
                "module Reader.Model; export interface Gate { func Open(self): i32; } export interface Readable { func Read(self): i32; } export struct Adapter[T] { Value: i32; export func Read(self): i32 { return self.Value; } } conform[T] Adapter[T] to Readable requires T: Gate;"
            else
                "module Reader.Model; import Std.IO.{Reader}; "
                + adapter.Replace("struct Adapter", "export struct Adapter").Replace("func Read", "export func Read")

        File.WriteAllText(librarySource, libraryText)

        let libraryIo =
            Path.GetRelativePath(library, Path.Combine(repository, "lib", "Std.IO")).Replace('\\', '/')

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            $"[package]\nname = \"reader-model\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nio = {{ path = \"{libraryIo}\" }}\n"
        )

        let source =
            if scenario = "implied" then
                "module Main; import Reader.Model.{Adapter,Token,Gate,Strong,Readable}; func ReadOne[R](value: R): i32 requires R: Readable { return value.Read(); } func Bridge[T](value: Adapter[T]): i32 requires T: Strong { return ReadOne(value); } export func Main(): i32 { let value = Adapter[Token] { Value: 42 }; return Bridge(value); }"
            elif scenario = "recursive" then
                "module Main; import Reader.Model.{Adapter,Token}; export func Main(): i32 { let value = Adapter[Token] { Value: 42 }; return value.Read(); }"
            elif scenario = "unused" then
                "module Main; import Reader.Model.{Adapter}; export func Main(): i32 { let value = Adapter[i32] { Value: 42 }; return value.Read(); }"
            elif scenario = "bytes" then
                """module Main;
import Std.IO.{ReadUpTo}; import Reader.Model.{Adapter};
import Std.Platform.{Args,File,FileError,PathView};
func CloseReader(take reader: Adapter[File]) [noalloc, no_panic, no_trap] { reader.Inner.Close(); }
@must_drop struct Input {
    Reader: Adapter[File];
    @cleanup func Close(take self) { CloseReader(take self.Reader); }
}
func Check(path: PathView): i32 fails FileError {
    var bytes: [u8; 2] = [13,29]; var buffer = bytes.AsMutableSpan();
    use input = Input { Reader: Adapter[File] { Inner: File.OpenRead(path) } };
    let count = ReadUpTo(change input.Reader, change buffer) catch { _ => 99, };
    let eof = input.Reader.Read(change buffer) catch { _ => 99, };
    if count != 1 or eof != 0 { return 1; }
    if bytes[0] != 42 or bytes[1] != 29 { return 2; }
    return 42;
}
func Run(in storage: Allocator): i32 fails FileError {
    let arguments = Args.Current();
    return match arguments.GetPath(1) { .None => 0, .Some(path) => Check(path), };
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"""
            else
                source
                    .Replace(adapter, "")
                    .Replace(
                        "import Std.IO.{Reader,ReadUpTo};",
                        "import Std.IO.{Reader,ReadUpTo}; import Reader.Model.{Adapter};"
                    )

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)

        let ioPath =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.IO")).Replace('\\', '/')

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"reader-adapter\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nio = {{ path = \"{ioPath}\" }}\nmodel = {{ path = \"model\" }}\n"
        )

        if scenario = "bytes" then
            let platform =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

            File.AppendAllText(manifest, $"platform = {{ path = \"{platform}\" }}\n")

            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

        let run executable =
            if scenario = "bytes" then
                let input = Path.Combine(root, "input.bin")
                File.WriteAllBytes(input, [| 42uy |])
                let start = ProcessStartInfo(executable, UseShellExecute = false)
                start.ArgumentList.Add input
                use child = Process.Start start
                child.WaitForExit()
                Assert.Equal(42, child.ExitCode)
            else
                Assert.Equal(42, Helpers.run executable)

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        run artifact.ExecutablePath
        File.Delete sourcePath
        File.Delete librarySource
        Assert.False(File.Exists librarySource)

        let adapterImports =
            if scenario = "implied" then
                [ "Adapter"; "Token"; "Gate"; "Strong"; "Readable" ]
            elif scenario = "recursive" then
                [ "Adapter"; "Token" ]
            else
                [ "Adapter" ]

        let compile (source: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "Buk.Std.IO" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.IO.bki"),
                  [ "Reader"; "ReadUpTo" ]
                  StableKey.create "reader-model" |> Helpers.get,
                  Path.Combine(output, "reader-model.bki"),
                  adapterImports
                  if scenario = "bytes" then
                      StableKey.create "Buk.Std.Platform" |> Helpers.get,
                      Path.Combine(output, "Buk.Std.Platform.bki"),
                      [ "Args"; "File"; "FileError"; "PathView" ] ]

        if scenario = "implied" then
            match compile (source.Replace("requires T: Strong", "requires T: Gate")) with
            | Error problem -> Assert.Contains("SEM095", sprintf "%A" problem)
            | Ok _ -> failwith "source-free consumer borrowed a stronger assumption from another instantiation"

        let compiled = compile source |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        run executable

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "BorrowCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``returned and stored backing stay independent through published generic carriers``(fallible: bool) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "returned-store"

        let library = Path.Combine(root, "model")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Borrow.Model; export view struct Envelope { Saved: Span[u8]; } export view struct Outer { Inner: Envelope; } export func Wrap[T](borrowed: Span[u8], marker: T): Outer { return Outer { Inner: Envelope { Saved: borrowed } }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"borrow-model\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let failure = if fallible then " fails i32" else ""

        let finish =
            if fallible then
                "if destination.Count == 99 { fail 7; } return borrowed.Inner.Saved;"
            else
                "return borrowed.Inner.Saved;"

        let source store =
            $"""module Main;
import Std.IO.{{Reader,ReadUpTo}};
import Borrow.Model.{{Outer,Wrap}};
import Std.Kernel.{{Option}};
view struct Input {{ Saved: Span[u8]; Count: usize;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails i32 {{
        let nested = Wrap(buffer.AsSpan(), true);
        let echoed = Save(change self, nested);
        let count = echoed.Count();
        let first: u8 = match echoed.GetChecked(0) {{ .None => 0, .Some(value) => value, }};
        if first != 42 {{ fail 8; }}
        let again = buffer.Mut();
        if again.Count() != count {{ fail 9; }}
        self.Count = count;
        return 0;
    }}
}}
conform Input to Reader {{ type Error = i32; }}
func Save(change destination: Input, borrowed: Outer): Span[u8]{failure} {{ {store} {finish} }}
export func Main(): i32 {{
    var kept: [u8; 2] = [11,13]; var target: [u8; 1] = [42];
    var input = Input {{ Saved: kept.AsSpan(), Count: 0 }};
    var buffer = target.AsMutableSpan();
    let count = ReadUpTo(change input, change buffer) catch {{ _ => 99, }};
    target = [7];
    if count == 0 and input.Saved.Count() == 2 and input.Count == 1 and target[0] == 7 {{ return 42; }}
    return 0;
}}"""

        let positive = source "destination = Input { Saved: destination.Saved, Count: 1 };"
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, positive)

        let io =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.IO")).Replace('\\', '/')

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"returned-store\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nio = {{ path = \"{io}\" }}\nkernel = {{ path = \"{kernel}\" }}\nmodel = {{ path = \"model\" }}\n"
        )

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compile text =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(text: string))
                [ StableKey.create "Buk.Std.IO" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.IO.bki"),
                  [ "Reader"; "ReadUpTo" ]
                  StableKey.create "borrow-model" |> Helpers.get,
                  Path.Combine(output, "borrow-model.bki"),
                  [ "Outer"; "Wrap" ]
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Kernel.bki"),
                  [ "Option" ] ]

        let compiled = compile positive |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        for store in
            [ "destination = Input { Saved: borrowed.Inner.Saved, Count: 1 };"
              "destination.Saved = borrowed.Inner.Saved;"
              "let alias = borrowed.Inner; destination.Saved = alias.Saved;"
              "if destination.Count == 0 { destination.Saved = borrowed.Inner.Saved; }"
              if fallible then
                  "destination.Saved = borrowed.Inner.Saved; fail 7;" ] do
            match compile (source store) with
            | Error(ConsumerVerification problem) ->
                Assert.Contains("MIR061 borrowed result cannot escape into", problem)
            | result -> failwithf "expected independent stored-backing rejection, got %A" result

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``whole Change retention agrees through published Reader capsules``() =
        let source body =
            $"""module Main;
import Std.IO.{{Reader,ReadUpTo}};
view struct Input {{ Saved: Span[u8]; Count: usize;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails i32 {{ {body} }}
}}
conform Input to Reader {{ type Error = i32; }}
func Apply(func change action(): usize): usize {{ return action(); }}
export func Main(): i32 {{
    var kept: [u8; 2] = [1, 1]; var target: [u8; 1] = [2];
    var input = Input {{ Saved: kept.AsSpan(), Count: 0 }};
    var buffer = target.AsMutableSpan();
    ReadUpTo(change input, change buffer) catch {{ _ => 99, }};
    if input.Saved.Count() == 2 and input.Count == 1 {{ return 42; }}
    return 0;
}}"""

        let positive =
            source
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; let independent = Input { Saved: self.Saved, Count: 1 }; Apply(|| { replacement = Input { Saved: independent.Saved, Count: borrowed.Count }; return 0; }); self = replacement; return 0;"

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "change-retention"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let manifest = Path.Combine(root, "buk.toml")
        let sourcePath = Path.Combine(root, "src", "main.buk")

        let ioPath =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.IO")).Replace('\\', '/')

        File.WriteAllText(sourcePath, positive)

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"change-retention\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nio = {{ path = \"{ioPath}\" }}\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let packages =
            [ StableKey.create "Buk.Std.IO" |> Helpers.get,
              Path.Combine(output, "Buk.Std.IO.bki"),
              [ "Reader"; "ReadUpTo" ] ]

        let compile text =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(text: string))
                packages

        let compiled = compile positive |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        for body in
            [ "self = Input { Saved: buffer.AsSpan(), Count: 1 }; return 0;"
              "self = Input { Saved: buffer.AsSpan(), Count: 1 }; fail 7;"
              "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; Apply(|| { replacement = borrowed; return 0; }); self = replacement; return 0;"
              "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; var action: func change(): usize = || { replacement = borrowed; return 0; }; Apply(|| { return action(); }); self = replacement; fail 7;" ] do
            let invalid = source body
            File.WriteAllText(sourcePath, invalid)

            match Service.build manifest (Path.Combine(root, "rejected")) with
            | Error(InfrastructureFailure problem) ->
                Assert.Contains("MIR061 borrowed result cannot escape into whole Change storage", problem)
            | result -> failwithf "expected source retention rejection, got %A" result

            match compile invalid with
            | Error(ConsumerVerification problem) ->
                Assert.Contains("MIR061 borrowed result cannot escape into whole Change storage", problem)
            | result -> failwithf "expected published retention rejection, got %A" result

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

    [<Theory;
      InlineData(true);
      InlineData(false);
      Trait("Category", "SemanticCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``ReadExact transports owned reader errors through published capsules``(mustDrop: bool) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "io-owned"

        for directory in [ "src"; "counter/vendor" ] do
            Directory.CreateDirectory(Path.Combine(root, directory)) |> ignore

        let ownership = if mustDrop then "@must_drop" else "@move_only"

        let cleanup =
            if mustDrop then
                "@cleanup func Close(take self) [noalloc, no_panic, no_trap] { Mark(self.Code); }"
            else
                ""

        let consume = if mustDrop then "fault.Close();" else ""
        let expectedCloses = if mustDrop then 1 else 0
        let expectedRecorded = if mustDrop then 23 else 0

        let source =
            $"""module Main;
import Std.IO.{{Reader,ReadExact,ReadExactError}};
import Counter.{{Mark,GetCount,GetCode}};
{ownership} struct Fault {{ Code: i32; {cleanup} }}
struct Input {{ Calls: i32; }}
conform Input to Reader {{
    type Error = Fault;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails Fault {{
        self.Calls = self.Calls + 1;
        fail Fault {{ Code: 23 }};
    }}
}}
func Consume(take fault: Fault): i32 {{
    let code = fault.Code;
    let premature = GetCount() != 0;
    {consume}
    if premature {{ return 0; }}
    return code;
}}
func Recover(take error: ReadExactError[Fault]): i32 {{
    return match error {{ .Reader(fault) => Consume(take fault), .UnexpectedEof(count) => 0, }};
}}
func Run(change input: Input, change buffer: MutableSpan[u8]): i32 fails ReadExactError[Fault] {{
    ReadExact(change input, change buffer);
    return 0;
}}
export func Main(): i32 {{
    var bytes: [u8; 2] = [7; 2];
    var buffer = bytes.Mut();
    var input = Input {{ Calls: 0 }};
    let code = Run(change input, change buffer) catch {{ error => Recover(take error), }};
    if code != 23 or input.Calls != 1 {{ return 0; }}
    var again = buffer.Mut();
    if again.Count() != 2 {{ return 0; }}
    if GetCount() != {expectedCloses} or GetCode() != {expectedRecorded} {{ return 0; }}
    return 42;
}}
"""

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let nativeSource = Path.Combine(root, "counter", "vendor", "counter.c")
        let nativeObject = Path.Combine(root, "counter", "vendor", "counter" + extension)

        File.WriteAllText(
            nativeSource,
            "static int count, code; void Record(int value) { ++count; code = value; } int Closes(void) { return count; } int Recorded(void) { return code; }"
        )

        let start =
            ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

        Helpers.nativeCCompileArguments nativeSource nativeObject
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)
        let target = Target.admittedHost () |> Helpers.get

        let relative =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.IO")).Replace(char 92, char 47)

        let counter = Path.Combine(root, "counter")
        Directory.CreateDirectory(Path.Combine(counter, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(counter, "src", "counter.buk"),
            "@link(test) module Counter; export extern unsafe func Record(code: i32): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func Closes(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func Recorded(): i32 [noalloc, no_panic, no_trap]; export func Mark(code: i32) [noalloc, no_panic, no_trap] { unsafe \"test counter records cleanup\" { Record(code); } } export func GetCount(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes cleanup\" { return Closes(); } } export func GetCode(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes payload\" { return Recorded(); } }"
        )

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            Path.Combine(counter, "buk.toml"),
            $"""[package]
name = "io-counter"
kind = "library"
root = "src"
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Counter"]
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "counter" }}]
[native.test.targets."{target.Triple}".inputs.counter]
kind = "object-file"
path = "vendor/counter{extension}"
"""
        )

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"io-owned\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nio = {{ path = \"{relative}\" }}\ncounter = {{ path = \"counter\" }}\n"
        )

        Service.grantResolvedAuthority manifest [ "io-counter" ]
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let compiled =
            Service.compilePublishedSourceFree
                target
                (SourceFileId.create 79)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "Buk.Std.IO" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.IO.bki"),
                  [ "Reader"; "ReadExact"; "ReadExactError" ]
                  StableKey.create "io-counter" |> Helpers.get,
                  Path.Combine(root, "out", "io-counter.bki"),
                  [ "Mark"; "GetCount"; "GetCode" ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                [ nativeObject ]
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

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

        let root =
            Path.Combine(repository, ".buk", "tests", "buk-threading-" + Guid.NewGuid().ToString("N"))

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
        | Error(InfrastructureFailure message) -> Assert.Contains("MIR057 fallible Take owner escapes failure", message)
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

    [<Theory;
      InlineData(0, 0, false);
      InlineData(0, 1, false);
      InlineData(0, 2, false);
      InlineData(1, 0, false);
      InlineData(1, 1, false);
      InlineData(1, 2, false);
      InlineData(2, 0, false);
      InlineData(2, 1, false);
      InlineData(2, 2, false);
      InlineData(2, 0, true);
      InlineData(2, 1, true);
      InlineData(2, 2, true);
      InlineData(2, 3, true);
      InlineData(2, 4, true);
      InlineData(2, 5, true);
      InlineData(2, 6, true);
      Trait("Category", "SemanticCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``WriteAll and Copy preserve owned failure payloads after progress``
        (ownershipKind: int, operation: int, panicRecovery: bool)
        =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "io-write-owned"

        for directory in [ "src"; "counter/vendor" ] do
            Directory.CreateDirectory(Path.Combine(root, directory)) |> ignore

        // Exercise the actual conditional resource classification of each envelope.
        // The same published generic body must transport ordinary Copy and both
        // owned payload kinds without cleanup before the caller receives them.
        let mustDrop = ownershipKind = 2

        let ownership =
            match ownershipKind with
            | 0 -> ""
            | 1 -> "@move_only"
            | _ -> "@must_drop"

        let cleanup =
            if mustDrop then
                "@cleanup func Close(take self) [noalloc, no_panic, no_trap] { Mark(self.Code); }"
            else
                ""

        let consume =
            if mustDrop then
                if panicRecovery then
                    "use received = take fault; if premature { received.Close(); return Invalid; } panic;"
                else
                    "fault.Close(); if premature { return Invalid; } return code;"
            else
                "if premature { return Invalid; } return code;"

        let readerFailure = operation = 1
        let expectedFault = if readerFailure then 23 else 37
        let expectedCloses = if mustDrop then 1 else 0
        let expectedRecorded = if mustDrop then expectedFault else 0

        let expectedReadCalls =
            if operation = 0 then 0
            elif readerFailure then 2
            else 1

        let expectedAccepted = if readerFailure then 2 else 1

        let expectedRecovered =
            if operation = 0 then expectedFault
            elif readerFailure then 123
            else 237

        let run =
            if operation = 0 then
                "func Run(change input: Input, change output: Output, change buffer: MutableSpan[u8]): i32 fails WriteAllError[Fault] { WriteAll(change output, buffer.AsSpan().Prefix(PayloadLength)); return Invalid; }"
            else
                "func Run(change input: Input, change output: Output, change buffer: MutableSpan[u8]): i32 fails CopyError[Fault,Fault] { let total = Copy(change input, change output, change buffer); return Invalid; }"

        let recover =
            if operation = 0 then
                "func Recover(take error: WriteAllError[Fault]): i32 { return match error { .Writer(fault) => Consume(take fault), .NoProgress => Invalid, }; }"
            else
                "func Recover(take error: CopyError[Fault,Fault]): i32 { return match error { .Reader(fault) => Consume(take fault) + ReaderTag, .Writer(fault) => Consume(take fault) + WriterTag, .InvalidBuffer => Invalid, .NoProgress => Invalid, }; }"

        let source =
            $"""module Main;
import Std.IO.{{Reader,Writer,WriteAll,WriteAllError,Copy,CopyError}};
import Counter.{{Mark,GetCount,GetCode}};
import Std.Kernel.{{Option}};
const Invalid: i32 = 0;
const Success: i32 = 42;
const InitialCalls: i32 = 0;
const CallStride: i32 = 1;
const FirstCall: i32 = 1;
const ExpectedWriteCalls: i32 = 2;
const ExpectedReadCalls: i32 = {expectedReadCalls};
const ReaderFaultCode: i32 = 23;
const WriterFaultCode: i32 = 37;
const ReaderTag: i32 = 100;
const WriterTag: i32 = 200;
const ExpectedRecovered: i32 = {expectedRecovered};
const ExpectedCloses: i32 = {expectedCloses};
const ExpectedRecorded: i32 = {expectedRecorded};
const NoCloses: i32 = 0;
const BufferCapacity: usize = 4;
const PayloadLength: usize = 2;
const SingleByte: usize = 1;
const InitialAccepted: usize = 0;
const ExpectedAccepted: usize = {expectedAccepted};
const FirstIndex: usize = 0;
const SecondIndex: usize = 1;
const FirstSentinelIndex: usize = 2;
const LastSentinelIndex: usize = 3;
const Sentinel: u8 = 165;
const FirstByte: u8 = 0;
const SecondByte: u8 = 255;
{ownership} struct Fault {{ Code: i32; {cleanup} }}
struct Input {{ Calls: i32; }}
struct Output {{ Calls: i32; Accepted: usize; }}
// These fixtures isolate error transport: the caller initializes the bytes before
// lending the buffer, and the scripted reader reports that initialized prefix.
func MissingByte(): u8 {{ panic; }}
func ReadByte(bytes: Span[u8], index: usize): u8 {{
    return match bytes.GetChecked(index) {{ .None => MissingByte(), .Some(value) => value, }};
}}
conform Input to Reader {{
    type Error = Fault;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails Fault {{
        self.Calls = self.Calls + CallStride;
        if self.Calls == FirstCall {{
            if ReadByte(buffer.AsSpan(), FirstIndex) != FirstByte or ReadByte(buffer.AsSpan(), SecondIndex) != SecondByte {{ panic; }}
            return PayloadLength;
        }}
        fail Fault {{ Code: ReaderFaultCode }};
    }}
}}
conform Output to Writer {{
    type Error = Fault;
    func Write(change self, bytes: Span[u8]): usize fails Fault {{
        self.Calls = self.Calls + CallStride;
        if self.Calls == FirstCall {{
            if bytes.Count() != PayloadLength or ReadByte(bytes, FirstIndex) != FirstByte {{ panic; }}
        }} else {{
            if bytes.Count() != SingleByte or ReadByte(bytes, FirstIndex) != SecondByte {{ panic; }}
            if {if readerFailure then "false" else "true"} {{ fail Fault {{ Code: WriterFaultCode }}; }}
        }}
        self.Accepted = self.Accepted + SingleByte;
        return SingleByte;
    }}
}}
func Consume(take fault: Fault): i32 {{
    let code = fault.Code;
    let premature = GetCount() != NoCloses;
    {consume}
}}
{recover}
{run}
export func Main(): i32 {{
    var bytes: [u8; BufferCapacity] = [Sentinel; BufferCapacity];
    bytes[FirstIndex] = FirstByte;
    bytes[SecondIndex] = SecondByte;
    var buffer = bytes.AsMutableSpan();
    var input = Input {{ Calls: InitialCalls }};
    var output = Output {{ Calls: InitialCalls, Accepted: InitialAccepted }};
    let code = Run(change input, change output, change buffer) catch {{ error => Recover(take error), }};
    if code != ExpectedRecovered or input.Calls != ExpectedReadCalls {{ return Invalid; }}
    if output.Calls != ExpectedWriteCalls or output.Accepted != ExpectedAccepted {{ return Invalid; }}
    if bytes[FirstIndex] != FirstByte or bytes[SecondIndex] != SecondByte {{ return Invalid; }}
    if bytes[FirstSentinelIndex] != Sentinel or bytes[LastSentinelIndex] != Sentinel {{ return Invalid; }}
    if GetCount() != ExpectedCloses or GetCode() != ExpectedRecorded {{ return Invalid; }}
    return Success;
}}
"""

        let source =
            if operation < 3 then
                source
            else
                let copy = operation <> 3
                let readOvercount = operation = 4
                let writeOvercount = operation = 3 || operation = 5

                let readResult =
                    if readOvercount then
                        "buffer.Count() + SingleByte"
                    else
                        "SingleByte"

                let writeResult =
                    if writeOvercount then
                        "bytes.Count() + SingleByte"
                    else
                        "bytes.Count()"

                let failure = if copy then "CopyError[i32,i32]" else "WriteAllError[i32]"

                let call =
                    if copy then
                        "Copy(change input, change output, change buffer);"
                    else
                        "WriteAll(change output, bytes.AsSpan());"

                let io =
                    if operation = 6 then
                        let originalSource =
                            File.ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "IO.buk"))

                        let original = "var total = InitialByteCount;"
                        Assert.Equal(1, originalSource.Split([| original |], StringSplitOptions.None).Length - 1)
                        // Bounded fault injection changes only the initial total:
                        // one real read and complete write then overflow through
                        // the production checked addition, with the guard armed.
                        originalSource
                            .Replace("module Std.IO;", "")
                            .Replace(
                                original,
                                "const SeededTotal: usize = 18446744073709551615; var total = SeededTotal;"
                            )
                    else
                        "import Std.IO.{Reader,Writer,WriteAll,WriteAllError,Copy,CopyError};"

                $"""module Main;
import Counter.{{Mark}};
{io}
const Failed: i32 = 0;
const GuardCode: i32 = 37;
const NoCalls: usize = 0;
const SingleByte: usize = 1;
const EndOfInput: usize = 0;
const PayloadByte: u8 = 255;
@must_drop struct Guard {{
    Code: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ Mark(self.Code); }}
}}
struct Input {{ Calls: usize; }}
conform Input to Reader {{
    type Error = i32;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails i32 {{
        if self.Calls == NoCalls {{
            self.Calls = SingleByte;
            return {readResult};
        }}
        return EndOfInput;
    }}
}}
enum Sink {{ Ready }}
conform Sink to Writer {{
    type Error = i32;
    func Write(change self, bytes: Span[u8]): usize fails i32 {{ return {writeResult}; }}
}}
func Run(): i32 fails {failure} {{
    use guard = Guard {{ Code: GuardCode }};
    var bytes: [u8; SingleByte] = [PayloadByte; SingleByte];
    var buffer = bytes.AsMutableSpan();
    var input = Input {{ Calls: NoCalls }};
    var output = Sink.Ready;
    {call}
    return Failed;
}}
export func Main(): i32 {{ return Run() catch {{ _ => Failed, }}; }}
"""

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let nativeSource = Path.Combine(root, "counter", "vendor", "counter.c")
        let nativeObject = Path.Combine(root, "counter", "vendor", "counter" + extension)

        File.WriteAllText(
            nativeSource,
            """#ifdef _WIN32
__declspec(dllimport) void* __stdcall GetStdHandle(unsigned long);
__declspec(dllimport) int __stdcall WriteFile(void*, const void*, unsigned long, unsigned long*, void*);
static void Emit(const char* text, unsigned long length) {
    unsigned long offset = 0;
    while (offset < length) {
        unsigned long written = 0;
        if (!WriteFile(GetStdHandle((unsigned long)-11), text + offset, length - offset, &written, (void*)0)) return;
        if (written == 0 || written > length - offset) return;
        offset += written;
    }
}
#else
extern long write(int, const void*, unsigned long);
static void Emit(const char* text, unsigned long length) {
    unsigned long offset = 0;
    while (offset < length) {
        long written = write(1, text + offset, length - offset);
        if (written <= 0 || (unsigned long)written > length - offset) return;
        offset += (unsigned long)written;
    }
}
#endif
static int count, code;
void Record(int value) {
    ++count;
    code = value;
    const char* text = "close:??\n";
    if (value == 23) text = "close:23\n";
    if (value == 37) text = "close:37\n";
    Emit(text, 9);
}
int Closes(void) { return count; }
int Recorded(void) { return code; }
"""
        )

        let start =
            ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

        Helpers.nativeCCompileArguments nativeSource nativeObject
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)
        let target = Target.admittedHost () |> Helpers.get

        let relative =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.IO")).Replace(char 92, char 47)

        let counter = Path.Combine(root, "counter")
        Directory.CreateDirectory(Path.Combine(counter, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(counter, "src", "counter.buk"),
            "@link(test) module Counter; export extern unsafe func Record(code: i32): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func Closes(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func Recorded(): i32 [noalloc, no_panic, no_trap]; export func Mark(code: i32) [noalloc, no_panic, no_trap] { unsafe \"test counter records cleanup\" { Record(code); } } export func GetCount(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes cleanup\" { return Closes(); } } export func GetCode(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes payload\" { return Recorded(); } }"
        )

        let kernelRelative =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace(char 92, char 47)

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            Path.Combine(counter, "buk.toml"),
            $"""[package]
name = "io-counter"
kind = "library"
root = "src"
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Counter"]
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "counter" }}]
[native.test.targets."{target.Triple}".inputs.counter]
kind = "object-file"
path = "vendor/counter{extension}"
"""
        )

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"io-owned\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nio = {{ path = \"{relative}\" }}\ncounter = {{ path = \"counter\" }}\nkernel = {{ path = \"{kernelRelative}\" }}\n"
        )

        Service.grantResolvedAuthority manifest [ "io-counter"; "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        let runExecutable executable =
            let start =
                ProcessStartInfo(executable, UseShellExecute = false, RedirectStandardOutput = true)

            use child = Process.Start start
            let output = child.StandardOutput.ReadToEnd().Replace("\r\n", "\n")
            child.WaitForExit()
            Assert.Equal((if panicRecovery then 101 else 42), child.ExitCode)
            Assert.Equal((if mustDrop then $"close:{expectedFault}\n" else ""), output)

        runExecutable artifact.ExecutablePath

        let compiled =
            Service.compilePublishedSourceFree
                target
                (SourceFileId.create 79)
                (Encoding.UTF8.GetBytes source)
                [ if operation <> 6 then
                      StableKey.create "Buk.Std.IO" |> Helpers.get,
                      Path.Combine(root, "out", "Buk.Std.IO.bki"),
                      [ "Reader"; "Writer"; "WriteAll"; "WriteAllError"; "Copy"; "CopyError" ]
                  StableKey.create "io-counter" |> Helpers.get,
                  Path.Combine(root, "out", "io-counter.bki"),
                  [ "Mark"; "GetCount"; "GetCode" ]
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Kernel.bki"),
                  [ "Option" ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                [ nativeObject ]
                (Path.Combine(root, "source-free"))

        runExecutable executable

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``Output Writer reports invalid stdout and empty WriteAll never invokes its writer``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "io-native-failure"

        for directory in [ "src"; "counter/vendor" ] do
            Directory.CreateDirectory(Path.Combine(root, directory)) |> ignore

        // Only the child invalidates its own stdout. The error contract supplies
        // no partial count. A separate Writer probe observes whether empty input
        // reaches a Writer body at all, even when that body enters native code.
        let source =
            """module Main;
import Std.IO.{Writer,WriteAll,WriteAllError};
import Std.Platform.{Output,ConsoleError};
import Counter.{InvalidateOutput,TouchNative,NativeCalls};
const Invalid: i32 = 0;
const Success: i32 = 42;
const InvalidationSucceeded: i32 = 1;
const NoNativeCalls: i32 = 0;
const ExpectedFailure: i32 = 7;
const UnexpectedProgressFailure: i32 = 9;
const EmptyLength: usize = 0;
const PayloadLength: usize = 1;
const BinaryByte: u8 = 255;
const NoProgress: usize = 0;
enum Probe { Ready }
conform Probe to Writer {
    type Error = ConsoleError;
    func Write(change self, bytes: Span[u8]): usize fails ConsoleError {
        TouchNative();
        return NoProgress;
    }
}
func ConsoleFailure(error: ConsoleError): i32 {
    return match error { .WriteFailed => ExpectedFailure, };
}
func Recover(error: WriteAllError[ConsoleError]): i32 {
    return match error { .Writer(fault) => ConsoleFailure(fault), .NoProgress => UnexpectedProgressFailure, };
}
func EmptyProbe(change probe: Probe, bytes: Span[u8]): i32 fails WriteAllError[ConsoleError] {
    WriteAll(change probe, bytes);
    return Success;
}
func EmptyOutput(change output: Output, bytes: Span[u8]): i32 fails WriteAllError[ConsoleError] {
    WriteAll(change output, bytes);
    return Success;
}
func NonemptyOutput(change output: Output, bytes: Span[u8]): i32 fails WriteAllError[ConsoleError] {
    WriteAll(change output, bytes);
    return Invalid;
}
export func Main(): i32 {
    if InvalidateOutput() != InvalidationSucceeded { return Invalid; }
    let empty: [u8; EmptyLength] = [BinaryByte; EmptyLength];
    let payload: [u8; PayloadLength] = [BinaryByte; PayloadLength];
    var probe = Probe.Ready;
    let skipped = EmptyProbe(change probe, empty.AsSpan()) catch { error => Recover(error), };
    if skipped != Success or NativeCalls() != NoNativeCalls { return Invalid; }
    var output = Output.Standard;
    let emptyResult = EmptyOutput(change output, empty.AsSpan()) catch { error => Recover(error), };
    if emptyResult != Success { return Invalid; }
    let failed = NonemptyOutput(change output, payload.AsSpan()) catch { error => Recover(error), };
    if failed != ExpectedFailure { return Invalid; }
    return Success;
}
"""

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let nativeSource = Path.Combine(root, "counter", "vendor", "counter.c")
        let nativeObject = Path.Combine(root, "counter", "vendor", "counter" + extension)

        File.WriteAllText(
            nativeSource,
            """#ifdef _WIN32
__declspec(dllimport) int __stdcall SetStdHandle(unsigned long, void*);
int Invalidate(void) { return SetStdHandle((unsigned long)-11, (void*)0) != 0; }
#else
extern int close(int);
int Invalidate(void) { return close(1) == 0; }
#endif
static int calls;
void Touch(void) { ++calls; }
int Calls(void) { return calls; }
"""
        )

        let start =
            ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

        Helpers.nativeCCompileArguments nativeSource nativeObject
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)
        let target = Target.admittedHost () |> Helpers.get

        let relative =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace(char 92, char 47)

        let ioRelative =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.IO")).Replace(char 92, char 47)

        let counter = Path.Combine(root, "counter")
        Directory.CreateDirectory(Path.Combine(counter, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(counter, "src", "counter.buk"),
            """@link(test) module Counter;
export extern unsafe func Invalidate(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func Touch(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func Calls(): i32 [noalloc, no_panic, no_trap];
export func InvalidateOutput(): i32 [noalloc, no_panic, no_trap] {
    unsafe "the isolated test child invalidates only its own process stdout" { return Invalidate(); }
}
export func TouchNative() [noalloc, no_panic, no_trap] {
    unsafe "the test probe records native entry without accessing caller storage" { Touch(); }
}
export func NativeCalls(): i32 [noalloc, no_panic, no_trap] {
    unsafe "the isolated child reads its native probe count" { return Calls(); }
}
"""
        )

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            Path.Combine(counter, "buk.toml"),
            $"""[package]
name = "io-counter"
kind = "library"
root = "src"
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Counter"]
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "counter" }}]
[native.test.targets."{target.Triple}".inputs.counter]
kind = "object-file"
path = "vendor/counter{extension}"
"""
        )

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"io-native-failure\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{relative}\" }}\nio = {{ path = \"{ioRelative}\" }}\ncounter = {{ path = \"counter\" }}\n"
        )

        Service.grantResolvedAuthority manifest ("io-counter" :: Helpers.platformAuthorityPackages)
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let compiled =
            Service.compilePublishedSourceFree
                target
                (SourceFileId.create 79)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "Buk.Std.IO" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.IO.bki"),
                  [ "Writer"; "WriteAll"; "WriteAllError" ]
                  StableKey.create "io-counter" |> Helpers.get,
                  Path.Combine(root, "out", "io-counter.bki"),
                  [ "InvalidateOutput"; "TouchNative"; "NativeCalls" ]
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Platform.bki"),
                  [ "Output"; "ConsoleError" ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                [ nativeObject ]
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``From Take preserves Copy reuse unless explicitly taken``(explicitTake: bool) =
        let argument = if explicitTake then "take value" else "value"

        let source =
            $"module Main; import Std.Kernel.{{From}}; struct Wrapped {{ Value: i32; }} conform Wrapped to From[i32] {{ func From(take value: i32): Wrapped {{ return Wrapped {{ Value: value }}; }} }} export func Main(): i32 {{ let value = 21; let wrapped = Wrapped.From({argument}); return value + wrapped.Value; }}"

        let root = Helpers.tempKernelSourcePackage source

        let result =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

        if explicitTake then
            match result with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
            | value -> failwithf "expected retired Copy diagnostic, got %A" value
        else
            let artifact = result |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``native failure barriers precede one conversion and identity bypasses From``() =
        let source =
            """module Main;
import Std.Kernel.{From,Result};
union Low { Code(i32) }
union High { Converted(Low) }
conform High to From[Low] {
    func From(take value: Low): High { return High.Converted(value); }
}
// If identity propagation invokes another conversion, execution will Panic.
conform High to From[High] { func From(take value: High): High { panic; } }
func Reject(): i32 fails Low { fail Low.Code(42); }
func Forward(): i32 fails High { return Reject(); }
func Identity(): i32 fails High { return Forward(); }
func NativeCatch(): i32 fails High { return Reject() catch { .Code(value) => value, }; }
func NativeAttempt(): i32 fails High {
    let outcome: Result[i32,Low] = attempt Reject();
    return match outcome { .Ok(_) => 1, .Err(error) => match error { .Code(value) => value, }, };
}
func Reenter(): i32 fails High { let outcome: Result[i32,Low] = attempt Reject(); return try outcome; }
export func Main(): i32 {
    let propagated = Identity() catch { .Converted(error) => match error { .Code(value) => value, }, };
    let caught = NativeCatch() catch { _ => 2, };
    let attempted = NativeAttempt() catch { _ => 3, };
    let reentered = Reenter() catch { .Converted(error) => match error { .Code(value) => value, }, };
    if propagated != 42 or caught != 42 or attempted != 42 or reentered != 42 { return 4; }
    return 42;
}
"""

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "BorrowCore")>]
    member _.``From result cannot borrow storage from its consumed source``(ownsStorage: bool) =
        let sourceType, result =
            if ownsStorage then
                "struct Low { Bytes: [u8; 1]; }", "value.Bytes.AsSpan()"
            else
                "view struct Low { Bytes: Span[u8]; }", "value.Bytes"

        let source =
            $"module Main; import Std.Kernel.{{From}}; {sourceType} view struct High {{ Bytes: Span[u8]; }} conform High to From[Low] {{ func From(take value: Low): High {{ return High {{ Bytes: {result} }}; }} }} export func Main(): i32 {{ return 42; }}"

        let root = Helpers.tempKernelSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(InfrastructureFailure message) ->
            Assert.Contains("HIR022", message)
            Assert.Contains("BoundaryAuthorityMismatch", message)
        | result -> failwithf "expected consumed-source backing rejection, got %A" result

    [<Fact; Trait("Category", "Native")>]
    member _.``multiple direct public dependencies compile and link once``() =
        let root = Helpers.testArtifactRoot "multi-dependency"

        let common = Path.Combine(root, "common")
        let left = Path.Combine(root, "left")
        let right = Path.Combine(root, "right")
        let tool = Path.Combine(root, "tool")

        for directory in [ common; left; right; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(common, "src", "common.buk"),
            "module Common; export func Base(): i32 { return 20; }"
        )

        File.WriteAllText(
            Path.Combine(common, "buk.toml"),
            "[package]\nname = \"common\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(left, "src", "left.buk"),
            "module Left; import Common.{Base}; export func LeftValue(): i32 { return Base(); }"
        )

        File.WriteAllText(
            Path.Combine(right, "src", "right.buk"),
            "module Right; import Common.{Base}; export func RightValue(): i32 { return Base() + 2; }"
        )

        File.WriteAllText(
            Path.Combine(left, "buk.toml"),
            "[package]\nname = \"left\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\ncommon = { path = \"../common\" }\n"
        )

        File.WriteAllText(
            Path.Combine(right, "buk.toml"),
            "[package]\nname = \"right\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\ncommon = { path = \"../common\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Left.{LeftValue}; import Right.{RightValue}; export func Main(): i32 { return LeftValue() + RightValue(); }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nleft = { path = \"../left\" }\nright = { path = \"../right\" }\n"
        )

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
