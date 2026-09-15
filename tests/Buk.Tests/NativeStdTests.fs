// What this file is:
// Std and dogfood native tests. `NativeStdTests` is one xUnit collection in that domain.
// What it does:
// Consumes public Std packages and Rift/Weave dogfood.
// Why and how:
// Published package trees use unique roots under the current worktree. Class-level Slice traits select product filters without replacing Category traits.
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

[<Trait("Slice", "stdlib")>]
type NativeStdTests() =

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
            "module Std.Memory; func TrustedUtf8View(bytes: Span[u8]): StringView { return \"\"; } export func Probe(): usize { let bytes: [u8; 1] = [255]; let text = TrustedUtf8View(bytes.AsSpan()); return text.ByteLength(); }"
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

func Equals(args: Args, index: usize, expected: StringView): bool
{
    return match args.Get(index)
    {
        .None => false,
        .Some(value) => value.EqualsAscii(expected),
    };
}

func UnicodeResult(value: OsStringView): i32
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

func Run(in storage: Allocator): i32 fails AllocError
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

export func Main(in storage: Allocator): i32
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
    func From(take value: ProcessError): LauncherError { return LauncherError.Process(value); }
}

conform LauncherError to From[AllocError]
{
    func From(take value: AllocError): LauncherError { return LauncherError.Allocation(value); }
}

func RequiredArgument(args: Args, index: usize): OsStringView fails ProcessError
{
    return match args.Get(index)
    {
        .None => fail ProcessError.Native(87),
        .Some(value) => value,
    };
}

func RequiredPath(args: Args, index: usize): PathView fails ProcessError
{
    return match args.GetPath(index)
    {
        .None => fail ProcessError.Native(87),
        .Some(value) => value,
    };
}

func MissingFails(path: PathView, in storage: Allocator): bool fails ProcessError
{
    var command = Process.Command(path);
    use child = command.Spawn();
    return false;
}

func Run(in storage: Allocator): i32 fails LauncherError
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

export func Main(in storage: Allocator): i32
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
                "module Main; import Std.Json.{BooleanObject, BooleanText, IsBoolean, IsNull}; func Run(in storage: Allocator): i32 fails AllocError { let document = BooleanObject(\"\\n\\n\\n\\n\", true); if document.AsBytes().Count() == 33 { if IsBoolean(BooleanText(true)) { if IsBoolean(BooleanText(false)) { if IsNull(\"null\") { return 42; } } } } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let testing =
            buildTool
                "testing-tool"
                "Std.Testing"
                "module Main; import Std.Testing.{Expect, ExpectEqual, TestError}; func Run(): i32 fails TestError { Expect(true); ExpectEqual(42, 42); return 42; } export func Main(): i32 { return Run() catch { _ => 0, }; }"

        let memory =
            buildTool
                "memory-tool"
                "Std.Memory"
                "module Main; import Std.Memory.{ByteBuilder, OwnedBytes, String, StringBuilder, StringMap}; struct Cell { Value: i32; } func Ignore() { return; } func Mark(change value: bool) { value = true; return; } func Run(in storage: Allocator): i32 fails AllocError { var bytes = List[u8].Create(1); bytes.AddReserved(42); var byteBuilder = ByteBuilder.Create(1); byteBuilder.AppendByte(42); let ownedBytes = byteBuilder.Build(); var text = StringBuilder.Create(0); text.Append(\"Buk\"); let builtText = text.Build(); var map = StringMap[Cell].Create(0); let key = String.ToOwned(\"answer\"); map.Add(take key, Cell { Value: 42 }) catch { _ => Ignore(), }; var duplicate = false; let duplicateKey = String.ToOwned(\"answer\"); map.Add(take duplicateKey, Cell { Value: 0 }) catch { _ => Mark(change duplicate), }; let found = map.Get(\"answer\"); if duplicate { if bytes.Count() == 1 { if ownedBytes.Count() == 1 { if builtText.ByteLength() == 3 { if map.Count() == 1 { return match found { .None => 0, .Some(item) => item.Value, }; } } } } } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        Assert.Equal(42, Helpers.run json.ExecutablePath)
        Assert.Equal(42, Helpers.run testing.ExecutablePath)
        Assert.Equal(42, Helpers.run memory.ExecutablePath)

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
            """module Main; import Std.Kernel.{CapacityError, Min, Option, Rejected, TextContains, TextEquals, TextStartsWith}; struct Cell { Value: i32; } @move_only struct Token { Value: i32; } func Shape(item: Option[View[Cell]]): i32 { return 0; } func Ignore() { return; } func Recover(take failure: Rejected[Token,CapacityError], change value: i32) { value = failure.Value.Value; return; } func Bounded(): i32 { var values = SmallList[i32, 1].Create(); values.Add(42) catch { _ => Ignore(), }; var tokens = SmallList[Token, 1].Create(); tokens.Add(Token { Value: 7 }) catch { _ => Ignore(), }; var rejected = 0; tokens.Add(Token { Value: 23 }) catch { failure => Recover(take failure, change rejected), }; if rejected != 23 { return 0; } if tokens.Count() != 1 { return 0; } let original = match tokens.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if original != 7 { return 0; } return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; } func Run(in storage: Allocator): i32 fails AllocError { var values = List[Cell].Create(1); values.Add(Cell { Value: 20 }) catch { _ => Ignore(), }; values.Add(Cell { Value: 22 }) catch { _ => Ignore(), }; let second = values.GetChecked(1); return match second { .None => 0, .Some(value) => value.Value + 20, }; } export func Main(in storage: Allocator): i32 { let value = Run() catch { _ => 0, }; if TextEquals("Buk", "Buk") { if TextStartsWith("Buk alpha", "Buk") { if TextContains("useful core alpha", "core") { return Min(value, Bounded()); } } } return 0; }"""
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
            "module Model; export struct Cell { Value: i32; } export func Make(value: i32): Cell { return Cell { Value: value }; } export func Third(values: [i32; 3]): i32 { return values[2]; }"
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"model\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(adapter, "src", "adapter.buk"),
            "module Adapter; import Model.{Cell, Make, Third}; export func Wrap(value: i32): Cell { return Make(value); } export func ReadThird(values: [i32; 3]): i32 { return Third(values); }"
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
