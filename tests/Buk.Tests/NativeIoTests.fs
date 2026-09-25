// What this file is:
// Native-domain Std IO and file tests. `NativeIoTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs programs that write files, construct owned paths, qualify the S03-S10
// streaming sources on both targets and release Windows file and directory owners exactly once.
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
type NativeIoTests() =

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``S10 native FileWriter copies truncates appends finishes and composes failures``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "s10-file-writer"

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
    func From(take value: PathFromTextError): AppError { return AppError.Path(value); }
}

conform AppError to From[FileError]
{
    func From(take value: FileError): AppError { return AppError.File(value); }
}

func CopyFile(source: PathView, destination: PathView): usize fails AppError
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

func AppendFile(destination: PathView) fails AppError
{
    use output = File.OpenAppend(destination);
    let append: [u8; AppendByteCount] = [AppendFirst, AppendSecond];
    WriteAll(change output, append.AsSpan()) catch { error => fail AppError.Write(take error), };
    output.Finish() catch { error => fail AppError.Finish(take error), };
}

func UnexpectedOpen(path: PathView): bool fails FileError
{
    use file = File.OpenRead(path);
    return false;
}

func MissingIsReported(path: PathView): bool
{
    return UnexpectedOpen(path) catch { .Native(_) => true, _ => false, };
}

func UnexpectedWrite(path: PathView): bool fails FileError
{
    use output = File.OpenWrite(path);
    return false;
}

func WriteOpenFailureIsReported(path: PathView): bool
{
    return UnexpectedWrite(path) catch { .Native(_) => true, _ => false, };
}

func Set(change target: bool, value: bool) { target = value; }

func OperationFailureRemainsPrimary(destination: PathView): bool fails AppError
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

func FinishFailuresStayStructured(destination: PathView): i32 fails FileError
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

func Run(in storage: Allocator): i32 fails AppError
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

export func Main(in storage: Allocator): i32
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
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        run sourceFree [] true

        if OperatingSystem.IsLinux() then
            run sourceFree [ "/dev/full" ] false

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Borrow")>]
    member _.``owned paths construct losslessly and compose through borrowed file views``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "owned-paths"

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
    func From(take value: PathFromTextError): AppError { return AppError.Path(value); }
}

conform AppError to From[FileError]
{
    func From(take value: FileError): AppError { return AppError.File(value); }
}

func UnexpectedConstruction(value: StringView, in storage: Allocator): bool fails PathFromTextError
{
    let path = Path.FromText(value);
    return false;
}

func EmbeddedNulRejected(in storage: Allocator): bool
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

func Borrow(path: Path): PathView [noalloc] { return path.AsView(); }

func Run(in storage: Allocator): i32 fails AppError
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

