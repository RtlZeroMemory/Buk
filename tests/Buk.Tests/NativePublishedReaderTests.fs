// What this file is:
// Native-domain published Reader tests. `NativePublishedReaderTests` is one xUnit collection in that domain.
// What it does:
// Checks generic Reader adapters, returned/stored backing, whole-Change retention and ReadExact
// errors through published capsules, plus linking several direct public dependencies once.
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
type NativePublishedReaderTests() =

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
