// What this file is:
// Native-domain executable Buk tests. `NativeIoTests` is one xUnit collection in that domain.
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
                "import Std.Sys.Console.{GetStdHandle, WriteFile}; func Observe(change buffer: MutableSpan[u8]) [noalloc, no_panic, no_trap] { var probe = buffer.Mut(); if probe.Count() == "
                + string capacity
                + " { unsafe \"non-throwing cleanup trace uses the authenticated native sink; ordinary Output may Panic\" { let text = \"buffer-live\\n\"; let amount = Out[u32].Create(); WriteFile(GetStdHandle(4294967285), text.AsBytes().AsPointer(), 12, amount, NullableMutPtr[C.Void].Null()); } } }"
            else
                "import Std.Sys.Console.{write}; func Observe(change buffer: MutableSpan[u8]) [noalloc, no_panic, no_trap] { var probe = buffer.Mut(); if probe.Count() == "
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
    File: File;
    Calls: usize;
    Position: usize;
    Limit: usize;
    @cleanup func Close(take self) {{ self.File.Close(); }}
    func Read(change self, change buffer: MutableSpan[u8]): usize fails FileError {{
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
func Check(path: PathView): i32 fails FileError {{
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
func Run(in storage: Allocator): i32 fails FileError {{
    let arguments = Args.Current();
    return match arguments.GetPath(1) {{ .None => 0, .Some(path) => Check(path), }};
}}
export func Main(in storage: Allocator): i32 {{ return Run() catch {{ _ => 0, }}; }}"""

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "io-short"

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

            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))
            |> run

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
        | Error(ConsumerVerification problem) -> Assert.Contains("MIR062", problem)
        | result -> failwithf "owner-backed PathView escaped local storage: %A" result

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

        let root = Helpers.testArtifactRoot "s03-stream"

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
    File: File;
    Calls: usize;
    @cleanup func Close(take self) {{ self.File.Close(); }}
    func Read(change self, change buffer: MutableSpan[u8]): usize fails FileError {{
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
    Calls: usize;
    func Write(change self, bytes: Span[u8]): usize fails i32 {{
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
func Run(path: PathView): i32 fails FileError {{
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

        NativeSupport.linkPublishedConsumer
            artifact
            compiled.Artifact.ObjectBytes
            []
            (Path.Combine(root, "source-free"))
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

        let root = Helpers.testArtifactRoot "s03-direct"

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
export func Transfer[R,W](change input: R, change output: W, change buffer: MutableSpan[u8]): usize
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
func Check(path: PathView): i32 fails FileError {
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

        NativeSupport.linkPublishedConsumer
            artifact
            compiled.Artifact.ObjectBytes
            []
            (Path.Combine(root, "source-free"))
        |> run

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
struct Input { Calls: usize; }
conform Input to Reader {
    type Error = i32;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails i32 {
        if self.Calls == TestEmpty { self.Calls = TestChunk; return TestChunk; }
        return TestEmpty;
    }
}
enum Sink { Ready }
conform Sink to Writer {
    type Error = i32;
    func Write(change self, bytes: Span[u8]): usize fails i32 { return bytes.Count(); }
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
view struct Fault {{ Saved: Span[u8]; }}
view struct Sink {{ Saved: Span[u8]; Count: usize; }}
conform Sink to Writer {{
    type Error = {errorType};
    func Write(change self, bytes: Span[u8]): usize fails {errorType} {{ {body} }}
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

        let root = Helpers.testArtifactRoot "s03-writer-retention"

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

        NativeSupport.linkPublishedConsumer
            artifact
            compiled.Artifact.ObjectBytes
            []
            (Path.Combine(root, "source-free"))
        |> Helpers.run
        |> fun code -> Assert.Equal(42, code)

        let invalidSources =
            [ source "i32" "self.Saved = bytes; return bytes.Count();" ""
              source "i32" "self = Sink { Saved: bytes, Count: bytes.Count() }; return bytes.Count();" ""
              source
                  "i32"
                  "return Retain(change self, bytes);"
                  "func Retain(change destination: Sink, bytes: Span[u8]): usize fails i32 { destination.Saved = bytes; fail FaultCode; }"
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
                      [ "Args"; "Path"; "File"; "Directory"; "FileError" ] ]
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
                                  [ owner ] ]
                        with
                        | Error(ConsumerDiagnostics diagnostics) ->
                            Assert.Contains(
                                diagnostics,
                                fun diagnostic -> diagnostic.Id = "SEM117" && diagnostic.Stage = "binding"
                            )
                        | result -> failwithf "retired %s owner was not rejected: %A" owner result