export func Main(in storage: Allocator): i32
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

        run (
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))
        )

        let escaping =
            "module Main; import Std.Kernel.{From}; import Std.Platform.{Path,PathFromTextError,PathView}; const Success: i32 = 42; func Bad(in storage: Allocator): PathView fails PathFromTextError { let path = Path.FromText(\"local\"); return path.AsView(); } export func Main(): i32 { return Success; }"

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
        | Error(ConsumerInvariant problem) -> Assert.Contains("MIR062", problem)
        | result -> failwithf "owner-backed PathView escaped local storage: %A" result

    [<Fact; Trait("Category", "SourceErgonomics"); Trait("Category", "Projection")>]
    member _.``S03-S10 streaming sources qualify on both admitted targets``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "s03-targets"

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

            let root = Helpers.testArtifactRoot "file-close"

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
                NativeSupport.compileWindowsProbe target.Triple (Path.Combine(root, "vendor")) native

            let action =
                match scenario with
                | "failure" -> "fail FileError.Native(77);"
                | "panic" -> "panic;"
                | "explicit" -> "directory.Close(); file.Close(); return 42;"
                | _ -> "return 42;"

            let source =
                $"""module Main;
import Std.Platform.{{Args, Path, File, Directory, FileError}};
func Run(in storage: Allocator): i32 fails FileError {{
    let arguments = Args.Current();
    let filePath = match arguments.GetPath(1) {{ .Some(value) => value, .None => panic, }};
    let directoryPath = match arguments.GetPath(2) {{ .Some(value) => value, .None => panic, }};
    use file = File.OpenRead(filePath);
    let ownedDirectoryPath = Path.ToOwned(directoryPath);
    use directory = Directory.Open(ownedDirectoryPath.AsView());
    {action}
}}
export func Main(in storage: Allocator): i32 {{ return Run() catch {{ .Native(_) => 43, _ => 44, }}; }}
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
                      [ "Args"; "Path"; "File"; "Directory"; "FileError" ]
                      // Directory inherits Kernel's Iterator defaults; Kernel ships their
                      // capsules (decision CP4).
                      StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), [] ]
                |> Helpers.get

            run (
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    [ nativeObject ]
                    (Path.Combine(root, "source-free"))
            )

            if scenario = "normal" then
                for owner in [ "File"; "Directory"; "ChildProcess" ] do
                    for afterClose in [ "value.Close();"; "let observed = value;" ] do
                        let negative =
                            $"module Main; import Std.Platform.{{{owner}}}; func Probe(take value: {owner}) {{ value.Close(); {afterClose} }} export func Main(): i32 {{ return 42; }}"

                        match
                            Service.compilePublishedSourceFree
                                target
                                (SourceFileId.create 1)
                                (Encoding.UTF8.GetBytes negative)
                                [ StableKey.create "Buk.Std.Platform" |> Helpers.get,
                                  Path.Combine(output, "Buk.Std.Platform.bki"),
                                  [ owner ]
                                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                                  Path.Combine(output, "Buk.Std.Kernel.bki"),
                                  [] ]
                        with
                        | Error(ConsumerDiagnostics diagnostics) ->
                            Assert.Contains(
                                diagnostics,
                                fun diagnostic -> diagnostic.Id = "SEM117" && diagnostic.Stage = "binding"
                            )
                        | result -> failwithf "retired %s owner was not rejected: %A" owner result

    // STDIN-001: a native executable reads piped standard input on both targets, as
    // bytes (Std.IO Copy into Output) and as LineReader byte lines, built from source
    // and source-free. Pipes deliver CRLF, invalid UTF-8, NUL, a final unterminated
    // line, empty input, a writer that closes mid-line after short writes, and more
    // bytes than one read. A closed standard input reports InputError.Unavailable.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``STDIN-001 standard input reads piped bytes and lines on both targets``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "stdin-lines"
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let source =
            """module Main;

import Std.IO.{Copy, CopyError};
import Std.IO.Buffered.{LineError, LineReader};
import Std.Kernel.{Option};
import Std.Kernel.Format.{DisplayFormat, Hex};
import Std.Platform.{Args, ConsoleError, Input, InputError, Output};

const LineCapacity: usize = 64;
const CopyBufferBytes: usize = 4096;
const FirstPrintable: u8 = 32;
const AsciiDelete: u8 = 127;
const Success: i32 = 42;
const Unavailable: i32 = 90;
const NativeFailure: i32 = 91;
const OutputFailure: i32 = 92;
const CopyMode: usize = 2;

func Show(change output: Output, line: Span[u8]) fails ConsoleError
{
    output.Write("[");
    for byte in line
    {
        let value: u8 = byte;
        if value >= FirstPrintable and value < AsciiDelete
        {
            let single: [u8; 1] = [value];
            output.WriteBytes(single.AsSpan());
        }
        else
        {
            output.Write("<");
            Hex(value).Display(change output);
            output.Write(">");
        }
    }
    output.Write("]\n");
}

union Outcome { Line, TooLong, End, Failed(InputError) }

func Record(change outcome: Outcome, value: Outcome): Option[Span[u8]]
{
    outcome = value;
    return .None;
}

// One ReadLine per call, so each line's borrow ends inside this function.
func Step(change lines: LineReader, change input: Input, change output: Output): Outcome fails ConsoleError
{
    var outcome = Outcome.End;
    let next = lines.ReadLine(change input) catch
    {
        .TooLong => Record(change outcome, .TooLong),
        .Reader(error) => Record(change outcome, .Failed(error)),
    };
    if next is .Some(line)
    {
        Show(change output, line);
        return .Line;
    }
    return outcome;
}

func Failure(error: InputError): i32
{
    return match error { .Unavailable => Unavailable, .Native(_) => NativeFailure, };
}

func Lines(in storage: Allocator): i32 fails ConsoleError
{
    var input = Input.Standard;
    var output = Output.Standard;
    var lines = LineReader.Create(LineCapacity) catch { _ => panic, };
    loop
    {
        let outcome = Step(change lines, change input, change output);
        if outcome is .End
        {
            output.WriteLine("end");
            return Success;
        }
        if outcome is .TooLong { output.WriteLine("too long"); }
        if outcome is .Failed(error) { return Failure(error); }
    }
}

func CopyAll(): i32
{
    var input = Input.Standard;
    var output = Output.Standard;
    var bytes: [u8; CopyBufferBytes] = [0; CopyBufferBytes];
    var buffer = bytes.AsMutableSpan();
    let copied = Copy(change input, change output, change buffer) catch
    {
        .Reader(error) => panic,
        _ => panic,
    };
    return Success;
}

