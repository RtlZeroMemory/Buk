// What this file is:
// Native-domain write failure and conversion tests. `NativeWriteFailureTests` is one xUnit collection in that domain.
// What it does:
// Checks owned failure payloads after WriteAll/Copy progress, invalid stdout reporting, From
// Take/Copy reuse, native failure barriers and storage borrowing across From conversions.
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
type NativeWriteFailureTests() =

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
                "func Run(change input: Input, change output: Output, change buffer: MutableSpan[u8]): i32 fails WriteAllError[Fault] { try WriteAll(change output, buffer.AsSpan().Prefix(PayloadLength)); return Invalid; }"
            else
                "func Run(change input: Input, change output: Output, change buffer: MutableSpan[u8]): i32 fails CopyError[Fault,Fault] { let total = try Copy(change input, change output, change buffer); return Invalid; }"

        let recover =
            if operation = 0 then
                "func Recover(take error: WriteAllError[Fault]): i32 { return match error { .Writer(fault) => Consume(take fault), .NoProgress => Invalid, }; }"
            else
                "func Recover(take error: CopyError[Fault,Fault]): i32 { return match error { .Reader(fault) => Consume(take fault) + ReaderTag, .Writer(fault) => Consume(take fault) + WriterTag, .InvalidBuffer => Invalid, .NoProgress => Invalid, }; }"

        let source =
            $"""module Main;
import Std.IO.{{Reader,Writer,WriteAll,WriteAllError,Copy,CopyError}};
import Counter.{{Mark,GetCount,GetCode}};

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
                        "try Copy(change input, change output, change buffer);"
                    else
                        "try WriteAll(change output, bytes.AsSpan());"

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

            use child =
                Buk.Compiler.ChildProcess.start System.Threading.CancellationToken.None start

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
                      StableKey.create "Buk.Std.IO" |> Helpers.get, Path.Combine(root, "out", "Buk.Std.IO.bki"), true
                  StableKey.create "io-counter" |> Helpers.get, Path.Combine(root, "out", "io-counter.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Kernel.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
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
    try WriteAll(change probe, bytes);
    return Success;
}
func EmptyOutput(change output: Output, bytes: Span[u8]): i32 fails WriteAllError[ConsoleError] {
    try WriteAll(change output, bytes);
    return Success;
}
func NonemptyOutput(change output: Output, bytes: Span[u8]): i32 fails WriteAllError[ConsoleError] {
    try WriteAll(change output, bytes);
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
                [ StableKey.create "Buk.Std.IO" |> Helpers.get, Path.Combine(root, "out", "Buk.Std.IO.bki"), true
                  StableKey.create "io-counter" |> Helpers.get, Path.Combine(root, "out", "io-counter.bki"), true
                  StableKey.create "Buk.Std.Platform" |> Helpers.get,
                  Path.Combine(root, "out", "Buk.Std.Platform.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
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
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
            | value -> failwithf "expected retired Copy diagnostic, got %A" value
        else
            let artifact = result |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``native failure barriers precede one conversion and identity bypasses From``(moveOnly: bool) =
        let source =
            """module Main;
import Std.Kernel.{From};
union Low { Code(i32) }
union High { Converted(Low) }
conform High to From[Low] {
    func From(take value: Low): High { return High.Converted(take value); }
}
// If identity propagation invokes another conversion, execution will Panic.
conform High to From[High] { func From(take value: High): High { panic; } }
func Reject(): i32 fails Low { fail Low.Code(42); }
func Forward(): i32 fails High { return try Reject(); }
func Identity(): i32 fails High { return try Forward(); }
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

        let source =
            if moveOnly then
                source.Replace("union Low", "@move_only union Low")
            else
                source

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

        // A view of the consumed source's own storage escapes storage the callee
        // destroys (BA1, SEM351). A view the consumed source only carries is a transfer
        // into the result that the From slot reads since BORROW-PRECISION-001 RELATIONS
        // T4.1 (BA11): the member refines and the result keeps the carried loan, so the
        // caller's write or escape of the source is rejected
        // (tests/corpus/fail/borrow-precision/ba11-from-view-carrier-transfer-*.buk) and
        // its valid use runs (tests/corpus/run/borrow-precision/ba11-from-view-carrier-transfer.buk).
        let build =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

        if ownsStorage then
            match build with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Equal<string list>([ "SEM351" ], diagnostics |> List.map _.Id)
            | result -> failwithf "expected consumed-source backing rejection, got %A" result
        else
            Assert.Equal(42, Helpers.run (Helpers.get build).ExecutablePath)
