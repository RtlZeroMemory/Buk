namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

type NativeTests() =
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

    [<Fact; Trait("Category", "Native")>]
    member _.``untrusted function with trusted primitive spelling stays ordinary Buk``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func WriteStandardOutputBytes(i32 value): i32 { return value; } export func Main(): i32 { return WriteStandardOutputBytes(42); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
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
        let root =
            Path.Combine(Path.GetTempPath(), "buk-sys-" + Guid.NewGuid().ToString("N"))

        let kernel = Path.Combine(root, "Std.Kernel")
        let sys = Path.Combine(root, "Std.Sys")
        let memory = Path.Combine(root, "Std.Memory")
        let platform = Path.Combine(root, "Std.Platform")
        let json = Path.Combine(root, "Std.Json")
        let tool = Path.Combine(root, "tool")

        for directory in [ kernel; sys; memory; platform; json; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for source, destination in
            [ Path.Combine(repository, "lib", "Std.Kernel", "src", "kernel.buk"),
              Path.Combine(kernel, "src", "kernel.buk")
              Path.Combine(repository, "lib", "Std.Kernel", "buk.toml"), Path.Combine(kernel, "buk.toml")
              Path.Combine(repository, "lib", "Std.Sys", "src", "sys.buk"), Path.Combine(sys, "src", "sys.buk")
              Path.Combine(repository, "lib", "Std.Memory", "src", "memory.buk"),
              Path.Combine(memory, "src", "memory.buk")
              Path.Combine(repository, "lib", "Std.Platform", "src", "platform.buk"),
              Path.Combine(platform, "src", "platform.buk")
              Path.Combine(repository, "lib", "Std.Json", "src", "json.buk"), Path.Combine(json, "src", "json.buk")
              Path.Combine(repository, "lib", "Std.Json", "buk.toml"), Path.Combine(json, "buk.toml") ] do
            File.Copy(source, destination)

        File.WriteAllText(
            Path.Combine(sys, "buk.toml"),
            "[package]\nname = \"Buk.Std.Sys\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(memory, "buk.toml"),
            "[package]\nname = \"Buk.Std.Memory\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        File.WriteAllText(
            Path.Combine(platform, "buk.toml"),
            "[package]\nname = \"Buk.Std.Platform\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\nsys = { path = \"../Std.Sys\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            """module Main;

import Std.Platform.{ConsoleError, ErrorOutput, MonotonicNow, MonotonicTicksPerSecond, Output, Process, Since};

func WriteDirect(): i32 fails ConsoleError
{
    let output = Output.Standard;
    let error = ErrorOutput.Standard;
    output.Write("Buk stdout");
    error.Write("Buk stderr");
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
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\njson = { path = \"../Std.Json\" }\nplatform = { path = \"../Std.Platform\" }\n"
        )

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let start =
            ProcessStartInfo(
                artifact.ExecutablePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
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
        Assert.Equal("Buk stdout", standardOutput)
        Assert.Equal("Buk stderr", standardError)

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
    if value.CodeUnitCount() != 3 { return 0; }
    if value.CodeUnit(0) != 955 { return 0; }
    if value.CodeUnit(1) != 55357 { return 0; }
    if value.CodeUnit(2) == 56832 { return 42; }
    return 0;
}

export func Main(): i32
{
    let arguments = Args.Current();
    let repeated = Args.Current();
    if arguments.Count() != 7 { return 0; }
    if repeated.Count() != arguments.Count() { return 0; }
    if !Equals(arguments, 1, "") { return 0; }
    if !Equals(arguments, 2, "two words") { return 0; }
    if !Equals(arguments, 3, "a\"b") { return 0; }
    if !Equals(arguments, 4, "trail\\") { return 0; }
    if !Equals(arguments, 5, "&|<>") { return 0; }
    if !Equals(repeated, 2, "two words") { return 0; }
    return match arguments.Get(6)
    {
        .None => 0,
        .Some(value) => UnicodeResult(value),
    };
}
"""
        )

        File.WriteAllText(
            Path.Combine(launcher, "src", "main.buk"),
            """module Main;

import Std.Platform.{Args, Directory, DirectoryEntry, OsStringView, PathView, Process, ProcessError};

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

func Run(in: Allocator storage): i32 fails ProcessError
{
    let arguments = Args.Current();
    if arguments.Count() != 9 { return 0; }

    var command = Process.Command(RequiredPath(arguments, 1));
    var index: usize = 3;
    while index < 9
    {
        command.ArgNative(RequiredArgument(arguments, index));
        index = index + 1;
    }

    use child = command.Spawn();
    if child.Wait() != 42 { return 0; }

    let missingRejected = MissingFails(RequiredPath(arguments, 2)) catch { _ => true, };
    if !missingRejected { return 0; }
    return 42;
}

export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 0, };
}
"""
        )

        for directory, name in [ helper, "process-helper"; launcher, "process-launcher" ] do
            File.WriteAllText(
                Path.Combine(directory, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\njson = {{ path = \"../Std.Json\" }}\nplatform = {{ path = \"../Std.Platform\" }}\n"
            )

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
              "Std.Sys", "sys.buk"
              "Std.Memory", "memory.buk"
              "Std.Platform", "platform.buk"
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

    [<Fact; Trait("Category", "Native")>]
    member _.``Rift compares files and directories through public Std packages``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(Path.GetTempPath(), "buk-rift-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        let artifact =
            Service.build (Path.Combine(repository, "dogfood", "Rift", "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let sourceFree = Path.Combine(root, "source-free")
        Directory.CreateDirectory sourceFree |> ignore

        let publishedPackages =
            [ "Buk.Std.Json", [ "BooleanObject"; "Document" ]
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

        Service.compilePublishedSourceFree
            (Buk.Project.Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 77)
            (File.ReadAllBytes(Path.Combine(repository, "dogfood", "Rift", "src", "main.buk")))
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

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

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
        Assert.True(File.Exists(Path.Combine(output, "model.obj")))
        Assert.True(File.Exists(Path.Combine(output, "adapter.bki")))
        Assert.True(File.Exists(Path.Combine(output, "adapter.obj")))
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
            Helpers.tempSourcePackage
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
            Helpers.tempSourcePackage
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
            |> List.find (fun body -> body.FunctionId <> mixedProgram.MainFunctionId)

        let panicFunctions, _ = Hir.exitFacts mixedHir
        Assert.Contains(readBody.FunctionId, panicFunctions)

        let mixedArtifact =
            Service.build (Path.Combine(mixedExit, "buk.toml")) (Path.Combine(mixedExit, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run mixedArtifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``UTF-8 text literal reaches native code as StringView``() =
        let root =
            Helpers.tempSourcePackage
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
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Sum(StringView value): usize { var total: usize = 0; for byte in value.AsBytes() { total = total + usize.From(byte); } return total; } export func Main(): i32 { if Sum(\"Buk\") == 290 { return 42; } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``for uses shared and mutable collection iterators``() =
        let root =
            Helpers.tempSourcePackage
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

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList Drain requires explicit mutable capture``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Add(change i32 total, take i32 value) [noalloc, no_panic, no_trap] { total = total + value; return; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; var total = 0; items.Drain(|take value| Add(change total, take value)); return total; }"

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM015")
        | result -> failwithf "expected explicit-capture diagnostic, got %A" result

        let unsafeRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Bad(take i32 value) { panic; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain(|take value| Bad(take value)); return 0; }"

        match Service.build (Path.Combine(unsafeRoot, "buk.toml")) (Path.Combine(unsafeRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | result -> failwithf "expected scoped-consumer safety diagnostic, got %A" result

        let allocatingRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } func Reserve(change List[i32] values) { values.Reserve(1) catch { _ => Ignore(), }; return; } func Run(in: Allocator storage): i32 fails AllocError { var scratch = List[i32].Create(0); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain([change scratch] |take value| Reserve(change scratch)); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(allocatingRoot, "buk.toml")) (Path.Combine(allocatingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sharedRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } func Observe(i32 expected, take i32 value) [noalloc, no_panic, no_trap] { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let expected = 42; items.Drain(|take value| Observe(expected, take value)); return expected; }"

        let sharedArtifact =
            Service.build (Path.Combine(sharedRoot, "buk.toml")) (Path.Combine(sharedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run sharedArtifact.ExecutablePath)

        let collisionRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let value = 0; items.Drain([value] |take value| Ignore()); return 0; }"

        match Service.build (Path.Combine(collisionRoot, "buk.toml")) (Path.Combine(collisionRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM011")
        | result -> failwithf "expected duplicate closure binding diagnostic, got %A" result

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections discharge residual resource payloads``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-small-list-discharge-" + Guid.NewGuid().ToString("N"))

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for package, source in [ "Std.Kernel", "kernel.buk"; "Std.Sys", "sys.buk"; "Std.Memory", "memory.buk" ] do
            let target = Path.Combine(root, package)
            Directory.CreateDirectory(Path.Combine(target, "src")) |> ignore
            File.Copy(Path.Combine(repository, "lib", package, "buk.toml"), Path.Combine(target, "buk.toml"))
            File.Copy(Path.Combine(repository, "lib", package, "src", source), Path.Combine(target, "src", source))

        let tryBuildTool name (source: string) =
            let tool = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore
            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\nsys = {{ path = \"../Std.Sys\" }}\n"
            )

            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-" + name))

        let buildTool name source = tryBuildTool name source |> Helpers.get

        let common =
            """module Main;

import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Memory.{Discharge};
import Std.Sys.{WriteStandardOutputBytes};

@must_drop struct Resource
{
    u8 Marker;
    @cleanup func Close(take self)
    {
        let bytes: [u8; 1] = [self.Marker];
        WriteStandardOutputBytes(bytes.AsSpan());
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

func Add(change SmallList[Resource, 3] items, u8 marker)
{
    items.Add(Resource { Marker: marker }) catch { failure => Recover(take failure), };
    return;
}
"""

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
        let bytes: [u8; 1] = [68];
        WriteStandardOutputBytes(bytes.AsSpan());
    }
    let maximum: i32 = 2147483647;
    return maximum + 1;
}
                 """)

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

        let ownedPanic =
            buildTool
                "owned-panic"
                (common
                 + """
func Initialize(usize index): Resource
{
    if index == 0 { return Resource { Marker: 65 }; }
    if index == 1 { return Resource { Marker: 66 }; }
    panic;
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = OwnedArray[Resource].Create(3, Initialize);
    return 0;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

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

        Assert.Equal((42, "BACFED"), run normal.ExecutablePath)
        Assert.Equal((42, "IKJ"), run forCleanup.ExecutablePath)
        Assert.Equal((42, "HG"), run failure.ExecutablePath)
        Assert.Equal((42, "BA"), run listReturn.ExecutablePath)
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
        let listPanicCode, listPanicOutput = run listPanic.ExecutablePath
        Assert.NotEqual(0, listPanicCode)
        Assert.Equal("BA", listPanicOutput)

        let ownedPanicCode, ownedPanicOutput = run ownedPanic.ExecutablePath
        Assert.NotEqual(0, ownedPanicCode)
        Assert.Equal("BA", ownedPanicOutput)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collection identities are admitted``() =
        let root =
            Helpers.tempSourcePackage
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
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(2); values.AddReserved(20); values.AddReserved(22); var total = 0; for value in take values { total = total + value; } return total; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays use direct shared iteration``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values = [20, 22]; var total = 0; for value in values { total = total + value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays expose mutable and consuming iteration``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } export func Main(): i32 { var values = [Cell { Value: 19 }, Cell { Value: 21 }]; for value in values.Mut() { value.Value = value.Value + 1; } var total = 0; for value in take values { total = total + value.Value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Add rejects capacity overflow``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } struct Holder { SmallList[i32, 2] Items; } func Ignore() { return; } func Mark(change bool value) { value = true; return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => Ignore(), }; var rejected = false; items.Add(42) catch { _ => Mark(change rejected), }; items.Clear(); items.Add(42) catch { _ => Ignore(), }; let removed = match items.Remove(0) { .None => 0, .Some(value) => value, }; var source = SmallList[i32, 3].Create(); source.Add(10) catch { _ => Ignore(), }; source.Add(11) catch { _ => Ignore(), }; source.Add(21) catch { _ => Ignore(), }; var iter = source.IntoIter(); let first = match iter.Next() { .None => 0, .Some(value) => value, }; let second = match iter.Next() { .None => 0, .Some(value) => value, }; let third = match iter.Next() { .None => 0, .Some(value) => value, }; var holder = Holder { Items: SmallList[i32, 2].Create() }; holder.Items.Add(42) catch { _ => Ignore(), }; let nested = match holder.Items.Remove(0) { .None => 0, .Some(value) => value, }; holder.Items.Clear(); if rejected { if items.IsEmpty() { if holder.Items.IsEmpty() { if nested == removed { if first + second + third == removed { return removed; } } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } enum BoundsError { OutOfBounds } struct Rejected[T,E] { T Value; E Error; } @move_only struct Payload { i32 Value; } func Ignore() { return; } func Recover(take Rejected[Payload,BoundsError] failure): Payload { return take failure.Value; } export func Main(): i32 { var items = SmallList[Payload, 1].Create(); items.Add(Payload { Value: 11 }) catch { _ => Ignore(), }; let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let unchanged = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if current == 31 { if rejected.Value == 42 { if unchanged == 31 { return 42; } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum BoundsError { OutOfBounds } struct Rejected[T,E] { T Value; E Error; } @move_only struct Payload { i32 Value; } func Recover(take Rejected[Payload,BoundsError] failure): Payload { return take failure.Value; } func Run(in: Allocator storage): i32 fails AllocError { var source = List[Payload].Create(1); source.AddReserved(Payload { Value: 11 }); var items = OwnedArray[Payload].FromList(take source); let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if rejected.Value == 42 { if current == 31 { return 42; } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Create initializes once in ascending order``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Initialize(change usize next, usize index): i32 { if index != next { return 0; } next = next + 1; return 13; } func Run(in: Allocator storage): i32 fails AllocError { var next: usize = 0; var items = OwnedArray[i32].Create(3, [change next] |index| Initialize(change next, index)); let empty = OwnedArray[i32].Create(0, [change next] |index| Initialize(change next, index)); var total = 0; for item in take items { total = total + item; } if next != 3 { return 0; } return total + 3; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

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
            let root = Helpers.tempSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List AddReserved reservation violation traps safely``() =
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

        Assert.NotEqual(0, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections reclaim nested storage owners``() =
        let sources =
            [ "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var outer = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); outer.AddReserved(take first); outer.AddReserved(take second); outer.AddReserved(take third); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var source = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); source.AddReserved(take first); source.AddReserved(take second); source.AddReserved(take third); var outer = OwnedArray[List[i32]].FromList(take source); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var outer = SmallList[List[i32], 2].Create(); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { let outer: [List[i32]; 2] = [List[i32].Create(1), List[i32].Create(1)]; return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }" ]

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

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collections expose checked mutable views``() =
        let root =
            Helpers.tempSourcePackage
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
                "win-x64",
                "bukc.exe"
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
