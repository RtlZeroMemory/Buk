// What this file is:
// Native-domain startup argument tests. `NativeStartupTests` is one xUnit collection in that domain.
// What it does:
// Checks Windows and POSIX startup argument backing, startup/snapshot view lifetimes and a consumer
// that pattern-matches successful, rejected and early-exit argument inputs.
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
type NativeStartupTests() =

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``POSIX startup preserves empty repeated and invalid UTF8 arguments``() =
        if OperatingSystem.IsLinux() then
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            let root = Helpers.testArtifactRoot "posix-argv"

            Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

            let source =
                """module Main;
import Std.Kernel.{Option};
import Std.Platform.{Args,OsString,OsStringView};
func First(): OsStringView [noalloc] {
    let arguments = Args.Current();
    return match arguments.Get(2) { .None => panic, .Some(value) => value, };
}
func Run(in storage: Allocator): i32 fails AllocError {
    let first = First();
    let arguments = Args.Current();
    if arguments.Count() != 4 { return 1; }
    let empty = match arguments.Get(1) { .None => panic, .Some(value) => value, };
    if empty.CodeUnitCount() != 0 { return 2; }
    if first.CodeUnitCount() != 4 { return 3; }
    if first.CodeUnit(0) != 255 or first.CodeUnit(1) != 192 or first.CodeUnit(2) != 175 or first.CodeUnit(3) != 128 { return 4; }
    let owned = OsString.ToOwned(first);
    let ownedView = owned.AsView();
    let repeated = match arguments.Get(3) { .None => panic, .Some(value) => value, };
    let snapshot = arguments.ToOwned();
    let copied = match snapshot.Get(2) { .None => panic, .Some(value) => value, };
    if copied.CodeUnitCount() != 4 or snapshot.Count() != 4 { return 5; }
    let copiedEmpty = match snapshot.Get(1) { .None => panic, .Some(value) => value, };
    if copiedEmpty.CodeUnitCount() != 0 { return 6; }
    var index: usize = 0;
    while index < 4 {
        if first.CodeUnit(index) != repeated.CodeUnit(index) or first.CodeUnit(index) != copied.CodeUnit(index)
            or first.CodeUnit(index) != ownedView.CodeUnit(index) { return 7; }
        index = index + 1;
    }
    return 42;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 8, }; }
"""

            let sourcePath = Path.Combine(root, "src", "main.buk")
            File.WriteAllText(sourcePath, source)

            let platform =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

            let kernel =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

            let manifest = Path.Combine(root, "buk.toml")

            File.WriteAllText(
                manifest,
                $"[package]\nname = \"posix-argv\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{platform}\" }}\nkernel = {{ path = \"{kernel}\" }}\n"
            )

            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

            let output = Path.Combine(root, "out")
            let artifact = Service.build manifest output |> Helpers.get
            let launcherSource = Path.Combine(root, "launcher.c")
            let launcher = Path.Combine(root, "launcher")

            File.WriteAllText(
                launcherSource,
                "#include <unistd.h>\nint main(int argc, char **argv) { if (argc != 2) return 110; char units[] = {(char)0xff, (char)0xc0, (char)0xaf, (char)0x80, 0}; char *arguments[] = {\"program\", \"\", units, units, 0}; execv(argv[1], arguments); return 111; }\n"
            )

            let compile =
                ProcessStartInfo(
                    Helpers.executableOnPath "clang",
                    UseShellExecute = false,
                    RedirectStandardError = true
                )

            [ launcherSource; "-o"; launcher ] |> List.iter compile.ArgumentList.Add
            use compiler = Process.Start compile
            let errors = compiler.StandardError.ReadToEnd()
            compiler.WaitForExit()
            Assert.True(compiler.ExitCode = 0, errors)

            let run executable =
                let start = ProcessStartInfo(launcher, UseShellExecute = false)
                start.ArgumentList.Add executable
                use launched = Process.Start start

                if not (launched.WaitForExit(30000)) then
                    launched.Kill(true)
                    launched.WaitForExit()
                    failwith "POSIX argv probe exceeded 30 seconds"

                Assert.Equal(42, launched.ExitCode)

            run artifact.ExecutablePath
            File.Delete sourcePath
            Assert.False(File.Exists sourcePath)

            let compiled =
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes source)
                    [ StableKey.create "Buk.Std.Platform" |> Helpers.get,
                      Path.Combine(output, "Buk.Std.Platform.bki"),
                      [ "Args"; "OsString"; "OsStringView" ]
                      StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                      Path.Combine(output, "Buk.Std.Kernel.bki"),
                      [ "Option" ] ]
                |> Helpers.get

            run (
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    []
                    (Path.Combine(root, "source-free"))
            )

    [<Theory;
      InlineData("normal");
      InlineData("panic");
      InlineData("failure");
      InlineData("negative-count");
      InlineData("auxiliary-thread");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``Windows startup owns native argument backing once across completion``(scenario: string) =
        if OperatingSystem.IsWindows() then
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            let root = Helpers.testArtifactRoot "startup-probe"

            let probe = Path.Combine(root, "probe")

            for directory in
                [ Path.Combine(root, "src")
                  Path.Combine(probe, "src")
                  Path.Combine(probe, "vendor") ] do
                Directory.CreateDirectory directory |> ignore

            let mode =
                match scenario with
                | "failure" -> 1
                | "negative-count" -> 2
                | "auxiliary-thread" -> 3
                | _ -> 0

            let native =
                """
#define MODE PROBE_MODE
__declspec(dllimport) void* __stdcall GetStdHandle(unsigned);
__declspec(dllimport) int __stdcall WriteFile(void*, const void*, unsigned, unsigned*, void*);
__declspec(dllimport) void* __stdcall CreateThread(void*, unsigned long long, unsigned (__stdcall *)(void*), void*, unsigned, unsigned*);
__declspec(dllimport) int __stdcall CloseHandle(void*);
__declspec(dllimport) void __stdcall Sleep(unsigned);
static unsigned acquired, freed, entered;
static unsigned short program[] = { 112, 0 };
static unsigned short empty[] = { 0 };
static unsigned short units[] = { 65, 0xd800, 0x3bb, 0 };
static unsigned short* arguments[] = { program, empty, units };
static void mark(char code) { char text[3] = {'[', code, ']'}; unsigned written; WriteFile(GetStdHandle((unsigned)-12), text, 3, &written, 0); }
static unsigned __stdcall auxiliary(void* context) { Sleep(0xffffffffu); return 0; }
unsigned short* __stdcall GetCommandLineW(void) {
    mark('G');
    if (MODE == 3) { void* thread = CreateThread(0, 0, auxiliary, 0, 0, 0); if (!thread || !CloseHandle(thread)) mark('X'); }
    return program;
}
unsigned short** __stdcall CommandLineToArgvW(const unsigned short* command, int* count) {
    acquired++; mark('A');
    if (command != program || acquired != 1) { mark('X'); return 0; }
    if (MODE == 1) return 0;
    *count = MODE == 2 ? -1 : 3;
    return arguments;
}
void* __stdcall LocalFree(void* block) {
    freed++;
    if (block != arguments || freed != 1 || ((MODE == 0 || MODE == 3) && entered != 1) || ((MODE == 1 || MODE == 2) && entered)) mark('X');
    else mark('F');
    return 0;
}
int ArgumentProbeMain(void) {
    entered++; mark('M');
    return acquired == 1 && !freed && entered == 1 ? 42 : 1;
}
void ArgumentProbeMutate(void) { units[0] = 90; mark('D'); }
"""
                |> fun text -> text.Replace("PROBE_MODE", string mode)

            let target = Target.admittedHost () |> Helpers.get

            let nativeObject, _ =
                NativeSupport.compileWindowsProbe target.Triple (Path.Combine(probe, "vendor")) native

            let probeSource = Path.Combine(probe, "src", "probe.buk")

            File.WriteAllText(
                probeSource,
                """
@link(probe) module Arguments.Probe;
import Std.Platform.{Args};
export extern unsafe func ArgumentProbeMain(): i32;
export extern unsafe func ArgumentProbeMutate();
export func MarkMain(): i32 { unsafe "the probe records startup ordering and validates its own counters" { return ArgumentProbeMain(); } }
export func MutateProbeBacking() { unsafe "the native fixture owns this fake argument backing and mutates it to check snapshot independence" { ArgumentProbeMutate(); } }
export func CountFromLibrary(): usize [noalloc] { let arguments = Args.Current(); return arguments.Count(); }
"""
            )

            let platform =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

            let probePlatform =
                Path.GetRelativePath(probe, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

            let kernel =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

            File.WriteAllText(
                Path.Combine(probe, "buk.toml"),
                $"""[package]
name = "argument-probe"
kind = "library"
root = "src"
[dependencies]
platform = {{ path = "{probePlatform}" }}
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Arguments.Probe"]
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
                if scenario = "panic" then
                    "panic;"
                else
                    "return Run() catch { _ => 9, };"

            let source =
                """module Main;
import Std.Kernel.{Option};
import Std.Platform.{Args,OsString,OsStringView};
import Arguments.Probe.{MarkMain,MutateProbeBacking,CountFromLibrary};
func First(): OsStringView [noalloc] {
    let arguments = Args.Current();
    return match arguments.Get(2) { .None => panic, .Some(value) => value, };
}
func Run(in storage: Allocator): i32 fails AllocError {
    let first = First();
    let arguments = Args.Current();
    if arguments.Count() != 3 or CountFromLibrary() != 3 { return 1; }
    let empty = match arguments.Get(1) { .None => panic, .Some(value) => value, };
    if empty.CodeUnitCount() != 0 { return 2; }
    if first.CodeUnitCount() != 3 { return 3; }
    if first.CodeUnit(0) != 65 or first.CodeUnit(1) != 55296 or first.CodeUnit(2) != 955 { return 4; }
    let owned = OsString.ToOwned(first);
    let ownedView = owned.AsView();
    let snapshot = arguments.ToOwned();
    MutateProbeBacking();
    let copied = match snapshot.Get(2) { .None => panic, .Some(value) => value, };
    if copied.CodeUnit(0) != 65 or copied.CodeUnit(1) != 55296 or copied.CodeUnit(2) != 955
        or ownedView.CodeUnit(0) != 65 or ownedView.CodeUnit(1) != 55296 or ownedView.CodeUnit(2) != 955 { return 5; }
    if first.CodeUnit(0) != 90 { return 6; }
    let copiedEmpty = match snapshot.Get(1) { .None => panic, .Some(value) => value, };
    if copiedEmpty.CodeUnitCount() != 0 or snapshot.Count() != 3 { return 7; }
    return 42;
}
export func Main(in storage: Allocator): i32 {
    if MarkMain() != 42 { return 8; }
    MAIN_ACTION
}
"""
                |> fun text -> text.Replace("MAIN_ACTION", action)

            let sourcePath = Path.Combine(root, "src", "main.buk")
            File.WriteAllText(sourcePath, source)
            let manifest = Path.Combine(root, "buk.toml")

            File.WriteAllText(
                manifest,
                $"""[package]
name = "startup-probe"
kind = "executable"
root = "src"
entry = "src/main.buk"
[dependencies]
platform = {{ path = "{platform}" }}
kernel = {{ path = "{kernel}" }}
probe = {{ path = "probe" }}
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

            Service.grantResolvedAuthority manifest (Helpers.platformAuthorityPackages @ [ "argument-probe" ])
            |> Helpers.get
            |> ignore

            let output = Path.Combine(root, "out")
            let artifact = Service.build manifest output |> Helpers.get

            let run executable =
                let start =
                    ProcessStartInfo(executable, UseShellExecute = false, RedirectStandardError = true)

                use launched = Process.Start start
                let reading = launched.StandardError.ReadToEndAsync()

                if not (launched.WaitForExit(30000)) then
                    launched.Kill(true)
                    launched.WaitForExit()
                    failwith "startup argument probe exceeded 30 seconds"

                let markers = reading.GetAwaiter().GetResult()

                let expectedExit, expectedMarkers =
                    match scenario with
                    | "normal"
                    | "auxiliary-thread" -> 42, "[G][A][M][D][F]"
                    | "panic" -> 101, "[G][A][M][F]"
                    | "failure" -> 102, "[G][A]"
                    | _ -> 102, "[G][A][F]"

                Assert.True(launched.ExitCode = expectedExit, $"exit {launched.ExitCode}: {markers}")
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
                      [ "Args"; "OsString"; "OsStringView" ]
                      StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                      Path.Combine(output, "Buk.Std.Kernel.bki"),
                      [ "Option" ]
                      StableKey.create "argument-probe" |> Helpers.get,
                      Path.Combine(output, "argument-probe.bki"),
                      [ "MarkMain"; "MutateProbeBacking"; "CountFromLibrary" ] ]
                |> Helpers.get

            run (
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    [ nativeObject ]
                    (Path.Combine(root, "source-free"))
            )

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
