// What this file is:
// Native-domain Std IO short-read tests for ReadUpTo. `NativeIoReadUpToTests` is one xUnit collection in that domain.
// What it does:
// Runs the ReadUpTo half of the short-read matrix; the shared case body lives in ShortReadCase
// and checks counts, reader calls, buffer bytes and Panic cleanup after failures.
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

// One short-read body for both halves of its theory. ReadUpTo rows (readExact = false) run in
// NativeIoReadUpToTests and ReadExact rows in NativeIoReadExactTests, so the two halves build
// in parallel collections.
module internal ShortReadCase =
    let run
        (readExact: bool)
        (capacity: int)
        (limit: int)
        (chunk: int)
        (failAt: int)
        (oversized: bool)
        (expectedCount: int)
        (expectedCalls: int)
        (written: int)
        (expectedExit: int)
        =
        let oversized = if oversized then "true" else "false"

        // The partitions of `bytes`, the reader and the Panic cleanup live in one block: a
        // partition keeps `bytes` exclusively borrowed while it is live (BR-13), and the
        // deferred Observe keeps `buffer` live to every exit of its scope, so the bytes are
        // read back only after that scope ends.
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
import Std.Kernel.{{From}};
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
        let read = try self.File.Read(change destination);
        self.Position = self.Position + read;
        return read;
    }}
}}
conform Input to Reader {{ type Error = FileError; }}
func Check(path: PathView): i32 fails FileError {{
    var bytes: [u8; 7] = [99; 7];
    {{
        var whole = bytes.AsMutableSpan();
        let (before, rest) = whole.SplitAtMut(1);
        let (buffer, after) = rest.SplitAtMut({capacity});
        use input = Input {{ File: try File.OpenRead(path), Calls: 0, Position: 0, Limit: {limit} }};
        {panicCleanup}
        {readOperation}
        if count != {expectedCount} or input.Calls != {expectedCalls} {{ return 0; }}
        if buffer.Count() != {capacity} or input.Position != {written} {{ return 0; }}
        input.Limit = {written};
        let second = ReadUpTo(change input, change buffer) catch {{ _ => 99, }};
        if second != 0 {{ return 0; }}
    }}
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
    return match arguments.GetPath(1) {{ .None => 0, .Some(path) => try Check(path), }};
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
                [ "Buk.Std.IO", true; "Buk.Std.Kernel", true; "Buk.Std.Platform", true ]
                |> List.map (fun (name, direct) ->
                    StableKey.create name |> Helpers.get, Path.Combine(root, "out", name + ".bki"), direct)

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

[<Trait("Slice", "native")>]
type NativeIoReadUpToTests() =

    [<Theory;
      InlineData(false, 5, 5, 2, 0, false, 5, 3, 5, 42);
      InlineData(false, 5, 3, 2, 0, false, 3, 3, 3, 42);
      InlineData(false, 5, 0, 2, 0, false, 0, 1, 0, 42);
      InlineData(false, 0, 5, 2, 0, false, 0, 0, 0, 42);
      InlineData(false, 5, 5, 1, 0, false, 5, 5, 5, 42);
      InlineData(false, 5, 5, 9, 0, false, 5, 1, 5, 42);
      InlineData(false, 5, 5, 2, 2, false, 99, 2, 2, 42);
      InlineData(false, 5, 5, 2, 0, true, 0, 0, 0, 101);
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
        ShortReadCase.run
            readExact
            capacity
            limit
            chunk
            failAt
            oversized
            expectedCount
            expectedCalls
            written
            expectedExit
