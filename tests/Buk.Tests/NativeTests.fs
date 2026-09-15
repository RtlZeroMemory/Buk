// What this file is:
// NativeTests exercises compiled Buk programs and native integration boundaries.
// What it does:
// Checks executable results, byte streams, cleanup traces and published consumers.
// Why and how:
// Host-owned expected values and native probes distinguish source admission from
// actual platform behavior; source-free checks state their compilation boundary.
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

type NativeTests() =
    let linkPublishedConsumer (artifact: BuildArtifact) (objectBytes: byte array) additionalObjects directory =
        Directory.CreateDirectory directory |> ignore
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(directory, "consumer" + extension)
        File.WriteAllBytes(objectPath, objectBytes)

        let dependencyObjects =
            Directory.GetFiles(Path.GetDirectoryName artifact.ObjectPath, "*" + extension)
            |> Array.filter (fun path -> Path.GetFullPath path <> Path.GetFullPath artifact.ObjectPath)
            |> Array.toList

        Assert.True(File.Exists artifact.ObjectPath)
        Assert.NotEmpty dependencyObjects
        let executable = Path.Combine(directory, "consumer.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                (Target.admittedHost () |> Helpers.get)
                (Helpers.nativeLinker ())
                (objectPath :: dependencyObjects @ additionalObjects)
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        let start =
            ProcessStartInfo(
                plan.LinkerPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        plan.Arguments |> List.iter start.ArgumentList.Add
        use link = Process.Start start
        let output = link.StandardOutput.ReadToEnd()
        let error = link.StandardError.ReadToEnd()
        link.WaitForExit()
        Assert.True(link.ExitCode = 0, output + error)
        executable

    let compileWindowsProbe triple directory (native: string) =
        let nativePath = Path.Combine(directory, "probe.c")
        let nativeObject = Path.Combine(directory, "probe.obj")
        File.WriteAllText(nativePath, native)

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath "clang.exe",
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"--target={triple}"; "-c"; nativePath; "-o"; nativeObject ]
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let errors = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, errors)
        let nativeArchive = Path.Combine(directory, "probe.lib")

        let archiveStart =
            ProcessStartInfo(
                Helpers.executableOnPath "llvm-lib.exe",
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"/out:{nativeArchive}"; nativeObject ]
        |> List.iter archiveStart.ArgumentList.Add

        use archiver = Process.Start archiveStart
        let archiveError = archiver.StandardError.ReadToEnd()
        archiver.WaitForExit()
        Assert.True(archiver.ExitCode = 0, archiveError)
        nativeObject, nativeArchive

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``S10 native FileWriter copies truncates appends finishes and composes failures``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "s10-file-writer-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let source =
            """module Main;

import Std.IO.{Copy, CopyError, Reader, Writer, WriteAll, WriteAllError};
import Std.Kernel.{From};
import Std.Platform.{Args, File, FileError, FileFinishError, FileOperationError, FileWriter, FinishFileFailure, Path, PathFromTextError, PathView};

const BufferBytes: usize = 3;
const EmptyByte: u8 = 0;
const AppendByteCount: usize = 2;
const AppendFirst: u8 = 17;
const AppendSecond: u8 = 238;
const ExpectedCopyBytes: usize = 11;
const ExpectedEmptyBytes: usize = 0;
const Success: i32 = 42;
const Failure: i32 = 0;
const ProbePathArgument: usize = 1;
const ProbeArgumentCount: usize = 2;

union AppError
{
    Path(PathFromTextError),
    File(FileError),
    Finish(FileFinishError),
    Copy(CopyError[FileError, FileError]),
    Write(WriteAllError[FileError]),
}

conform AppError to From[PathFromTextError]
{
    func From(take PathFromTextError value): AppError { return AppError.Path(value); }
}

conform AppError to From[FileError]
{
    func From(take FileError value): AppError { return AppError.File(value); }
}

func CopyFile(PathView source, PathView destination): usize fails AppError
{
    use output = File.OpenWrite(destination);
    use input = File.OpenRead(source);
    var bytes: [u8; BufferBytes] = [EmptyByte; BufferBytes];
    var buffer = bytes.AsMutableSpan();
    let total = Copy(change input, change output, change buffer) catch
    {
        error => fail AppError.Copy(take error),
    };
    input.Close();
    output.Finish() catch { error => fail AppError.Finish(take error), };
    return total;
}

func AppendFile(PathView destination) fails AppError
{
    use output = File.OpenAppend(destination);
    let append: [u8; AppendByteCount] = [AppendFirst, AppendSecond];
    WriteAll(change output, append.AsSpan()) catch { error => fail AppError.Write(take error), };
    output.Finish() catch { error => fail AppError.Finish(take error), };
}

func UnexpectedOpen(PathView path): bool fails FileError
{
    use file = File.OpenRead(path);
    return false;
}

func MissingIsReported(PathView path): bool
{
    return UnexpectedOpen(path) catch { .Native(_) => true, _ => false, };
}

func UnexpectedWrite(PathView path): bool fails FileError
{
    use output = File.OpenWrite(path);
    return false;
}

func WriteOpenFailureIsReported(PathView path): bool
{
    return UnexpectedWrite(path) catch { .Native(_) => true, _ => false, };
}

func Set(change bool target, bool value) { target = value; }

func OperationFailureRemainsPrimary(PathView destination): bool fails AppError
{
    use output = File.OpenAppend(destination);
    var correct = false;
    FinishFileFailure(take output, CopyError[FileError, FileError].InvalidBuffer) catch
    {
        .Operation(.InvalidBuffer) => Set(change correct, true),
        _ => Set(change correct, false),
    };
    return correct;
}

func FinishFailuresStayStructured(PathView destination): i32 fails FileError
{
    use finishOutput = File.OpenAppend(destination);
    var finishReported = false;
    finishOutput.Finish() catch
    {
        .Flush(_) => Set(change finishReported, true),
        .FlushAndClose(_, _) => Set(change finishReported, true),
        _ => Set(change finishReported, false),
    };
    use operationOutput = File.OpenAppend(destination);
    var bothReported = false;
    FinishFileFailure(take operationOutput, CopyError[FileError, FileError].InvalidBuffer) catch
    {
        .OperationAndFinish(.InvalidBuffer, .Flush(_)) => Set(change bothReported, true),
        .OperationAndFinish(.InvalidBuffer, .FlushAndClose(_, _)) => Set(change bothReported, true),
        _ => Set(change bothReported, false),
    };
    if finishReported and bothReported { return Success; }
    return Failure;
}

func Run(in: Allocator storage): i32 fails AppError
{
    let source = Path.FromText("source.bin");
    let destination = Path.FromText("destination.bin");
    let emptySource = Path.FromText("empty.bin");
    let emptyDestination = Path.FromText("empty-destination.bin");
    let missing = Path.FromText("missing.bin");
    let directory = Path.FromText(".");
    if CopyFile(source.AsView(), destination.AsView()) != ExpectedCopyBytes { return Failure; }
    AppendFile(destination.AsView());
    if CopyFile(emptySource.AsView(), emptyDestination.AsView()) != ExpectedEmptyBytes { return Failure; }
    if not MissingIsReported(missing.AsView()) { return Failure; }
    if not WriteOpenFailureIsReported(directory.AsView()) { return Failure; }
    if not OperationFailureRemainsPrimary(destination.AsView()) { return Failure; }
    return Success;
}

export func Main(in: Allocator storage): i32
{
    let arguments = Args.Current();
    if arguments.Count() == ProbeArgumentCount
    {
        return match arguments.GetPath(ProbePathArgument)
        {
            .None => Failure,
            .Some(path) => FinishFailuresStayStructured(path) catch { _ => Failure, },
        };
    }
    return Run() catch { _ => Failure, };
}
"""

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)

        let dependencies =
            [ "io", "Std.IO"; "platform", "Std.Platform"; "kernel", "Std.Kernel" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"s10-file-writer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + dependencies
            + "\n"
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        let input = [| 0uy; 255uy; 1uy; 2uy; 128uy; 3uy; 4uy; 5uy; 6uy; 7uy; 254uy |]
        let appended = [| 17uy; 238uy |]
        File.WriteAllBytes(Path.Combine(root, "source.bin"), input)
        File.WriteAllBytes(Path.Combine(root, "empty.bin"), [||])
        File.WriteAllBytes(Path.Combine(root, "destination.bin"), [| 99uy; 98uy; 97uy |])
        File.WriteAllBytes(Path.Combine(root, "empty-destination.bin"), [| 96uy |])

        let run executable arguments verify =
            let start =
                ProcessStartInfo(executable, UseShellExecute = false, WorkingDirectory = root)

            arguments |> List.iter start.ArgumentList.Add
            use launched = Process.Start start
            launched.WaitForExit()
            Assert.Equal(42, launched.ExitCode)

            if verify then
                Assert.Equal<byte>(
                    Array.append input appended,
                    File.ReadAllBytes(Path.Combine(root, "destination.bin"))
                )

                Assert.Empty(File.ReadAllBytes(Path.Combine(root, "empty-destination.bin")))

        run artifact.ExecutablePath [] true

        if OperatingSystem.IsLinux() then
            run artifact.ExecutablePath [ "/dev/full" ] false

        File.Delete sourcePath

        let publishedPackages =
            [ StableKey.create "Buk.Std.IO" |> Helpers.get,
              Path.Combine(output, "Buk.Std.IO.bki"),
              [ "Copy"; "CopyError"; "Reader"; "Writer"; "WriteAll"; "WriteAllError" ]
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), [ "From" ]
              StableKey.create "Buk.Std.Platform" |> Helpers.get,
              Path.Combine(output, "Buk.Std.Platform.bki"),
              [ "Args"
                "File"
                "FileError"
                "FileFinishError"
                "FileOperationError"
                "FileWriter"
                "FinishFileFailure"
                "Path"
                "PathFromTextError"
                "PathView" ] ]

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 810)
                (Encoding.UTF8.GetBytes source)
                publishedPackages
            |> Helpers.get

        let sourceFree =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        run sourceFree [] true

        if OperatingSystem.IsLinux() then
            run sourceFree [ "/dev/full" ] false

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
func Snapshot(in: Allocator storage): OwnedArgs fails AllocError {
    let arguments = Args.Current();
    return arguments.ToOwned();
}
func Run(in: Allocator storage): i32 fails AllocError {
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
export func Main(in: Allocator storage): i32 { return Run() catch { _ => 4, }; }
"""
            | "escape" ->
                """module Main;
import Std.Kernel.{Option};
import Std.Platform.{Args,OsStringView};
func Bad(in: Allocator storage): Option[OsStringView] fails AllocError {
    let arguments = Args.Current();
    let snapshot = arguments.ToOwned();
    return snapshot.Get(0);
}
export func Main(): i32 { return 42; }
"""
            | _ -> source

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "startup-args-" + Guid.NewGuid().ToString("N"))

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

            let root =
                Path.Combine(repository, "artifacts", "tests", "startup-probe-" + Guid.NewGuid().ToString("N"))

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
                compileWindowsProbe target.Triple (Path.Combine(probe, "vendor")) native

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
func Run(in: Allocator storage): i32 fails AllocError {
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
export func Main(in: Allocator storage): i32 {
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
                linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    [ nativeObject ]
                    (Path.Combine(root, "source-free"))
            )

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``POSIX startup preserves empty repeated and invalid UTF8 arguments``() =
        if OperatingSystem.IsLinux() then
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            let root =
                Path.Combine(repository, "artifacts", "tests", "posix-argv-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

            let source =
                """module Main;
import Std.Kernel.{Option};
import Std.Platform.{Args,OsString,OsStringView};
func First(): OsStringView [noalloc] {
    let arguments = Args.Current();
    return match arguments.Get(2) { .None => panic, .Some(value) => value, };
}
func Run(in: Allocator storage): i32 fails AllocError {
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
export func Main(in: Allocator storage): i32 { return Run() catch { _ => 8, }; }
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

            run (linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free")))

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``associated scalar expressions preserve source deleted metadata and dispatch``() =
        let source =
            "module Main; import Numbers.{Number,Flag,Valued,Policy,Keep}; export func Main(): i32 { if Number.Value != 42 { return 1; } if not Flag.Value { return 2; } if Number.Capacity != 41 { return 3; } if Flag.Capacity != 43 { return 4; } return Keep(Number { Payload: Number.Value }).Payload; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; const Seed = 20; struct Self { const Seed = 99; } struct Settings { const Step = 1; } export interface Valued { type Item; const Value: Self.Item; } export interface Policy { const Capacity: i32 = Seed * 2 + Settings.Step; } export struct Number { i32 Payload; const Seed = 42; } export struct Flag { bool Payload; } conform Number to Valued { type Item = i32; const Value: i32 = Self.Seed; } conform Flag to Valued { type Item = bool; const Value: bool = not false; } conform Number to Policy; conform Flag to Policy { const Capacity: i32 = Seed * 2 + 3; } export func Keep[T](T value): T requires T: Valued { return value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"associated-constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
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

        let consumer =
            "module Main; import Numbers.{Number,Flag,Valued,Policy,Keep}; export func Main(): i32 { if Number.Value != 42 { return 1; } if not Flag.Value { return 2; } if Number.Capacity != 41 { return 3; } if Flag.Capacity != 43 { return 4; } if Keep(Flag { Payload: Flag.Value }).Payload { return Number.Value; } return 5; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "associated-constant-values" |> Helpers.get,
                  Path.Combine(output, "associated-constant-values.bki"),
                  [ "Number"; "Flag"; "Valued"; "Policy"; "Keep" ] ]
            |> Helpers.get

        let builtins = Helpers.builtins compiled.Bound.Context

        for ownerName, interfaceName, slotName, expectedType, expectedValue in
            [ "Number", "Valued", "Value", builtins.I32, BoundInt32Constant 42
              "Flag", "Valued", "Value", builtins.Bool, BoundBooleanConstant true
              "Number", "Policy", "Capacity", builtins.I32, BoundInt32Constant 41
              "Flag", "Policy", "Capacity", builtins.I32, BoundInt32Constant 43 ] do
            let owner = compiled.Bound.Types |> List.find (fun value -> value.Name = ownerName)

            let interface' =
                compiled.Bound.Interfaces |> List.find (fun value -> value.Name = interfaceName)

            let conformance =
                compiled.Bound.Conformances
                |> List.filter (fun value ->
                    value.TargetTypeId = owner.TypeId && value.InterfaceId = interface'.InterfaceId)
                |> List.exactlyOne

            let slot, value = conformance.AssociatedConsts |> List.exactlyOne
            Assert.Equal(slotName, slot)
            Assert.Equal(expectedType, value.Type)
            Assert.Equal(expectedValue, value.Kind)

        let policy =
            compiled.Bound.Interfaces |> List.find (fun value -> value.Name = "Policy")

        let _, typeId, defaultValue = policy.AssociatedConsts |> List.exactlyOne
        Assert.Equal(builtins.I32, typeId)
        Assert.Equal(BoundInt32Constant 41, defaultValue.Value.Kind)

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``constant repeat counts survive a fresh generic source-deleted instantiation``() =
        let source =
            "module Main; import Counts.{Answer,Capacity}; export func Main(): i32 { let values: [u8; Capacity] = [42; Capacity]; if values.Count() != 3 { return 7; } if values[2] != 42 { return 8; } return Answer(true); }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "counts")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "counts.buk")

        File.WriteAllText(
            librarySource,
            "module Counts; const Extra: usize = 1; export const Capacity: usize = Extra + 2; func Next(change i32 count): i32 { count = count + 1; return count; } export func Answer[T](T marker): i32 { marker; const Empty: usize = Capacity - Capacity; var count = 0; let empty: [i32; Empty] = [Next(change count); Empty]; if count != 1 { return 1; } let values: [i32; Capacity] = [Next(change count); Capacity]; if count != 2 { return 2; } if empty.Count() != 0 { return 3; } if values.Count() != 3 { return 4; } if values[0] != 2 { return 5; } let index: usize = 2; if values[index] != 2 { return 6; } return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"constant-repeat-counts\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\ncounts = { path = \"counts\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source.Replace("Answer(true)", "Answer(17)")))
                [ StableKey.create "constant-repeat-counts" |> Helpers.get,
                  Path.Combine(output, "constant-repeat-counts.bki"),
                  [ "Answer"; "Capacity" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``local constants survive a fresh generic source-deleted instantiation``() =
        let source =
            "module Main; import Numbers.{Answer}; export func Main(): i32 { return Answer(true); }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        let producer =
            "module Numbers; export func Answer[T](T marker): i32 { marker; const Seed: i32 = 21; const Result = Seed * 2; let work: scoped func(): i32 = [] || Result; return work(); }"

        File.WriteAllText(librarySource, producer)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"local-constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let bound =
            Helpers.parse producer
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        Assert.DoesNotContain(bound.ClosureAuthorityFacts, fun value -> value.Role = ClosureCapture)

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

        let consumer = source.Replace("Answer(true)", "Answer(17)")

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "local-constant-values" |> Helpers.get,
                  Path.Combine(output, "local-constant-values.bki"),
                  [ "Answer" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic inherent constants preserve template owners after source deletion``() =
        let source =
            "module Main; import Numbers.{Owner,Other,Read}; type Alias[T] = Owner[T]; export func Main(): i32 { if Alias[i32].Value != 42 { return 1; } if Other[i32].Value != 17 { return 2; } return Read(17); }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export struct Owner[T] { export const Value = Owner[T].Half * 2; const Half = 21; } export struct Other[T] { export const Value = 17; } export func Read[T](T marker): i32 { marker; return Owner[T].Value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"generic-inherent-values\"\nkind = \"library\"\nroot = \"src\"\n"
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

        let compile consumer =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer: string))
                [ StableKey.create "generic-inherent-values" |> Helpers.get,
                  Path.Combine(output, "generic-inherent-values.bki"),
                  [ "Owner"; "Other"; "Read" ] ]

        let consumer = source.Replace("[i32]", "[bool]").Replace("Read(17)", "Read(true)")
        let compiled = compile consumer |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile (consumer.Replace("Alias[bool].Value", "Alias[bool].Half")) with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Stage = "binding")
        | other -> failwithf "private generic inherent constant crossed its declaration owner: %A" other

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``inherent constants preserve exported owners after source deletion``() =
        let source =
            "module Main; import Numbers.{Answer,Other}; type Alias = Answer; export func Main(): i32 { if Other.Value != 17 { return 1; } return Alias.Value; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export struct Answer { const Half = 21; export const Value = Answer.Half * 2; } export struct Other { export const Value = 17; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"inherent-constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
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

        let compile (consumer: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "inherent-constant-values" |> Helpers.get,
                  Path.Combine(output, "inherent-constant-values.bki"),
                  [ "Answer"; "Other" ] ]

        let compiled = compile source |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile (source.Replace("Alias.Value", "Alias.Half")) with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Stage = "binding")
        | result -> failwithf "private inherent constant crossed its owner: %A" result

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``module constants survive source deletion without runtime wrappers``() =
        let source =
            "module Main; import Numbers.{Answer,Floor,Limit,Enabled}; export func Main(): i32 { if Floor != -9223372036854775808 { return 1; } if Limit != 4294967295 { return 2; } if not Enabled { return 3; } return Answer; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; const Half = 21; export const Answer = Half * 2; export const Floor: i64 = -9223372036854775808; export const Limit: u32 = 4294967295; export const Enabled = true and (Answer == 42);"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "constant-values" |> Helpers.get,
                  Path.Combine(output, "constant-values.bki"),
                  [ "Answer"; "Floor"; "Limit"; "Enabled" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        for declaration in
            [ "func Answer(): i32 { return 1; }"
              "struct Answer { i32 Value; }"
              "type Answer = i32;"
              "interface Answer {}" ] do
            let conflicting =
                $"module Main; import Numbers.{{Answer}}; {declaration} export func Main(): i32 {{ return 42; }}"

            match
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes conflicting)
                    [ StableKey.create "constant-values" |> Helpers.get,
                      Path.Combine(output, "constant-values.bki"),
                      [ "Answer" ] ]
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM326")
            | result -> failwithf "imported constant collision was not rejected by binding: %A" result

        match
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes "module Main; import Numbers.{Half}; export func Main(): i32 { return Half; }")
                [ StableKey.create "constant-values" |> Helpers.get,
                  Path.Combine(output, "constant-values.bki"),
                  [ "Half" ] ]
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM015" && diagnostic.Stage = "binding")
        | result -> failwithf "private constant crossed the published contract: %A" result

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``published native handle callers preserve unsafe exclusive authority``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "published-handles-" + Guid.NewGuid().ToString("N"))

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
                    $"module Main; import Std.Sys.{package}.{{{operation},{handle}}}; func Probe({mode}{handle} handle) {{ {body} }} export func Main(): i32 {{ return 42; }}"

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
      InlineData("normal");
      InlineData("explicit");
      InlineData("failure");
      InlineData("panic");
      InlineData("missing-file");
      InlineData("missing-directory");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``Windows file and directory owners release once on every controlled exit``(scenario: string) =
        if OperatingSystem.IsWindows() then
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            let root =
                Path.Combine(repository, "artifacts", "tests", "file-close-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
            Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
            let target = Target.admittedHost () |> Helpers.get

            let native =
                """
__declspec(dllimport) void* __stdcall GetModuleHandleA(const char*);
__declspec(dllimport) void* __stdcall GetProcAddress(void*, const char*);
__declspec(dllimport) void* __stdcall GetStdHandle(unsigned);
__declspec(dllimport) int __stdcall WriteFile(void*, const void*, unsigned, unsigned*, void*);
typedef void* (__stdcall *OpenFile)(const unsigned short*, unsigned, unsigned, void*, unsigned, unsigned, void*);
typedef void* (__stdcall *OpenFind)(const unsigned short*, void*);
typedef int (__stdcall *Close)(void*);
static void* file;
static void* directory;
static int fileLive, directoryLive;
static void marker(char code) { char text[3] = {'[', code, ']'}; unsigned written; WriteFile(GetStdHandle((unsigned)-12), text, 3, &written, 0); }
void* __stdcall CreateFileW(const unsigned short* path, unsigned access, unsigned sharing, void* security, unsigned creation, unsigned attributes, void* templateFile) {
    OpenFile original = (OpenFile)GetProcAddress(GetModuleHandleA("kernel32.dll"), "CreateFileW");
    if (!original) { marker('X'); return (void*)-1; }
    void* result = original(path, access, sharing, security, creation, attributes, templateFile);
    if (result != (void*)-1) { file = result; fileLive = 1; marker('O'); }
    return result;
}
void* __stdcall FindFirstFileW(const unsigned short* path, void* data) {
    OpenFind original = (OpenFind)GetProcAddress(GetModuleHandleA("kernel32.dll"), "FindFirstFileW");
    if (!original) { marker('X'); return (void*)-1; }
    void* result = original(path, data);
    if (result != (void*)-1) { directory = result; directoryLive = 1; marker('E'); }
    return result;
}
int __stdcall CloseHandle(void* handle) {
    if (handle == file && !fileLive) { marker('X'); return 0; }
    Close original = (Close)GetProcAddress(GetModuleHandleA("kernel32.dll"), "CloseHandle");
    int result = original ? original(handle) : 0;
    if (handle == file) { fileLive = 0; marker(result ? 'F' : 'X'); }
    return result;
}
int __stdcall FindClose(void* handle) {
    if (handle != directory || !directoryLive) { marker('X'); return 0; }
    Close original = (Close)GetProcAddress(GetModuleHandleA("kernel32.dll"), "FindClose");
    int result = original ? original(handle) : 0;
    directoryLive = 0; marker(result ? 'D' : 'X'); return result;
}
"""

            let nativeObject, _ =
                compileWindowsProbe target.Triple (Path.Combine(root, "vendor")) native

            let action =
                match scenario with
                | "failure" -> "fail FileError.Native(77);"
                | "panic" -> "panic;"
                | "explicit" -> "directory.Close(); file.Close(); return 42;"
                | _ -> "return 42;"

            let source =
                $"""module Main;
import Std.Platform.{{Args, Path, File, Directory, FileError}};
func Run(in: Allocator storage): i32 fails FileError {{
    let arguments = Args.Current();
    let filePath = match arguments.GetPath(1) {{ .Some(value) => value, .None => panic, }};
    let directoryPath = match arguments.GetPath(2) {{ .Some(value) => value, .None => panic, }};
    use file = File.OpenRead(filePath);
    let ownedDirectoryPath = Path.ToOwned(directoryPath);
    use directory = Directory.Open(ownedDirectoryPath.AsView());
    {action}
}}
export func Main(in: Allocator storage): i32 {{ return Run() catch {{ .Native(_) => 43, _ => 44, }}; }}
"""

            let sourcePath = Path.Combine(root, "src", "main.buk")
            File.WriteAllText(sourcePath, source)

            let platform =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

            let manifest = Path.Combine(root, "buk.toml")

            File.WriteAllText(
                manifest,
                $"""[package]
name = "file-close"
kind = "executable"
root = "src"
entry = "src/main.buk"
[dependencies]
platform = {{ path = "{platform}" }}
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

            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

            let output = Path.Combine(root, "out")
            let artifact = Service.build manifest output |> Helpers.get
            let filePath = Path.Combine(root, "input.bin")
            File.WriteAllBytes(filePath, [| 0uy; 255uy |])

            let run executable =
                let start =
                    ProcessStartInfo(executable, UseShellExecute = false, RedirectStandardError = true)

                start.ArgumentList.Add(
                    if scenario = "missing-file" then
                        filePath + ".absent"
                    else
                        filePath
                )

                start.ArgumentList.Add(
                    if scenario = "missing-directory" then
                        Path.Combine(root, "absent")
                    else
                        root
                )

                use child = Process.Start start
                let reading = child.StandardError.ReadToEndAsync()

                if not (child.WaitForExit(30000)) then
                    child.Kill(true)
                    child.WaitForExit()
                    failwith "file cleanup probe exceeded 30 seconds"

                let markers = reading.GetAwaiter().GetResult()

                let expectedExit =
                    match scenario with
                    | "normal" -> 42
                    | "explicit" -> 42
                    | "panic" -> 101
                    | _ -> 43

                let expectedMarkers =
                    match scenario with
                    | "missing-file" -> ""
                    | "missing-directory" -> "[O][F]"
                    | _ -> "[O][E][D][F]"

                Assert.True(child.ExitCode = expectedExit, $"exit {child.ExitCode}: {markers}")
                Assert.Equal(expectedMarkers, markers)

            run artifact.ExecutablePath
            File.Delete sourcePath

            let compiled =
                Service.compilePublishedSourceFree
                    target
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes source)
                    [ StableKey.create "Buk.Std.Platform" |> Helpers.get,
                      Path.Combine(output, "Buk.Std.Platform.bki"),
                      [ "Args"; "Path"; "File"; "Directory"; "FileError" ] ]
                |> Helpers.get

            run (
                linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    [ nativeObject ]
                    (Path.Combine(root, "source-free"))
            )

            if scenario = "normal" then
                for owner in [ "File"; "Directory"; "ChildProcess" ] do
                    for afterClose in [ "value.Close();"; "let observed = value;" ] do
                        let negative =
                            $"module Main; import Std.Platform.{{{owner}}}; func Probe(take {owner} value) {{ value.Close(); {afterClose} }} export func Main(): i32 {{ return 42; }}"

                        match
                            Service.compilePublishedSourceFree
                                target
                                (SourceFileId.create 1)
                                (Encoding.UTF8.GetBytes negative)
                                [ StableKey.create "Buk.Std.Platform" |> Helpers.get,
                                  Path.Combine(output, "Buk.Std.Platform.bki"),
                                  [ owner ] ]
                        with
                        | Error(ConsumerDiagnostics diagnostics) ->
                            Assert.Contains(
                                diagnostics,
                                fun diagnostic -> diagnostic.Id = "SEM117" && diagnostic.Stage = "binding"
                            )
                        | result -> failwithf "retired %s owner was not rejected: %A" owner result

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

            let root =
                Path.Combine(repository, "artifacts", "tests", "process-close-" + Guid.NewGuid().ToString("N"))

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
                compileWindowsProbe target.Triple (Path.Combine(probe, "vendor")) native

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
func Run(in: Allocator storage): i32 fails ProcessError {{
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
export func Main(in: Allocator storage): i32 {{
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
                linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    [ nativeObject ]
                    (Path.Combine(root, "source-free"))

            run executable

    [<Theory;
      InlineData("fail .Bad");
      InlineData("{ fail .Bad; }");
      InlineData("fail E.Bad");
      InlineData("{ fail E.Bad; }");
      InlineData("{ let inner: func(): i32 = || 0; return Failing(); }");
      InlineData("With(|| fail .Bad)");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``callback failure context is local beneath an outer catch``(body: string) =
        let source =
            $"module Main; union E {{ Bad }} func Failing(): i32 fails E {{ fail .Bad; }} func With(func action(): i32 fails E): i32 fails E {{ return action(); }} export func Main(): i32 {{ return With(|| {body}) catch {{ .Bad => 42, }}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false, false, false);
      InlineData(false, true, false);
      InlineData(true, false, false);
      InlineData(true, true, false);
      InlineData(false, false, true);
      InlineData(true, true, true);
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``generic callback failure slots infer native errors before conversion``
        (wrapped: bool, block: bool, explicit: bool)
        =
        let expectedFailure = if wrapped then "Wrapped[E]" else "E"
        let nativeFailure = if wrapped then "Wrapped[i32]" else "i32"
        let failure = if wrapped then "Wrapped[i32].Error(42)" else "42"

        let recovery =
            if wrapped then
                ".Error(value) => value"
            else
                "value => value"

        let body = if block then "{ return Failing(); }" else "Failing()"
        let arguments = if explicit then "[i32]" else ""

        let source =
            $"module Main; union Wrapped[E] {{ Error(E) }} func Failing(): i32 fails {nativeFailure} {{ fail {failure}; }} func With[E](func action(): i32 fails {expectedFailure}): i32 fails {expectedFailure} {{ return action(); }} export func Main(): i32 {{ return With{arguments}(|| {body}) catch {{ {recovery}, }}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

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
struct Left { bool Failed;
    func Read(change self, change MutableSpan[u8] buffer): usize fails LeftError {
        if self.Failed { fail LeftError.Bad(17); } self.Failed = true; return 0;
    }
}
struct Right { bool Failed;
    func Read(change self, change MutableSpan[u8] buffer): usize fails RightError {
        if self.Failed { fail RightError.Bad(25); } self.Failed = true; return 0;
    }
}
conform Left to Reader { type Error = LeftError; }
conform Right to Reader { type Error = RightError; }
struct Adapter[R] { R Inner;
    func Read(change self, change MutableSpan[u8] buffer): usize fails R.Error requires R: Reader {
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

        let root =
            Path.Combine(repository, "artifacts", "tests", "reader-adapter-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "model")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let adapterStart = source.IndexOf("struct Adapter[R]", StringComparison.Ordinal)
        let adapterEnd = source.IndexOf("export func Main", StringComparison.Ordinal)
        let adapter = source.Substring(adapterStart, adapterEnd - adapterStart)
        let librarySource = Path.Combine(library, "src", "adapter.buk")

        let libraryText =
            if scenario = "implied" then
                "module Reader.Model; export interface Gate {} export interface Strong requires Self: Gate {} export interface Readable { func Read(self): i32; } export struct Token { bool Flag; } conform Token to Gate; conform Token to Strong; export struct Adapter[T] { i32 Value; export func Read(self): i32 requires T: Gate { return self.Value; } } conform[T] Adapter[T] to Readable requires T: Strong;"
            elif scenario = "recursive" then
                "module Reader.Model; export interface Gate {} export interface Ready {} export interface Readable { func Read(self): i32; } export struct Token { bool Flag; } conform Token to Gate; export struct Wrapped[T] { T Value; } conform[T] Wrapped[T] to Ready requires T: Gate; export struct Adapter[T] { i32 Value; export func Read(self): i32 requires Wrapped[T]: Ready { return self.Value; } } conform[T] Adapter[T] to Readable requires T: Gate;"
            elif scenario = "unused" then
                "module Reader.Model; export interface Gate { func Open(self): i32; } export interface Readable { func Read(self): i32; } export struct Adapter[T] { i32 Value; export func Read(self): i32 { return self.Value; } } conform[T] Adapter[T] to Readable requires T: Gate;"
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
                "module Main; import Reader.Model.{Adapter,Token,Gate,Strong,Readable}; func ReadOne[R](R value): i32 requires R: Readable { return value.Read(); } func Bridge[T](Adapter[T] value): i32 requires T: Strong { return ReadOne(value); } export func Main(): i32 { let value = Adapter[Token] { Value: 42 }; return Bridge(value); }"
            elif scenario = "recursive" then
                "module Main; import Reader.Model.{Adapter,Token}; export func Main(): i32 { let value = Adapter[Token] { Value: 42 }; return value.Read(); }"
            elif scenario = "unused" then
                "module Main; import Reader.Model.{Adapter}; export func Main(): i32 { let value = Adapter[i32] { Value: 42 }; return value.Read(); }"
            elif scenario = "bytes" then
                """module Main;
import Std.IO.{ReadUpTo}; import Reader.Model.{Adapter};
import Std.Platform.{Args,File,FileError,PathView};
func CloseReader(take Adapter[File] reader) [noalloc, no_panic, no_trap] { reader.Inner.Close(); }
@must_drop struct Input {
    Adapter[File] Reader;
    @cleanup func Close(take self) { CloseReader(take self.Reader); }
}
func Check(PathView path): i32 fails FileError {
    var bytes: [u8; 2] = [13,29]; var buffer = bytes.AsMutableSpan();
    use input = Input { Reader: Adapter[File] { Inner: File.OpenRead(path) } };
    let count = ReadUpTo(change input.Reader, change buffer) catch { _ => 99, };
    let eof = input.Reader.Read(change buffer) catch { _ => 99, };
    if count != 1 or eof != 0 { return 1; }
    if bytes[0] != 42 or bytes[1] != 29 { return 2; }
    return 42;
}
func Run(in: Allocator storage): i32 fails FileError {
    let arguments = Args.Current();
    return match arguments.GetPath(1) { .None => 0, .Some(path) => Check(path), };
}
export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"""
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
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        run executable

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "BorrowCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``returned and stored backing stay independent through published generic carriers``(fallible: bool) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "returned-store-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "model")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "module Borrow.Model; export view struct Envelope { Span[u8] Saved; } export view struct Outer { Envelope Inner; } export func Wrap[T](Span[u8] borrowed, T marker): Outer { return Outer { Inner: Envelope { Saved: borrowed } }; }"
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
view struct Input {{ Span[u8] Saved; usize Count;
    func Read(change self, change MutableSpan[u8] buffer): usize fails i32 {{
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
func Save(change Input destination, Outer borrowed): Span[u8]{failure} {{ {store} {finish} }}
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
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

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
view struct Input {{ Span[u8] Saved; usize Count;
    func Read(change self, change MutableSpan[u8] buffer): usize fails i32 {{ {body} }}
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

        let root =
            Path.Combine(repository, "artifacts", "tests", "change-retention-" + Guid.NewGuid().ToString("N"))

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
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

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

    [<Theory;
      InlineData("func With(i32 value, func action(i32): i32): i32 { return action(value); } export func Main(): i32 { let value = 1; let result = With(21, |value| { return With(value, |value| { return value + 21; }); }); if value != 1 { return 0; } return result; }");
      InlineData("func Dispatch(func take action(): i32 fails i32): i32 fails i32 { return action(); } func Compose[T](T value, func take action(T): i32 fails i32): i32 fails i32 { return Dispatch(|| { return action(value); }); } export func Main(): i32 { return Compose(42, |value| { return value; }) catch { error => error, }; }");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``block callbacks compose nested parameters and generic Take callables``(declarations: string) =
        let root = Helpers.tempSourcePackage ("module Main; " + declarations)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("return 21;");
      InlineData("Fail(); return 0;");
      InlineData("let value = Fail() catch { error => error, }; return value;");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``block callbacks isolate outer Take owners on return and failure``(body: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Consume(take Resource owner): i32 {{ let value = owner.Value; owner.Close(); return value; }} func Fail(): i32 fails i32 {{ fail 21; }} func With(func action(): i32 fails i32): i32 fails i32 {{ return action(); }} func Run(take Resource owner): i32 {{ use saved = take owner; let result = With(|| {{ {body} }}) catch {{ error => error, }}; return Consume(take saved) + result; }} export func Main(): i32 {{ use owner = Resource {{ Value: 21 }}; return Run(take owner); }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("var local = 20; while local < 22 { local = local + 1; } value = local; return value + 20;", 22);
      InlineData("defer { value = 42; } return 42;", 42);
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``block callbacks infer statement and defer authority``(body: string, changed: int) =
        let source =
            $"module Main; func Apply(func change action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ var value = 0; let result = Apply(|| {{ {body} }}); if value == {changed} {{ return result; }} return 0; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``scoped closure composition traverses callable invocation arguments``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; type Work = scoped func(): i32; type Runner = scoped func(Work): i32; func Value(): i32 { return 42; } func Apply(Work action): i32 { return action(); } func Compose(Work action, Runner dispatch): i32 { return dispatch(|| action()); } export func Main(): i32 { return Compose(Value, Apply); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Callable");
      Trait("Category", "BorrowCore");
      Trait("Category", "Native")>]
    member _.``outer Change respects a live callable loan``(loan: bool) =
        let calls =
            if loan then
                "let result = Run(change action); return result + relay() - 42;"
            else
                "let first = relay(); let result = Run(change action); return first + result - 42;"

        let source =
            $"module Main; type Action = scoped func change(): i32; func Run(change Action action): i32 {{ return action(); }} export func Main(): i32 {{ var state = 0; var action: Action = || {{ state = 42; return state; }}; var relay: Action = || action(); {calls} }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok artifact when not loan -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Ok _ -> failwith "outer Change bypassed a live callable loan"
        | Error(UserDiagnostics diagnostics) when loan ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error failure -> failwithf "unexpected callable loan result: %A" failure

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``scoped callbacks compose with principal Change captures``(generic: bool) =
        let parameters, payload = if generic then "[T]", "T" else "", "Cell"

        let source =
            $"module Main; struct Cell {{ i32 Value; }} func Add42(change Cell value): i32 {{ value.Value = value.Value + 42; return value.Value; }} func Apply(func change work(): i32): i32 {{ return work(); }} func Mutate{parameters}(change {payload} value, func action(change {payload}): i32): i32 {{ return Apply(|| action(change value)); }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; Mutate(change cell, |value| Add42(change value)); return cell.Value; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``left deep binary closure binds explains and executes``() =
        let declarations =
            [ 0..79 ]
            |> List.map (fun index -> $"let value{index} = {index + 1};")
            |> String.concat " "

        let expression =
            [ 0..79 ] |> List.map (fun index -> $"value{index}") |> String.concat " + "

        let root =
            Helpers.tempSourcePackage
                $"module Main; export func Main(): i32 {{ {declarations} let action: func(): i32 = || {expression}; if action() == 3240 {{ return 42; }} return 0; }}"

        let manifest = Path.Combine(root, "buk.toml")
        let report = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.Empty(report.Diagnostics)

        let captures =
            report.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Equal(80, captures.Length)
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``nested Copy capture stores a structural snapshot``() =
        let source =
            "module Main; struct Pair { i32 Left; i32 Right; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { var value = Pair { Left: 20, Right: 22 }; let action: func(): i32 = [copy value] || Apply([copy value] || value.Left + value.Right); value.Left = 99; return action(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Native")>]
    [<InlineData("")>]
    [<InlineData("change ")>]
    [<InlineData("take ")>]
    member _.``explicit Copy capture snapshots mutable storage``(invocation: string) =
        let invoke =
            if invocation = "take " then
                "action() + 21"
            else
                "action() + action()"

        let source =
            $"module Main; func Read(take i32 value): i32 {{ return value; }} export func Main(): i32 {{ var value = 21; var action: func {invocation}(): i32 = [copy value] || Read(take value); value = 99; if value != 99 {{ return 0; }} return {invoke}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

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
            $"module Main; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None, Other }} func Make(): Wrap {{ return {value}; }} func Consume(take R value): i32 {{ let result = value.Value; value.Close(); return result; }} export func Main(): i32 {{ {body} }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``empty case field update transfers one resource payload``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } union State { Empty, Ready(Resource) } struct Holder { State State; @cleanup func Close(take self) { Consume(take self.State); return; } } func Consume(take State state): i32 { return match state { .Empty => 0, .Ready(value) => Read(take value), }; } func Read(take Resource value): i32 { let result = value.Value; value.Close(); return result; } func Roundtrip(take Resource value): Resource { return take value; } func Restore(change Resource value) { value = Roundtrip(take value); return; } func Fill(change Holder holder, take Resource value) { if holder.State is .Empty { holder.State = State.Ready(take value); } else { value.Close(); } return; } export func Main(): i32 { use holder = Holder { State: State.Empty }; use value = Resource { Value: 42 }; Restore(change value); Fill(change holder, take value); return Consume(take holder.State); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Projection")>]
    member _.``source free callable layout authentication rejects stale two word contracts``() =
        let model =
            "module Model; export type Action = func(i32): i32; func Local(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage model

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse model
            |> Binding.bindPackageModule "callablemodel" None None None context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "callablemodel" |> Helpers.get

        let projected =
            Projection.projectModule package ProjectionCohort.current builtins bound hir [] None None
            |> Helpers.get

        let required =
            Projection.tryPublicAbiTypeKeys projected.Declarations projected.TypeApplications projected.FixedArrays
            |> Helpers.get
            |> Set.toList

        Assert.NotEmpty(required)

        let callable =
            projected.Declarations
            |> List.filter (fun value ->
                match value.Shape with
                | TypeDeclaration { Kind = CallableTypeContract _ } -> true
                | _ -> false)
            |> Assert.Single

        Assert.Equal<StableKey list>([ callable.DeclarationKey ], required)
        let signer, trust = ProjectionAuthority.createEphemeral ()
        let host = Target.admittedHost () |> Helpers.get

        let source =
            "module Main; import Model.{Action}; export func Main(): i32 { let action: Action = |value| value; return action(42); }"

        for size in [ 16; 24 ] do
            let overlay =
                Projection.targetOverlay
                    host.Triple
                    64
                    (required |> List.map (fun key -> key, { Size = size; Alignment = 8 }))

            let path = Path.Combine(root, string size + ".bki")

            Projection.emit signer path { projected with Targets = [ overlay ] }
            |> Helpers.get
            |> ignore

            let dependency =
                Service.loadSourceFreeDependency trust package ProjectionCohort.current path
                |> Helpers.get

            let names =
                projected.Declarations
                |> List.filter (fun value -> value.Name = "Action")
                |> List.map _.DeclarationKey

            Assert.NotEmpty(names)

            match
                Service.compileSourceFreeConsumer
                    host
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes source)
                    names
                    dependency
            with
            | Error(ConsumerVerification problem) when size = 16 ->
                Assert.Contains("BKI503", problem)
                Assert.Contains(StableKey.value callable.DeclarationKey, problem)
            | Ok compiled when size = 24 -> Assert.NotEmpty(compiled.Artifact.ObjectBytes)
            | other -> failwithf "unexpected callable layout outcome for %d: %A" size other

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "SemanticCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``contextual closure parameters execute through source free generic capsules``(block: bool) =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-closure-context-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for path in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(path, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "model.buk")
        let libraryManifest = Path.Combine(library, "buk.toml")
        File.WriteAllText(libraryManifest, "[package]\nname = \"closuremodel\"\nkind = \"library\"\nroot = \"src\"\n")

        let model =
            "module Closure.Model; export type Changing = scoped func change(): i32; export func RepeatChange(func change action(): i32): i32 { return action() + action(); } export func Set(change i32 value): i32 { value = 42; return value; } export func ApplyChange(func action(change i32): i32): i32 { var value = 0; return action(change value); } export interface Setter { func Set(change self): i32; } export struct Cell { i32 Value; func Set(change self): i32 { self.Value = 42; return self.Value; } } conform Cell to Setter; export func Mutate[T](change T value): i32 requires T: Setter { var work: func change(): i32 = || value.Set(); return work(); } export func Snapshot[T](take T value, i32 seed): T { var snapshot = seed; let read: func(): i32 = [copy snapshot] || snapshot; snapshot = 99; if read() != seed { panic; } return take value; } func ApplyNested(func change work(): i32): i32 { return work(); } export func Compose[T](change T value, func action(change T): i32): i32 { return ApplyNested(|| action(change value)); } export func Through[T](take T value): T { let work: func(take T): T = |item| take item; let result = work(take value); let send: func take(): T = || take result; return send(); }"

        let model =
            model
            + " func Seed[T](T marker): i32 { return 42; } export func NestedCall[T](T marker, func action(i32): i32): i32 { return action(Seed(marker)); } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Acquire[T](T marker): Resource { return Resource { Value: 42 }; } export func ThroughUse[T](T marker): i32 { use resource = Acquire(marker); return resource.Value; }"

        let model =
            if block then
                model
                    .Replace("|| value.Set()", "|| { return value.Set(); }")
                    .Replace("|| action(change value)", "|| { let result = action(change value); return result; }")
                    .Replace("|item| take item", "|item| { return take item; }")
                    .Replace("|| take result", "|| { return take result; }")
            else
                model

        File.WriteAllText(
            librarySource,
            model
                .Replace("|item|", "|take item|")
                .Replace("= || value.Set()", "= [change value] || value.Set()")
                .Replace("= || take result", "= [take result] || take result")
                .Replace("= || { return value.Set(); }", "= [change value] || { return value.Set(); }")
                .Replace("= || { return take result; }", "= [take result] || { return take result; }")
        )

        let explicitContract =
            Service.semanticExplanation "api" libraryManifest |> Helpers.get

        Assert.True(explicitContract.Diagnostics.IsEmpty, Service.renderSemanticExplanation false explicitContract)
        File.WriteAllText(librarySource, model)

        let inferredContract =
            Service.semanticExplanation "api" libraryManifest |> Helpers.get

        Assert.True(inferredContract.Diagnostics.IsEmpty, Service.renderSemanticExplanation false inferredContract)
        Assert.Equal(explicitContract.PublicContractHash, inferredContract.PublicContractHash)

        let source =
            "module Main; import Closure.Model.{Set,ApplyChange,Through,Mutate,Cell,Snapshot,Compose,NestedCall,ThroughUse,Changing,RepeatChange}; export func Main(): i32 { var count = 20; var action: Changing = || { count = count + 1; return count; }; if RepeatChange(change action) != 43 or count != 22 { return 0; } if NestedCall(true, |value| value) != 42 or NestedCall(7, |value| value) != 42 or ThroughUse(true) != 42 or ThroughUse(7) != 42 { return 0; } let seed = 20; let observe: func(): i32 = || seed; var state = Cell { Value: 0 }; Compose(change state, |value| Set(change value.Value)); if state.Value != 42 { return 0; } state.Value = 0; Mutate(change state); return state.Value + ApplyChange(|value| Set(change value)) + Through(Snapshot(0, 21)) + observe() - 62; }"

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"closureconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let host = Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "closuremodel" |> Helpers.get,
                  Path.Combine(output, "closuremodel.bki"),
                  [ "Set"
                    "ApplyChange"
                    "Through"
                    "Mutate"
                    "Cell"
                    "Snapshot"
                    "Compose"
                    "NestedCall"
                    "ThroughUse"
                    "Changing"
                    "RepeatChange" ] ]
            |> Helpers.get

        for rejectedSource, diagnosticId in
            [ source.Replace("RepeatChange(change action)", "RepeatChange(action)"), "SEM119"
              source.Replace("var action: Changing", "let action: Changing"), "SEM122" ] do
            match
                Service.compilePublishedSourceFree
                    host
                    (SourceFileId.create 2)
                    (Encoding.UTF8.GetBytes rejectedSource)
                    [ StableKey.create "closuremodel" |> Helpers.get,
                      Path.Combine(output, "closuremodel.bki"),
                      [ "Set"
                        "ApplyChange"
                        "Through"
                        "Mutate"
                        "Cell"
                        "Snapshot"
                        "Compose"
                        "NestedCall"
                        "ThroughUse"
                        "Changing"
                        "RepeatChange" ] ]
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
            | Error failure -> failwithf "unexpected source-free outer Change failure: %A" failure
            | Ok _ -> failwith "source-free callable contract lost outer Change authority"

        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(output, "consumer-free" + extension)
        File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)
        let executable = Path.Combine(output, "consumer-free.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                host
                (Helpers.nativeLinker ())
                [ objectPath; Path.Combine(output, "closuremodel" + extension) ]
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        let start =
            ProcessStartInfo(
                plan.LinkerPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        plan.Arguments |> List.iter start.ArgumentList.Add
        use link = Process.Start start
        link.WaitForExit()
        Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())
        Assert.Equal(42, Helpers.run executable)

    [<Theory;
      InlineData(false, 5, 5, 2, 0, false, 5, 3, 5, 42);
      InlineData(false, 5, 3, 2, 0, false, 3, 3, 3, 42);
      InlineData(false, 5, 0, 2, 0, false, 0, 1, 0, 42);
      InlineData(false, 0, 5, 2, 0, false, 0, 0, 0, 42);
      InlineData(false, 5, 5, 1, 0, false, 5, 5, 5, 42);
      InlineData(false, 5, 5, 9, 0, false, 5, 1, 5, 42);
      InlineData(false, 5, 5, 2, 2, false, 99, 2, 2, 42);
      InlineData(false, 5, 5, 2, 0, true, 0, 0, 0, 101);
      InlineData(true, 5, 5, 2, 0, false, 5, 3, 5, 42);
      InlineData(true, 5, 3, 2, 0, false, 3, 3, 3, 42);
      InlineData(true, 5, 0, 2, 0, false, 0, 1, 0, 42);
      InlineData(true, 0, 5, 2, 0, false, 0, 0, 0, 42);
      InlineData(true, 5, 5, 1, 0, false, 5, 5, 5, 42);
      InlineData(true, 5, 5, 9, 0, false, 5, 1, 5, 42);
      InlineData(true, 5, 5, 2, 2, false, 99, 2, 2, 42);
      InlineData(true, 5, 5, 2, 0, true, 0, 0, 0, 101);
      Trait("Category", "Native");
      Trait("Category", "SemanticCore")>]
    member _.``Std IO fills across short reads and preserves buffer after failure``
        (
            readExact: bool,
            capacity: int,
            limit: int,
            chunk: int,
            failAt: int,
            oversized: bool,
            expectedCount: int,
            expectedCalls: int,
            written: int,
            expectedExit: int
        ) =
        let oversized = if oversized then "true" else "false"

        let panicCleanup =
            if expectedExit = 101 then
                "defer { Observe(change buffer); }"
            else
                ""

        let observer =
            if expectedExit <> 101 then
                ""
            elif OperatingSystem.IsWindows() then
                "import Std.Sys.Console.{GetStdHandle, WriteFile}; func Observe(change MutableSpan[u8] buffer) [noalloc, no_panic, no_trap] { var probe = buffer.Mut(); if probe.Count() == "
                + string capacity
                + " { unsafe \"non-throwing cleanup trace uses the authenticated native sink; ordinary Output may Panic\" { let text = \"buffer-live\\n\"; let amount = Out[u32].Create(); WriteFile(GetStdHandle(4294967285), text.AsBytes().AsPointer(), 12, amount, NullableMutPtr[C.Void].Null()); } } }"
            else
                "import Std.Sys.Console.{write}; func Observe(change MutableSpan[u8] buffer) [noalloc, no_panic, no_trap] { var probe = buffer.Mut(); if probe.Count() == "
                + string capacity
                + " { unsafe \"non-throwing cleanup trace uses the authenticated native sink; ordinary Output may Panic\" { let text = \"buffer-live\\n\"; const TraceBytes: usize = 12; write(1, text.AsBytes().AsPointer(), C.Size.From(TraceBytes)); } } }"

        let readOperation =
            if readExact then
                let expectedOutcome =
                    if failAt > 0 then 2
                    elif expectedCount < capacity then 1
                    else 0

                $"let (outcome, count) = match attempt ReadExact(change input, change buffer) {{ .Ok(_) => (0, buffer.Count()), .Err(error) => match error {{ .Reader(native) => match native {{ .Native(23) => (2, 99), _ => (3, 0), }}, .UnexpectedEof(actual) => (1, actual), }}, }}; if outcome != {expectedOutcome} {{ return 0; }}"
            else
                "let count = ReadUpTo(change input, change buffer) catch { .Native(23) => 99, _ => 0, };"

        let source =
            $"""module Main;
import Std.IO.{{Reader, ReadUpTo, ReadExact, ReadExactError}};
import Std.Kernel.{{From, Result}};
import Std.Platform.{{Args, File, FileError, PathView}};
{observer}
@must_drop struct Input {{
    File File;
    usize Calls;
    usize Position;
    usize Limit;
    @cleanup func Close(take self) {{ self.File.Close(); }}
    func Read(change self, change MutableSpan[u8] buffer): usize fails FileError {{
        self.Calls = self.Calls + 1;
        if self.Calls == {failAt} {{ fail FileError.Native(23); }}
        if {oversized} {{ return buffer.Count() + 1; }}
        var count: usize = {chunk};
        if count > buffer.Count() {{ count = buffer.Count(); }}
        if count > self.Limit - self.Position {{ count = self.Limit - self.Position; }}
        var borrowed = buffer.Mut();
        let (destination, unused) = borrowed.SplitAtMut(count);
        let read = self.File.Read(change destination);
        self.Position = self.Position + read;
        return read;
    }}
}}
conform Input to Reader {{ type Error = FileError; }}
func Check(PathView path): i32 fails FileError {{
    var bytes: [u8; 7] = [99; 7];
    var whole = bytes.AsMutableSpan();
    let (before, rest) = whole.SplitAtMut(1);
    let (buffer, after) = rest.SplitAtMut({capacity});
    use input = Input {{ File: File.OpenRead(path), Calls: 0, Position: 0, Limit: {limit} }};
    {panicCleanup}
    {readOperation}
    if count != {expectedCount} or input.Calls != {expectedCalls} {{ return 0; }}
    if buffer.Count() != {capacity} or input.Position != {written} {{ return 0; }}
    input.Limit = {written};
    let second = ReadUpTo(change input, change buffer) catch {{ _ => 99, }};
    if second != 0 {{ return 0; }}
    var index: usize = 0;
    while index < 7 {{
        var expected: u8 = 99;
        if index > 0 and index <= {written} {{ let sequence: [u8; 7] = [99, 1, 2, 3, 4, 5, 99]; expected = sequence[index]; }}
        if bytes[index] != expected {{ return 0; }}
        index = index + 1;
    }}
    return 42;
}}
func Run(in: Allocator storage): i32 fails FileError {{
    let arguments = Args.Current();
    return match arguments.GetPath(1) {{ .None => 0, .Some(path) => Check(path), }};
}}
export func Main(in: Allocator storage): i32 {{ return Run() catch {{ _ => 0, }}; }}"""

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "io-short-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        let dependencies =
            [ "io", "Std.IO"
              "kernel", "Std.Kernel"
              "platform", "Std.Platform"
              "console", "Std.Sys.Console" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"io-short\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + dependencies
            + "\n"
        )

        File.AppendAllText(manifest, "\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n")

        Service.grantResolvedAuthority manifest ("io-short" :: Helpers.platformAuthorityPackages)
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        let input = Path.Combine(root, "input.bin")
        File.WriteAllBytes(input, [| 1uy; 2uy; 3uy; 4uy; 5uy |])

        let run executable =
            let start =
                ProcessStartInfo(executable, UseShellExecute = false, RedirectStandardOutput = true)

            start.ArgumentList.Add input
            use child = Process.Start start
            let output = child.StandardOutput.ReadToEnd()
            child.WaitForExit()
            Assert.Equal(expectedExit, child.ExitCode)
            Assert.Equal((if expectedExit = 101 then "buffer-live\n" else ""), output)

        run artifact.ExecutablePath

        if failAt = 2 || (readExact && expectedExit = 42) then
            let publishedPackages =
                [ "Buk.Std.IO", [ "Reader"; "ReadUpTo"; "ReadExact"; "ReadExactError" ]
                  "Buk.Std.Kernel", [ "Result" ]
                  "Buk.Std.Platform", [ "Args"; "File"; "FileError"; "PathView" ] ]
                |> List.map (fun (name, declarations) ->
                    StableKey.create name |> Helpers.get, Path.Combine(root, "out", name + ".bki"), declarations)

            let compiled =
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 78)
                    (Encoding.UTF8.GetBytes source)
                    publishedPackages
                |> Helpers.get

            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))
            |> run

    [<Theory;
      InlineData(true);
      InlineData(false);
      Trait("Category", "SemanticCore");
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``ReadExact transports owned reader errors through published capsules``(mustDrop: bool) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "io-owned-" + Guid.NewGuid().ToString("N"))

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
{ownership} struct Fault {{ i32 Code; {cleanup} }}
struct Input {{ i32 Calls; }}
conform Input to Reader {{
    type Error = Fault;
    func Read(change self, change MutableSpan[u8] buffer): usize fails Fault {{
        self.Calls = self.Calls + 1;
        fail Fault {{ Code: 23 }};
    }}
}}
func Consume(take Fault fault): i32 {{
    let code = fault.Code;
    let premature = GetCount() != 0;
    {consume}
    if premature {{ return 0; }}
    return code;
}}
func Recover(take ReadExactError[Fault] error): i32 {{
    return match error {{ .Reader(fault) => Consume(take fault), .UnexpectedEof(count) => 0, }};
}}
func Run(change Input input, change MutableSpan[u8] buffer): i32 fails ReadExactError[Fault] {{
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
            "@link(test) module Counter; export extern unsafe func Record(i32 code): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func Closes(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func Recorded(): i32 [noalloc, no_panic, no_trap]; export func Mark(i32 code) [noalloc, no_panic, no_trap] { unsafe \"test counter records cleanup\" { Record(code); } } export func GetCount(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes cleanup\" { return Closes(); } } export func GetCode(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes payload\" { return Recorded(); } }"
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
            linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                [ nativeObject ]
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``associated reader errors execute through source free generic capsules``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-reader-errors-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for path in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(path, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "reader.buk")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"readermodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            librarySource,
            "module Reader.Model; export interface Reader { type Error; func Read(change self): i32 fails Self.Error; } export func ReadOne[R](change R input): i32 fails R.Error requires R: Reader { return input.Read(); }"
        )

        let source =
            "module Main; import Reader.Model.{Reader,ReadOne}; union LeftError { Left(i32) } union RightError { Right(i32) } struct LeftInput { i32 Code; func Read(change self): i32 fails LeftError { fail LeftError.Left(self.Code); } } struct RightInput { i32 Code; func Read(change self): i32 fails RightError { fail RightError.Right(self.Code); } } conform LeftInput to Reader { type Error = LeftError; } conform RightInput to Reader { type Error = RightError; } export func Main(): i32 { var left = LeftInput { Code: 20 }; var right = RightInput { Code: 22 }; let a = ReadOne(change left) catch { .Left(value) => value, }; let b = ReadOne(change right) catch { .Right(value) => value, }; if a != 20 { return 0; } if b != 22 { return 0; } return a + b; }"

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"readerconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let host = Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "readermodel" |> Helpers.get,
                  Path.Combine(output, "readermodel.bki"),
                  [ "Reader"; "ReadOne" ] ]
            |> Helpers.get

        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(output, "reader-free" + extension)
        File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)
        let executable = Path.Combine(output, "reader-free.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                host
                (Helpers.nativeLinker ())
                [ objectPath; Path.Combine(output, "readermodel" + extension) ]
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        let start =
            ProcessStartInfo(
                plan.LinkerPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        plan.Arguments |> List.iter start.ArgumentList.Add
        use link = Process.Start start
        link.WaitForExit()
        Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())
        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``contextual Drain and OwnedArray parameters preserve callback behavior``() =
        let source =
            "module Main; import Std.Kernel.{Option,CapacityError,Rejected}; func Set(change i32 total, take i32 value) [noalloc, no_panic, no_trap] { total = value; return; } func Ignore() { return; } func AddSeed(change i32 total, i32 seed, take i32 value) [noalloc, no_panic, no_trap] { if seed == 21 { Set(change total, take value); } return; } func Run(in: Allocator storage): i32 fails AllocError { let seed = 21; let values = OwnedArray[i32].Create(2, [copy seed] |index| seed); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; var total = 0; items.Drain([change total, copy seed] |value| AddSeed(change total, seed, take value)); let first = match values.GetChecked(0) { .None => 0, .Some(value) => value, }; let second = match values.GetChecked(1) { .None => 0, .Some(value) => value, }; if first + second == 42 { return total; } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Native")>]
    [<InlineData("var state = Outer { Inner: Inner { Value: 0 } }; Apply(|| Set(change state.Inner.Value)); return state.Inner.Value;")>]
    [<InlineData("var state = 0; let offset = 7; let result = Apply(|| Apply(|| Set(change state) + offset)); if result != 49 { return 0; } return state;")>]
    [<InlineData("var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => Ignore(), }; var clear: func change() = || items.Clear(); clear(); if items.Count() == 0 { return 42; } return 0;")>]
    [<InlineData("let values: [i32; 2] = [20, 42]; let index: usize = 1; let read: func(): i32 = || values[index]; return read();")>]
    member _.``principal captures preserve nested field and collection backing``(body: string) =
        let root =
            Helpers.tempKernelSourcePackage
                $"module Main; import Std.Kernel.{{Option,CapacityError,Rejected}}; struct Inner {{ i32 Value; }} struct Outer {{ Inner Inner; }} func Set(change i32 value): i32 {{ value = 42; return value; }} func Apply(func change action(): i32): i32 {{ return action(); }} func Ignore() {{ return; }} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``package creates a deterministic runnable executable archive``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        let first = Path.Combine(root, "first.zip")
        let second = Path.Combine(root, "second.zip")
        Service.package manifest first |> Helpers.get |> ignore
        let lockPath = Path.Combine(root, "buk.lock")
        let unchanged = DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc)
        File.SetLastWriteTimeUtc(lockPath, unchanged)
        Service.package manifest second |> Helpers.get |> ignore
        Assert.Equal<byte>(File.ReadAllBytes first, File.ReadAllBytes second)
        Assert.Equal(unchanged, File.GetLastWriteTimeUtc lockPath)

        let entryBytes name =
            use archive = ZipFile.OpenRead(first)
            let entry = archive.GetEntry(name) |> Option.ofObj |> Option.get
            use source = entry.Open()
            use destination = new MemoryStream()
            source.CopyTo destination
            destination.ToArray()

        Assert.Equal<byte>(File.ReadAllBytes manifest, entryBytes "buk.toml")
        Assert.Equal<byte>(File.ReadAllBytes lockPath, entryBytes "buk.lock")

        let stable = File.ReadAllBytes first
        Service.package manifest first |> Helpers.get |> ignore
        Assert.Equal<byte>(stable, File.ReadAllBytes first)
        Assert.Empty(Directory.GetFiles(root, "first.zip.*.tmp"))

        let extracted = Path.Combine(root, "package")
        ZipFile.ExtractToDirectory(first, extracted)
        Assert.True(File.Exists(Path.Combine(extracted, "buk.toml")))
        Assert.True(File.Exists(Path.Combine(extracted, "buk.lock")))

        let executable =
            Directory.GetFiles(Path.Combine(extracted, "bin")) |> Array.exactlyOne

        if not (OperatingSystem.IsWindows()) then
            Assert.True((File.GetUnixFileMode executable).HasFlag UnixFileMode.UserExecute)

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
                "module Main; func Build[A](in: A storage): i32 fails AllocError requires A: Allocator { let values = List[i32].Create(1); return 42; } export func Main(in: Allocator storage): i32 { return Build[Allocator]() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``opaque custom Allocator implementation specializes statically``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; opaque CustomAllocator: Allocator; func Build[A](in: A storage): i32 fails AllocError requires A: Allocator { let values = List[i32].Create(1); return 42; } export func Main(in: Allocator storage): i32 { return Build[CustomAllocator]() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``generic StorageDestination without Allocator proof is rejected``() =
        let source =
            "module Main; func Build[A](in: A storage): i32 { return 42; } export func Main(): i32 { return 0; }"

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
                "module Main; func WriteStandardOutputBytes(i32 value): i32 { return value; } export func Main(): i32 { return WriteStandardOutputBytes(42); }"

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
@callconv(.WinApi) @export(.C) export func Worker(NullableMutPtr[C.Void] context): u32 [noalloc, no_panic, no_trap] { return 42; }
func Joined(take NativeThreadHandle handle): i32 { if JoinThread(take handle) { return 42; } return 0; }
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
@export(.C) export func Worker(NullableMutPtr[C.Void] context): NullableMutPtr[C.Void] [noalloc, no_panic, no_trap] { return NullableMutPtr[C.Void].Null(); }
func Joined(take NativeThreadHandle handle): i32 { if JoinThread(take handle) { return 42; } return 0; }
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
                "module Main; struct Cell { i32 Value; export func Create(i32 value): Cell { return Cell { Value: value }; } } export func Main(): i32 { let cell = Cell.Create(42); return cell.Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sys Sync Mutex acquires and releases a real operating system mutex``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "sys-mutex-" + Guid.NewGuid().ToString("N"))

        let mutex =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sys.Sync.Mutex")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"sys-mutex\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmutex = {{ path = \"{mutex}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sys.Sync.Mutex.{NativeMutex}; func Exercise(NativeMutex incoming): i32 { var mutex = incoming; var result = 0; let acquired = match mutex.Lock() { .Acquired => true, .Abandoned => true, _ => false, }; if acquired { if mutex.Unlock() { result = 42; } } unsafe \"the low-level test owns the token returned by its unsafe creation call\" { mutex.CloseInPlace(); } return result; } export func Main(): i32 { let created = unsafe \"the test accepts ownership of one native mutex token\" { NativeMutex.Create() }; return match created { .Created(mutex) => Exercise(mutex), .Failed(error) => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel"; "Buk.Std.Sys.Sync.Mutex" ]
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sync Mutex scopes mutable access over the native mutex``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "std-sync-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-sync\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; union Error { Bad } struct Cell { i32 Value; } func Write(MutView[Cell] value): i32 { value.Value = 20; return value.Value; } func Set(change Cell value): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { value.Value = 42; return value.Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Use(take Mutex[Cell] incoming): i32 fails Error { use mutex = Keep(take incoming); { use guard = mutex.Lock(); let first = Write(guard.Value()); } let result = mutex.WithLock(Set); mutex.Release(); return result; } export func Main(): i32 { return match Mutex[Cell].Create(Cell { Value: 0 }) { .Created(mutex) => Use(take mutex) catch { .Bad => 0, }, .NotCreated(failure) => failure.Error, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``concurrency map records nested canonical lock order``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "lock-order-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-order\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; struct Cell { i32 Value; } func Ordered(change Mutex[Cell] first, change Mutex[Cell] second) { { use firstGuard = first.Lock(); use secondGuard = second.Lock(); } return; } func Nested(change Mutex[Cell] first, change Mutex[Cell] second) { Ordered(change first, change second); return; } export func Main(): i32 { return 42; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "2",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``lock-order summaries propagate through a long call chain``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "lock-chain-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-chain\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        let chain =
            [ for index in 0..127 ->
                  let target = if index = 127 then "Ordered" else $"Step{index + 1}"
                  $"func Step{index}(change Mutex[Cell] first, change Mutex[Cell] second) {{ {target}(change first, change second); return; }}" ]
            |> String.concat " "

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            $"module Main; import Std.Sync.{{Mutex}}; struct Cell {{ i32 Value; }} func Ordered(change Mutex[Cell] first, change Mutex[Cell] second) {{ {{ use firstGuard = first.Lock(); use secondGuard = second.Lock(); }} return; }} {chain} export func Main(): i32 {{ return 42; }}"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "129",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``nested explicit guard release retires the held lock``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "lock-release-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-release\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; struct Cell { i32 Value; } func Released(change Mutex[Cell] first, change Mutex[Cell] second) { use firstGuard = first.Lock(); { firstGuard.Release(); } use secondGuard = second.Lock(); return; } export func Main(): i32 { return 0; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "0",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Projection")>]
    member _.``concurrency map composes authenticated source-free lock order``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "lock-order-source-free-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        let sync =
            Path.GetRelativePath(library, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let toolSync =
            Path.GetRelativePath(tool, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        for directory in [ library; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            $"[package]\nname = \"lock-order-library\"\nversion = \"0.1.0\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(library, "src", "library.buk"),
            "module Lock.Order; import Std.Sync.{Mutex}; export struct Cell { i32 Value; } export func Ordered(change Mutex[Cell] first, change Mutex[Cell] second) { { use firstGuard = first.Lock(); use secondGuard = second.Lock(); } return; }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            $"[package]\nname = \"lock-order-tool\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nordered = {{ path = \"../library\", version = \"0.1.0\" }}\nsync = {{ path = \"{toolSync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Lock.Order.{Cell, Ordered}; import Std.Sync.{Mutex}; func Probe(change Mutex[Cell] first, change Mutex[Cell] second) { Ordered(change first, change second); return; } export func Main(): i32 { return 42; }"
        )

        Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let report =
            Service.semanticReport "concurrency" (Path.Combine(tool, "buk.toml"))
            |> Helpers.get

        let summary =
            report.Facts |> List.find (fun fact -> fact.Kind = "lock-order-summary")

        Assert.Equal(
            Some "1",
            summary.Properties
            |> List.tryPick (fun (name, value) -> if name = "edge-count" then Some value else None)
        )

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``definite recursive mutex acquisition is diagnosed``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "lock-recursion-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"lock-recursion\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Mutex}; struct Cell { i32 Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Run(take Mutex[Cell] incoming): i32 { use mutex = Keep(take incoming); use first = mutex.Lock(); use second = mutex.Lock(); return 0; } export func Main(): i32 { return match Mutex[Cell].Create(Cell { Value: 0 }) { .Created(mutex) => Run(take mutex), .NotCreated(failure) => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM305")
        | other -> failwithf "expected definite lock recursion diagnostic, got %A" other

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``concurrency map separates proven dynamic and unknown classifications``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "lock-classification-" + Guid.NewGuid().ToString("N"))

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
            "module Main; import Std.Sync.{Mutex}; struct Cell { i32 Value; } func Dynamic(change Mutex[Cell] first, change Mutex[Cell] second) { { use a = first.Lock(); use b = second.Lock(); } { use b = second.Lock(); use a = first.Lock(); } return; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Proven(take Mutex[Cell] firstIncoming, take Mutex[Cell] secondIncoming) { use first = Keep(take firstIncoming); use second = Keep(take secondIncoming); { use a = first.Lock(); use b = second.Lock(); } { use b = second.Lock(); use a = first.Lock(); } first.Release(); second.Release(); return; } func Unknown(change Mutex[Cell] value, func callback(): Unit) { use guard = value.Lock(); callback(); return; } export func Main(): i32 { return 0; }"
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

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Shared Atomic supports real interior synchronization``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "shared-atomic-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"shared-atomic\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{LoadOrder, StoreOrder}; struct State { Atomic[i32] Value; } func Run(in: Allocator storage): i32 fails AllocError { use owner = Shared[State].Create(State { Value: Atomic[i32].Create(0) }); use other = owner.Retain(); owner.Get().Value.Store(42, order: StoreOrder.Release); let result = other.Get().Value.Load(order: LoadOrder.Acquire); owner.Release(); other.Release(); return result; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sync RwLock scopes native shared and exclusive access``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "std-rwlock-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-rwlock\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{RwLock}; union Error { Bad } struct Cell { i32 Value; } func Write(MutView[Cell] value, i32 replacement): i32 { value.Value = replacement; return value.Value; } func Set(change Cell value): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { value.Value = 42; return value.Value; } func Read(Cell value): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { return value.Value; } func Keep(take RwLock[Cell] value): RwLock[Cell] { return take value; } func Use(take RwLock[Cell] incoming): i32 fails Error { use lock = Keep(take incoming); { use readGuard = lock.ReadLock(); let first = readGuard.Value().Value; } { use writeGuard = lock.WriteLock(); let second = Write(writeGuard.Value(), 20); } let changed = lock.WithWrite(Set); let observed = lock.WithRead(Read); let inner = lock.IntoInner(); return match inner { .Healthy(value) => changed + observed + value.Value - 84, .Poisoned(value) => value.Value, }; } export func Main(): i32 { return match RwLock[Cell].Create(Cell { Value: 0 }) { .Created(lock) => Use(take lock) catch { .Bad => 1, }, .NotCreated(failure) => failure.Error, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Std Sync Once retries typed failure then initializes exactly once``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "std-once-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-once\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{Once}; union Error { Bad } struct Cell { i32 Value; } func FailFirst(): Cell fails Error { fail Error.Bad; } func First(): Cell fails Error { return Cell { Value: 21 }; } func Second(): Cell fails Error { return Cell { Value: 42 }; } func Run(): i32 fails Error { use once = Once[Cell].Create(); let first = once.GetOrInit(FailFirst) catch { .Bad => once.GetOrInit(First), }; let snapshot = first.Value; let second = once.GetOrInit(Second); let result = snapshot + second.Value; once.Release(); return result; } export func Main(): i32 { return Run() catch { .Bad => 0, }; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Atomic operations preserve requested LLVM orders and execute natively``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "std-atomic-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-atomic\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{CompareExchange, CompareFailureOrder, LoadOrder, RmwOrder, StoreOrder, WeakCompareExchange}; export func Main(): i32 { if not Atomic[i32].IsAlwaysLockFree() { return 0; } let counter = Atomic[i32].Create(1); let first = counter.Load(LoadOrder.Acquire); counter.Store(20, StoreOrder.Release); let added = counter.FetchAdd(2, RmwOrder.AcqRel); let exchanged = counter.Exchange(40, RmwOrder.SeqCst); let strong = counter.CompareExchange(40, 42, RmwOrder.SeqCst, CompareFailureOrder.Acquire); let weak = counter.CompareExchangeWeak(99, 0, RmwOrder.Acquire, CompareFailureOrder.Acquire); let strongValue = match strong { .Exchanged(value) => value, .Mismatch(value) => 0, }; let weakValue = match weak { .Exchanged(value) => 0, .Mismatch(value) => value, .Spurious(value) => value, }; return first + added + exchanged + strongValue + weakValue + counter.Load(LoadOrder.SeqCst) - 125; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("load atomic i32", artifact.LlvmText)
        Assert.Contains("atomicrmw add", artifact.LlvmText)
        Assert.Contains("cmpxchg", artifact.LlvmText)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``Atomic compare exchange rejects an invalid failure order at binding``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "std-atomic-order-" + Guid.NewGuid().ToString("N"))

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"std-atomic-order\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Sync.{CompareExchange, CompareFailureOrder, RmwOrder}; export func Main(): i32 { let value = Atomic[i32].Create(1); let result = value.CompareExchange(1, 2, RmwOrder.Release, CompareFailureOrder.Acquire); return 0; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error problem -> Assert.Contains("SEM304", string problem)
        | Ok _ -> failwith "invalid compare-exchange order pair was admitted"

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value invokes a named function``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Set(change i32 value): i32 { value = 42; return value; } func Apply(func action(change i32): i32 [no_panic, no_trap]): i32 { var value = 0; return action(change value); } export func Main(): i32 { return Apply(Set); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``callable panic and trap ceilings are independent``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func PanicCeiling(): i32 [noalloc, no_panic] { if false { trap; } return 20; } func TrapCeiling(): i32 [noalloc, no_trap] { if false { panic; } return 22; } func Apply(func left(): i32 [no_panic], func right(): i32 [no_trap]): i32 { return left() + right(); } export func Main(): i32 { return Apply(PanicCeiling, TrapCeiling) + Apply(|| PanicCeiling(), || TrapCeiling()); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(84, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``suspending callable preserves explicit await``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Value(): i32 suspends { return 42; } func Apply(func action(): i32 suspends): i32 { return await action(); } export func Main(): i32 { return await Apply(Value); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``callable invocation kinds widen monotonically``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Change(func change action(): i32): i32 { return action(); } func Take(func take action(): i32): i32 { return action(); } export func Main(): i32 { var first: scoped func(): i32 = || 20; var second: scoped func change(): i32 = || 22; return Change(change first) + Take(take second); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value invokes a capturing closure``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Apply(func action(i32): i32 [no_panic, no_trap]): i32 { return action(2); } export func Main(): i32 { let answer = 42; return Apply([answer] |value| answer); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native"); Trait("Category", "Callable")>]
    member _.``implicit closure capture traverses an invoked callable``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Value(): i32 { return 42; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { let outer: scoped func(): i32 = Value; return Apply(|| outer()); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value preserves typed failure``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union E { Bad } func Fail(): i32 fails E { fail E.Bad; } func Apply(func action(): i32 fails E [no_panic, no_trap]): i32 fails E { return action(); } export func Main(): i32 { return Apply(Fail) catch { .Bad => 42, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``scoped callable value preserves panic``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Boom(): i32 { panic; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { return Apply(Boom); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``func change callable mutates its environment``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Set(change i32 value): i32 { value = 42; return value; } func Apply(func change action(): i32 [no_panic, no_trap]): i32 { return action(); } export func Main(): i32 { var state = 0; var action: no_panic no_trap func change(): i32 = || Set(change state); Apply(change action); return state; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``func take callable consumes its environment``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Apply(func take action(): i32 [no_panic, no_trap]): i32 { return action(); } export func Main(): i32 { let answer = 42; return Apply(take [take answer] || answer); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``multiple direct public dependencies compile and link once``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-multi-dependency-" + Guid.NewGuid().ToString("N"))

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

    [<Fact; Trait("Category", "Native")>]
    member _.``counterfeit Std package names receive no compiler primitive authority``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-counterfeit-std-" + Guid.NewGuid().ToString("N"))

        let memory = Path.Combine(root, "memory")
        let sys = Path.Combine(root, "sys")
        let tool = Path.Combine(root, "tool")

        for directory in [ memory; sys; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(memory, "buk.toml"),
            "[package]\nname = \"Buk.Std.Memory\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(memory, "src", "memory.buk"),
            "module Std.Memory; func TrustedUtf8View(Span[u8] bytes): StringView { return \"\"; } export func Probe(): usize { let bytes: [u8; 1] = [255]; let text = TrustedUtf8View(bytes.AsSpan()); return text.ByteLength(); }"
        )

        File.WriteAllText(
            Path.Combine(sys, "buk.toml"),
            "[package]\nname = \"Buk.Std.Sys\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(sys, "src", "sys.buk"),
            "module Std.Sys; export func CurrentProcessId(): usize { return 42; }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"counterfeit-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmemory = { path = \"../memory\" }\nsys = { path = \"../sys\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Std.Memory.{Probe}; import Std.Sys.{CurrentProcessId}; export func Main(): i32 { if Probe() != 0 { return 0; } if CurrentProcessId() != 42 { return 0; } return 42; }"
        )

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Std Platform console writes through its authenticated Sys dependency``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, ".buk", "tests", "buk-sys-" + Guid.NewGuid().ToString("N"))

        let tool = Path.Combine(root, "tool")
        Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore

        let platformPath =
            Path.GetRelativePath(tool, Path.Combine(repository, "lib", "Std.Platform"))

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            """module Main;

import Std.Platform.{ConsoleError, ErrorOutput, MonotonicNow, MonotonicTicksPerSecond, Output, Process, Since};

func WriteDirect(): i32 fails ConsoleError
{
    let output = Output.Standard;
    let error = ErrorOutput.Standard;
    output.Write("Buk stdout λ😀");
    error.Write("Buk stderr λ😀");
    return 42;
}

export func Main(): i32
{
    if Process.CurrentId() == 0 { return 0; }
    let before = MonotonicNow();
    let elapsed = Since(MonotonicNow(), before);
    if MonotonicTicksPerSecond() <= 0 { return 0; }
    if elapsed.IsNegative() { return 0; }
    return WriteDirect() catch { _ => 0, };
}
"""
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            $"[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{platformPath.Replace('\\', '/')}\", version = \"0.1.0\" }}\n"
        )

        Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let start =
            ProcessStartInfo(
                artifact.ExecutablePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            )

        let inputPath = Path.Combine(root, "🐕-input.bin")
        File.WriteAllBytes(inputPath, Encoding.UTF8.GetBytes("Buk"))
        let scanPath = Path.Combine(root, "scan")
        Directory.CreateDirectory(scanPath) |> ignore
        Directory.CreateDirectory(Path.Combine(scanPath, "nest")) |> ignore
        File.WriteAllBytes(Path.Combine(scanPath, "🐕.txt"), Encoding.UTF8.GetBytes("Buk"))
        start.ArgumentList.Add(inputPath)
        start.ArgumentList.Add("🐕")
        start.ArgumentList.Add(scanPath)
        start.Environment["BUK_EMPTY_ENV_TEST"] <- ""
        start.ArgumentList.Add("BUK_EMPTY_ENV_TEST")
        use childProcess = Process.Start start
        let standardOutput = childProcess.StandardOutput.ReadToEnd()
        let standardError = childProcess.StandardError.ReadToEnd()
        childProcess.WaitForExit()

        Assert.Equal(42, childProcess.ExitCode)
        Assert.Equal("Buk stdout λ😀", standardOutput)
        Assert.Equal("Buk stderr λ😀", standardError)

        let helper = Path.Combine(root, "process-helper")
        let launcher = Path.Combine(root, "process-launcher")

        for directory in [ helper; launcher ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(helper, "src", "main.buk"),
            """module Main;

import Std.Platform.{Args, Directory, DirectoryEntry, OsStringView};

func Equals(Args args, usize index, StringView expected): bool
{
    return match args.Get(index)
    {
        .None => false,
        .Some(value) => value.EqualsAscii(expected),
    };
}

func UnicodeResult(OsStringView value): i32
{
    if value.CodeUnitCount() == 3
    {
        if value.CodeUnit(0) != 955 { return 0; }
        if value.CodeUnit(1) != 55357 { return 0; }
        if value.CodeUnit(2) == 56832 { return 42; }
        return 0;
    }
    if value.CodeUnitCount() != 6 { return 0; }
    if value.CodeUnit(0) != 206 { return 0; }
    if value.CodeUnit(1) != 187 { return 0; }
    if value.CodeUnit(2) != 240 { return 0; }
    if value.CodeUnit(3) != 159 { return 0; }
    if value.CodeUnit(4) != 152 { return 0; }
    if value.CodeUnit(5) == 128 { return 42; }
    return 0;
}

func Run(in: Allocator storage): i32 fails AllocError
{
    let arguments = Args.Current();
    let repeated = Args.Current();
    if arguments.Count() != 7 { return 0; }
    if repeated.Count() != arguments.Count() { return 0; }
    if not Equals(arguments, 1, "") { return 0; }
    if not Equals(arguments, 2, "two words") { return 0; }
    if not Equals(arguments, 3, "a\"b") { return 0; }
    if not Equals(arguments, 4, "trail\\") { return 0; }
    if not Equals(arguments, 5, "&|<>") { return 0; }
    if not Equals(repeated, 2, "two words") { return 0; }
    let result = match arguments.Get(6)
    {
        .None => 0,
        .Some(value) => UnicodeResult(value),
    };
    return result;
}

export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 0, };
}
"""
        )

        File.WriteAllText(
            Path.Combine(launcher, "src", "main.buk"),
            """module Main;

import Std.Platform.{Args, Directory, DirectoryEntry, OsString, OsStringView, Path, PathView, Process, ProcessError};
import Std.Kernel.{From};

union LauncherError { Process(ProcessError), Allocation(AllocError) }

conform LauncherError to From[ProcessError]
{
    func From(take ProcessError value): LauncherError { return LauncherError.Process(value); }
}

conform LauncherError to From[AllocError]
{
    func From(take AllocError value): LauncherError { return LauncherError.Allocation(value); }
}

func RequiredArgument(Args args, usize index): OsStringView fails ProcessError
{
    return match args.Get(index)
    {
        .None => fail ProcessError.Native(87),
        .Some(value) => value,
    };
}

func RequiredPath(Args args, usize index): PathView fails ProcessError
{
    return match args.GetPath(index)
    {
        .None => fail ProcessError.Native(87),
        .Some(value) => value,
    };
}

func MissingFails(PathView path, in: Allocator storage): bool fails ProcessError
{
    var command = Process.Command(path);
    use child = command.Spawn();
    return false;
}

func Run(in: Allocator storage): i32 fails LauncherError
{
    let arguments = Args.Current();
    if arguments.Count() != 9 { return 0; }

    let executableText = RequiredArgument(arguments, 1);
    let ownedExecutableText = OsString.ToOwned(executableText);
    let executable = Path.FromOsString(ownedExecutableText.AsView());
    var command = Process.Command(executable.AsView());
    var index: usize = 3;
    while index < 9
    {
        command.ArgNative(RequiredArgument(arguments, index));
        index = index + 1;
    }

    use child = command.Spawn();
    let first = child.Wait();
    let second = child.Wait();
    if first != 42 { return 0; }
    if second != 42 { return 0; }

    let missingRejected = MissingFails(RequiredPath(arguments, 2)) catch { _ => true, };
    if not missingRejected { return 0; }
    return 42;
}

export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 0, };
}
"""
        )

        for directory, name in [ helper, "process-helper"; launcher, "process-launcher" ] do
            let dependency =
                Path.GetRelativePath(directory, Path.Combine(repository, "lib", "Std.Platform"))

            let kernelDependency =
                Path.GetRelativePath(directory, Path.Combine(repository, "lib", "Std.Kernel"))

            File.WriteAllText(
                Path.Combine(directory, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernelDependency.Replace('\\', '/')}\", version = \"0.1.0\" }}\nplatform = {{ path = \"{dependency.Replace('\\', '/')}\", version = \"0.1.0\" }}\n"
            )

            Service.grantResolvedAuthority (Path.Combine(directory, "buk.toml")) Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

        let helperArtifact =
            Service.build (Path.Combine(helper, "buk.toml")) (Path.Combine(root, "out-process-helper"))
            |> Helpers.get

        let launcherArtifact =
            Service.build (Path.Combine(launcher, "buk.toml")) (Path.Combine(root, "out-process-launcher"))
            |> Helpers.get

        let missingExecutable = Path.Combine(root, "missing-process.exe")

        let processStart =
            ProcessStartInfo(launcherArtifact.ExecutablePath, UseShellExecute = false)

        [ helperArtifact.ExecutablePath
          missingExecutable
          ""
          "two words"
          "a\"b"
          "trail\\"
          "&|<>"
          "λ😀" ]
        |> List.iter processStart.ArgumentList.Add

        use launched = Process.Start processStart
        launched.WaitForExit()
        Assert.Equal(42, launched.ExitCode)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Borrow")>]
    member _.``owned paths construct losslessly and compose through borrowed file views``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, ".buk", "tests", "owned-paths-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.WriteAllBytes(Path.Combine(root, "owned-λ😀.bin"), [| 42uy |])

        let source =
            """module Main;