export func Main(in storage: Allocator): i32
{
    if Args.Current().Count() == CopyMode { return CopyAll(); }
    return Lines() catch { _ => OutputFailure, };
}
"""

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)

        let dependencies =
            [ "io", "Std.IO"
              "buffered", "Std.IO.Buffered"
              "platform", "Std.Platform"
              "kernel", "Std.Kernel" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"stdin-lines\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + dependencies
            + "\n"
        )

        Service.grantResolvedAuthority manifest ("Buk.Std.Memory" :: Helpers.platformAuthorityPackages)
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get

        // Writes and flushes each chunk, so the reader sees short reads, then closes
        // the pipe: the writer's close is the reader's end of input.
        let run executable (arguments: string list) (chunks: byte array list) =
            let start =
                ProcessStartInfo(
                    executable,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            use collected = new MemoryStream()
            let reader = child.StandardOutput.BaseStream.CopyToAsync collected
            let errors = child.StandardError.ReadToEndAsync()

            for chunk in chunks do
                child.StandardInput.BaseStream.Write(chunk, 0, chunk.Length)
                child.StandardInput.BaseStream.Flush()

            child.StandardInput.Close()
            reader.Wait()
            child.WaitForExit()
            child.ExitCode, collected.ToArray(), errors.Result

        let lines executable chunks =
            let exitCode, bytes, standardError = run executable [] chunks
            Assert.Equal("", standardError)
            exitCode, Encoding.ASCII.GetString bytes

        let large =
            Array.init 200000 (fun index -> byte ((index * 7919 + index / 251) % 256))

        let verify executable =
            Assert.Equal((42, "[ab]\n[cd]\n[]\n[]\n[last]\nend\n"), lines executable [ "ab\r\ncd\n\n\r\nlast"B ])
            Assert.Equal((42, "end\n"), lines executable [])

            Assert.Equal(
                (42, "[<ff><fe><80>]\n[<0><c3>]\nend\n"),
                lines executable [ [| 0xFFuy; 0xFEuy; 0x80uy; 10uy; 0uy; 0xC3uy |] ]
            )

            // Short writes split a CR LF pair and the writer closes mid-line: the
            // unterminated remainder is the final line.
            Assert.Equal(
                (42, "[alpha]\n[beta]\n[gam]\nend\n"),
                lines executable [ "alp"B; "ha\r"B; "\nbeta\n"B; "g"B; "am"B ]
            )

            // 65 content bytes and an LF exceed the 64-byte capacity; the next line reads.
            Assert.Equal((42, "too long\n[ok]\nend\n"), lines executable [ Array.create 65 (byte 'x'); "\nok\n"B ])

            let exitCode, copied, standardError =
                run executable [ "copy" ] [ large.[..99999]; large.[100000..] ]

            Assert.Equal((42, ""), (exitCode, standardError))
            Assert.Equal<byte>(large, copied)

            Assert.Equal(90, NativeSupport.runWithClosedStandardInput executable)
            // Standard input open only for writing is unreadable on both targets.
            let writeOnly =
                if OperatingSystem.IsWindows() then
                    "0>write-only.txt"
                else
                    "0>/dev/null"

            Assert.Equal(90, NativeSupport.runWithShellRedirection executable writeOnly root)

            // A directory on standard input is a native failure with its code (POSIX EISDIR).
            if OperatingSystem.IsLinux() then
                Assert.Equal(91, NativeSupport.runWithShellRedirection executable "</" root)

        verify artifact.ExecutablePath

        File.Delete sourcePath

        let publishedPackages =
            [ StableKey.create "Buk.Std.IO" |> Helpers.get,
              Path.Combine(output, "Buk.Std.IO.bki"),
              [ "Copy"; "CopyError" ]
              StableKey.create "Buk.Std.IO.Buffered" |> Helpers.get,
              Path.Combine(output, "Buk.Std.IO.Buffered.bki"),
              [ "LineError"; "LineReader" ]
              StableKey.create "Buk.Std.Kernel" |> Helpers.get,
              Path.Combine(output, "Buk.Std.Kernel.bki"),
              [ "DisplayFormat"; "Hex"; "Option" ]
              StableKey.create "Buk.Std.Platform" |> Helpers.get,
              Path.Combine(output, "Buk.Std.Platform.bki"),
              [ "Args"; "ConsoleError"; "Input"; "InputError"; "Output" ] ]

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 811)
                (Encoding.UTF8.GetBytes source)
                publishedPackages
            |> Helpers.get

        verify (
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))
        )
