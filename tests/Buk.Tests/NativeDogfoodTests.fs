// What this file is:
// Std and dogfood native tests. `NativeDogfoodTests` is one xUnit collection in that domain.
// What it does:
// Consumes public Std packages and Rift/Weave/bsum dogfood.
// Why and how:
// Published package trees use unique roots under the current worktree. Class-level Slice traits select product filters without replacing Category traits.
// Tracked dogfood manifests build with their committed lock (--locked) and never rewrite it.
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
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "stdlib")>]
type NativeDogfoodTests() =
    // Tests never write tracked files: a repository manifest builds against its committed
    // lock, so identity drift fails here with the regeneration command instead of
    // silently rewriting dogfood/*/buk.lock.
    static let buildTracked manifest output =
        match Service.buildLocked manifest output with
        | Ok artifact -> artifact
        | Error problem ->
            failwithf
                "%s did not build against its tracked buk.lock (regenerate stale locks with: pwsh ./tools/buk.ps1 locks -Apply): %A"
                manifest
                problem

    // Rift is a multi-module package: every member file is copied beside its entry.
    static let copyRiftSources repository root =
        let target = Path.Combine(root, "src")
        Directory.CreateDirectory target |> ignore

        for source in Directory.GetFiles(Path.Combine(repository, "dogfood", "Rift", "src"), "*.buk") do
            File.Copy(source, Path.Combine(target, Path.GetFileName source))


    [<Theory;
      InlineData("true", 0, "{\"equal\":true}\n");
      InlineData("false", 1, "{\"equal\":false}\n");
      InlineData("closed", 42, "");
      Trait("Category", "Native")>]
    member _.``Rift reports directly without allocation and preserves sink failure``
        (mode: string, expectedExit: int, expectedOutput: string)
        =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "rift-report"

        copyRiftSources repository root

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

        let root = Helpers.testArtifactRoot "rift-short"

        copyRiftSources repository root
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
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
            buildTracked (Path.Combine(repository, "dogfood", "Rift", "buk.toml")) (Path.Combine(root, "out"))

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

        // Rift is a multi-module package; its source-free compilation reads every member file.
        let riftSources =
            let source = Path.Combine(repository, "dogfood", "Rift")

            Directory.GetFiles(Path.Combine(source, "src"), "*.buk")
            |> Array.map (fun path ->
                path, Path.GetRelativePath(source, path).Replace('\\', '/'), File.ReadAllBytes path)
            |> Array.toList
            |> PackageSources.create (Path.Combine(source, "buk.toml")) (Some "src/main.buk")
            |> Result.mapError (fun (path, problem) -> $"{path}: {problem}")
            |> Helpers.get

        let compiled =
            Service.compilePublishedPackageSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                riftSources
                publishedPackages
            |> Helpers.get

        let sourceFreeExecutable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] sourceFree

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
            buildTracked (Path.Combine(repository, "dogfood", "Weave", "buk.toml")) (Path.Combine(root, "out"))

        let sourceFree = Path.Combine(root, "source-free")
        Directory.CreateDirectory sourceFree |> ignore

        let publishedPackages =
            [ "Buk.Std.IO", [ "Reader" ]
              "Buk.Std.Kernel", [ "From"; "Option"; "TryFrom"; "WriteRune" ]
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

    // bsum is the flagship (FLAGSHIP-001). Fixtures are written byte-exact here, so
    // CRLF input and a CR/LF pair split across the 4096-byte read buffer survive
    // checkout line-ending policy. Golden tables follow dogfood/bsum/README.md.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Dogfood")>]
    member _.``bsum summarizes csv, tsv and log files with aligned golden tables``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let manifest = Path.Combine(repository, "dogfood", "bsum", "buk.toml")
        let root = Helpers.testArtifactRoot "bsum"

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact = buildTracked manifest (Path.Combine(root, "out"))

        let sourceFree = Path.Combine(root, "source-free")
        Directory.CreateDirectory sourceFree |> ignore

        let publishedPackages =
            [ "Buk.Std.Kernel", [ "DisplayFormat"; "From"; "Result"; "TextWriter"; "TryFrom"; "WriteRune" ]
              "Buk.Std.Platform",
              [ "Args"
                "ConsoleError"
                "ErrorOutput"
                "File"
                "FileError"
                "OsStringView"
                "Output"
                "PathView" ] ]
            |> List.map (fun (name, declarations) ->
                let bundle = Path.Combine(sourceFree, name + ".bki")
                File.Copy(Path.Combine(root, "out", name + ".bki"), bundle)
                StableKey.create name |> Helpers.get, bundle, declarations)

        let bsumSources =
            let source = Path.Combine(repository, "dogfood", "bsum")

            Directory.GetFiles(Path.Combine(source, "src"), "*.buk")
            |> Array.map (fun path ->
                path, Path.GetRelativePath(source, path).Replace('\\', '/'), File.ReadAllBytes path)
            |> Array.toList
            |> PackageSources.create manifest (Some "src/main.buk")
            |> Result.mapError (fun (path, problem) -> $"{path}: {problem}")
            |> Helpers.get

        let compiled =
            Service.compilePublishedPackageSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                bsumSources
                publishedPackages
            |> Helpers.get

        let sourceFreeExecutable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] sourceFree

        let inputs = Path.Combine(root, "inputs")
        Directory.CreateDirectory inputs |> ignore

        let write name (text: string) =
            File.WriteAllBytes(Path.Combine(inputs, name), Encoding.UTF8.GetBytes text)

        write "sales.csv" "region,item,units\nnorth,\"widget, large\",4\n\nsouth,gadget,7\neast,gizmo"
        write "crlf.csv" "a,b\r\nc,d\r\n\r\ne\r\n"
        write "data.tsv" "id\tname\tscore\n1\tann\t9\n2\tbob\n"
        write "app.log" "boot ok\nwarn: disk, low\n\nshutdown\n"
        write "empty.csv" ""
        write "tail.csv" "x,y\r"
        write "données.csv" "k\n"
        // "p\n" then 1000 five-byte CRLF lines: the CR of line 819 is byte 4095 and its
        // LF is byte 4096, the first byte of the second read.
        write "chunked.csv" ("p\n" + String.replicate 1000 "a,b\r\n")
        Assert.Equal(byte '\r', File.ReadAllBytes(Path.Combine(inputs, "chunked.csv"))[4095])
        // Every per-line fact must survive the 4096-byte read boundary. Each file
        // below changes its row if the scanner drops that fact at the boundary:
        // a blank CRLF line whose CR is byte 4095; a line whose two delimiters are
        // bytes 4093 and 4095; an open quote (byte 4094) whose quoted comma is byte 4096,
        // on a two-field line that would count three fields if the quote were lost.
        write "straddle-blank.csv" (String.replicate 819 "a,bc\n" + "\r\n" + String.replicate 10 "a,bc\n")
        write "straddle-fields.csv" (String.replicate 700 "a,b,c\n")
        write "straddle-quote.csv" (String.replicate 682 "a,b,c\n" + "x,\"y,z\"\n" + String.replicate 5 "a,b,c\n")
        // Column widths follow the widest value: a total wider than every row, a row
        // wider than its heading, and a field count wider than "max".
        write "half.csv" (String.replicate 15000 "a,b\n")
        write "wide.csv" (String.replicate 30000 "a,b\n")
        write "many.csv" (String.replicate 1499 "f," + "f\na\n")
        write "wide-min.csv" (String.replicate 1499 "f," + "f\n")

        let bytesOf name =
            File.ReadAllBytes(Path.Combine(inputs, name))

        Assert.Equal<byte>("\n\r\n"B, (bytesOf "straddle-blank.csv")[4094..4096])
        Assert.Equal<byte>(",b,c"B, (bytesOf "straddle-fields.csv")[4093..4096])
        Assert.Equal<byte>("\"y,"B, (bytesOf "straddle-quote.csv")[4094..4096])
        // CSV quote state ends with its line; TSV has no quoting; only a CR directly
        // before LF is part of the terminator; blank-only files do not widen a total.
        write "reset.csv" "a,\"b\nc,d\n"
        write "quoted.tsv" "a\t\"b\tc\"\n"
        write "crcr.csv" "x\r\r\n"
        write "blanks.csv" "\n\n"
        Directory.CreateDirectory(Path.Combine(inputs, "folder")) |> ignore

        let runOne executable arguments =
            let start =
                ProcessStartInfo(
                    executable,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = inputs,
                    StandardOutputEncoding = UTF8Encoding(false),
                    StandardErrorEncoding = UTF8Encoding(false)
                )

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let standardOutput = child.StandardOutput.ReadToEnd()
            let standardError = child.StandardError.ReadToEnd()
            child.WaitForExit()
            child.ExitCode, standardOutput, standardError

        let run arguments =
            let expected = runOne artifact.ExecutablePath arguments
            Assert.Equal<int * string * string>(expected, runOne sourceFreeExecutable arguments)
            expected

        let lines (rows: string list) =
            String.concat "" (rows |> List.map (fun row -> row + "\n"))

        let usage = "usage: bsum [--csv | --tsv | --lines] <file>...\n"

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    5     68      1    2    3  sales.csv" ],
             ""),
            run [ "sales.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    3     28      0    2    3  data.tsv" ],
             ""),
            run [ "--tsv"; "data.tsv" ]
        )

        // The same TSV read as CSV has one field per line: the mode decides the split.
        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    3     28      0    1    1  data.tsv" ],
             ""),
            run [ "data.tsv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  file"
                   "    4     34      1  app.log"
                   "    4     15      1  crlf.csv"
                   "    8     49      2  total" ],
             ""),
            run [ "app.log"; "--lines"; "crlf.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    5     68      1    2    3  sales.csv"
                   "    4     15      1    1    2  crlf.csv"
                   " 1001   5002      0    1    2  chunked.csv"
                   "    0      0      0    0    0  empty.csv"
                   " 1010   5085      2    1    3  total" ],
             ""),
            run [ "--csv"; "sales.csv"; "crlf.csv"; "chunked.csv"; "empty.csv" ]
        )

        // A carriage return with no line feed after it is content, not a terminator.
        // Native names print ASCII units as themselves and other units as '?'.
        let nonAscii =
            if OperatingSystem.IsWindows() then
                "donn?es.csv"
            else
                "donn??es.csv"

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    1      4      0    2    2  tail.csv"
                   "    1      2      0    1    1  " + nonAscii
                   "    2      6      0    1    2  total" ],
             ""),
            run [ "tail.csv"; "données.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "  830   4147      1    2    2  straddle-blank.csv"
                   "  700   4200      0    3    3  straddle-fields.csv"
                   "  688   4130      0    2    3  straddle-quote.csv"
                   " 2218  12477      1    2    3  total" ],
             ""),
            run [ "straddle-blank.csv"; "straddle-fields.csv"; "straddle-quote.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines   bytes  blank  min  max  file"
                   "15000   60000      0    2    2  half.csv"
                   "15000   60000      0    2    2  half.csv"
                   "30000  120000      0    2    2  total" ],
             ""),
            run [ "half.csv"; "half.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines   bytes  blank  min   max  file"
                   "30000  120000      0    2     2  wide.csv"
                   "    2    3002      0    1  1500  many.csv"
                   "30002  123002      0    1  1500  total" ],
             ""),
            run [ "wide.csv"; "many.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank   min   max  file"
                   "    1   3000      0  1500  1500  wide-min.csv" ],
             ""),
            run [ "wide-min.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    2      9      0    2    2  reset.csv"
                   "    1      4      0    1    1  crcr.csv"
                   "    2      2      2    0    0  blanks.csv"
                   "    5     15      2    1    2  total" ],
             ""),
            run [ "reset.csv"; "crcr.csv"; "blanks.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    5     68      1    2    3  sales.csv"
                   "    2      2      2    0    0  blanks.csv"
                   "    7     70      3    2    3  total" ],
             ""),
            run [ "sales.csv"; "blanks.csv" ]
        )

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    1      8      0    3    3  quoted.tsv" ],
             ""),
            run [ "--tsv"; "quoted.tsv" ]
        )

        // A missing file is reported and skipped; the remaining inputs still print.
        Assert.Equal(
            (1,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    5     68      1    2    3  sales.csv" ],
             "bsum: cannot read 'missing.csv': native error 2\n"),
            run [ "missing.csv"; "sales.csv" ]
        )

        Assert.Equal((1, "", "bsum: cannot read 'missing.csv': native error 2\n"), run [ "missing.csv" ])

        // A directory cannot be read as a file; the native code is the target's own.
        let folderExit, folderOutput, folderError = run [ "folder"; "sales.csv" ]
        Assert.Equal(1, folderExit)

        Assert.Equal(
            lines
                [ "lines  bytes  blank  min  max  file"
                  "    5     68      1    2    3  sales.csv" ],
            folderOutput
        )

        Assert.StartsWith("bsum: cannot read 'folder': native error ", folderError)

        if OperatingSystem.IsWindows() then
            Assert.Equal("bsum: cannot read 'folder': native error 5\n", folderError)

        // `--help` wins wherever it appears, over every usage problem.
        Assert.Equal((0, usage, ""), run [ "--help" ])
        Assert.Equal((0, usage, ""), run [ "sales.csv"; "-h" ])
        Assert.Equal((0, usage, ""), run [ "--bogus"; "--help" ])
        Assert.Equal((0, usage, ""), run [ "--csv"; "--tsv"; "--help"; "x" ])
        Assert.Equal((0, usage, ""), run [ "-"; "-h" ])
        Assert.Equal((2, "", "bsum: no input files\n" + usage), run [])
        Assert.Equal((2, "", "bsum: no input files\n" + usage), run [ "--tsv" ])
        Assert.Equal((2, "", "bsum: unknown option '--sum'\n" + usage), run [ "--sum"; "sales.csv" ])
        // Control characters in a name print as '?', like non-ASCII units.
        Assert.Equal((2, "", "bsum: unknown option '--a?b'\n" + usage), run [ "--a\tb"; "sales.csv" ])
        // Without `--help`, the first problem in argument order is the one reported.
        Assert.Equal((2, "", "bsum: unknown option '--x'\n" + usage), run [ "--x"; "-" ])

        Assert.Equal((2, "", "bsum: reading standard input is not supported yet\n" + usage), run [ "sales.csv"; "-" ])

        Assert.Equal((2, "", "bsum: conflicting mode '--lines'\n" + usage), run [ "--tsv"; "x"; "--lines" ])

        Assert.Equal(
            (0,
             lines
                 [ "lines  bytes  blank  min  max  file"
                   "    3     28      0    2    3  data.tsv" ],
             ""),
            run [ "--tsv"; "--tsv"; "data.tsv" ]
        )

        let solution = File.ReadAllText(Path.Combine(repository, "Buk.sln"))

        Directory.GetFiles(Path.Combine(repository, "dogfood", "bsum"), "*.buk", SearchOption.AllDirectories)
        |> Array.iter (fun source ->
            let relative = Path.GetRelativePath(repository, source).Replace('/', '\\')
            Assert.Contains(relative, solution))

    // Both console text sinks deliver through the same TextWriter route: a generic
    // writer, WriteRune and WriteLine reach exactly their own stream, in call order.
    [<Fact; Trait("Category", "Native")>]
    member _.``Console TextWriter sinks write exact text to stdout and stderr``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "text-writer-console"
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let source =
            """module Main;

import Std.Kernel.{DisplayFormat, TextWriter, WriteRune};
import Std.Platform.{ConsoleError, ErrorOutput, Output};

func Emit[W](change writer: W, value: i64) fails W.Error requires W: TextWriter
{
    W.Write(change writer, "value=");
    value.Display(change writer);
    WriteRune(change writer, 'é');
    WriteRune(change writer, '\n');
}

func Run(): i32 fails ConsoleError
{
    var output = Output.Standard;
    var error = ErrorOutput.Standard;
    Emit(change output, -7);
    Emit(change error, 12);
    output.WriteLine("out");
    error.WriteLine("err");
    return 42;
}

export func Main(): i32
{
    return Run() catch { _ => 1, };
}
"""

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        let dependencies =
            [ "kernel", "Std.Kernel"; "platform", "Std.Platform" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"text-writer-console\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + dependencies
            + "\n"
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        let start =
            ProcessStartInfo(
                artifact.ExecutablePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = UTF8Encoding(false),
                StandardErrorEncoding = UTF8Encoding(false)
            )

        use child = Process.Start start
        let standardOutput = child.StandardOutput.ReadToEnd()
        let standardError = child.StandardError.ReadToEnd()
        child.WaitForExit()
        Assert.Equal((42, "value=-7é\nout\n", "value=12é\nerr\n"), (child.ExitCode, standardOutput, standardError))

    // HARNESS-HARDEN-001: a tracked manifest whose lock went stale fails the build with the
    // regeneration command and keeps the lock bytes; the old in-place build rewrote them.
    [<Fact; Trait("Category", "Dogfood")>]
    member _.``tracked builds fail on a stale lock without rewriting it``() =
        let root = Helpers.testArtifactRoot "tracked-lock"
        let library = Path.Combine(root, "numbers")
        let app = Path.Combine(root, "app")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"numbers\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let librarySource = Path.Combine(library, "src", "numbers.buk")
        File.WriteAllText(librarySource, "module Numbers;\nexport func Answer(): i32 { return 42; }\n")
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nnumbers = { path = \"../numbers\" }\n"
        )

        File.WriteAllText(
            Path.Combine(app, "src", "main.buk"),
            "module Main;\nimport Numbers.{Answer};\nexport func Main(): i32 { return Answer(); }\n"
        )

        let lock = Service.resolvePackages manifest |> Helpers.get
        let written = File.ReadAllBytes lock
        buildTracked manifest (Path.Combine(root, "out")) |> ignore
        File.WriteAllText(librarySource, "module Numbers;\nexport func Answer(): i32 { return 43; }\n")

        let failure =
            Assert.ThrowsAny<exn>(fun () -> buildTracked manifest (Path.Combine(root, "stale")) |> ignore)

        Assert.Contains("locks -Apply", failure.Message)
        Assert.Contains("PRJ024", failure.Message)
        Assert.Equal<byte[]>(written, File.ReadAllBytes lock)