import Std.Kernel.{From};
import Std.Platform.{File, FileError, Path, PathFromTextError, PathView};

const EmptyCount: usize = 0;
const AsciiCount: usize = 3;
const NativeUnicodeCount: usize = NATIVE_UNICODE_COUNT;
const BufferCount: usize = 1;
const FirstBufferIndex: usize = 0;
const InitialByte: u8 = 0;
const ExpectedByte: u8 = 42;
const Success: i32 = 42;
const Failure: i32 = 0;
const TinyScratchBytes: usize = 1;

union AppError { Path(PathFromTextError), File(FileError) }

conform AppError to From[PathFromTextError]
{
    func From(take PathFromTextError value): AppError { return AppError.Path(value); }
}

conform AppError to From[FileError]
{
    func From(take FileError value): AppError { return AppError.File(value); }
}

func UnexpectedConstruction(StringView value, in: Allocator storage): bool fails PathFromTextError
{
    let path = Path.FromText(value);
    return false;
}

func EmbeddedNulRejected(in: Allocator storage): bool
{
    return UnexpectedConstruction("a\0b") catch
    {
        .EmbeddedNul => true,
        _ => false,
    };
}

func AllocationRejected(): bool
{
    scratch TinyScratchBytes as temp
    {
        return UnexpectedConstruction("allocation", in: temp) catch
        {
            .Allocation(_) => true,
            _ => false,
        };
    }
}

