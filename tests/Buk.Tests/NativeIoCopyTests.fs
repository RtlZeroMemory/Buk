// What this file is:
// Native-domain S03 streaming Copy tests. `NativeIoCopyTests` is one xUnit collection in that domain.
// What it does:
// Checks Copy chunk draining, loop reachability, shared suffix bounds, binary file-to-output copies,
// checked totals and Writer retention through published capsules.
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
type NativeIoCopyTests() =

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
        return try self.File.Read(change destination);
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
    use input = Input {{ File: try File.OpenRead(path), Calls: InitialCount }};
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
                [ StableKey.create "Buk.Std.IO" |> Helpers.get, Path.Combine(root, "out", "Buk.Std.IO.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Kernel.bki"),
                  true
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Platform.bki"),
                  true ]
            |> Helpers.get

        NativeSupport.linkPublishedConsumer artifact compiled.Artifact.Objects [] (Path.Combine(root, "source-free"))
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
    fails CopyError[R.Error,W.Error] requires R: Reader + MustDrop, W: Writer + MustDrop {
    return try Copy(change input, change output, change buffer);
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
    use file = try File.OpenRead(path);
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
                [ StableKey.create "s03-adapter" |> Helpers.get, Path.Combine(root, "out", "s03-adapter.bki"), true
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Platform.bki"),
                  true
                  // The adapter's capsule references Std.IO's Copy; its owner ships
                  // the capsule (decision CP4).
                  StableKey.create "Buk.Std.IO" |> Helpers.get, Path.Combine(root, "out", "Buk.Std.IO.bki"), false ]
            |> Helpers.get

        NativeSupport.linkPublishedConsumer artifact compiled.Artifact.Objects [] (Path.Combine(root, "source-free"))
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
    try Copy(change input, change output, change buffer);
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
    try WriteAll(change sink, bytes.AsSpan());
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
            [ StableKey.create "Buk.Std.IO" |> Helpers.get, Path.Combine(output, "Buk.Std.IO.bki"), true ]

        let compile text =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(text: string))
                packages

        let compiled = compile positive |> Helpers.get

        NativeSupport.linkPublishedConsumer artifact compiled.Artifact.Objects [] (Path.Combine(root, "source-free"))
        |> Helpers.run
        |> fun code -> Assert.Equal(42, code)

        // CARRIED-LOAN-CONTAINERS-001: a store of `bytes` into `self`, directly or
        // through a retaining helper or through a closure's Change capture (G2a: a
        // closure's captures flow into each other), is Write's retention, which the Writer
        // slot does not state (SEM356 on the conformance). Since FR1 (decision FR1, the
        // RESIDUALS merge 2cd9f4e8a) a failure payload is the second exit value with its
        // own relation facts, so a borrowed failure payload is a failure fact the Writer
        // slot does not state either: SEM356 on the conformance, where it was an escape
        // (SEM351) before. Each diagnostic names its own function, so the check pins only
        // the quoted name.
        let slotMismatch = "SEM356", "'Write'"

        let invalidSources =
            [ slotMismatch, source "i32" "self.Saved = bytes; return bytes.Count();" ""
              slotMismatch, source "i32" "self = Sink { Saved: bytes, Count: bytes.Count() }; return bytes.Count();" ""
              slotMismatch,
              source
                  "i32"
                  "return try Retain(change self, bytes);"
                  "func Retain(change destination: Sink, bytes: Span[u8]): usize fails i32 { destination.Saved = bytes; fail FaultCode; }"
              slotMismatch,
              source
                  "i32"
                  "var replacement = Sink { Saved: self.Saved, Count: InitialCount }; let borrowed = Sink { Saved: bytes, Count: Capacity }; Apply(|| { replacement = borrowed; return InitialCount; }); self = replacement; fail FaultCode;"
                  ""
              for saved in [ "bytes"; "bytes.Prefix(Partition)"; "bytes.Suffix(Partition)" ] do
                  slotMismatch, source "Fault" $"fail Fault {{ Saved: {saved} }};" "" ]

        for (rule, name), invalid in invalidSources do
            File.WriteAllText(sourcePath, invalid)

            match Service.build manifest (Path.Combine(root, "rejected")) with
            | Error(Helpers.Diagnosed diagnostics) -> RuntimeSupport.expectUserRule rule name diagnostics
            | result -> failwithf "expected Writer source retention rejection, got %A" result

            match compile invalid with
            | Error(ConsumerDiagnostics diagnostics) -> RuntimeSupport.expectUserRule rule name diagnostics
            | result -> failwithf "expected Writer published retention rejection, got %A" result