func Borrow(Path path): PathView [noalloc] { return path.AsView(); }

func Run(in: Allocator storage): i32 fails AppError
{
    let empty = Path.FromText("");
    let ascii = Path.FromText("Buk");
    let unicode = Path.FromText("λ😀");
    if empty.CodeUnitCount() != EmptyCount { return Failure; }
    if ascii.CodeUnitCount() != AsciiCount { return Failure; }
    if unicode.CodeUnitCount() != NativeUnicodeCount { return Failure; }
    if not EmbeddedNulRejected() { return Failure; }
    if not AllocationRejected() { return Failure; }
    let filePath = Path.FromText("owned-λ😀.bin");
    use file = File.OpenRead(Borrow(filePath));
    var bytes: [u8; BufferCount] = [InitialByte; BufferCount];
    var buffer = bytes.AsMutableSpan();
    if file.Read(change buffer) != BufferCount { return Failure; }
    if bytes[FirstBufferIndex] != ExpectedByte { return Failure; }
    return Success;
}

export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => Failure, };
}
"""
            |> fun value -> value.Replace("NATIVE_UNICODE_COUNT", if OperatingSystem.IsWindows() then "3" else "6")

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)

        let platform =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"owned-paths\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\" }}\nplatform = {{ path = \"{platform}\" }}\n"
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get

        let run executable =
            let start =
                ProcessStartInfo(executable, UseShellExecute = false, WorkingDirectory = root)

            use launched = Process.Start start
            launched.WaitForExit()
            Assert.Equal(42, launched.ExitCode)

        run artifact.ExecutablePath
        File.Delete sourcePath

        let target = Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree
                target
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Kernel.bki"),
                  [ "From" ]
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Platform.bki"),
                  [ "File"; "FileError"; "Path"; "PathFromTextError"; "PathView" ] ]
            |> Helpers.get

        run (linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free")))

        let escaping =
            "module Main; import Std.Kernel.{From}; import Std.Platform.{Path,PathFromTextError,PathView}; const Success: i32 = 42; func Bad(in: Allocator storage): PathView fails PathFromTextError { let path = Path.FromText(\"local\"); return path.AsView(); } export func Main(): i32 { return Success; }"

        match
            Service.compilePublishedSourceFree
                target
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes escaping)
                [ StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Kernel.bki"),
                  [ "From" ]
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Platform.bki"),
                  [ "Path"; "PathFromTextError"; "PathView" ] ]
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(
                diagnostics,
                fun diagnostic -> diagnostic.Id = "SEM151" || diagnostic.Id = "MIR061" || diagnostic.Id = "MIR062"
            )
        | Error(ConsumerVerification problem) -> Assert.Contains("MIR062", problem)
        | result -> failwithf "owner-backed PathView escaped local storage: %A" result

    [<Fact; Trait("Category", "Native")>]
    member _.``Std Json and Testing compile and execute through public packages``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-std-core-" + Guid.NewGuid().ToString("N"))

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for package, source in
            [ "Std.Kernel", "kernel.buk"
              "Std.Memory", "memory.buk"
              "Std.Json", "json.buk"
              "Std.Testing", "testing.buk" ] do
            let target = Path.Combine(root, "lib", package)
            Directory.CreateDirectory(Path.Combine(target, "src")) |> ignore
            File.Copy(Path.Combine(repository, "lib", package, "buk.toml"), Path.Combine(target, "buk.toml"))
            File.Copy(Path.Combine(repository, "lib", package, "src", source), Path.Combine(target, "src", source))

        let buildTool (name: string) (dependency: string) (source: string) =
            let tool = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore
            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nvalue = {{ path = \"../lib/{dependency}\" }}\n"
            )

            if dependency <> "Std.Testing" then
                Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
                |> Helpers.get
                |> ignore

            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-" + name))
            |> Helpers.get

        let json =
            buildTool
                "json-tool"
                "Std.Json"
                "module Main; import Std.Json.{BooleanObject, BooleanText, IsBoolean, IsNull}; func Run(in: Allocator storage): i32 fails AllocError { let document = BooleanObject(\"\\n\\n\\n\\n\", true); if document.AsBytes().Count() == 33 { if IsBoolean(BooleanText(true)) { if IsBoolean(BooleanText(false)) { if IsNull(\"null\") { return 42; } } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let testing =
            buildTool
                "testing-tool"
                "Std.Testing"
                "module Main; import Std.Testing.{Expect, ExpectEqual, TestError}; func Run(): i32 fails TestError { Expect(true); ExpectEqual(42, 42); return 42; } export func Main(): i32 { return Run() catch { _ => 0, }; }"

        let memory =
            buildTool
                "memory-tool"
                "Std.Memory"
                "module Main; import Std.Memory.{ByteBuilder, OwnedBytes, String, StringBuilder, StringMap}; struct Cell { i32 Value; } func Ignore() { return; } func Mark(change bool value) { value = true; return; } func Run(in: Allocator storage): i32 fails AllocError { var bytes = List[u8].Create(1); bytes.AddReserved(42); var byteBuilder = ByteBuilder.Create(1); byteBuilder.AppendByte(42); let ownedBytes = byteBuilder.Build(); var text = StringBuilder.Create(0); text.Append(\"Buk\"); let builtText = text.Build(); var map = StringMap[Cell].Create(0); let key = String.ToOwned(\"answer\"); map.Add(take key, Cell { Value: 42 }) catch { _ => Ignore(), }; var duplicate = false; let duplicateKey = String.ToOwned(\"answer\"); map.Add(take duplicateKey, Cell { Value: 0 }) catch { _ => Mark(change duplicate), }; let found = map.Get(\"answer\"); if duplicate { if bytes.Count() == 1 { if ownedBytes.Count() == 1 { if builtText.ByteLength() == 3 { if map.Count() == 1 { return match found { .None => 0, .Some(item) => item.Value, }; } } } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        Assert.Equal(42, Helpers.run json.ExecutablePath)
        Assert.Equal(42, Helpers.run testing.ExecutablePath)
        Assert.Equal(42, Helpers.run memory.ExecutablePath)

    [<Theory;
      InlineData("true", 0, "{\"equal\":true}\n");
      InlineData("false", 1, "{\"equal\":false}\n");
      InlineData("closed", 42, "");
      Trait("Category", "Native")>]
    member _.``Rift reports directly without allocation and preserves sink failure``
        (mode: string, expectedExit: int, expectedOutput: string)
        =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "rift-report-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let imports, close =
            if OperatingSystem.IsWindows() then
                "import Std.Sys.Console.{GetStdHandle}; import Std.Sys.Process.{CloseHandle};",
                "if CloseHandle(GetStdHandle(4294967285)) == 0 { return 0; }"
            else
                "import Std.Sys.Process.{close};", "if close(1) != 0 { return 0; }"

        let entry =
            if mode = "closed" then
                "unsafe \"close only this child process stdout to exercise the real sink failure\" { "
                + close
                + " } return Report(true) catch { .Console(error) => match error { .WriteFailed => 42, }, _ => 0, };"
            else
                "return Report(" + mode + ") catch { _ => 2, };"

        let source =
            File
                .ReadAllText(Path.Combine(repository, "dogfood", "Rift", "src", "main.buk"))
                .Replace("module Main;", "module Main;\n" + imports)
                .Replace("export func Main(", "func ProductMain(")
            + "\nexport func Main(): i32 [noalloc] { "
            + entry
            + " }\n"

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        let dependencies =
            [ "io", "Std.IO"
              "kernel", "Std.Kernel"
              "platform", "Std.Platform"
              "console", "Std.Sys.Console"
              "process", "Std.Sys.Process" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\", version = \"0.1.0\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"rift-report\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + dependencies
            + "\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n"
        )

        Service.grantResolvedAuthority manifest ("rift-report" :: Helpers.platformAuthorityPackages)
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        let start =
            ProcessStartInfo(
                artifact.ExecutablePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        use child = Process.Start start
        use output = new MemoryStream()
        child.StandardOutput.BaseStream.CopyTo output
        let error = child.StandardError.ReadToEnd()
        child.WaitForExit()
        Assert.Equal(expectedExit, child.ExitCode)
        Assert.Equal<byte>(Encoding.UTF8.GetBytes expectedOutput, output.ToArray())
        Assert.Equal("", error)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native"); Trait("Category", "Dogfood")>]
    member _.``Rift compares differently chunked native reads and propagates late failure``(fault: bool) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "rift-short-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        File.Copy(Path.Combine(repository, "dogfood", "Rift", "src", "main.buk"), Path.Combine(root, "src", "main.buk"))
        let fault = if fault then 1 else 0

        let native =
            $"""
static long long handles[2];
static unsigned calls[2];
static void trace(unsigned index, char outcome);
static unsigned slot(long long handle) {{
    if (!handles[0] || handles[0] == handle) {{ handles[0] = handle; return 0; }}
    handles[1] = handle; return 1;
}}
#ifdef _WIN32
__declspec(dllimport) void* __stdcall GetModuleHandleA(const char*);
__declspec(dllimport) void* __stdcall GetProcAddress(void*, const char*);
__declspec(dllimport) void __stdcall SetLastError(unsigned);
__declspec(dllimport) long long __stdcall GetStdHandle(unsigned);
__declspec(dllimport) int __stdcall WriteFile(long long, const void*, unsigned, unsigned*, void*);
static void trace(unsigned index, char outcome) {{ char text[4] = {{'[', index ? 'R' : 'L', outcome, ']'}}; unsigned written; WriteFile(GetStdHandle((unsigned)-12), text, 4, &written, 0); }}
typedef int (__stdcall *NativeRead)(long long, void*, unsigned, unsigned*, void*);
int __stdcall ReadFile(long long handle, void* bytes, unsigned count, unsigned* amount, void* overlapped) {{
    unsigned index = slot(handle);
    calls[index]++;
    if ({fault} && index == 1 && calls[index] == 3) {{ trace(index, '!'); SetLastError(1234); return 0; }}
    unsigned chunk = index ? 7 : 3;
    NativeRead original = (NativeRead)GetProcAddress(GetModuleHandleA("kernel32.dll"), "ReadFile");
    if (!original) {{ trace(index, 'X'); SetLastError(1235); return 0; }}
    int result = original(handle, bytes, count < chunk ? count : chunk, amount, overlapped);
    trace(index, result ? (char)('0' + *amount) : 'X');
    return result;
}}
#else
extern long syscall(long, ...);
extern int* __errno_location(void);
static void trace(unsigned index, char outcome) {{ char text[4] = {{'[', index ? 'R' : 'L', outcome, ']'}}; syscall(1, 2, text, 4); }}
long read(int handle, void* bytes, unsigned long count) {{
    unsigned index = slot(handle);
    calls[index]++;
    if ({fault} && index == 1 && calls[index] == 3) {{ trace(index, '!'); *__errno_location() = 5; return -1; }}
    unsigned long chunk = index ? 7 : 3;
    long result = syscall(0, handle, bytes, count < chunk ? count : chunk);
    trace(index, result >= 0 ? (char)('0' + result) : 'X');
    return result;
}}
#endif
"""

        let target = Target.admittedHost () |> Helpers.get
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let cSource = Path.Combine(root, "vendor", "short.c")
        let cObject = Path.Combine(root, "vendor", "short" + extension)
        File.WriteAllText(cSource, native)

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath (if OperatingSystem.IsWindows() then "clang.exe" else "clang"),
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"--target={target.Triple}"; "-c"; cSource; "-o"; cObject ]
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)

        let dependencies =
            [ "io", "Std.IO"; "kernel", "Std.Kernel"; "platform", "Std.Platform" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"""[package]
name = "rift-short"
kind = "executable"
root = "src"
entry = "src/main.buk"
[dependencies]
{dependencies}
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "short" }}]
[native.test.targets."{target.Triple}".inputs.short]
kind = "object-file"
path = "vendor/short{extension}"
"""
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        let left = Path.Combine(root, "left.bin")
        let right = Path.Combine(root, "right.bin")

        let run (leftBytes: byte array) (rightBytes: byte array) expectedExit expectedOutput expectedError =
            File.WriteAllBytes(left, leftBytes)
            File.WriteAllBytes(right, rightBytes)

            let start =
                ProcessStartInfo(
                    artifact.ExecutablePath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            [ "file"; left; right ] |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            use bytes = new MemoryStream()
            child.StandardOutput.BaseStream.CopyTo bytes
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.Equal(expectedExit, child.ExitCode)
            Assert.Equal<byte>(Encoding.UTF8.GetBytes(expectedOutput: string), bytes.ToArray())

            let markers =
                System.Text.RegularExpressions.Regex.Matches(error, "\\[[LR][0-7!X]\\]")
                |> Seq.cast<System.Text.RegularExpressions.Match>
                |> Seq.map _.Value
                |> Seq.toList

            Assert.NotEmpty markers
            Assert.StartsWith(String.concat "" markers, error)
            Assert.Equal(expectedError, error.Substring(markers.Length * 4))
            Assert.DoesNotContain(markers, fun value -> value.Contains("X"))
            let leftMarkers = markers |> List.filter (fun value -> value[1] = 'L')
            let rightMarkers = markers |> List.filter (fun value -> value[1] = 'R')
            Assert.NotEmpty leftMarkers
            Assert.NotEmpty rightMarkers

            if leftBytes.Length >= 3 then
                Assert.Contains("[L3]", leftMarkers)

            if rightBytes.Length >= 7 then
                Assert.Contains("[R7]", rightMarkers)

            if fault = 1 then
                Assert.Equal<string list>([ "[R7]"; "[R7]"; "[R!]" ], rightMarkers)
            else
                Assert.DoesNotContain(markers, fun value -> value.Contains("!"))

        let bytes = Array.init 512 (fun index -> byte (index % 251))

        if fault = 1 then
            run bytes bytes 2 "" "rift: operational failure\n"
        else
            for length in [ 0; 1; 17; 255; 256; 257; 512 ] do
                let prefix = Array.take length bytes
                run prefix prefix 0 "{\"equal\":true}\n" ""

            let changed = Array.copy bytes
            changed[300] <- changed[300] ^^^ 1uy
            run bytes changed 1 "{\"equal\":false}\n" ""
            run bytes (Array.take 511 bytes) 1 "{\"equal\":false}\n" ""
            run (Array.take 511 bytes) bytes 1 "{\"equal\":false}\n" ""

    [<Fact; Trait("Category", "Native"); Trait("Category", "Dogfood")>]
    member _.``Rift compares files and directories through public Std packages``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(Path.GetTempPath(), "buk-rift-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        Service.grantResolvedAuthority
            (Path.Combine(repository, "dogfood", "Rift", "buk.toml"))
            Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(repository, "dogfood", "Rift", "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let sourceFree = Path.Combine(root, "source-free")
        Directory.CreateDirectory sourceFree |> ignore

        let publishedPackages =
            [ "Buk.Std.IO", [ "Reader"; "ReadUpTo" ]
              "Buk.Std.Kernel", [ "From" ]
              "Buk.Std.Platform",
              [ "Args"
                "ConsoleError"
                "Directory"
                "DirectoryEntry"
                "ErrorOutput"
                "File"
                "FileError"
                "JoinEntry"
                "OsStringView"
                "Output"
                "Path"
                "PathView" ] ]
            |> List.map (fun (name, declarations) ->
                let bundle = Path.Combine(sourceFree, name + ".bki")
                File.Copy(Path.Combine(root, "out", name + ".bki"), bundle)
                StableKey.create name |> Helpers.get, bundle, declarations)

        let compiled =
            Service.compilePublishedSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 77)
                (File.ReadAllBytes(Path.Combine(repository, "dogfood", "Rift", "src", "main.buk")))
                publishedPackages
            |> Helpers.get

        let sourceFreeExecutable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] sourceFree

        let runOne executable arguments =
            let start =
                ProcessStartInfo(
                    executable,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            arguments |> List.iter start.ArgumentList.Add
            use childProcess = Process.Start start
            let standardOutput = childProcess.StandardOutput.ReadToEnd()
            let standardError = childProcess.StandardError.ReadToEnd()
            childProcess.WaitForExit()
            childProcess.ExitCode, standardOutput, standardError

        let run arguments =
            let expected = runOne artifact.ExecutablePath arguments
            Assert.Equal<int * string * string>(expected, runOne sourceFreeExecutable arguments)
            expected

        let leftFile = Path.Combine(root, "left.bin")
        let rightFile = Path.Combine(root, "right.bin")
        File.WriteAllBytes(leftFile, [| 0uy; 1uy; 2uy; 255uy |])
        File.WriteAllBytes(rightFile, [| 0uy; 1uy; 2uy; 255uy |])
        Assert.Equal((0, "{\"equal\":true}\n", ""), run [ "file"; leftFile; rightFile ])

        File.WriteAllBytes(rightFile, [| 0uy; 1uy; 3uy; 255uy |])
        Assert.Equal((1, "{\"equal\":false}\n", ""), run [ "file"; leftFile; rightFile ])

        let leftDirectory = Path.Combine(root, "left")
        let rightDirectory = Path.Combine(root, "right")
        Directory.CreateDirectory(Path.Combine(leftDirectory, "nested")) |> ignore
        File.WriteAllText(Path.Combine(leftDirectory, "b.txt"), "B")
        File.WriteAllText(Path.Combine(leftDirectory, "a.txt"), "A")
        File.WriteAllText(Path.Combine(leftDirectory, "nested", "value.txt"), "same")
        File.WriteAllText(Path.Combine(leftDirectory, "λ-😀.txt"), "unicode")
        Directory.CreateDirectory rightDirectory |> ignore
        File.WriteAllText(Path.Combine(rightDirectory, "a.txt"), "A")
        Directory.CreateDirectory(Path.Combine(rightDirectory, "nested")) |> ignore
        File.WriteAllText(Path.Combine(rightDirectory, "nested", "value.txt"), "same")
        File.WriteAllText(Path.Combine(rightDirectory, "b.txt"), "B")
        File.WriteAllText(Path.Combine(rightDirectory, "λ-😀.txt"), "unicode")
        Assert.Equal((0, "{\"equal\":true}\n", ""), run [ "dir"; leftDirectory; rightDirectory ])

        File.WriteAllText(Path.Combine(rightDirectory, "nested", "value.txt"), "different")
        Assert.Equal((1, "{\"equal\":false}\n", ""), run [ "dir"; leftDirectory; rightDirectory ])

        let createReparsePoint link target =
            try
                Directory.CreateSymbolicLink(link, target) |> ignore
                true
            with
            | :? IOException
            | :? UnauthorizedAccessException ->
                let start = ProcessStartInfo("cmd.exe", UseShellExecute = false)
                [ "/d"; "/c"; "mklink"; "/J"; link; target ] |> List.iter start.ArgumentList.Add
                use child = Process.Start start
                child.WaitForExit()
                child.ExitCode = 0

        let reparsePointsCreated =
            createReparsePoint (Path.Combine(leftDirectory, "left-link")) (Path.Combine(leftDirectory, "nested"))
            && createReparsePoint (Path.Combine(rightDirectory, "right-link")) (Path.Combine(rightDirectory, "nested"))

        Assert.True(reparsePointsCreated, "Windows reparse evidence requires symbolic-link capability")
        Assert.Equal((2, "", "rift: operational failure\n"), run [ "dir"; leftDirectory; rightDirectory ])

        Assert.Equal((2, "", "usage: rift <file|dir> <left> <right>\n"), run [])
        Assert.Equal((2, "", "usage: rift <file|dir> <left> <right>\n"), run [ "invalid"; leftFile; rightFile ])
        Assert.Equal((2, "", "rift: operational failure\n"), run [ "file"; leftFile; Path.Combine(root, "missing") ])

        let solution = File.ReadAllText(Path.Combine(repository, "Buk.sln"))

        Directory.GetFiles(Path.Combine(repository, "dogfood", "Rift"), "*.buk", SearchOption.AllDirectories)
        |> Array.iter (fun source ->
            let relative = Path.GetRelativePath(repository, source).Replace('/', '\\')
            Assert.Contains(relative, solution))

    [<Fact; Trait("Category", "Dogfood")>]
    member _.``every checked-in dogfood package has registered black-box coverage``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let discovered =
            Directory.GetFiles(Path.Combine(repository, "dogfood"), "buk.toml", SearchOption.AllDirectories)
            |> Array.map (Path.GetDirectoryName >> Path.GetFileName)
            |> Set.ofArray

        Assert.Equal<Set<string>>(Set.ofList [ "Rift"; "Weave" ], discovered)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Dogfood")>]
    member _.``Weave reports deterministic impacted nodes through its generic frontier``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(Path.GetTempPath(), "buk-weave-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        Service.grantResolvedAuthority
            (Path.Combine(repository, "dogfood", "Weave", "buk.toml"))
            Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(repository, "dogfood", "Weave", "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let sourceFree = Path.Combine(root, "source-free")
        Directory.CreateDirectory sourceFree |> ignore

        let publishedPackages =
            [ "Buk.Std.IO", [ "Reader" ]
              "Buk.Std.Kernel", [ "From"; "Option" ]
              "Buk.Std.Platform", [ "Args"; "ConsoleError"; "ErrorOutput"; "OsStringView"; "Output" ] ]
            |> List.map (fun (name, declarations) ->
                let bundle = Path.Combine(sourceFree, name + ".bki")
                File.Copy(Path.Combine(root, "out", name + ".bki"), bundle)
                StableKey.create name |> Helpers.get, bundle, declarations)

        Service.compilePublishedSourceFree
            (Buk.Project.Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 78)
            (File.ReadAllBytes(Path.Combine(repository, "dogfood", "Weave", "src", "main.buk")))
            publishedPackages
        |> Helpers.get
        |> ignore

        let run arguments =
            let start =
                ProcessStartInfo(
                    artifact.ExecutablePath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            arguments |> List.iter start.ArgumentList.Add
            use childProcess = Process.Start start
            let standardOutput = childProcess.StandardOutput.ReadToEnd()
            let standardError = childProcess.StandardError.ReadToEnd()
            childProcess.WaitForExit()
            childProcess.ExitCode, standardOutput, standardError

        let edges = [ "A>B"; "A>C"; "B>D"; "C>D"; "D>E" ]
        Assert.Equal((0, "A B C D E\n", ""), run ("A" :: edges))
        Assert.Equal((0, "A B C D E\n", ""), run ("A" :: List.rev edges))
        Assert.Equal((0, "H\n", ""), run [ "H" ])
        Assert.Equal((2, "", "usage: weave <A-H> [A>B ...]\n"), run [])

        let solution = File.ReadAllText(Path.Combine(repository, "Buk.sln"))

        Directory.GetFiles(Path.Combine(repository, "dogfood", "Weave"), "*.buk", SearchOption.AllDirectories)
        |> Array.iter (fun source ->
            let relative = Path.GetRelativePath(repository, source).Replace('/', '\\')
            Assert.Contains(relative, solution))

    [<Fact; Trait("Category", "Native")>]
    member _.``Std Kernel is consumable through its public package``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-kernel-" + Guid.NewGuid().ToString("N"))

        let kernel = Path.Combine(root, "kernel")
        let tool = Path.Combine(root, "tool")

        for directory in [ kernel; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        File.Copy(
            Path.Combine(repository, "lib", "Std.Kernel", "src", "kernel.buk"),
            Path.Combine(kernel, "src", "kernel.buk")
        )

        File.Copy(Path.Combine(repository, "lib", "Std.Kernel", "buk.toml"), Path.Combine(kernel, "buk.toml"))

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            """module Main; import Std.Kernel.{CapacityError, Min, Option, Rejected, TextContains, TextEquals, TextStartsWith}; struct Cell { i32 Value; } @move_only struct Token { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Ignore() { return; } func Recover(take Rejected[Token,CapacityError] failure, change i32 value) { value = failure.Value.Value; return; } func Bounded(): i32 { var values = SmallList[i32, 1].Create(); values.Add(42) catch { _ => Ignore(), }; var tokens = SmallList[Token, 1].Create(); tokens.Add(Token { Value: 7 }) catch { _ => Ignore(), }; var rejected = 0; tokens.Add(Token { Value: 23 }) catch { failure => Recover(take failure, change rejected), }; if rejected != 23 { return 0; } if tokens.Count() != 1 { return 0; } let original = match tokens.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if original != 7 { return 0; } return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.Add(Cell { Value: 20 }) catch { _ => Ignore(), }; values.Add(Cell { Value: 22 }) catch { _ => Ignore(), }; let second = values.GetChecked(1); return match second { .None => 0, .Some(value) => value.Value + 20, }; } export func Main(in: Allocator storage): i32 { let value = Run() catch { _ => 0, }; if TextEquals("Buk", "Buk") { if TextStartsWith("Buk alpha", "Buk") { if TextContains("useful core alpha", "core") { return Min(value, Bounded()); } } } return 0; }"""
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../kernel\" }\n"
        )

        let manifest = Path.Combine(tool, "buk.toml")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        Assert.True(Service.emitHir manifest |> Result.isOk)
        Assert.True(Service.emitMir manifest |> Result.isOk)
        Assert.True(Service.emitLlvm manifest |> Result.isOk)

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``declared local library builds source-free and links publicly``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-public-" + Guid.NewGuid().ToString("N"))

        let model = Path.Combine(root, "model")
        let adapter = Path.Combine(root, "adapter")
        let tool = Path.Combine(root, "tool")

        for directory in [ model; adapter; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(model, "src", "model.buk"),
            "module Model; export struct Cell { i32 Value; } export func Make(i32 value): Cell { return Cell { Value: value }; } export func Third([i32; 3] values): i32 { return values[2]; }"
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"model\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(adapter, "src", "adapter.buk"),
            "module Adapter; import Model.{Cell, Make, Third}; export func Wrap(i32 value): Cell { return Make(value); } export func ReadThird([i32; 3] values): i32 { return Third(values); }"
        )

        File.WriteAllText(
            Path.Combine(adapter, "buk.toml"),
            "[package]\nname = \"adapter\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nmodel = { path = \"../model\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Adapter.{ReadThird, Wrap}; export func Main(): i32 { let cell = Wrap(40); return cell.Value + ReadThird([0, 1, 2]); }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nadapter = { path = \"../adapter\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(tool, "buk.toml")) output |> Helpers.get

        Assert.True(File.Exists(Path.Combine(output, "model.bki")))
        let objectExtension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        Assert.True(File.Exists(Path.Combine(output, "model" + objectExtension)))
        Assert.True(File.Exists(Path.Combine(output, "adapter.bki")))
        Assert.True(File.Exists(Path.Combine(output, "adapter" + objectExtension)))
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Phase 5 integer widths use the ordinary native pipeline``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func I64(i64 left, i64 right): bool { return left + right == 42; } func U16(u16 left, u16 right): bool { return left + right == 42; } func U32(u32 left, u32 right): bool { return left + right == 42; } export func Main(): i32 { if I64(20, 22) { if U16(20, 22) { if U32(20, 22) { return 42; } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array type syntax reaches ordinary ABI planning``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Shape([i32; 3] values, [u8; 4] bytes, List[[u8; 4]] nested): i32 { return 42; } export func Main(): i32 { return 42; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("[3 x i32]", llvm)
        Assert.Contains("[4 x i8]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array literals evaluate in ordinary code``() =
        let root =
            Helpers.tempKernelSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
struct Cell { i32 Value; }
@move_only struct Owner { i32 Value; }
func Next(change i32 count): i32 { count = count + 1; return count; }
func Accept([Cell; 3] values): i32 { return 40; }
func Write(MutView[Cell] value): i32 { value.Value = 42; return value.Value; }
export func Main(): i32
{
    var count = 0;
    var listed = [Cell { Value: 20 }, Cell { Value: 21 }, Cell { Value: 22 }];
    let repeated = [Next(change count); 3];
    let runtimeIndex: usize = 2;
    let indexed = repeated[runtimeIndex];
    let owners: [Owner; 1] = [Owner { Value: 7 }];
    let borrowedValue = owners[0].Value;
    let span = listed.AsSpan();
    let spanCount = span.Count();
    let foundValue = match listed.GetChecked(2) { .None => 0, .Some(value) => value.Value, };
    let missingValue = match listed.GetChecked(3) { .None => 1, .Some(value) => value.Value, };
    let changedValue = match listed.GetMutChecked(1) { .None => 0, .Some(value) => Write(value), };
    if count != 1 { return 0; }
    if indexed != 1 { return 0; }
    if borrowedValue != 7 { return 0; }
    if listed.Count() != 3 { return 0; }
    if repeated.Count() != 3 { return 0; }
    if spanCount != 3 { return 0; }
    if foundValue != 22 { return 0; }
    if missingValue != 1 { return 0; }
    if changedValue != 42 { return 0; }
    return Accept(listed) + 2;
}
"""

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("insertvalue [3 x i32]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``checked fixed-array access accepts nested places``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func Write(MutView[Cell] value): i32 { value.Value = 20; return value.Value; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 1 }, Cell { Value: 22 }] }; let left = match holder.Values.GetMutChecked(0) { .None => 0, .Some(value) => Write(value), }; let right = match holder.Values.GetChecked(1) { .None => 0, .Some(value) => value.Value, }; return left + right; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``live fixed-array span blocks inline owner relocation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { i32 Value; } export func Main(): i32 { var values = [Cell { Value: 20 }, Cell { Value: 22 }]; let span = values.AsSpan(); values = [Cell { Value: 1 }, Cell { Value: 2 }]; return span.Count(); }"

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "fixed-array relocation was accepted while an inline-backed Span remained live"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData(false, "let index: bool = false;"); InlineData(true, "let index: bool = false;")>]
    [<InlineData(false, "let index: i32 = 0;"); InlineData(true, "let index: i32 = 0;")>]
    [<InlineData(false, "const index: bool = false;"); InlineData(true, "const index: bool = false;")>]
    [<InlineData(false, "const index: i32 = 0;"); InlineData(true, "const index: i32 = 0;")>]
    member _.``fixed-array index admission rejects exact non-usize values before verification``
        (field: bool, index: string)
        =
        let receiver = if field then "holder.Values" else "values"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ [i32; 1] Values; }} export func Main(): i32 {{ let values = [42]; let holder = Holder {{ Values: [42] }}; {index} return {receiver}[index]; }}"

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun value -> value.Id = "SEM218" && value.Stage = "binding")
        | other -> failwithf "invalid index did not produce a source admission diagnostic: %A" other

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("Make()[0]"); InlineData("[42][0]"); InlineData("MakeHolder().Values[0]")>]
    [<InlineData("nested[0][0]")>]
    [<InlineData("Make()[(0 + 0)]"); InlineData("nested[Index()][Index()]")>]
    member _.``fixed-array index materializes general receivers and ordinary expressions``(access: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ [i32; 1] Values; }} func Index(): usize {{ return 0; }} func Make(): [i32; 1] {{ return [42]; }} func MakeHolder(): Holder {{ return Holder {{ Values: [42] }}; }} export func Main(): i32 {{ let nested = [[42]]; return {access}; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = 42;", "values[0]")>]
    [<InlineData("holder.Values[0] = 42;", "holder.Values[0]")>]
    [<InlineData("nested[0][0] = 42;", "nested[0][0]")>]
    [<InlineData("cells[0].Value = 42;", "cells[0].Value")>]
    [<InlineData("Set(change values[0]);", "values[0]")>]
    [<InlineData("Set(change nested[0][0]);", "nested[0][0]")>]
    [<InlineData("SetCell(change cells[0]);", "cells[0].Value")>]
    member _.``fixed-array indexed places mutate original storage``(operation: string, result: string) =
        let source =
            $"module Main; struct Holder {{ [i32; 1] Values; }} @move_only struct Cell {{ i32 Value; }} func Set(change i32 value) {{ value = 42; }} func SetCell(change Cell value) {{ value.Value = 42; }} export func Main(): i32 {{ var values = [0]; var holder = Holder {{ Values: [0] }}; var nested = [[0]]; var cells: [Cell; 1] = [Cell {{ Value: 0 }}]; {operation} return {result}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``nested indexing retains noncopy array views``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Cell { i32 Value; } export func Main(): i32 { let values: [[Cell; 1]; 1] = [[Cell { Value: 42 }]]; return values[0][0].Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<InlineData(0, false, true); InlineData(0, true, false); InlineData(1, false, false)>]
    [<InlineData(2, true, true); InlineData(3, true, true); InlineData(4, true, true)>]
    member _.``reservation kills end active and unactivated branches``(accessPoint: int, writes: bool, accepted: bool) =
        let point = PointId.create
        let loan = LoanId.create 1

        let place =
            { Root = LocalId.create 1
              Projections = [] }

        let input =
            { Points = [ 0..4 ] |> List.map point
              Edges =
                [ 0, 1; 0, 2; 1, 3; 1, 4 ]
                |> List.map (fun (left, right) -> point left, point right)
              Loans = []
              LoanUses = []
              LoanKills = [ 2; 3; 4 ] |> List.map (fun index -> loan, point index)
              ChangeReservations =
                [ { Loan = loan
                    Place = place
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = None } ]
              Accesses =
                [ { Point = point accessPoint
                    Place = place
                    Kind = if writes then WriteAccess else ReadAccess } ]
              DisjointPlaces = []
              AffineFacts = []
              DisjointLoans = []
              SharedStrongClaims = []
              SharedLoanBackings = []
              SharedBackingReleases = []
              LoanCarriers = []
              CrossingEvidence = []
              CrossingDemands = []
              SuspensionResumePolicy = SameExecutionContextSameNativeThread
              SuspensionDemands = []
              Backings = []
              PlaceBackings = []
              Invalidations = []
              RegionChildren = []
              Marks = []
              BackingsAfterMarks = []
              Rewinds = [] }

        Assert.Equal(accepted, (Relations.solve input).Errors.IsEmpty)

        let afterKill =
            { input with
                Accesses = []
                LoanUses = [ loan, point 3 ] }

        Assert.False((Relations.solve afterKill).Errors.IsEmpty)

        let killedActivation =
            { input with
                Accesses = []
                LoanKills = [ loan, point 1 ] }

        Assert.False((Relations.solve killedActivation).Errors.IsEmpty)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = values[0] + 1;")>]
    [<InlineData("Set(change values[0], values[0] + 1);")>]
    member _.``indexed mutation reserves its destination while reading the value``(operation: string) =
        let source =
            $"module Main; func Set(change i32 target, i32 value) {{ target = value; }} export func Main(): i32 {{ var values = [41]; {operation} return values[0]; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = Reset(change values);")>]
    [<InlineData("Set(change values[0], Reset(change values));")>]
    [<InlineData("values[0] = Consume(take values);")>]
    member _.``indexed reservations reject overlapping writes and owner retirement``(operation: string) =
        let source =
            $"module Main; func Reset(change [i32; 1] values): i32 {{ values = [0]; return 42; }} func Consume(take [i32; 1] values): i32 {{ return values[0]; }} func Set(change i32 target, i32 value) {{ target = value; }} export func Main(): i32 {{ var values = [41]; {operation} return 42; }}"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202" || diagnostic.Id = "SEM117")
        | Error error -> failwithf "expected borrow/ownership diagnostics, got %A" error
        | Ok _ -> failwith "overlapping indexed reservation was admitted"

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("Borrow(change holder)[0] = 42;")>]
    [<InlineData("Set(change Borrow(change holder)[0]);")>]
    member _.``returned mutable array views retain indexed authority``(operation: string) =
        let source =
            $"module Main; struct Holder {{ [i32; 1] Values; }} func Borrow(change Holder holder): MutView[[i32; 1]] {{ return holder.Values; }} func Set(change i32 value) {{ value = 42; }} export func Main(): i32 {{ var holder = Holder {{ Values: [0] }}; {operation} return holder.Values[0]; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``retained mutable array views reject overlapping independent authority``() =
        let source =
            "module Main; struct Holder { [i32; 1] Values; } func Borrow(change Holder holder): MutView[[i32; 1]] { return holder.Values; } func Set(change i32 value) { value = 42; } export func Main(): i32 { var holder = Holder { Values: [0] }; let first = Borrow(change holder); let second = Borrow(change holder); Set(change first[0]); Set(change second[0]); return 42; }"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | other -> failwithf "expected overlapping retained-view diagnostic, got %A" other

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``fixed-array nested index stores evaluate each index before the value``() =
        let source =
            "module Main; func Index(change i32 trace, i32 digit): usize { trace = trace * 10 + digit; return 0; } func Value(change i32 trace): i32 { trace = trace * 10 + 3; return 42; } export func Main(): i32 { var trace = 0; var values = [[0]]; values[Index(change trace, 1)][Index(change trace, 2)] = Value(change trace); if trace == 123 { return values[0][0]; } return 1; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("let values = [0]; values[0] = 42;")>]
    [<InlineData("var values = [0]; Set(change values[0], change values[0]);")>]
    [<InlineData("var values = [0]; Consume(take values[0]);")>]
    [<InlineData("var values: [Cell; 1] = [Cell { Value: 0 }]; values[0] = Cell { Value: 42 };")>]
    member _.``fixed-array indexed places reject immutable overlap take and resource replacement``(operation: string) =
        let source =
            $"module Main; @move_only struct Cell {{ i32 Value; }} func Set(change i32 left, change i32 right) {{ left = right; }} func Consume(take i32 value) {{ value; }} export func Main(): i32 {{ {operation} return 42; }}"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(UserDiagnostics _) -> ()
        | other -> failwithf "invalid indexed place did not reject at source binding: %A" other

    [<Fact; Trait("Category", "Native")>]
    member _.``fixed-array index evaluates receiver then index exactly once``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Make(change i32 trace): [i32; 1] { trace = trace * 10 + 1; return [42]; } func Index(change i32 trace): usize { trace = trace * 10 + 2; return 0; } export func Main(): i32 { var trace = 0; let result = Make(change trace)[(Index(change trace) + 0)]; if trace == 12 { return result; } return 1; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("1", "0"); InlineData("18446744073709551615", "1")>]
    member _.``fixed-array index checks ordinary bounds and arithmetic before access``(index: string, step: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; func Make(): [i32; 1] {{ return [42]; }} export func Main(): i32 {{ let index: usize = {index}; let step: usize = {step}; return Make()[index + step]; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``fixed-array temporary view permits immediate observation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Cell { i32 Value; } func Make(): [Cell; 1] { return [Cell { Value: 42 }]; } export func Main(): i32 { return Make()[0].Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(false, false); InlineData(false, true); InlineData(true, false); InlineData(true, true)>]
    member _.``fixed-array index admission preserves usize local and field neighbors``(field: bool, constant: bool) =
        let receiver = if field then "holder.Values" else "values"
        let keyword = if constant then "const" else "let"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ [i32; 1] Values; }} export func Main(): i32 {{ let values = [42]; let holder = Holder {{ Values: [42] }}; {keyword} index: usize = 0; return {receiver}[index]; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("parameter"); InlineData("bound-call"); InlineData("nested-field"); InlineData("noncopy")>]
    member _.``fixed-array index admission preserves represented place families``(scenario: string) =
        let body =
            match scenario with
            | "parameter" -> "return Read(Make(), 0);"
            | "bound-call" -> "let values = Make(); return values[0];"
            | "nested-field" ->
                "let outer = Outer { Inner: Holder { Values: [42] } }; let index: usize = 0; return outer.Inner.Values[index];"
            | _ -> "let values: [Cell; 1] = [Cell { Value: 42 }]; let value = values[0]; return value.Value;"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ [i32; 1] Values; }} struct Outer {{ Holder Inner; }} @move_only struct Cell {{ i32 Value; }} func Make(): [i32; 1] {{ return [42]; }} func Read([i32; 1] values, usize index): i32 {{ return values[index]; }} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``fixed-array direct indexing diagnoses constants and panics for runtime bounds``() =
        let runtime =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; let index: usize = 3; return values[index]; }"

        let artifact =
            Service.build (Path.Combine(runtime, "buk.toml")) (Path.Combine(runtime, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

        let constant =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; return values[3]; }"

        match Service.build (Path.Combine(constant, "buk.toml")) (Path.Combine(constant, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM219")
        | Error problem -> failwith $"constant bounds failure was not a user diagnostic: {problem}"
        | Ok _ -> failwith "constant out-of-bounds fixed-array index was accepted"

        let mixedExit =
            Helpers.tempSourcePackage
                "module Main; union E { Bad } func Read([i32; 3] values, usize index): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"

        let mixedContext = Helpers.semanticContext ()

        let mixedHir =
            Helpers.parse
                "module Main; union E { Bad } func Read([i32; 3] values, usize index): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"
            |> Binding.bindModule mixedContext
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins mixedContext))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins mixedContext)
            |> Helpers.get

        let mixedProgram = Hir.value mixedHir

        let readBody =
            mixedProgram.Bodies
            |> List.find (fun body -> body.FunctionId <> mixedProgram.MainFunctionId.Value)

        let panicFunctions, _ = Hir.exitFacts mixedHir
        Assert.Contains(readBody.FunctionId, panicFunctions)

        let mixedArtifact =
            Service.build (Path.Combine(mixedExit, "buk.toml")) (Path.Combine(mixedExit, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run mixedArtifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "LLVM")>]
    [<InlineData("\"\"", "0", -1)>]
    [<InlineData("\"A\"", "1", -1)>]
    [<InlineData("\"A\"", "9223372036854775808", -1)>]
    [<InlineData("\"A\"", "0", 65)>]
    [<InlineData("\"Bük\\n\"", "1", 195)>]
    member _.``checked StringView bytes guard backing reads``(text: string, index: string, expected: int) =
        let source =
            "module Main; union Option[T] { None, Some(T) } func Read(StringView text, usize index): Option[u8] { return text.GetByteChecked(index); } func Check(u8 byte): i32 { if byte == EXPECTED { return 42; } return 0; } export func Main(): i32 { return match Read(TEXT, INDEX) { .None => NONE, .Some(byte) => SOME, }; }"
                .Replace("TEXT", text)
                .Replace("INDEX", index)
                .Replace("EXPECTED", string (max 0 expected))
                .Replace("NONE", if expected < 0 then "42" else "0")
                .Replace("SOME", if expected < 0 then "0" else "Check(byte)")

        let root = Helpers.tempKernelSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // Check the general function as well: a constant caller may be optimized,
        // but the false bounds edge must bypass both address formation and load.
        Assert.Matches(
            @"(?s)br i1 %text_in_bounds, label %text_byte_present, label %text_byte_done.*?text_byte_present:.*?load i8, ptr %text_byte_address.*?br label %text_byte_done.*?text_byte_done:.*?phi ",
            llvm
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``UTF-8 text literal reaches native code as StringView``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Read(StringView value, usize index): Option[u8] { return value.GetByteChecked(index); } func Observe(StringView value): u8 { if value.ByteLength() == 5 { return match Read(value, 1) { .None => 0, .Some(byte) => byte, }; } return 0; } export func Main(): i32 { if Observe(\"Bük\\n\") == 195 { return 42; } return 0; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("%buk_string_view = type { ptr, i64 }", llvm)
        Assert.Contains("@buk_text_0 = private constant [5 x i8]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``StringView bytes support functional iterator traversal``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Sum(StringView value): usize { var total: usize = 0; for byte in value.AsBytes() { total = total + usize.From(byte); } return total; } export func Main(): i32 { if Sum(\"Buk\") == 290 { return 42; } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``for uses shared and mutable collection iterators``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 19 }); values.AddReserved(Cell { Value: 21 }); for item in values.Mut() { item.Value = item.Value + 1; } var total: i32 = 0; for item in values { total = total + item.Value; } return total; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList requires a discharge policy for resource payloads``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Main(): i32 { let items = SmallList[Resource, 1].Create(); return 0; }"

        let lookalike =
            Helpers.tempSourcePackage
                "module Main; interface Discharge[T] { func Discharge(take T value); } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } enum Policy { Value } conform Policy to Discharge[Resource] { func Discharge(take Resource value) { value.Close(); return; } } func Run(using Policy policy): i32 { use items = SmallList[Resource, 1].Create(); return 42; } export func Main(): i32 { let policy = Policy.Value; return Run(policy: policy); }"

        for rejected in [ root; lookalike ] do
            match Service.build (Path.Combine(rejected, "buk.toml")) (Path.Combine(rejected, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
            | result -> failwithf "expected SEM227 diagnostic, got %A" result

        let renamed =
            Helpers.tempSourcePackage
                "module Main; interface Dispose[T] { func Release(take T value) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } enum Policy { Value } conform Policy to Dispose[Resource] { func Release(take Resource value) [noalloc, no_panic, no_trap] { value.Close(); return; } } func Run(using Policy policy): i32 { use items = SmallList[Resource, 1].Create(); return 42; } export func Main(): i32 { let policy = Policy.Value; return Run(policy: policy); }"

        let artifact =
            Service.build (Path.Combine(renamed, "buk.toml")) (Path.Combine(renamed, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList Drain infers mutable capture and preserves callback safety``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Add(change i32 total, take i32 value) [noalloc, no_panic, no_trap] { total = value; return; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; var total = 0; items.Drain(|take value| Add(change total, take value)); return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let unsafeRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Bad(take i32 value) { panic; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain(|take value| Bad(take value)); return 0; }"

        match Service.build (Path.Combine(unsafeRoot, "buk.toml")) (Path.Combine(unsafeRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | result -> failwithf "expected scoped-consumer safety diagnostic, got %A" result

        let allocatingRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } func Reserve(change List[i32] values) { values.Reserve(1) catch { _ => Ignore(), }; return; } func Run(in: Allocator storage): i32 fails AllocError { var collected = List[i32].Create(0); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain([change collected] |take value| Reserve(change collected)); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(allocatingRoot, "buk.toml")) (Path.Combine(allocatingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sharedRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } func Observe(i32 expected, take i32 value) [noalloc, no_panic, no_trap] { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let expected = 42; items.Drain(|take value| Observe(expected, take value)); return expected; }"

        let sharedArtifact =
            Service.build (Path.Combine(sharedRoot, "buk.toml")) (Path.Combine(sharedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run sharedArtifact.ExecutablePath)

        let collisionRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let value = 0; items.Drain([value] |take value| Ignore()); return 0; }"

        match Service.build (Path.Combine(collisionRoot, "buk.toml")) (Path.Combine(collisionRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM011")
        | result -> failwithf "expected duplicate closure binding diagnostic, got %A" result

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections discharge residual resource payloads``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-small-list-discharge-" + Guid.NewGuid().ToString("N"))

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for package, source in [ "Std.Kernel", "kernel.buk"; "Std.Memory", "memory.buk" ] do
            let target = Path.Combine(root, package)
            Directory.CreateDirectory(Path.Combine(target, "src")) |> ignore
            File.Copy(Path.Combine(repository, "lib", package, "buk.toml"), Path.Combine(target, "buk.toml"))
            File.Copy(Path.Combine(repository, "lib", package, "src", source), Path.Combine(target, "src", source))

        let rawOutput, nativeManifest =
            if OperatingSystem.IsWindows() then
                ("""@link(system)
module Main;
import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Memory.{Discharge};
@callconv(.C) export extern unsafe func putchar(i32 character): i32 [noalloc, no_panic, no_trap];
func WriteMarker(i32 marker) [noalloc, no_panic, no_trap]
{
    unsafe "the C runtime consumes the marker synchronously" { putchar(marker); }
    return;
}
                """,
                 """[native.system.targets."x86_64-pc-windows-msvc"]
order = [{ input = "c" }]
[native.system.targets."x86_64-pc-windows-msvc".inputs.c]
kind = "system-library"
name = "ucrt.lib"
                """)
            else
                ("""@link(system)
module Main;
import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Memory.{Discharge};
@callconv(.C) export extern unsafe func putchar(i32 character): i32 [noalloc, no_panic, no_trap];
func WriteMarker(i32 marker) [noalloc, no_panic, no_trap]
{
    unsafe "the C runtime consumes the marker synchronously" { putchar(marker); }
    return;
}
                """,
                 """[native.system.targets."x86_64-unknown-linux-gnu"]
order = [{ input = "c" }]
[native.system.targets."x86_64-unknown-linux-gnu".inputs.c]
kind = "system-library"
name = "c"
                """)

        let tryBuildTool name (source: string) =
            let tool = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore
            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n{nativeManifest}"
            )

            Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) [ name; "Buk.Std.Kernel"; "Buk.Std.Memory" ]
            |> Helpers.get
            |> ignore

            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-" + name))

        let buildTool name source = tryBuildTool name source |> Helpers.get

        let common =
            rawOutput
            + """
@must_drop struct Resource
{
    i32 Marker;
    @cleanup func Close(take self)
    {
        WriteMarker(self.Marker);
        return;
    }
}

enum ResourceDischarge { Policy }

conform ResourceDischarge to Discharge[Resource]
{
    func Discharge(take Resource value)
    {
        value.Close();
        return;
    }
}

func Recover(take Rejected[Resource,CapacityError] failure)
{
    failure.Value.Close();
    return;
}

func Add(change SmallList[Resource, 3] items, i32 marker)
{
    items.Add(Resource { Marker: marker }) catch { failure => Recover(take failure), };
    return;
}
"""

        let resourceReplacementSources =
            seq {
                for owned, argumentKind in
                    [ false, "fresh"
                      false, "armed"
                      false, "nested"
                      true, "fresh"
                      true, "armed"
                      true, "nested" ] do
                    for rejected in [ false; true ] do
                        for terminal in [ "return 42;"; "fail Exit.Done;"; "panic;" ] do
                            let family = if owned then "owned" else "small"
                            let outcome = if rejected then "rejected" else "replaced"

                            let exitName =
                                if terminal = "panic;" then "panic"
                                elif terminal.StartsWith("fail") then "failure"
                                else "normal"

                            let storage = if owned then ", in: Allocator storage" else ""
                            let mainStorage = if owned then "in: Allocator storage" else ""

                            let acquire =
                                if owned then
                                    "use items = OwnedArray[Resource].Create(1, Initialize);"
                                else
                                    "use items = SmallList[Resource, 1].Create(); use initial = Resource { Marker: 65 }; items.Add(take initial) catch { failure => Recover(take failure), };"

                            let index = if rejected then 1 else 0
                            let expectedStored = if rejected then 65 else 66

                            let incoming =
                                if argumentKind <> "fresh" then
                                    "use incoming = Resource { Marker: 66 };"
                                else
                                    ""

                            let argument =
                                match argumentKind with
                                | "armed" -> "take incoming"
                                | "nested" -> "Mark(take incoming)"
                                | _ -> "Resource { Marker: 66 }"

                            let source =
                                common
                                    .Replace(
                                        "{CapacityError, Option, Rejected}",
                                        "{CapacityError, From, Option, Rejected}"
                                    )
                                    .Replace(
                                        "import Std.Memory.{Discharge};",
                                        "import Std.Memory.{BoundsError, Discharge};"
                                    )
                                + $"""
union Exit {{ Done, Allocation(AllocError) }}
conform Exit to From[AllocError]
{{
    func From(take AllocError error): Exit {{ return Exit.Allocation(error); }}
}}
func Initialize(usize index): Resource {{ return Resource {{ Marker: 65 }}; }}
func Mark(take Resource value): Resource {{ WriteMarker(77); return take value; }}
func RecoverSet(take Rejected[Resource,BoundsError] failure): Resource {{ return take failure.Value; }}
func FinishFailure(): i32 {{ WriteMarker(70); return 42; }}
func Run(using ResourceDischarge policy{storage}): i32 fails Exit
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    {acquire}
    if items.Count() != 1 {{ panic; }}
    {incoming}
    use {outcome} = items.Set({index}, {argument}) catch {{ failure => RecoverSet(take failure), }};
    let stored = match items.GetChecked(0) {{ .None => 0, .Some(value) => value.Marker, }};
    if stored != {expectedStored} {{ panic; }}
    {terminal}
}}
export func Main({mainStorage}): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ .Done => FinishFailure(), .Allocation(_) => 1, }};
}}
"""

                            let name = $"set-{family}-{outcome}-{exitName}-{argumentKind}"

                            let trace =
                                (if argumentKind = "nested" then "M" else "")
                                + (if rejected then "BADU" else "ABDU")
                                + (if exitName = "failure" then "F" else "")

                            yield name, source, ((if exitName = "panic" then 101 else 42), trace)

                for full in [ false; true ] do
                    let fill =
                        if full then
                            "items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };"
                        else
                            ""

                    let source =
                        common
                        + $"""
func Run(using ResourceDischarge policy): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    use items = SmallList[Resource, 1].Create();
    {fill}
    use incoming = Resource {{ Marker: 66 }};
    items.Add(take incoming) catch {{ failure => Recover(take failure), }};
    if items.Count() != 1 {{ panic; }}
    return 42;
}}
export func Main(): i32 {{ let policy = ResourceDischarge.Policy; return Run(policy: policy); }}
"""

                    yield $"add-armed-full-{full}", source, (42, if full then "BADU" else "BDU")

                let genericPolicy =
                    common
                        .Replace("enum ResourceDischarge { Policy }", "enum ResourceDischarge[T] { Policy }")
                        .Replace("conform ResourceDischarge to", "conform[T] ResourceDischarge[T] to")
                    + """
func Run(using ResourceDischarge[i32] policy): i32
{
    use items = SmallList[Resource, 1].Create();
    items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };
    return 42;
}
export func Main(): i32 { let policy = ResourceDischarge[i32].Policy; return Run(policy: policy); }
"""

                yield "generic-policy", genericPolicy, (42, "A")

                for owned in [ false; true ] do
                    for count, index in [ 0, 0; 1, 0; 1, 1 ] do
                        let acquire =
                            if owned then
                                $"use items = OwnedArray[Resource].Create({count}, Initialize);"
                            else
                                "use items = SmallList[Resource, 1].Create();"
                                + (if count = 1 then
                                       "items.Add(Resource { Marker: [] }) catch { failure => Recover(take failure), };"
                                   else
                                       "")

                        let source =
                            common
                                .Replace(
                                    "import Std.Memory.{Discharge};",
                                    "import Std.Memory.{BoundsError, Discharge};"
                                )
                                .Replace("i32 Marker;", "[i32; 0] Marker;")
                                .Replace("WriteMarker(self.Marker);", "WriteMarker(82);")
                                .Replace("Resource { Marker: marker }", "Resource { Marker: [] }")
                            + $"""
func Initialize(usize index): Resource {{ return Resource {{ Marker: [] }}; }}
func RecoverSet(take Rejected[Resource,BoundsError] failure): Resource {{ return take failure.Value; }}
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{{
    {acquire}
    use incoming = Resource {{ Marker: [] }};
    use returned = items.Set({index}, take incoming) catch {{ failure => RecoverSet(take failure), }};
    if items.Count() != {count} {{ panic; }}
    return 42;
}}
export func Main(in: Allocator storage): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ _ => 1, }};
}}
"""

                        yield $"set-zero-sized-{owned}-{count}-{index}", source, (42, if count = 0 then "R" else "RR")
            }

        let normalSource =
            """
func Consume(change i32 count, take Resource value)
{
    value.Close();
    count = 1;
    return;
}

func Run(using ResourceDischarge policy): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 65);
    Add(change items, 66);
    items.Clear();
    Add(change items, 67);
    var drained = 0;
    items.Drain([change drained] |take value| Consume(change drained, take value));
    if drained != 1 { return 0; }
    Add(change items, 68);
    Add(change items, 69);
    Add(change items, 70);
    use iter = items.IntoIter();
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let normal = buildTool "normal" (common + normalSource)

        let forSource =
            """
func Run(using ResourceDischarge policy): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 73);
    Add(change items, 74);
    Add(change items, 75);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let forCleanup = buildTool "for-cleanup" (common + forSource)

        let panicSource =
            """
func Run(using ResourceDischarge policy): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    panic;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let panic = buildTool "panic" (common + panicSource)

        let arithmeticUse =
            buildTool
                "arithmetic-use-panic"
                (common
                 + """
export func Main(): i32
{
    use resource = Resource { Marker: 85 };
    let maximum: i32 = 2147483647;
    return maximum + 1;
}
                 """)

        let arithmeticDefer =
            buildTool
                "arithmetic-defer-panic"
                (common
                 + """
export func Main(): i32
{
    defer
    {
        WriteMarker(68);
    }
    let maximum: i32 = 2147483647;
    return maximum + 1;
}
                 """)

        let negationPanics =
            [ for width, minimum in [ "i32", "2147483648"; "i64", "9223372036854775808" ] do
                  yield
                      buildTool
                          ("negation-panic-" + width)
                          (common
                           + $"func Negate({width} value): {width} {{ return -value; }} export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let minimum: {width} = -{minimum}; let ignored = Negate(minimum); return 0; }}") ]

        let booleanOwnership =
            [ for operation, left, expected in
                  [ "and", "false", (42, "DU")
                    "and", "true", (101, "CUD")
                    "or", "true", (42, "DU")
                    "or", "false", (101, "CUD") ] do
                  let artifact =
                      buildTool
                          ($"boolean-ownership-{operation}-{left}")
                          (common
                           + $"func Consume(take Resource value): bool {{ WriteMarker(67); value.Close(); return true; }} export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let ignored = {left} {operation} match Consume(take guard) {{ true => panic, false => panic, }}; return 42; }}")

                  yield artifact, expected ]

        let comparisonPanics =
            [ for name, operation in [ "equal", "=="; "not-equal", "!="; "less-equal", "<="; "greater-equal", ">=" ] do
                  yield
                      buildTool
                          ("comparison-panic-" + name)
                          (common.Replace(
                              "import Std.Kernel.{CapacityError, Option, Rejected};",
                              "import Std.Kernel.{CapacityError, Eq, Ord, Ordering, Option, Rejected};"
                           )
                           + $"struct Key {{ i32 Value; func Equals(self, Key other): bool {{ panic; }} func Compare(self, Key other): Ordering {{ panic; }} }} conform Key to Eq; conform Key to Ord; export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let first = Key {{ Value: 1 }}; let second = Key {{ Value: 2 }}; let ignored = first {operation} second; return 0; }}") ]

        let failureSource =
            """
enum E { Bad }

func Run(using ResourceDischarge policy): i32 fails E
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    fail E.Bad;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { .Bad => 42, };
}
"""

        let failure = buildTool "failure" (common + failureSource)

        let listReturn =
            buildTool
                "list-return"
                (common
                 + """
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let reservationPanic =
            buildTool
                "reservation-panic"
                (common
                 + """
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use guard = Resource { Marker: 85 };
    defer { WriteMarker(68); }
    use items = List[Resource].Create(1);
    items.AddReserved(Resource { Marker: 65 });
    use incoming = Resource { Marker: 66 };
    items.AddReserved(take incoming);
    return 0;
}
export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let deliberateTrap =
            buildTool
                "reservation-trap-neighbor"
                (common
                 + """
export func Main(): i32
{
    use guard = Resource { Marker: 85 };
    defer { WriteMarker(68); }
    trap;
}
                 """)

        let capturedTakeTools =
            [ for fails in [ false; true ] do
                  for retained in [ false; true ] do
                      for closure in [ "direct"; "explicit"; "inferred"; "nested" ] do
                          let exit = if fails then "fail E.Bad;" else "return 42;"
                          let binding = if retained then "use retained = take incoming;" else ""
                          let owner = if retained then "retained" else "incoming"

                          let expression =
                              $"Consume(Maybe(), take {owner}) catch {{ .Bad => RecoverCaptured(take {owner}), }}"

                          let invoke =
                              if closure = "direct" then
                                  $"return {expression};"
                              else
                                  let captures = if closure = "explicit" then $"[take {owner}]" else ""

                                  let body =
                                      if closure = "nested" then
                                          $"Invoke(take || {expression})"
                                      else
                                          expression

                                  $"let actionValue: scoped func take(): i32 = {captures} || {body}; use action = take actionValue; return action();"

                          let source =
                              common
                              + $"""
enum E {{ Bad }}
func Maybe(): i32 fails E {{ WriteMarker(70); {exit} }}
func Consume(i32 code, take Resource value): i32 {{ WriteMarker(67); value.Close(); return code; }}
func RecoverCaptured(take Resource value): i32 {{ WriteMarker(72); value.Close(); return 42; }}
func Invoke(func take action(): i32): i32 {{ return action(); }}
func Run(take Resource incoming): i32
{{
    {binding}
    {invoke}
}}
export func Main(): i32 {{ use value = Resource {{ Marker: 82 }}; return Run(take value); }}
"""

                          yield fails, buildTool ($"captured-take-{fails}-{retained}-{closure}") source ]

        let closureAbandonTools =
            [ for panics in [ false; true ] do
                  for explicit in [ false; true ] do
                      let captures = if explicit then "[take resource]" else ""
                      let exit = if panics then "panic;" else "fail E.Bad;"

                      let source =
                          common
                          + $"""
enum E {{ Bad }}
func Consume(take Resource value): i32 {{ value.Close(); return 42; }}
func Run(): i32 fails E
{{
    use resource = Resource {{ Marker: 82 }};
    let actionValue: scoped func take(): i32 = {captures} || Consume(take resource);
    use action = take actionValue;
    {exit}
}}
export func Main(): i32 {{ return Run() catch {{ _ => 42, }}; }}
"""

                      yield panics, buildTool ($"closure-abandon-{panics}-{explicit}") source ]

        let fixedArrayStoreTools =
            [ for outcome in [ "bounds"; "overflow"; "rhs"; "success" ] do
                  let index =
                      if outcome = "bounds" then "1"
                      elif outcome = "overflow" then "18446744073709551615"
                      else "0"

                  let step = if outcome = "overflow" then "1" else "0"
                  let value = if outcome = "rhs" then "panic;" else "return 42;"

                  let source =
                      common
                      + $"""
func Index(): usize {{ WriteMarker(73); return {index}; }}
func Value(): i32 {{ WriteMarker(86); {value} }}
export func Main(): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    var values = [0];
    values[Index() + {step}] = Value();
    return values[0];
}}
"""

                  yield outcome, buildTool ($"fixed-array-store-{outcome}") source ]

        let fixedArrayIndexTools =
            [ for field in [ false; true ] do
                  for panics in [ false; true ] do
                      let receiver = if field then "holder.Values" else "values"
                      let index = if panics then 1 else 0

                      let source =
                          common
                          + $"""
struct Holder {{ [i32; 1] Values; }}
func Make(): [i32; 1] {{ WriteMarker(82); return [42]; }}
func Index(): usize {{ WriteMarker(73); return {index}; }}
export func Main(): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    let values = Make();
    let holder = Holder {{ Values: values }};
    let index = Index();
    return {receiver}[index];
}}
"""

                      yield panics, buildTool ($"fixed-array-index-{field}-{panics}") source ]

        let matchCleanupTools =
            [ for panics in [ false; true ] do
                  let choose = if panics then "true" else "false"

                  let source =
                      common
                      + $"""
func ConsumeMatched(take Resource value): i32 {{ value.Close(); return 42; }}
func Run(bool choose): i32
{{
    use value = Resource {{ Marker: 82 }};
    let result = match choose {{ true if panic => 0, _ => ConsumeMatched(take value), }};
    return result;
}}
export func Main(): i32 {{ return Run({choose}); }}
"""

                  yield panics, buildTool ($"match-cleanup-{panics}") source ]

        let operandExitTools =
            [ for panics in [ false; true ] do
                  for shape in
                      [ "array"
                        "tuple"
                        "call"
                        "take"
                        "fresh"
                        "callable-exit"
                        "callable-producer"
                        "literal-producer"
                        "bounds-exit"
                        "move" ] do
                      let body =
                          match shape with
                          | "array" -> "let values = [First(), Later()];"
                          | "tuple" -> "let values = (First(), Later());"
                          | "call" -> "let value = Pair(First(), Later());"
                          | "take" -> "let value = Consume(take guard, Later());"
                          | "fresh" -> "let value = Consume(MakeResource(), Later());"
                          | "callable-exit" ->
                              "let later: func(): i32 fails E = Later; let value = Consume(MakeResource(), later());"
                          | "callable-producer" ->
                              "let maker: func(): Resource [noalloc, no_panic, no_trap] = MakeResource; use value = (maker(), Later()).0;"
                          | "literal-producer" -> "use value = (Resource { Marker: 66 }, Later()).0;"
                          | "bounds-exit" ->
                              "let values = [42]; let index: usize = 1; use value = (MakeResource(), values[index]).0;"
                          | _ -> "let value = ConsumeMove(Make(), Later());"

                      let exit = if panics then "panic;" else "fail E.Bad;"

                      let source =
                          common
                          + $"""
enum E {{ Bad }}
@move_only struct Payload {{ i32 Value; }}
func Make(): Payload [noalloc, no_panic, no_trap]
{{
    WriteMarker(67);
    return Payload {{ Value: 42 }};
}}
func First(): i32 [noalloc, no_panic, no_trap] {{ WriteMarker(67); return 42; }}
func MakeResource(): Resource [noalloc, no_panic, no_trap] {{ WriteMarker(67); return Resource {{ Marker: 66 }}; }}
func Later(): i32 fails E {{ WriteMarker(70); {exit} }}
func Pair(i32 first, i32 second): i32 {{ return first; }}
func Consume(take Resource value, i32 second): i32 {{ value.Close(); return second; }}
func ConsumeMove(Payload value, i32 second): i32 {{ return value.Value; }}
func Run(): i32 fails E
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    {body}
    return 0;
}}
export func Main(): i32 {{ return Run() catch {{ .Bad => 42, }}; }}
"""

                      if
                          List.contains
                              shape
                              [ "take"
                                "fresh"
                                "callable-exit"
                                "callable-producer"
                                "literal-producer"
                                "bounds-exit" ]
                      then
                          match tryBuildTool ($"operand-{shape}-{panics}") source with
                          | Error(UserDiagnostics diagnostics) ->
                              Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
                          | Error problem -> failwithf "unexpected owning argument rejection for %s: %A" shape problem
                          | Ok _ -> failwithf "unentered owning argument was accepted for %s" shape
                      else
                          let artifact = buildTool ($"operand-{shape}-{panics}") source
                          yield panics, shape, artifact ]

        let listAdd =
            buildTool
                "list-add"
                (common
                 + """
func RecoverAdd(take Rejected[Resource,AllocError] failure)
{
    failure.Value.Close();
    return;
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(0);
    items.Add(Resource { Marker: 65 }) catch { failure => RecoverAdd(take failure), };
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listFailure =
            buildTool
                "list-failure"
                (common
                 + """
enum E { Bad }

func Fail(take List[Resource] incoming): i32 fails E
{
    use items = OwnedArray[Resource].FromList(take incoming);
    fail E.Bad;
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return Fail(take items) catch { .Bad => 42, };
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPartial =
            buildTool
                "list-partial"
                (common
                 + """
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(3);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    items.AddReserved(Resource { Marker: 67 });
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPanic =
            buildTool
                "list-panic"
                (common
                 + """
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    panic;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let ownedPartial =
            buildTool
                "owned-partial"
                (common
                 + """
func Initialize(usize index): Resource
{
    if index == 0 { return Resource { Marker: 65 }; }
    if index == 1 { return Resource { Marker: 66 }; }
    return Resource { Marker: 67 };
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = OwnedArray[Resource].Create(3, Initialize);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let fixedPartial =
            buildTool
                "fixed-partial"
                (common
                 + """
func Values(): [Resource; 3]
{
    return [Resource { Marker: 65 }, Resource { Marker: 66 }, Resource { Marker: 67 }];
}

func Run(take [Resource; 3] items, using ResourceDischarge policy): i32
{
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(take Values(), policy: policy);
}
                 """)

        let constructionSources =
            [ for count, prefix, expected in
                  [ 0, 0, (42, "Z")
                    3, 0, (101, "Z")
                    3, 1, (101, "AZ")
                    3, 2, (101, "BAZ")
                    3, 3, (42, "CBAZ") ] do
                  let source =
                      $"""
func Initialize(usize index): Resource
{{
    if index == {prefix} {{ panic; }}
    if index == 0 {{ return Resource {{ Marker: 65 }}; }}
    if index == 1 {{ return Resource {{ Marker: 66 }}; }}
    return Resource {{ Marker: 67 }};
}}
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{{
    use outer = Resource {{ Marker: 90 }};
    use items = OwnedArray[Resource].Create({count}, Initialize);
    return 42;
}}
export func Main(in: Allocator storage): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ _ => 0, }};
}}
"""

                  yield $"owned-prefix-{count}-{prefix}", source, expected ]

            @ [ "owned-allocation-rejection",
                """
func Initialize(usize index): Resource
{
    WriteMarker(73);
    return Resource { Marker: 65 };
}
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use outer = Resource { Marker: 90 };
    use items = OwnedArray[Resource].Create(18446744073709551615, Initialize);
    return 0;
}
export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 42, };
}
""",
                (42, "Z")
                "small-zero-capacity",
                """
func Run(using ResourceDischarge policy): i32
{
    use outer = Resource { Marker: 90 };
    use items = SmallList[Resource, 0].Create();
    items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };
    return 42;
}
export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
""",
                (42, "AZ") ]

        let constructionSources =
            constructionSources
            @ [ for tuple in [ false; true ] do
                    for panics in [ false; true ] do
                        let payload = "Stored"

                        let declaration =
                            if tuple then
                                "type Stored = (List[i32], i32);"
                            else
                                "struct Stored { List[i32] Items; }"

                        let value =
                            if tuple then
                                "(take inner, 0)"
                            else
                                "Stored { Items: take inner }"

                        let terminal = if panics then "if index == 1 { panic; }" else ""

                        let source =
                            $"""
{declaration}
func AbortPayload(): {payload} {{ panic; }}
func Make(in: Allocator storage): {payload} fails AllocError
{{
    let inner = List[i32].Create(1);
    return {value};
}}
func Initialize(usize index, in: Allocator storage): {payload}
{{
    {terminal}
    return Make() catch {{ _ => AbortPayload(), }};
}}
func Run(in: Allocator storage): i32 fails AllocError
{{
    use outer = Resource {{ Marker: 90 }};
    let items = OwnedArray[{payload}].Create(2, [storage] |index| Initialize(index, in: storage));
    return 42;
}}
export func Main(in: Allocator storage): i32
{{
    return Run() catch {{ _ => 0, }};
}}
"""

                        yield $"owned-storage-{tuple}-{panics}", source, ((if panics then 101 else 42), "Z") ]

        for name, body in [ "empty", ""; "break", "break;"; "continue", "continue;" ] do
            let leakingSource =
                $"""
func Run(using ResourceDischarge policy): i32
{{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    for value in take items {{ {body} }}
    return 42;
}}

export func Main(): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}}
"""

            match tryBuildTool ("leak-" + name) (common + leakingSource) with
            | Error _ -> ()
            | Ok _ -> failwith $"MustDrop for payload escaped through {name} body"

        let run path =
            let start =
                ProcessStartInfo(
                    path,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            use childProcess = Process.Start start
            let output = childProcess.StandardOutput.ReadToEnd()
            childProcess.StandardError.ReadToEnd() |> ignore
            childProcess.WaitForExit()
            childProcess.ExitCode, output

        for explicit in [ false; true ] do
            for reversed in [ false; true ] do
                for panics in [ false; true ] do
                    let application = if explicit then "Dispatch[Cell]" else "Dispatch"
                    let terminal = if panics then "panic;" else "fail E.Bad;"
                    let callback = "|item| { WriteMarker(67); return item.Value; }"

                    let arguments =
                        if reversed then
                            $"action: {callback}, value: FailCell(), later: Later()"
                        else
                            $"value: FailCell(), action: {callback}, later: Later()"

                    let source =
                        common
                        + $"""
enum E {{ Bad }}
struct Cell {{ i32 Value; }}
func FailCell(): Cell fails E {{ WriteMarker(70); {terminal} }}
func Later(): i32 {{ WriteMarker(76); return 0; }}
func Dispatch[T](T value, func action(T): i32, i32 later): i32 {{ return action(value); }}
func Run(): i32 fails E {{
    use guard = Resource {{ Marker: 82 }};
    return {application}({arguments});
}}
export func Main(): i32 {{ return Run() catch {{ .Bad => 42, }}; }}
"""

                    let artifact =
                        buildTool ($"inference-pre-entry-{explicit}-{reversed}-{panics}") source
                    // F is the failed argument and R is the armed caller cleanup.
                    // Neither later argument L nor callback body C may execute.
                    Assert.Equal(((if panics then 101 else 42), "FR"), run artifact.ExecutablePath)

        Assert.Equal((42, "BACFED"), run normal.ExecutablePath)

        for fails, artifact in capturedTakeTools do
            Assert.Equal((42, if fails then "FHR" else "FCR"), run artifact.ExecutablePath)

        for panics, artifact in closureAbandonTools do
            Assert.Equal(((if panics then 101 else 42), "R"), run artifact.ExecutablePath)

        for panics, artifact in matchCleanupTools do
            Assert.Equal(((if panics then 101 else 42), "R"), run artifact.ExecutablePath)

        for panics, artifact in fixedArrayIndexTools do
            Assert.Equal(((if panics then 101 else 42), "RIDU"), run artifact.ExecutablePath)

        for outcome, artifact in fixedArrayStoreTools do
            let code = if outcome = "success" then 42 else 101

            let trace =
                if outcome = "bounds" || outcome = "overflow" then
                    "IDU"
                else
                    "IVDU"

            Assert.Equal((code, trace), run artifact.ExecutablePath)

        for name, source, expected in resourceReplacementSources do
            let artifact = buildTool name source
            Assert.Equal(expected, run artifact.ExecutablePath)

        for name, source, expected in constructionSources do
            let artifact = buildTool name (common + source)
            Assert.Equal(expected, run artifact.ExecutablePath)

        // Byte-count overflow requires a nonzero-sized payload.
        for name, source, expected in
            constructionSources
            |> List.filter (fun (name, _, _) -> name <> "owned-allocation-rejection") do
            let zeroSized =
                (common + source)
                    .Replace("i32 Marker;", "[i32; 0] Marker;")
                    .Replace("WriteMarker(self.Marker)", "WriteMarker(82)")
                    .Replace("Marker: 65", "Marker: []")
                    .Replace("Marker: 66", "Marker: []")
                    .Replace("Marker: 67", "Marker: []")
                    .Replace("Marker: 90", "Marker: []")
                    .Replace("Marker: marker", "Marker: []")

            let artifact = buildTool (name + "-zero-sized") zeroSized
            Assert.Equal((fst expected, String.replicate (snd expected).Length "R"), run artifact.ExecutablePath)

        Assert.Equal((42, "IKJ"), run forCleanup.ExecutablePath)
        Assert.Equal((42, "HG"), run failure.ExecutablePath)
        Assert.Equal((42, "BA"), run listReturn.ExecutablePath)
        Assert.Equal((101, "BADU"), run reservationPanic.ExecutablePath)
        let trapCode, trapOutput = run deliberateTrap.ExecutablePath
        Assert.NotEqual(0, trapCode)
        Assert.NotEqual(101, trapCode)
        Assert.Equal("", trapOutput)

        for panics, shape, artifact in operandExitTools do
            let expectedTrace = if shape = "take" then "FDU" else "CFDU"
            Assert.Equal(((if panics then 101 else 42), expectedTrace), run artifact.ExecutablePath)

        Assert.Equal((42, "A"), run listAdd.ExecutablePath)
        Assert.Equal((42, "BA"), run listFailure.ExecutablePath)
        Assert.Equal((42, "ACB"), run listPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run ownedPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run fixedPartial.ExecutablePath)
        let panicCode, panicOutput = run panic.ExecutablePath
        Assert.NotEqual(0, panicCode)
        Assert.Equal("HG", panicOutput)
        Assert.Equal((101, "U"), run arithmeticUse.ExecutablePath)
        Assert.Equal((101, "D"), run arithmeticDefer.ExecutablePath)

        for artifact in negationPanics do
            Assert.Equal((101, "DU"), run artifact.ExecutablePath)

        for artifact, expected in booleanOwnership do
            Assert.Equal(expected, run artifact.ExecutablePath)

        for artifact in comparisonPanics do
            Assert.Equal((101, "DU"), run artifact.ExecutablePath)

        let listPanicCode, listPanicOutput = run listPanic.ExecutablePath
        Assert.NotEqual(0, listPanicCode)
        Assert.Equal("BA", listPanicOutput)


        let model = Path.Combine(root, "Resource.Model")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        let modelSource = Path.Combine(model, "src", "model.buk")

        File.WriteAllText(
            modelSource,
            common
                .Replace("module Main;", "module Resource.Model;")
                .Replace("@must_drop struct Resource", "@must_drop export struct Resource")
                .Replace("@cleanup func Close", "@cleanup export func Close")
                .Replace("enum ResourceDischarge", "export enum ResourceDischarge")
                .Replace("func WriteMarker", "export func WriteMarker")
                .Replace("func Recover(", "export func Recover(")
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            $"[package]\nname = \"resourcemodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Resource.Model\"]\n{nativeManifest}"
        )

        let sourceFreeSources =
            resourceReplacementSources
            |> Seq.filter (fun (name, _, _) -> name.EndsWith("-armed", StringComparison.Ordinal))
            |> Seq.map (fun (name, source, expected) ->
                name,
                "module Main; import Std.Kernel.{CapacityError, From, Option, Rejected}; import Std.Memory.{BoundsError, Discharge}; import Resource.Model.{Resource, ResourceDischarge, WriteMarker, Recover};\n"
                + source.Substring(source.IndexOf("union Exit", StringComparison.Ordinal)),
                expected)
            |> Seq.append (
                constructionSources
                |> Seq.map (fun (name, source, expected) ->
                    name,
                    "module Main; import Std.Kernel.{CapacityError, From, Option, Rejected}; import Std.Memory.{BoundsError, Discharge}; import Resource.Model.{Resource, ResourceDischarge, WriteMarker, Recover};\n"
                    + source,
                    expected)
            )
            |> Seq.toList

        let app = Path.Combine(root, "source-free-app")
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore
        let appSource = Path.Combine(app, "src", "main.buk")
        let _, firstSource, firstExpected = sourceFreeSources.Head
        File.WriteAllText(appSource, firstSource)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"resourceconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\nmemory = { path = \"../Std.Memory\" }\nmodel = { path = \"../Resource.Model\" }\n"
        )

        Service.grantResolvedAuthority manifest [ "resourcemodel"; "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "source-free-out")
        let published = Service.build manifest output |> Helpers.get
        Assert.Equal(firstExpected, run published.ExecutablePath)

        for path in
            [ modelSource
              appSource
              Path.Combine(root, "Std.Kernel", "src", "kernel.buk")
              Path.Combine(root, "Std.Memory", "src", "memory.buk") ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let packages =
            [ "Buk.Std.Kernel", [ "CapacityError"; "From"; "Option"; "Rejected" ]
              "Buk.Std.Memory", [ "BoundsError"; "Discharge" ]
              "resourcemodel", [ "Resource"; "ResourceDischarge"; "WriteMarker"; "Recover" ] ]
            |> List.map (fun (package, names) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let host = Target.admittedHost () |> Helpers.get

        for source, code in
            [ firstSource
                  .Replace("using ResourceDischarge policy", "using bool policy")
                  .Replace("let policy = ResourceDischarge.Policy", "let policy = true"),
              "SEM227"
              firstSource
                  .Replace(
                      "using ResourceDischarge policy",
                      "using ResourceDischarge policy, using ResourceDischarge second"
                  )
                  .Replace("Run(policy: policy)", "Run(policy: policy, second: policy)"),
              "SEM145" ] do
            match
                Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) packages
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = code)
            | result -> failwithf "expected source-free discharge rejection %s, got %A" code result

        let native: NativeLinkInput =
            { Dependency = "system"
              Id = "c"
              Kind = SystemLibrary
              Path = None
              SdkName = Some(if OperatingSystem.IsWindows() then "ucrt.lib" else "c")
              Identity = ContentHash.ofBytes (Encoding.UTF8.GetBytes nativeManifest) }

        for name, source, expected in sourceFreeSources do
            let compiled =
                Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) packages
                |> Helpers.get

            let objectPath = Path.Combine(output, name + ".obj")
            File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)
            let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
            let executable = Path.Combine(output, name + ".exe")

            let plan =
                Buk.Compiler.Service.createLinkPlanManyWithNative
                    host
                    (Helpers.nativeLinker ())
                    (objectPath
                     :: ([ "Buk.Std.Kernel"; "Buk.Std.Memory"; "resourcemodel" ]
                         |> List.map (fun package -> Path.Combine(output, package + extension))))
                    executable
                    [ native ]
                    [ NativeInput native.Id ]
                    { Payloads = [] }
                |> Helpers.get
                |> Buk.Compiler.Service.verifyLinkPlan
                |> Helpers.get
                |> LinkPlan.value

            let start =
                ProcessStartInfo(
                    plan.LinkerPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            plan.Arguments |> List.iter start.ArgumentList.Add
            use link = Process.Start start
            link.WaitForExit()
            Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())
            Assert.Equal(expected, run executable)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collection identities are admitted``() =
        let root =
            Helpers.tempKernelSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
enum CapacityError { Full }
struct Rejected[T,E] { T Value; E Error; }
func Ignore() { return; }
func Run(in: Allocator storage): i32 fails AllocError
{
    var small = SmallList[i32, 4].Create();
    small.Add(10) catch { _ => Ignore(), };
    small.Add(11) catch { _ => Ignore(), };
    small.Add(21) catch { _ => Ignore(), };
    let smallFound = match small.GetChecked(2) { .None => 0, .Some(value) => value, };
    var smallTotal: i32 = 0;
    for value in small { smallTotal = smallTotal + value; }
    var values = List[i32].Create(2);
    values.AddReserved(19);
    values.AddReserved(23);
    let owned = OwnedArray[i32].FromList(take values);
    let ownedFound = match owned.GetChecked(1) { .None => 0, .Some(value) => value, };
    var total: i32 = 0;
    for value in owned { total = total + value; }
    if small.IsEmpty() { return 0; }
    if small.Count() != 3 { return 0; }
    if small.Capacity() != 4 { return 0; }
    if smallFound != 21 { return 0; }
    if owned.IsEmpty() { return 0; }
    if owned.Count() != 2 { return 0; }
    if ownedFound != 23 { return 0; }
    return total;
}
export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 0, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``direct consuming List iteration transfers each element``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(2); values.AddReserved(20); values.AddReserved(22); var total = 0; for value in take values { total = total + value; } return total; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays use direct shared iteration``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values = [20, 22]; var total = 0; for value in values { total = total + value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays expose mutable and consuming iteration``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } export func Main(): i32 { var values = [Cell { Value: 19 }, Cell { Value: 21 }]; for value in values.Mut() { value.Value = value.Value + 1; } var total = 0; for value in take values { total = total + value.Value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Add rejects capacity overflow``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } struct Holder { SmallList[i32, 2] Items; } func Ignore() { return; } func Mark(change bool value) { value = true; return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => Ignore(), }; var rejected = false; items.Add(42) catch { _ => Mark(change rejected), }; items.Clear(); items.Add(42) catch { _ => Ignore(), }; let removed = match items.Remove(0) { .None => 0, .Some(value) => value, }; var source = SmallList[i32, 3].Create(); source.Add(10) catch { _ => Ignore(), }; source.Add(11) catch { _ => Ignore(), }; source.Add(21) catch { _ => Ignore(), }; var iter = source.IntoIter(); let first = match iter.Next() { .None => 0, .Some(value) => value, }; let second = match iter.Next() { .None => 0, .Some(value) => value, }; let third = match iter.Next() { .None => 0, .Some(value) => value, }; var holder = Holder { Items: SmallList[i32, 2].Create() }; holder.Items.Add(42) catch { _ => Ignore(), }; let nested = match holder.Items.Remove(0) { .None => 0, .Some(value) => value, }; holder.Items.Clear(); if rejected { if items.IsEmpty() { if holder.Items.IsEmpty() { if nested == removed { if first + second + third == removed { return removed; } } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } enum BoundsError { OutOfBounds } struct Rejected[T,E] { T Value; E Error; } @move_only struct Payload { i32 Value; } func Ignore() { return; } func Recover(take Rejected[Payload,BoundsError] failure): Payload { return take failure.Value; } export func Main(): i32 { var items = SmallList[Payload, 1].Create(); items.Add(Payload { Value: 11 }) catch { _ => Ignore(), }; let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let unchanged = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if current == 31 { if rejected.Value == 42 { if unchanged == 31 { return 42; } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum BoundsError { OutOfBounds } struct Rejected[T,E] { T Value; E Error; } @move_only struct Payload { i32 Value; } func Recover(take Rejected[Payload,BoundsError] failure): Payload { return take failure.Value; } func Run(in: Allocator storage): i32 fails AllocError { var source = List[Payload].Create(1); source.AddReserved(Payload { Value: 11 }); var items = OwnedArray[Payload].FromList(take source); let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if rejected.Value == 42 { if current == 31 { return 42; } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Create initializes once in ascending order``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Initialize(change usize next, usize index): i32 { if index != next { return 0; } next = next + 1; return 13; } func Run(in: Allocator storage): i32 fails AllocError { var next: usize = 0; var items = OwnedArray[i32].Create(3, |index| Initialize(change next, index)); let empty = OwnedArray[i32].Create(0, |index| Initialize(change next, index)); var total = 0; for item in take items { total = total + item; } if next != 3 { return 0; } return total + 3; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collection allocation rejects byte-count overflow``() =
        let sources =
            [ "module Main; func Run(in: Allocator storage): i32 fails AllocError { let values = List[i32].Create(18446744073709551615); return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 42, }; }"
              "module Main; func Initialize(usize index): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { let values = OwnedArray[i32].Create(18446744073709551615, Initialize); return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 42, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempKernelSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List AddReserved reservation violation enters controlled Panic``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
func Run(in: Allocator storage): i32 fails AllocError
{
    var values = List[i32].Create(0);
    values.AddReserved(42);
    return 0;
}

export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 42, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections reclaim nested storage owners``() =
        let sources =
            [ "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var outer = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); outer.AddReserved(take first); outer.AddReserved(take second); outer.AddReserved(take third); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var source = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); source.AddReserved(take first); source.AddReserved(take second); source.AddReserved(take third); var outer = OwnedArray[List[i32]].FromList(take source); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var outer = SmallList[List[i32], 2].Create(); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { let first = List[i32].Create(1); let second = List[i32].Create(1); let outer: [List[i32]; 2] = [take first, take second]; return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            let marker =
                if index < 2 then
                    "reclaim_element_remaining"
                else
                    "reclaim_inline_element"

            Assert.Contains(marker, artifact.LlvmText)
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``tuple storage fields reclaim on ordinary scope exit``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Run(in: Allocator storage): i32 fails AllocError { let inner = List[i32].Create(1); let pair: (List[i32], i32) = (take inner, 0); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collections expose checked mutable views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } struct Cell { i32 Value; } func Ignore() { return; } func Write(MutView[Cell] cell, i32 value): i32 { cell.Value = value; return cell.Value; } func Run(in: Allocator storage): i32 fails AllocError { var small = SmallList[Cell, 2].Create(); small.Add(Cell { Value: 1 }) catch { _ => Ignore(), }; small.Add(Cell { Value: 2 }) catch { _ => Ignore(), }; let left = match small.GetMutChecked(1) { .None => 0, .Some(cell) => Write(cell, 20), }; var values = List[Cell].Create(1); values.AddReserved(Cell { Value: 1 }); var owned = OwnedArray[Cell].FromList(take values); let right = match owned.GetMutChecked(0) { .None => 0, .Some(cell) => Write(cell, 22), }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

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

    [<Theory; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    [<InlineData("func Answer[const N: usize](): usize { return N + 1; }",
                 "if Answer[40 + 1]() == 42 { return 42; } return 0;")>]
    [<InlineData("func Make[const N: usize](): [i32; N + 1] { return [42; N + 1]; }",
                 "let values = Make[1](); return values[1];")>]
    [<InlineData("func Answer[const N: usize](): i32 { let values: [i32; N + 1] = [42; N + 1]; return values[N]; }",
                 "return Answer[1]();")>]
    member _.``const generic native values and dependent extents specialize``(declaration: string, body: string) =
        let root =
            Helpers.tempSourcePackage $"module Main; {declaration} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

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
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``associated const recipes select fresh source-deleted subjects in the same process``(defaulted: bool) =
        let declaration =
            if defaulted then
                "export interface Policy[const N: usize] { const Value: usize = N + 1; } export struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy[N];"
            else
                "export interface Policy { const Value: usize; } export struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy { const Value: usize = N + 1; }"

        let consumer argument expected =
            $"module Main; import Numbers.{{Owner,Policy}}; export func Main(): i32 {{ if Owner[{argument}].Value == {expected} {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage (consumer 41 42)
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")
        File.WriteAllText(librarySource, $"module Numbers; {declaration}")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"const-associated-recipes\"\nkind = \"library\"\nroot = \"src\"\n"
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

        // Same-process source-deleted evidence: Owner[42] was not selected by
        // the producer build. Its supplied/default recipe must yield 43 rather
        // than reusing the previously selected Owner[41] value of 42.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer 42 43))
                [ StableKey.create "const-associated-recipes" |> Helpers.get,
                  Path.Combine(output, "const-associated-recipes.bki"),
                  [ "Owner"; "Policy" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``constrained generic associated constants select distinct concrete subjects``() =
        let source =
            "module Main; interface Valued { const Value: i32; } struct First {} struct Second {} conform First to Valued { const Value: i32 = 41; } conform Second to Valued { const Value: i32 = 43; } func Read[T](): i32 requires T: Valued { return T.Value; } export func Main(): i32 { if Read[First]() != 41 { return 1; } if Read[Second]() != 43 { return 2; } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "SemanticCore"); Trait("Category", "PanicCore")>]
    [<InlineData("true", 42); InlineData("false", 101)>]
    member _.``constrained Boolean associated constants preserve lazy right operand execution``
        (enabled: string, expected: int)
        =
        let source =
            $"module Main; interface Switch {{ const Enabled: bool; }} struct Choice {{}} conform Choice to Switch {{ const Enabled: bool = {enabled}; }} func Check[T](): bool requires T: Switch {{ return T.Enabled or (1 / 0 == 0); }} export func Main(): i32 {{ if Check[Choice]() {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``constrained associated reads instantiate unseen source-deleted subjects in the same process``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; import Values.{First,Second,Valued,Read}; export func Main(): i32 { if Read[First]() == 41 { return 42; } return 1; }"

        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Values; export interface Valued { const Value: i32; } export struct First {} export struct Second {} conform First to Valued { const Value: i32 = 41; } conform Second to Valued { const Value: i32 = 43; } export func Read[T](): i32 requires T: Valued { return T.Value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"constrained-associated-values\"\nkind = \"library\"\nroot = \"src\"\n"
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
        // Same-process evidence: the producer only instantiated Read[First].
        // With both sources deleted, Read[Second] must specialize from its capsule.
        let consumer =
            "module Main; import Values.{First,Second,Valued,Read}; export func Main(): i32 { if Read[Second]() != 43 { return 1; } if Read[First]() != 41 { return 2; } return 42; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "constrained-associated-values" |> Helpers.get,
                  Path.Combine(output, "constrained-associated-values.bki"),
                  [ "First"; "Second"; "Valued"; "Read" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Theory; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    [<InlineData("func Read[T](): i32 requires T: Sized { let values: [i32; T.Capacity] = [42; T.Capacity]; return values[T.Capacity - 1]; }",
                 "return Read[Choice]();")>]
    [<InlineData("func Make[T](): [i32; T.Capacity] requires T: Sized { return [42; T.Capacity]; }",
                 "let values = Make[Choice](); return values[1];")>]
    [<InlineData("func Count[const N: usize](): usize { return N; } func Read[T](): usize requires T: Sized { return Count[T.Capacity](); }",
                 "if Read[Choice]() == 2 { return 42; } return 0;")>]
    member _.``constrained associated constants normalize in required positions``(declaration: string, body: string) =
        let source =
            $"module Main; interface Sized {{ const Capacity: usize; }} struct Choice {{}} conform Choice to Sized {{ const Capacity: usize = 2; }} {declaration} export func Main(): i32 {{ {body} }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``dependent inherent constants select distinct concrete arguments and forward generically``() =
        let source =
            "module Main; struct Owner[const N: usize] { const Value: usize = N + 1; } func Read[const N: usize](): usize { return Owner[N].Value; } func Forward[const N: usize](): usize { return Read[N](); } export func Main(): i32 { if Owner[40].Value != 41 { return 1; } if Owner[41].Value != 42 { return 2; } if Forward[40]() != 41 { return 3; } if Forward[41]() != 42 { return 4; } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``dependent inherent constants instantiate unseen source-deleted arguments in the same process``() =
        let consumer argument expected =
            $"module Main; import Numbers.{{Owner,Forward}}; export func Main(): i32 {{ if Owner[{argument}].Value != {expected} {{ return 1; }} if Forward[{argument}]() != {expected} {{ return 2; }} return 42; }}"

        let root = Helpers.tempSourcePackage (consumer 40 41)
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export struct Owner[const N: usize] { export const Value: usize = N + 1; } func Read[const N: usize](): usize { return Owner[N].Value; } export func Forward[const N: usize](): usize { return Read[N](); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"dependent-inherent-values\"\nkind = \"library\"\nroot = \"src\"\n"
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
        // Same-process evidence: the producer selected only N = 40. The capsule
        // must instantiate N = 41 and retain the private Read dependency.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer 41 42))
                [ StableKey.create "dependent-inherent-values" |> Helpers.get,
                  Path.Combine(output, "dependent-inherent-values.bki"),
                  [ "Owner"; "Forward" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``source-deleted associated override cannot hide overflowing generic default``() =
        let consumer argument =
            $"module Main; import Numbers.{{Owner,Policy}}; export func Main(): i32 {{ if Owner[{argument}].Value == 42 {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage (consumer "1")
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export interface Policy[const N: usize] { const Value: usize = N + 1; } export struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy[N] { const Value: usize = 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"const-default-overflow\"\nkind = \"library\"\nroot = \"src\"\n"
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
        // Same-process evidence: the valid producer selected only N = 1. The
        // unseen maximum argument must check the transported default before
        // accepting its otherwise valid override; no consumer artifact is legal.
        match
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer "18446744073709551615"))
                [ StableKey.create "const-default-overflow" |> Helpers.get,
                  Path.Combine(output, "const-default-overflow.bki"),
                  [ "Owner"; "Policy" ] ]
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "SEM323"
                    && diagnostic.Message = "constant arithmetic overflows its declared integer width"
            )
        | result -> failwithf "expected source-deleted declared-default overflow, got %A" result

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("Set(change Borrow(change holder)[0].Value);")>]
    [<InlineData("let borrowed = Borrow(change holder); Set(change borrowed[0].Value);")>]
    member _.``indexed mutable view field suffix retains Change authority``(operation: string) =
        let source =
            $"module Main; @move_only struct Cell {{ i32 Value; }} struct Holder {{ [Cell; 1] Values; }} func Borrow(change Holder holder): MutView[[Cell; 1]] {{ return holder.Values; }} func Set(change i32 value) {{ value = 42; }} export func Main(): i32 {{ var holder = Holder {{ Values: [Cell {{ Value: 0 }}] }}; {operation} return holder.Values[0].Value; }}"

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
            $"module Main; struct Pair[T,U] {{ T First; U Second; }} func Mark(change i32 trace, i32 digit): i32 {{ trace = trace * 10 + digit; return digit; }} export func Main(): i32 {{ var trace = 0; let value = {owner} {{ Second: Mark(change trace, 2), First: Mark(change trace, 1) }}; if trace != 21 {{ return 1; }} if value.First != 1 {{ return 2; }} if value.Second != 2 {{ return 3; }} return 42; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "SemanticCore")>]
    member _.``whole call evidence preserves argument evaluation and capture snapshot order``(reversed: bool) =
        for explicit in [ false; true ] do
            let application = if explicit then "Use[Cell]" else "Use"

            let arguments, expected =
                if reversed then
                    "action: [copy trace] |item| item.Value + trace, value: Mark(change trace)", 42
                else
                    "value: Mark(change trace), action: [copy trace] |item| item.Value + trace", 43

            let source =
                $"""module Main;
struct Cell {{ i32 Value; }}
func Mark(change i32 trace): Cell {{ trace = trace + 1; return Cell {{ Value: 42 }}; }}
func Use[T](T value, func action(T): i32): i32 {{ return action(value); }}
export func Main(): i32 {{
    var trace = 0;
    let result = {application}({arguments});
    if trace != 1 {{ return 1; }}
    if result != {expected} {{ return 2; }}
    return 42;
}}"""

            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "SemanticCore")>]
    member _.``ready callback chains infer expression and block outputs in either named order``(reversed: bool) =
        for explicit in [ false; true ] do
            for block in [ false; true ] do
                let first =
                    if block then
                        "|item| { return Cell { Value: item + 1 }; }"
                    else
                        "|item| Cell { Value: item + 1 }"

                let second = "|item| { return item.Value + 20; }"
                let application = if explicit then "Chain[i32,Cell,i32]" else "Chain"

                let arguments =
                    if reversed then
                        $"second: {second}, first: {first}, value: 21"
                    else
                        $"value: 21, first: {first}, second: {second}"

                let source =
                    $"module Main; struct Cell {{ i32 Value; }} func Chain[T,U,R](T value, func first(T): U, func second(U): R): R {{ return second(first(value)); }} export func Main(): i32 {{ return {application}({arguments}); }}"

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
struct Pair[T,U] {{ T Left; U Right; }}
union Choice[T] {{ Some(T), None }}
func Mark(change i32 trace, i32 value): i32 {{ trace = trace * 10 + value; return value; }}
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
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "SemanticCore")>]
    member _.``whole call callback failures retain native error beneath a distinct outer failure``(reversed: bool) =
        for explicit in [ false; true ] do
            let application = if explicit then "Apply[Cell,NativeError]" else "Apply"
            let callback = "|item| { defer { cleaned = not cleaned; } return Reject(item); }"

            let arguments =
                if reversed then
                    $"action: {callback}, value: Cell {{ Value: 42 }}"
                else
                    $"value: Cell {{ Value: 42 }}, action: {callback}"

            let source =
                $"""module Main;
struct Cell {{ i32 Value; }}
union NativeError {{ Bad(i32) }}
union OuterError {{ Bad(bool) }}
func Reject(Cell value): i32 fails NativeError {{ fail .Bad(value.Value); }}
func Apply[T,E](T value, func change action(T): i32 fails E): i32 fails E {{ return action(value); }}
func Run(): i32 fails OuterError {{
    var cleaned = false;
    let result = {application}({arguments}) catch {{ .Bad(value) => value, }};
    if not cleaned {{ return 1; }}
    return result;
}}
export func Main(): i32 {{ return Run() catch {{ .Bad(value) => 2, }}; }}"""

            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Callable");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``ready callback inference instantiates unseen types after same process source deletion``(explicit: bool) =
        let consumer nominal value =
            let application =
                if explicit then
                    $"Transform[{nominal},i32]"
                else
                    "Transform"

            $"module Main; import Pipeline.{{Transform}}; struct First {{ i32 Value; }} struct Second {{ i32 Value; }} export func Main(): i32 {{ return {application}(action: |item| {{ return item.Value; }}, value: {nominal} {{ Value: {value} }}); }}"

        let root = Helpers.tempSourcePackage (consumer "First" 42)
        let library = Path.Combine(root, "pipeline")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "pipeline.buk")

        File.WriteAllText(
            librarySource,
            "module Pipeline; export func Transform[T,R](T value, func action(T): R): R { return action(value); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"inference-pipeline\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\npipeline = { path = \"pipeline\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        // Second was not a producer specialization. This checks the exported
        // generic body capsule, rather than merely relinking the First instance.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer "Second" 42))
                [ StableKey.create "inference-pipeline" |> Helpers.get,
                  Path.Combine(output, "inference-pipeline.bki"),
                  [ "Transform" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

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
struct Cell {{ i32 Value; }}
@must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }}
func Dispatch[T](func take action(T): i32 fails i32, T value): i32 fails i32 {{ return action(value); }}
func FailCell(): Cell fails i32 {{ fail 21; }}
func Work(take Resource owner): i32 fails i32 {{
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
struct First {{ i32 Value; }}
struct Second {{ i32 Value; }}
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
            "module Shapes; export struct Pair[A,B] { A Left; B Right; } export union Choice[T] { None, Some(T) } export struct Crate[T] { T Value; export func Create(T value): Crate[T] { return Crate[T] { Value: value }; } export func IsReady(T value): bool { return true; } }"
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
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Theory;
      InlineData(false, 3, 2, 1, 0, 0, false, false, 42, "RWWRWWRWWRWR", 7);
      InlineData(false, 2, 5, 3, 0, 0, false, false, 42, "RWRWRWRWR", 7);
      InlineData(false, 0, 2, 1, 0, 0, false, false, 43, "", 0);
      InlineData(false, 3, 2, 0, 0, 0, false, false, 44, "RW", 0);
      InlineData(false, 3, 2, 1, 2, 0, false, false, 45, "RWWR", 2);
      InlineData(false, 3, 2, 1, 0, 2, false, false, 46, "RWW", 1);
      InlineData(false, 3, 2, 1, 0, 0, true, false, 101, "R", 0);
      InlineData(false, 3, 2, 1, 0, 0, false, true, 101, "RW", 0);
      InlineData(true, 3, 2, 1, 0, 0, false, false, 42, "R", 0);
      Trait("Category", "Native");
      Trait("Category", "Projection")>]
    member _.``S03 Copy drains binary chunks before next read``
        (
            empty: bool,
            capacity: int,
            readChunk: int,
            writeChunk: int,
            readFailure: int,
            writeFailure: int,
            readOvercount: bool,
            writeOvercount: bool,
            expectedExit: int,
            trace: string,
            outputCount: int
        ) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "s03-stream-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let source =
            $"""module Main;
import Std.IO.{{Reader, Writer, Copy, CopyError}};
import Std.Kernel.{{Result}};
import Std.Platform.{{Args, File, FileError, Output, ErrorOutput, PathView}};
const BufferCapacity: usize = {capacity};
const ReadChunk: usize = {readChunk};
const WriteChunk: usize = {writeChunk};
const ReadFailureCall: usize = {readFailure};
const WriteFailureCall: usize = {writeFailure};
const InitialCount: usize = 0;
const CountStep: usize = 1;
const Sentinel: u8 = 99;
const GuardBytes: usize = 1;
const StorageCapacity: usize = BufferCapacity + GuardBytes + GuardBytes;
const ReaderCode: i32 = 23;
const WriterCode: i32 = 29;
const Success: i32 = 42;
const InvalidBufferExit: i32 = 43;
const NoProgressExit: i32 = 44;
const ReaderExit: i32 = 45;
const WriterExit: i32 = 46;
const FailedCheck: i32 = 0;
const ExpectedTotal: usize = {(if empty then 0 else 7)};
const PathArgument: usize = 1;
@must_drop struct Input {{
    File File;
    usize Calls;
    @cleanup func Close(take self) {{ self.File.Close(); }}
    func Read(change self, change MutableSpan[u8] buffer): usize fails FileError {{
        ErrorOutput.Standard.Write("R") catch {{ _ => panic, }};
        self.Calls = self.Calls + CountStep;
        if self.Calls == ReadFailureCall {{ fail FileError.Native(ReaderCode); }}
        if {readOvercount.ToString().ToLowerInvariant()} {{ return buffer.Count() + CountStep; }}
        var count = ReadChunk;
        if count > buffer.Count() {{ count = buffer.Count(); }}
        var borrowed = buffer.Mut();
        let (destination, unused) = borrowed.SplitAtMut(count);
        return self.File.Read(change destination);
    }}
}}
conform Input to Reader {{ type Error = FileError; }}
struct Sink {{
    usize Calls;
    func Write(change self, Span[u8] bytes): usize fails i32 {{
        ErrorOutput.Standard.Write("W") catch {{ _ => panic, }};
        self.Calls = self.Calls + CountStep;
        if self.Calls == WriteFailureCall {{ fail WriterCode; }}
        if {writeOvercount.ToString().ToLowerInvariant()} {{ return bytes.Count() + CountStep; }}
        var count = WriteChunk;
        if count > bytes.Count() {{ count = bytes.Count(); }}
        Output.Standard.WriteBytes(bytes.Prefix(count)) catch {{ _ => panic, }};
        return count;
    }}
}}
conform Sink to Writer {{ type Error = i32; }}
func Run(PathView path): i32 fails FileError {{
    var bytes: [u8; StorageCapacity] = [Sentinel; StorageCapacity];
    var whole = bytes.Mut();
    let (before, rest) = whole.SplitAtMut(GuardBytes);
    let (buffer, after) = rest.SplitAtMut(BufferCapacity);
    use input = Input {{ File: File.OpenRead(path), Calls: InitialCount }};
    var output = Sink {{ Calls: InitialCount }};
    let (status, total) = match attempt Copy(change input, change output, change buffer) {{
        .Ok(total) => (Success, total),
        .Err(error) => match error {{
            .InvalidBuffer => (InvalidBufferExit, InitialCount),
            .NoProgress => (NoProgressExit, InitialCount),
            .Reader(native) => match native {{ .Native(code) => (code, InitialCount), _ => (FailedCheck, InitialCount), }},
            .Writer(code) => (code, InitialCount),
        }},
    }};
    var again = buffer.Mut();
    if again.Count() != BufferCapacity {{ return FailedCheck; }}
    if bytes[InitialCount] != Sentinel or bytes[StorageCapacity - GuardBytes] != Sentinel {{ return FailedCheck; }}
    if status == ReaderCode {{ return ReaderExit; }}
    if status == WriterCode {{ return WriterExit; }}
    if status != Success {{ return status; }}
    if total != ExpectedTotal {{ return FailedCheck; }}
    return Success;
}}
export func Main(): i32 {{
    let arguments = Args.Current();
    return match arguments.GetPath(PathArgument) {{ .None => FailedCheck, .Some(path) => Run(path) catch {{ _ => FailedCheck, }}, }};
}}
"""

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)

        let dependencies =
            [ "io", "Std.IO"; "platform", "Std.Platform"; "kernel", "Std.Kernel" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"s03-stream\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + dependencies
            + "\n"
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        // The oracle is host-owned binary data, independent of Buk's chunk loop.
        let inputBytes =
            if empty then
                [||]
            else
                [| 0uy; 255uy; 128uy; 13uy; 10uy; 65uy; 254uy |]

        let inputPath = Path.Combine(root, "input.bin")
        File.WriteAllBytes(inputPath, inputBytes)

        let run executable =
            let start =
                ProcessStartInfo(
                    executable,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            start.ArgumentList.Add inputPath
            use child = Process.Start start
            use output = new MemoryStream()
            child.StandardOutput.BaseStream.CopyTo output
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.Equal(expectedExit, child.ExitCode)
            Assert.Equal<byte>(Array.take outputCount inputBytes, output.ToArray())
            Assert.Equal(trace, error)

        run artifact.ExecutablePath
        File.Delete sourcePath

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 803)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "Buk.Std.IO" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.IO.bki"),
                  [ "Reader"; "Writer"; "Copy"; "CopyError" ]
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Kernel.bki"),
                  [ "Result" ]
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Platform.bki"),
                  [ "Args"; "File"; "FileError"; "Output"; "ErrorOutput"; "PathView" ] ]
            |> Helpers.get

        linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))
        |> run

    [<Theory;
      InlineData("while true { return Success; }");
      InlineData("while true { while true { break; } return Success; }");
      InlineData("while true { break; } return Success;");
      InlineData("while false { return Failed; } return Success;");
      Trait("Category", "Native")>]
    member _.``S03 constant loop reachability preserves exit ownership``(body: string) =
        let source =
            "module Main; const Success: i32 = 42; const Failed: i32 = 0; export func Main(): i32 { "
            + body
            + " }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(0, 42); InlineData(1, 42); InlineData(3, 42); InlineData(4, 101); Trait("Category", "Native")>]
    member _.``S03 shared suffix checks bounds and element stride``(start: int, expectedExit: int) =
        let source =
            $"""module Main;
union Option[T] {{ None, Some(T) }}
const Capacity: usize = 3;
const Start: usize = {start};
const FirstIndex: usize = 0;
const First: i32 = 1000;
const Second: i32 = 2000;
const Third: i32 = 3000;
const Expected: i32 = {(if start = 0 then 1000
                        elif start = 1 then 2000
                        else 0)};
const Success: i32 = 42;
const Failed: i32 = 0;
export func Main(): i32 {{
    let values: [i32; Capacity] = [First, Second, Third];
    let suffix = values.AsSpan().Suffix(Start);
    if suffix.Count() != Capacity - Start {{ return Failed; }}
    if Start < Capacity {{
        let observed = match suffix.GetChecked(FirstIndex) {{ .None => Failed, .Some(item) => item, }};
        if observed != Expected {{ return Failed; }}
    }}
    return Success;
}}
"""

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expectedExit, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``S03 File Copy Output preserves binary bytes and nominal text coexistence``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "s03-direct-" + Guid.NewGuid().ToString("N"))

        for directory in [ "src"; "adapter/src" ] do
            Directory.CreateDirectory(Path.Combine(root, directory)) |> ignore

        let ioPath =
            Path
                .GetRelativePath(Path.Combine(root, "adapter"), Path.Combine(repository, "lib", "Std.IO"))
                .Replace('\\', '/')

        let platformPath =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

        let adapterPath = Path.Combine(root, "adapter", "src", "adapter.buk")

        let adapterSource =
            """module Stream.Adapter;
import Std.IO.{Reader, Writer, Copy, CopyError};
export func Transfer[R,W](change R input, change W output, change MutableSpan[u8] buffer): usize
    fails CopyError[R.Error,W.Error] requires R: Reader, W: Writer {
    return Copy(change input, change output, change buffer);
}
"""

        File.WriteAllText(adapterPath, adapterSource)

        File.WriteAllText(
            Path.Combine(root, "adapter", "buk.toml"),
            $"[package]\nname = \"s03-adapter\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nio = {{ path = \"{ioPath}\" }}\n"
        )

        let source =
            """module Main;
import Stream.Adapter.{Transfer};
import Std.Platform.{Args, File, FileError, Output, PathView};
const BufferCapacity: usize = 3;
const InitialByte: u8 = 0;
const PathArgument: usize = 1;
const ExpectedBytes: usize = 7;
const Success: i32 = 42;
const Failure: i32 = 0;
func Check(PathView path): i32 fails FileError {
    use file = File.OpenRead(path);
    var output = Output.Standard;
    output.Write("text:") catch { _ => panic, };
    var bytes: [u8; BufferCapacity] = [InitialByte; BufferCapacity];
    var buffer = bytes.Mut();
    let total = Transfer(change file, change output, change buffer) catch { _ => panic, };
    if total != ExpectedBytes { return Failure; }
    output.Write(":end") catch { _ => panic, };
    return Success;
}
export func Main(): i32 {
    let arguments = Args.Current();
    return match arguments.GetPath(PathArgument) { .None => Failure, .Some(path) => Check(path) catch { _ => Failure, }, };
}
"""

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)
        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"s03-direct\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplatform = {{ path = \"{platformPath}\" }}\nadapter = {{ path = \"adapter\" }}\n"
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        let bytes = [| 0uy; 255uy; 128uy; 13uy; 10uy; 65uy; 254uy |]

        let expected =
            Array.concat [ Encoding.UTF8.GetBytes "text:"; bytes; Encoding.UTF8.GetBytes ":end" ]

        let input = Path.Combine(root, "input.bin")
        File.WriteAllBytes(input, bytes)

        let run executable =
            let start =
                ProcessStartInfo(executable, UseShellExecute = false, RedirectStandardOutput = true)

            start.ArgumentList.Add input
            use child = Process.Start start
            use output = new MemoryStream()
            child.StandardOutput.BaseStream.CopyTo output
            child.WaitForExit()
            Assert.Equal(42, child.ExitCode)
            Assert.Equal<byte>(expected, output.ToArray())

        run artifact.ExecutablePath
        File.Delete sourcePath
        File.Delete adapterPath

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 804)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "s03-adapter" |> Helpers.get,
                  Path.Combine(root, "out", "s03-adapter.bki"),
                  [ "Transfer" ]
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Platform.bki"),
                  [ "Args"; "File"; "FileError"; "Output"; "PathView" ] ]
            |> Helpers.get

        linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))
        |> run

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

        let root =
            Path.Combine(repository, "artifacts", "tests", "io-write-owned-" + Guid.NewGuid().ToString("N"))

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
                "func Run(change Input input, change Output output, change MutableSpan[u8] buffer): i32 fails WriteAllError[Fault] { WriteAll(change output, buffer.AsSpan().Prefix(PayloadLength)); return Invalid; }"
            else
                "func Run(change Input input, change Output output, change MutableSpan[u8] buffer): i32 fails CopyError[Fault,Fault] { let total = Copy(change input, change output, change buffer); return Invalid; }"

        let recover =
            if operation = 0 then
                "func Recover(take WriteAllError[Fault] error): i32 { return match error { .Writer(fault) => Consume(take fault), .NoProgress => Invalid, }; }"
            else
                "func Recover(take CopyError[Fault,Fault] error): i32 { return match error { .Reader(fault) => Consume(take fault) + ReaderTag, .Writer(fault) => Consume(take fault) + WriterTag, .InvalidBuffer => Invalid, .NoProgress => Invalid, }; }"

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
{ownership} struct Fault {{ i32 Code; {cleanup} }}
struct Input {{ i32 Calls; }}
struct Output {{ i32 Calls; usize Accepted; }}
// These fixtures isolate error transport: the caller initializes the bytes before
// lending the buffer, and the scripted reader reports that initialized prefix.
func MissingByte(): u8 {{ panic; }}
func ReadByte(Span[u8] bytes, usize index): u8 {{
    return match bytes.GetChecked(index) {{ .None => MissingByte(), .Some(value) => value, }};
}}
conform Input to Reader {{
    type Error = Fault;
    func Read(change self, change MutableSpan[u8] buffer): usize fails Fault {{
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
    func Write(change self, Span[u8] bytes): usize fails Fault {{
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
func Consume(take Fault fault): i32 {{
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
    i32 Code;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ Mark(self.Code); }}
}}
struct Input {{ usize Calls; }}
conform Input to Reader {{
    type Error = i32;
    func Read(change self, change MutableSpan[u8] buffer): usize fails i32 {{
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
    func Write(change self, Span[u8] bytes): usize fails i32 {{ return {writeResult}; }}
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
            "@link(test) module Counter; export extern unsafe func Record(i32 code): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func Closes(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func Recorded(): i32 [noalloc, no_panic, no_trap]; export func Mark(i32 code) [noalloc, no_panic, no_trap] { unsafe \"test counter records cleanup\" { Record(code); } } export func GetCount(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes cleanup\" { return Closes(); } } export func GetCode(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes payload\" { return Recorded(); } }"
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
            linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                [ nativeObject ]
                (Path.Combine(root, "source-free"))

        runExecutable executable

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``Output Writer reports invalid stdout and empty WriteAll never invokes its writer``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "io-native-failure-" + Guid.NewGuid().ToString("N"))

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
    func Write(change self, Span[u8] bytes): usize fails ConsoleError {
        TouchNative();
        return NoProgress;
    }
}
func ConsoleFailure(ConsoleError error): i32 {
    return match error { .WriteFailed => ExpectedFailure, };
}
func Recover(WriteAllError[ConsoleError] error): i32 {
    return match error { .Writer(fault) => ConsoleFailure(fault), .NoProgress => UnexpectedProgressFailure, };
}
func EmptyProbe(change Probe probe, Span[u8] bytes): i32 fails WriteAllError[ConsoleError] {
    WriteAll(change probe, bytes);
    return Success;
}
func EmptyOutput(change Output output, Span[u8] bytes): i32 fails WriteAllError[ConsoleError] {
    WriteAll(change output, bytes);
    return Success;
}
func NonemptyOutput(change Output output, Span[u8] bytes): i32 fails WriteAllError[ConsoleError] {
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
            linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                [ nativeObject ]
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``S03 Copy checked total panics in a bounded initial total mutation``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let source =
            File.ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "IO.buk"))

        let original = "var total = InitialByteCount;"
        Assert.Equal(1, source.Split([| original |], StringSplitOptions.None).Length - 1)
        // This bounded fixture cannot naturally transfer 2^64 bytes. Change only
        // the starting accumulator, preserving the production read/drain/add body.
        let mutated =
            source
                .Replace("module Std.IO;", "module Main;")
                .Replace(original, "const SeededTotal: usize = 18446744073709551615; var total = SeededTotal;")

        let consumer =
            """
const TestEmpty: usize = 0;
const TestChunk: usize = 1;
const TestByte: u8 = 7;
const TestFailed: i32 = 0;
struct Input { usize Calls; }
conform Input to Reader {
    type Error = i32;
    func Read(change self, change MutableSpan[u8] buffer): usize fails i32 {
        if self.Calls == TestEmpty { self.Calls = TestChunk; return TestChunk; }
        return TestEmpty;
    }
}
enum Sink { Ready }
conform Sink to Writer {
    type Error = i32;
    func Write(change self, Span[u8] bytes): usize fails i32 { return bytes.Count(); }
}
func Run(): i32 fails CopyError[i32,i32] {
    var bytes: [u8; TestChunk] = [TestByte; TestChunk];
    var buffer = bytes.AsMutableSpan();
    var input = Input { Calls: TestEmpty };
    var output = Sink.Ready;
    Copy(change input, change output, change buffer);
    return TestFailed;
}
export func Main(): i32 { return Run() catch { _ => TestFailed, }; }
"""

        let root = Helpers.tempSourcePackage (mutated + consumer)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``S03 Writer retention rejection agrees through published capsules``() =
        let source errorType body helper =
            $"""module Main;
import Std.IO.{{Writer,WriteAll,WriteAllError}};
const Capacity: usize = 2;
const Partition: usize = 1;
const InitialCount: usize = 0;
const Byte: u8 = 7;
const FaultCode: i32 = 23;
const Passed: i32 = 42;
const Failed: i32 = 0;
view struct Fault {{ Span[u8] Saved; }}
view struct Sink {{ Span[u8] Saved; usize Count; }}
conform Sink to Writer {{
    type Error = {errorType};
    func Write(change self, Span[u8] bytes): usize fails {errorType} {{ {body} }}
}}
func Apply(func change action(): usize): usize {{ return action(); }}
{helper}
func Check(): i32 fails WriteAllError[{errorType}] {{
    let kept: [u8; Capacity] = [Byte; Capacity];
    var bytes: [u8; Capacity] = [Byte; Capacity];
    var sink = Sink {{ Saved: kept.AsSpan(), Count: InitialCount }};
    WriteAll(change sink, bytes.AsSpan());
    bytes = [Byte; Capacity];
    if sink.Saved.Count() == Capacity and sink.Count == Capacity {{ return Passed; }}
    return Failed;
}}
export func Main(): i32 {{ return Check() catch {{ _ => Failed, }}; }}
"""

        let positive = source "i32" "self.Count = bytes.Count(); return bytes.Count();" ""
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "s03-writer-retention-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let sourcePath = Path.Combine(root, "src", "main.buk")
        let manifest = Path.Combine(root, "buk.toml")

        let ioPath =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.IO")).Replace('\\', '/')

        File.WriteAllText(sourcePath, positive)

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"s03-writer-retention\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nio = {{ path = \"{ioPath}\" }}\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let packages =
            [ StableKey.create "Buk.Std.IO" |> Helpers.get,
              Path.Combine(output, "Buk.Std.IO.bki"),
              [ "Writer"; "WriteAll"; "WriteAllError" ] ]

        let compile text =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(text: string))
                packages

        let compiled = compile positive |> Helpers.get

        linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))
        |> Helpers.run
        |> fun code -> Assert.Equal(42, code)

        let invalidSources =
            [ source "i32" "self.Saved = bytes; return bytes.Count();" ""
              source "i32" "self = Sink { Saved: bytes, Count: bytes.Count() }; return bytes.Count();" ""
              source
                  "i32"
                  "return Retain(change self, bytes);"
                  "func Retain(change Sink destination, Span[u8] bytes): usize fails i32 { destination.Saved = bytes; fail FaultCode; }"
              source
                  "i32"
                  "var replacement = Sink { Saved: self.Saved, Count: InitialCount }; let borrowed = Sink { Saved: bytes, Count: Capacity }; Apply(|| { replacement = borrowed; return InitialCount; }); self = replacement; fail FaultCode;"
                  ""
              for saved in [ "bytes"; "bytes.Prefix(Partition)"; "bytes.Suffix(Partition)" ] do
                  source "Fault" $"fail Fault {{ Saved: {saved} }};" "" ]

        for invalid in invalidSources do
            File.WriteAllText(sourcePath, invalid)

            match Service.build manifest (Path.Combine(root, "rejected")) with
            | Error(InfrastructureFailure problem) -> Assert.Contains("MIR061", problem)
            | result -> failwithf "expected Writer source retention rejection, got %A" result

            match compile invalid with
            | Error(ConsumerVerification problem) -> Assert.Contains("MIR061", problem)
            | result -> failwithf "expected Writer published retention rejection, got %A" result

    [<Fact; Trait("Category", "SourceErgonomics"); Trait("Category", "Projection")>]
    member _.``S03-S10 streaming sources qualify on both admitted targets``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "s03-targets-" + Guid.NewGuid().ToString("N"))

        let packages =
            [ "Std.IO"
              "Std.Platform"
              "Std.Kernel"
              "Std.Sys.Arguments"
              "Std.Sys.Console"
              "Std.Sys.Environment"
              "Std.Sys.Files"
              "Std.Sys.Process"
              "Std.Sys.Time" ]

        // Qualify the complete streaming dependency graph in an isolated inventory.
        // Exact byte copies retain source identity without changing repository-wide
        // authority or spending the whole-Std aggregate budget on unrelated roots.
        for package in packages do
            let source = Path.Combine(repository, "lib", package)
            let destination = Path.Combine(root, package)
            Directory.CreateDirectory(Path.Combine(destination, "src")) |> ignore

            for path in
                "buk.toml"
                :: (Directory.GetFiles(Path.Combine(source, "src"), "*.buk")
                    |> Array.map (fun path -> Path.GetRelativePath(source, path))
                    |> Array.toList) do
                let bytes = File.ReadAllBytes(Path.Combine(source, path))
                File.WriteAllBytes(Path.Combine(destination, path), bytes)
                Assert.Equal<byte>(bytes, File.ReadAllBytes(Path.Combine(destination, path)))

        for target in Target.admittedTargets do
            Service.grantResolvedAuthorityForTarget
                target.Triple
                (Path.Combine(root, "Std.Platform", "buk.toml"))
                Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

            Service.grantResolvedAuthorityForTarget
                target.Triple
                (Path.Combine(root, "Std.Sys.Console", "buk.toml"))
                [ "Buk.Std.Kernel"; "Buk.Std.Sys.Console" ]
            |> Helpers.get
            |> ignore

        let report = Service.numericPolicy root false |> Helpers.get

        for package in [ "Std.IO"; "Std.Platform"; "Std.Sys.Console" ] do
            let qualifications =
                report.Qualifications
                |> List.filter (fun value -> value.Manifest = Path.Combine(root, package, "buk.toml"))

            Assert.Equal(Target.admittedTargets.Length, qualifications.Length)
            Assert.All(qualifications, fun value -> Assert.True(value.Passed, sprintf "%A" value))

        Service.writeNumericPolicyReport (root + ".qualification.json") report
        |> Helpers.get

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``consuming From preserves allocated diagnostic backing``(reuseSource: bool) =
        let source =
            """module Main;
import Std.Kernel.{From,TextEquals};
import Std.Memory.{String};
struct AppError { String Message; }
conform AppError to From[String] {
    func From(take String value): AppError { return AppError { Message: take value }; }
}
func Reject(take String value): i32 fails String { fail value; }
func Forward(take String value): i32 fails AppError { return Reject(take value); }
func Recover(take AppError error): i32 {
    if TextEquals(error.Message.AsView(), "owned diagnostic") { return 42; }
    return 1;
}
func Run(in: Allocator storage): i32 fails AllocError {
    let message = String.ToOwned("owned diagnostic");
    let answer = Forward(take message) catch { error => Recover(take error), };
    REUSE
    return answer;
}
export func Main(in: Allocator storage): i32 { return Run() catch { _ => 2, }; }
"""
            |> fun text ->
                text.Replace(
                    "REUSE",
                    if reuseSource then
                        "let invalid = message.ByteLength();"
                    else
                        ""
                )

        let root = Helpers.tempKernelSourcePackage source
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let memory = Path.Combine(Path.GetDirectoryName root, "Std.Memory")
        Directory.CreateDirectory(Path.Combine(memory, "src")) |> ignore
        File.Copy(Path.Combine(repository, "lib", "Std.Memory", "buk.toml"), Path.Combine(memory, "buk.toml"))

        File.Copy(
            Path.Combine(repository, "lib", "Std.Memory", "src", "memory.buk"),
            Path.Combine(memory, "src", "memory.buk")
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "memory = { path = \"../Std.Memory\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        let result = Service.build manifest (Path.Combine(root, "out"))

        if reuseSource then
            match result with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
            | value -> failwithf "expected retired String diagnostic, got %A" value
        else
            let artifact = result |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``From Take preserves Copy reuse unless explicitly taken``(explicitTake: bool) =
        let argument = if explicitTake then "take value" else "value"

        let source =
            $"module Main; import Std.Kernel.{{From}}; struct Wrapped {{ i32 Value; }} conform Wrapped to From[i32] {{ func From(take i32 value): Wrapped {{ return Wrapped {{ Value: value }}; }} }} export func Main(): i32 {{ let value = 21; let wrapped = Wrapped.From({argument}); return value + wrapped.Value; }}"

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

    [<Theory; InlineData("panic"); InlineData("trap"); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``implicit From excludes abnormal exits while explicit calls retain them``(exitKind: string) =
        let prefix =
            $"module Main; import Std.Kernel.{{From}}; enum Low {{ Bad }} struct High {{ Low Value; }} conform High to From[Low] {{ func From(take Low value): High {{ {exitKind}; }} }} "

        let implicitRoot =
            Helpers.tempKernelSourcePackage (
                prefix
                + "func Reject(): i32 fails Low { fail Low.Bad; } func Forward(): i32 fails High { return Reject(); } export func Main(): i32 { return Forward() catch { _ => 42, }; }"
            )

        match Service.build (Path.Combine(implicitRoot, "buk.toml")) (Path.Combine(implicitRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM137")
        | value -> failwithf "expected ineligible implicit conversion, got %A" value

        let explicitRoot =
            Helpers.tempKernelSourcePackage (
                prefix
                + "export func Main(): i32 { let value = High.From(Low.Bad); return 42; }"
            )

        let artifact =
            Service.build (Path.Combine(explicitRoot, "buk.toml")) (Path.Combine(explicitRoot, "out"))
            |> Helpers.get

        let exitCode = Helpers.run artifact.ExecutablePath

        if exitKind = "panic" then
            Assert.Equal(101, exitCode)
        else
            Assert.NotEqual(42, exitCode)
            Assert.NotEqual(101, exitCode)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``native failure barriers precede one conversion and identity bypasses From``() =
        let source =
            """module Main;
import Std.Kernel.{From,Result};
union Low { Code(i32) }
union High { Converted(Low) }
conform High to From[Low] {
    func From(take Low value): High { return High.Converted(value); }
}
// If identity propagation invokes another conversion, execution will Panic.
conform High to From[High] { func From(take High value): High { panic; } }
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

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      InlineData(true, true);
      Trait("Category", "SemanticCore");
      Trait("Category", "Native")>]
    member _.``From preserves resource callback payloads and rejects scoped escape``
        (discard: bool, capturedPayload: bool)
        =
        let source =
            """module Main;
import Std.Kernel.{From};
import Counter.{Mark,GetCount,GetCode};
type Action = noalloc no_panic no_trap func(): i32;
@must_drop struct Resource {
    i32 Code;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { Mark(self.Code); }
}
union Low { Error(Resource,Action) }
struct High { Low Payload; }
conform High to From[Low] { func From(take Low value): High { return High { Payload: take value }; } }
func Answer(): i32 { return 42; }
func Reject(): i32 fails Low { fail Low.Error(Resource { Code: 37 }, Answer); }
func Forward(): i32 fails High { return Reject(); }
func Recover(take High error): i32 {
    return RecoverPayload(take error.Payload);
}
func RecoverPayload(take Low error): i32 {
    return match error { .Error(owner, callback) => RecoverParts(take owner, callback), };
}
func RecoverParts(take Resource owner, Action callback): i32 {
    let answer = callback();
    let premature = GetCount();
    owner.Close();
    if premature != 0 or GetCount() != 1 or GetCode() != 37 { return 1; }
    return answer;
}
export func Main(): i32 { return Forward() catch { HANDLER }; }
"""
            |> fun text ->
                text.Replace(
                    "HANDLER",
                    if discard then
                        "_ => 42,"
                    else
                        "error => Recover(take error),"
                )

        let source =
            if capturedPayload then
                """module Main;
import Std.Kernel.{From};
import Counter.{Mark,GetCount,GetCode};
type Action = scoped noalloc no_panic no_trap func take(): i32;
@must_drop struct Resource {
    i32 Code;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { Mark(self.Code); }
}
struct Low { Action Callback; }
struct High { Low Payload; }
conform High to From[Low] {
    func From(take Low value): High { return High { Payload: take value }; }
}
func Consume(take Resource value): i32 [noalloc, no_panic, no_trap] {
    let code = value.Code;
    value.Close();
    return code;
}
func Reject(take Low value): i32 fails Low { fail value; }
func Forward(take Low value): i32 fails High { return Reject(take value); }
func Recover(take High error): i32 {
    let premature = GetCount();
    let code = InvokePayload(take error.Payload);
    if premature != 0 or code != 37 or GetCount() != 1 or GetCode() != 37 { return 1; }
    return 42;
}
func InvokePayload(take Low value): i32 { return InvokeCallback(take value.Callback); }
func InvokeCallback(take Action callback): i32 { return callback(); }
export func Main(): i32 {
    use resource = Resource { Code: 37 };
    // Same principal Take capture and owned scoped callable binding as the
    // existing native closure-abandon fixtures; its body discharges the resource.
    let actionValue: Action = || Consume(take resource);
    use action = take actionValue;
    return Forward(Low { Callback: take action }) catch { HANDLER };
}
"""
                |> fun text ->
                    text.Replace(
                        "HANDLER",
                        if discard then
                            "_ => 42,"
                        else
                            "error => Recover(take error),"
                    )
            else
                source

        let root = Helpers.tempKernelSourcePackage source
        let counter = Path.Combine(root, "counter")
        Directory.CreateDirectory(Path.Combine(counter, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(counter, "vendor")) |> ignore
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let nativeSource = Path.Combine(counter, "vendor", "counter.c")
        let nativeObject = Path.Combine(counter, "vendor", "counter" + extension)

        File.WriteAllText(
            nativeSource,
            "static int count, code; void Record(int value) { ++count; code=value; } int Closes(void) { return count; } int Recorded(void) { return code; }"
        )

        let start =
            ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

        Helpers.nativeCCompileArguments nativeSource nativeObject
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let errors = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, errors)
        let target = Target.admittedHost () |> Helpers.get

        File.WriteAllText(
            Path.Combine(counter, "src", "counter.buk"),
            "@link(test) module Counter; export extern unsafe func Record(i32 code): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func Closes(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func Recorded(): i32 [noalloc, no_panic, no_trap]; export func Mark(i32 code) [noalloc, no_panic, no_trap] { unsafe \"test counter records cleanup\" { Record(code); } } export func GetCount(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes cleanup\" { return Closes(); } } export func GetCode(): i32 [noalloc, no_panic, no_trap] { unsafe \"test counter observes payload\" { return Recorded(); } }"
        )

        let counterManifest =
            $"""[package]
name = "s04-counter"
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

        File.WriteAllText(Path.Combine(counter, "buk.toml"), counterManifest)
        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "counter = { path = \"counter\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "s04-counter" ]
        |> Helpers.get
        |> ignore

        let result = Service.build manifest (Path.Combine(root, "out"))

        if capturedPayload then
            match result with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
            | value -> failwithf "expected scoped callback escape diagnostic, got %A" value
        elif discard then
            match result with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
            | value -> failwithf "expected resource discard diagnostic, got %A" value
        else
            let artifact = result |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)


    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("default", "direct", 11); InlineData("inherent", "direct", 22); InlineData("explicit", "direct", 33)>]
    [<InlineData("default", "generic", 11); InlineData("inherent", "generic", 22); InlineData("explicit", "generic", 33)>]
    [<InlineData("default", "erased", 11); InlineData("inherent", "erased", 22); InlineData("explicit", "erased", 33)>]
    member _.``S04 nominal selection preserves distinct default inherent and explicit results``
        (kind: string, route: string, expected: int)
        =
        let inherent =
            if kind = "default" then
                ""
            else
                "func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 22; }"

        let witness =
            if kind = "explicit" then
                "{ func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 33; } }"
            else
                ";"
        // Opaque return is the existing static nominal interface boundary; a
        // concrete Owner.Read call would intentionally name its inherent member.
        let call =
            match route with
            | "direct" -> "let value = Open(); return value.Read();"
            | "generic" -> "return Through(Owner { Value: 0 });"
            | _ -> "let value = Owner { Value: 0 }; return Dynamic(value);"

        let source =
            $"module Main; interface Reader {{ func Read(self): i32 [pure, noalloc, no_panic, no_trap] {{ return 11; }} }} struct Owner {{ i32 Value; {inherent} }} conform Owner to Reader {witness} func Open(): opaque Reader {{ return Owner {{ Value: 0 }}; }} func Through[T](T value): i32 requires T: Reader {{ return value.Read(); }} func Dynamic(erased Reader value): i32 {{ return value.Read(); }} export func Main(): i32 {{ {call} }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 defaults substitute associated slots and method parameters``() =
        let source =
            "module Main; interface Echo { type Item; func ItemValue(take Self.Item value): Self.Item [pure, noalloc] { let result: Self.Item = value; return result; } func Generic[T](take T value): T [pure, noalloc] { return value; } } struct Owner { i32 Value; } conform Owner to Echo { type Item = i32; } func Through[T](take T.Item value): T.Item requires T: Echo { return T.ItemValue(take value); } func GenericOwner[O,T](take T value): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { let number = GenericOwner[Owner,i32](20); let flag = GenericOwner[Owner,bool](true); if flag { return Through[Owner](22) + number; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)


    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 generic default associated prefix substitutes i32``() =
        let source =
            "module Main; interface Echo { type Item; func Generic[T](take T value): T [pure, noalloc] { return value; } } struct Owner { i32 Value; } conform Owner to Echo { type Item = i32; } func GenericOwner[O,T](take T value): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { return GenericOwner[Owner,i32](42); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 generic default associated prefix substitutes bool``() =
        let source =
            "module Main; interface Echo { type Item; func Generic[T](take T value): T [pure, noalloc] { return value; } } struct Owner { i32 Value; } conform Owner to Echo { type Item = i32; } func GenericOwner[O,T](take T value): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { if GenericOwner[Owner,bool](true) { return 42; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 associated slot default ItemValue through owner``() =
        let source =
            "module Main; interface Echo { type Item; func ItemValue(take Self.Item value): Self.Item [pure, noalloc] { let result: Self.Item = value; return result; } } struct Owner { i32 Value; } conform Owner to Echo { type Item = i32; } func Through[T](take T.Item value): T.Item requires T: Echo { return T.ItemValue(take value); } export func Main(): i32 { return Through[Owner](42); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``S04 generic default associated prefix survives source deletion``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-s04-echo-default-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for directory in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "model.buk")

        let source =
            "module Main; import Selection.Model.{Echo,Owner,GenericOwner,Through}; export func Main(): i32 { let number = GenericOwner[Owner,i32](20); let flag = GenericOwner[Owner,bool](true); if flag { return Through[Owner](22) + number; } return 0; }"

        File.WriteAllText(
            librarySource,
            "module Selection.Model; export interface Echo { type Item; func ItemValue(take Self.Item value): Self.Item [pure, noalloc] { let result: Self.Item = value; return result; } func Generic[T](take T value): T [pure, noalloc] { return value; } } export struct Owner { i32 Value; } conform Owner to Echo { type Item = i32; } export func Through[T](take T.Item value): T.Item requires T: Echo { return T.ItemValue(take value); } export func GenericOwner[O,T](take T value): T requires O: Echo { return O.Generic[T](take value); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"echomodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"echoconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "echomodel" |> Helpers.get,
                  Path.Combine(output, "echomodel.bki"),
                  [ "Echo"; "Owner"; "GenericOwner"; "Through" ] ]
            |> Helpers.get

        Assert.Equal(
            42,
            Helpers.run (
                linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(output, "source-free"))
            )
        )


    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``S04 exported unused defaults and producer mapping execute after source deletion``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-s04-defaults-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for directory in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "model.buk")

        let source =
            "module Main; import Selection.Model.{Reader,Unused,Owner,ReadOne}; struct Local { i32 Value; } conform Local to Unused; func AnswerFrom[T](): i32 requires T: Unused { return T.Answer(); } export func Main(): i32 { let native = ReadOne(Owner { Value: 0 }); let fresh = AnswerFrom[Local](); if native == 22 { return fresh; } return 0; }"

        File.WriteAllText(
            librarySource,
            "module Selection.Model; export interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 11; } } export interface Unused { func Answer(): i32 [pure, noalloc, no_panic, no_trap] { return 42; } } export struct Owner { i32 Value; export func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 22; } } conform Owner to Reader; export func ReadOne[T](T value): i32 requires T: Reader { return value.Read(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"selectionmodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"selectionconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "selectionmodel" |> Helpers.get,
                  Path.Combine(output, "selectionmodel.bki"),
                  [ "Reader"; "Unused"; "Owner"; "ReadOne" ] ]
            |> Helpers.get

        Assert.Equal(
            42,
            Helpers.run (
                linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(output, "source-free"))
            )
        )

        let hiddenDefault =
            "module Main; import Selection.Model.{Reader,Unused,Owner,ReadOne}; export func Main(): i32 { return Unused_Answer_default(); }"

        let hiddenResult =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 2)
                (Encoding.UTF8.GetBytes hiddenDefault)
                [ StableKey.create "selectionmodel" |> Helpers.get,
                  Path.Combine(output, "selectionmodel.bki"),
                  [ "Reader"; "Unused"; "Owner"; "ReadOne" ] ]

        Assert.Contains("SEM017", sprintf "%A" hiddenResult)
    // Same-process source deletion and host-native execution only; this does
    // not assert a fresh compiler process or Linux execution on Windows.


    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``private selected From survives fresh source deleted generic instantiation``() =
        let source =
            "module Main; import Conversion.{Probe}; export func Main(): i32 { return Probe(7); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "conversion")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "conversion.buk")

        File.WriteAllText(
            librarySource,
            "module Conversion; import Std.Kernel.{From}; struct Low { i32 Code; } struct High { Low Error; } conform High to From[Low] { func From(take Low value): High { return High { Error: value }; } } func Reject(): i32 fails Low { fail Low { Code: 42 }; } func Translate[T](T marker): i32 fails High { return Reject(); } export func Probe[T](T marker): i32 { return Translate(marker) catch { error => error.Error.Code, }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"s04-conversion\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "conversion = { path = \"conversion\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let kernelSource =
            Path.Combine(Path.GetDirectoryName root, "Std.Kernel", "src", "kernel.buk")

        for path in [ librarySource; Path.Combine(root, "src", "main.buk"); kernelSource ] do
            Assert.StartsWith(
                Path.GetFullPath(Path.GetDirectoryName root)
                + string Path.DirectorySeparatorChar,
                Path.GetFullPath path
            )

            File.Delete path
            Assert.False(File.Exists path)
        // The producer built i32. A bool instantiation forces capsule substitution
        // after all participating sources are absent, including private error types.
        let consumer = source.Replace("Probe(7)", "Probe(false)")

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 904)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "s04-conversion" |> Helpers.get,
                  Path.Combine(output, "s04-conversion.bki"),
                  [ "Probe" ]
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Kernel.bki"),
                  [ "From" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let privateConsumer =
            "module Main; import Conversion.{Low}; export func Main(): i32 { let hidden = Low { Code: 42 }; return hidden.Code; }"

        Assert.True(
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 905)
                (Encoding.UTF8.GetBytes privateConsumer)
                [ StableKey.create "s04-conversion" |> Helpers.get,
                  Path.Combine(output, "s04-conversion.bki"),
                  [ "Low" ] ]
            |> Result.isError
        )

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "NumericConversion")>]
    member _.``checked numeric conformance survives source deleted generic instantiation``() =
        let source =
            "module Main; import Numeric.{Pair,Probe}; import Std.Kernel.{From}; export func Main(): i32 { let seed = Pair(0, 42); seed; let checked: u8 = Probe(false, 42) catch { .OutOfRange => 0, }; return i32.From(checked); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "numeric")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "numeric.buk")

        File.WriteAllText(
            librarySource,
            "module Numeric; import Std.Kernel.{NumericConversionError,TryFrom}; export func Pair[T](T first, T second): T { first; return second; } export func Probe[T,S,D](T marker, S value): D fails NumericConversionError requires D: TryFrom[S] { marker; return D.TryFrom(value); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"s05-numeric\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "numeric = { path = \"numeric\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let kernelSource =
            Path.Combine(Path.GetDirectoryName root, "Std.Kernel", "src", "kernel.buk")

        for path in [ librarySource; Path.Combine(root, "src", "main.buk"); kernelSource ] do
            File.Delete path
            Assert.False(File.Exists path)

        let consumer =
            "module Main; import Numeric.{Pair,Probe}; import Std.Kernel.{From}; export func Main(): i32 { let byte: u8 = 42; let delayed = Pair(0, byte); let wide: u32 = 42; let checked: u8 = Probe(7, wide) catch { .OutOfRange => 0, }; checked; return i32.From(delayed); }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 906)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "s05-numeric" |> Helpers.get,
                  Path.Combine(output, "s05-numeric.bki"),
                  [ "Pair"; "Probe" ]
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Kernel.bki"),
                  [ "From"; "NumericConversionError"; "TryFrom" ] ]
            |> Helpers.get

        let executable =
            linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Ffi"); Trait("Category", "NumericConversion")>]
    member _.``native integer bridges execute in both directions``() =
        let source =
            "module Main; import Std.Kernel.{From}; func Exact[T,S](take S value): T requires T: From[S] { return T.From(take value); } export func Main(): i32 { let count: usize = 42; let size: C.Size = Exact(count); let round: usize = Exact(size); let signed: i64 = -1; let nativeSigned: C.SSize = Exact(signed); let roundSigned: i64 = Exact(nativeSigned); if round == 42 { if roundSigned == -1 { return 42; } } return 0; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "BorrowCore")>]
    member _.``From result cannot borrow storage from its consumed source``(ownsStorage: bool) =
        let sourceType, result =
            if ownsStorage then
                "struct Low { [u8; 1] Bytes; }", "value.Bytes.AsSpan()"
            else
                "view struct Low { Span[u8] Bytes; }", "value.Bytes"

        let source =
            $"module Main; import Std.Kernel.{{From}}; {sourceType} view struct High {{ Span[u8] Bytes; }} conform High to From[Low] {{ func From(take Low value): High {{ return High {{ Bytes: {result} }}; }} }} export func Main(): i32 {{ return 42; }}"

        let root = Helpers.tempKernelSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(InfrastructureFailure message) ->
            Assert.Contains("HIR022", message)
            Assert.Contains("BoundaryAuthorityMismatch", message)
        | result -> failwithf "expected consumed-source backing rejection, got %A" result

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 default template identities do not reserve source function names``() =
        let source =
            "module Main; interface Reader { func Read(): i32 [pure, noalloc] { return 11; } } interface A_B { func C(): i32 [pure, noalloc] { return 1; } } interface A { func B_C(): i32 [pure, noalloc] { return 2; } } func default_Reader_Read(): i32 { return 20; } func Reader_Read_default(): i32 { return 22; } export func Main(): i32 { return default_Reader_Read() + Reader_Read_default(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 11; } } struct Owner { func Read(self): i32 { panic; } } conform Owner to Reader;",
                 "SEM191")>]
    [<InlineData("type Work = func(): i32 suspends; interface Reader { func Read(self, Work callback): i32 { return 11; } } struct Owner { func Read(self, Work callback): i32 { return await callback(); } } conform Owner to Reader;",
                 "SEM233")>]
    [<InlineData("interface Reader { func Read(self): Span[u8] { panic; } } struct Owner { [u8; 1] Bytes; func Read(self): Span[u8] { return self.Bytes.AsSpan(); } } conform Owner to Reader;",
                 "HIR022 invalid interface or conformance identity")>]
    member _.``S04 incompatible settled callable contracts cannot fall back to defaults``
        (declarations: string, diagnostic: string)
        =
        let root =
            Helpers.tempSourcePackage ("module Main; " + declarations + " export func Main(): i32 { return 42; }")

        let result =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

        Assert.Contains(diagnostic, sprintf "%A" result)

type ScratchStorageTests() =
    let build source =
        let root = Helpers.tempKernelSourcePackage source

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch exact capacity allocates and reclaims through the ordinary owner``() =
        let artifact =
            build
                "module Main; func Consume(take Box[i32] value): i32 { return value.Get(); } func Run(): i32 fails AllocError { scratch 4 as temp { let value = Box[i32].Create(42, in: temp); return Consume(take value); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch loop entry resets one lexical reservation``() =
        let artifact =
            build
                "module Main; func Consume(take Box[i32] value): i32 { return value.Get(); } func Run(): i32 fails AllocError { var total = 0; var index = 0; while index < 2 { scratch 4 as temp { let value = Box[i32].Create(21, in: temp); total = total + Consume(take value); } index = index + 1; } return total; } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Run(usize capacity): i32 { scratch capacity as temp { return 42; } }")>]
    [<InlineData("func Run(): Box[i32] fails AllocError { scratch 4 as temp { let value = Box[i32].Create(42, in: temp); return value; } }")>]
    member _.``scratch rejects runtime capacity and escaping ownership``(declaration: string) =
        let result =
            Helpers.bind ("module Main; " + declaration + " export func Main(): i32 { return 42; }")

        Assert.True(Result.isError result, sprintf "%A" result)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``noalloc rejects allocation routed through scratch``() =
        let result =
            build
                "module Main; func Consume(take Box[i32] value): i32 { return value.Get(); } func Run(): i32 fails AllocError [noalloc] { scratch 4 as temp { let value = Box[i32].Create(42, in: temp); return Consume(take value); } } export func Main(): i32 { return 42; }"

        Assert.True(Result.isError result, sprintf "%A" result)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch zero capacity is legal and one-over capacity enters controlled Panic``() =
        let zero =
            build "module Main; export func Main(): i32 [noalloc] { scratch 0 as temp { return 42; } }"
            |> Helpers.get

        let exhausted =
            build
                "module Main; func Run(): i32 fails AllocError { scratch 3 as temp { let value = Box[i32].Create(42, in: temp); return 0; } } export func Main(): i32 { return Run() catch { _ => 42, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run zero.ExecutablePath)
        Assert.Equal(101, Helpers.run exhausted.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData(16, 42)>]
    [<InlineData(15, 101)>]
    member _.``scratch alignment padding consumes usable capacity``(capacity: int, expected: int) =
        let source =
            $"module Main; func Byte(take Box[u8] value): i32 {{ return 20; }} func Wide(take Box[i64] value): i32 {{ return 22; }} func Run(): i32 fails AllocError {{ scratch {capacity} as temp {{ let first = Box[u8].Create(1, in: temp); let left = Byte(take first); let second = Box[i64].Create(2, in: temp); return left + Wide(take second); }} }} export func Main(): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact = build source |> Helpers.get
        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch reclaim is monotonic and resize consumes a new region``() =
        let repeated =
            build
                "module Main; func Consume(take Box[i32] value): i32 { return value.Get(); } func Run(): i32 fails AllocError { scratch 4 as temp { let first = Box[i32].Create(20, in: temp); let ignored = Consume(take first); let second = Box[i32].Create(22, in: temp); return ignored + Consume(take second); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        let resized =
            build
                "module Main; func Consume(take List[i32] values): i32 { let count = values.Count(); return 42; } func Run(): i32 fails AllocError { scratch 12 as temp { var values = List[i32].Create(1, in: temp); values.AddReserved(42); values.Reserve(1); return Consume(take values); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(101, Helpers.run repeated.ExecutablePath)
        Assert.Equal(42, Helpers.run resized.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``nested and generic scratch regions retain distinct capacity``() =
        let artifact =
            build
                "module Main; func Consume(take Box[i32] value): i32 { return value.Get(); } func Generic[const N: usize](i32 value): i32 fails AllocError { scratch N as temp { let item = Box[i32].Create(value, in: temp); return Consume(take item); } } func Run(): i32 fails AllocError { scratch 4 as outer { let first = Box[i32].Create(20, in: outer); let left = Consume(take first); scratch 4 as inner { let second = Box[i32].Create(20, in: inner); let middle = Consume(take second); return left + middle + Generic[4](2); } } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Ffi"); Trait("Category", "Native")>]
    member _.``raw Offset advances in element units and permits one-past formation only``() =
        let artifact =
            build
                "module Main; export func Main(): i32 { var values: [i32; 2] = [20, 22]; let span = values.AsSpan(); unsafe \"the live span supplies the exact pointer extent\" { let pointer = span.AsPointer(); let second = pointer.Offset(1); let onePast = pointer.Offset(2); onePast.Nullable(); return second.Read(); } }"
            |> Helpers.get

        Assert.Equal(22, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Explanation")>]
    member _.``storage explanation separates semantic footprint from machine frame bytes``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { scratch 8 as temp { let value: i32 = 42; return value; } }"

        let report =
            Service.semanticExplanation "storage" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let facts = report.Explanations |> List.collect _.Truth
        let scratch = facts |> List.find (fun value -> value.Kind = "scratch-storage")

        let footprint =
            facts |> List.find (fun value -> value.Kind = "target-storage-footprint")

        Assert.Contains(("usable-capacity", "8"), scratch.Properties)
        Assert.Contains(("machine-frame-bytes", "not claimed"), footprint.Properties)
        Assert.Contains(("recursive-call-depth", "unknown and excluded"), footprint.Properties)
        Assert.Contains(("foreign-frame-contribution", "unknown and excluded"), footprint.Properties)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``generic scratch capacity survives source deleted projection``() =
        let source =
            "module Main; import Scratch.{Probe}; export func Main(): i32 { return Probe[1](); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "scratch")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "scratch.buk")

        File.WriteAllText(
            librarySource,
            "module Scratch; export func Probe[const N: usize](): i32 { scratch N as temp { return 42; } }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"s07-scratch\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "scratch = { path = \"scratch\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; Path.Combine(root, "src", "main.buk") ] do
            File.Delete path
            Assert.False(File.Exists path)

        let consumer =
            "module Main; import Scratch.{Probe}; export func Main(): i32 { return Probe[2](); }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 907)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "s07-scratch" |> Helpers.get, Path.Combine(output, "s07-scratch.bki"), [ "Probe" ] ]
            |> Helpers.get

        Assert.NotEmpty(compiled.Artifact.ObjectBytes)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Run(): View[i32] fails AllocError { scratch 4 as temp { var value = Box[i32].Create(42, in: temp); return value.Get(); } }")>]
    [<InlineData("type Work = func(): i32; func Run(): Work fails AllocError { scratch 4 as temp { let value = Box[i32].Create(42, in: temp); return [take value] || value.Get(); } }")>]
    [<InlineData("interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { scratch 4 as temp { return await waiter.Wait(); } }")>]
    member _.``scratch rejects view callable and suspension escape``(declaration: string) =
        let result =
            Helpers.bind ("module Main; " + declaration + " export func Main(): i32 { return 42; }")

        Assert.True(Result.isError result, sprintf "%A" result)
