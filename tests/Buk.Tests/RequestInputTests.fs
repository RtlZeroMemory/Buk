namespace Buk.Tests

open System
open System.ComponentModel
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions
open Buk.Compiler
open Xunit

// Request inputs (PERF-PRODUCTS-001 T2.7(a)): the compiler reads its environment, directory,
// console and temporary path only through a BuildRequest; child processes receive exactly the
// request's environment and directory; path arguments resolve against the request directory.
[<Trait("Slice", "cli"); Trait("Category", "RequestInputs")>]
type RequestInputTests() =

    // A process read that only BuildRequest.fs may make. `src/Buk.Client` (the NativeAOT client)
    // is a separate process whose job is to read them and send them to the host.
    static let ambientReads =
        [ @"\bEnvironment\.GetEnvironmentVariables?\b"
          @"\bEnvironment\.CurrentDirectory\b"
          @"\bEnvironment\.ExpandEnvironmentVariables\b"
          @"\bDirectory\.GetCurrentDirectory\b"
          @"\bConsole\."
          @"\bGetConsoleWindow\b"
          @"\bPath\.GetTempPath\b"
          @"\be?printfn?\b" ]
        |> List.map (fun pattern -> Regex(pattern, RegexOptions.CultureInvariant))

    // Process.Start reads the process PATH and directory: ChildProcess.run is the one launcher.
    static let processStart = Regex(@"\bProcess\.Start\b", RegexOptions.CultureInvariant)

    static let lineOf (text: string) (index: int) = 1 + (text.AsSpan(0, index).Count '\n')

    // Path.GetFullPath with one argument resolves against the process directory; every call
    // names its base (`Path.GetFullPath(path, request.WorkingDirectory)`) or is
    // AbsolutePath.normalize.
    static let singleArgumentFullPaths (text: string) =
        [ for found in Regex.Matches(text, @"\bPath\.GetFullPath\b") do
              let after = found.Index + found.Length
              let mutable depth = 0
              let mutable index = after
              let mutable closed = after >= text.Length || text[after] <> '('
              let mutable hasBase = false

              while not closed && index < text.Length do
                  match text[index] with
                  | '(' -> depth <- depth + 1
                  | ')' ->
                      depth <- depth - 1
                      closed <- depth = 0
                  | ',' when depth = 1 -> hasBase <- true
                  | _ -> ()

                  index <- index + 1

              if not hasBase then
                  yield lineOf text found.Index, "single-argument Path.GetFullPath" ]

    static let violations (text: string) =
        text.Split('\n')
        |> Array.indexed
        |> Array.choose (fun (index, line) ->
            ambientReads
            |> List.tryFind _.IsMatch(line)
            |> Option.map (fun pattern -> index + 1, pattern.ToString()))
        |> List.ofArray

    static let launches (text: string) =
        [ for found in processStart.Matches text -> lineOf text found.Index, "Process.Start" ]

    static let request directory variables =
        { BuildRequest.ofProcess () with
            WorkingDirectory = directory
            Environment = BuildRequest.environment variables |> Helpers.get }

    [<Fact>]
    member _.``only BuildRequest reads the process environment, directory, console or temporary path``() =
        Assert.NotEmpty(violations "let x = Environment.GetEnvironmentVariable \"A\"")
        Assert.NotEmpty(violations "    Console.Out.Write value")
        Assert.NotEmpty(violations "GetConsoleWindow ()")
        Assert.NotEmpty(violations "let x = Environment.ExpandEnvironmentVariables text")
        Assert.Empty(violations "let directory = request.WorkingDirectory")
        Assert.NotEmpty(launches "use child = Process.Start start")
        Assert.Empty(launches "let start = ProcessStartInfo(path)")

        for single in
            [ "Path.GetFullPath path"
              "Path.GetFullPath(path)"
              "List.map Path.GetFullPath"
              "Path.GetFullPath(Path.Combine(a, b))" ] do
            Assert.NotEmpty(singleArgumentFullPaths single)

        for based in
            [ "Path.GetFullPath(path, request.WorkingDirectory)"
              "Path.GetFullPath(Path.Combine(a, b), root)"
              "Path.GetFullPath(\n    path,\n    root\n)" ] do
            Assert.Empty(singleArgumentFullPaths based)

        // The base-free form normalizes an absolute path and never reads the process directory.
        let absolute = Path.Combine(Path.GetTempPath(), "a", "..", "b")
        Assert.Equal(Path.Combine(Path.GetTempPath(), "b"), Buk.Base.AbsolutePath.normalize absolute)

        for relative in [ "relative"; Path.Combine("a", "b") ] do
            Assert.Throws<ArgumentException>(fun () -> Buk.Base.AbsolutePath.normalize relative |> ignore)
            |> ignore

        let root = Helpers.repositoryRoot AppContext.BaseDirectory
        let source = Path.Combine(root, "src")
        let owner = Path.Combine(source, "Buk.Compiler", "BuildRequest.fs")
        let client = Path.Combine(source, "Buk.Client") + string Path.DirectorySeparatorChar

        let launcher = Path.Combine(source, "Buk.Compiler", "ChildProcess.fs")

        let named (left: string) right =
            String.Equals(left, right, StringComparison.OrdinalIgnoreCase)

        let found =
            Directory.EnumerateFiles(source, "*.fs", SearchOption.AllDirectories)
            |> Seq.filter (fun path ->
                not (path.StartsWith(client, StringComparison.OrdinalIgnoreCase))
                && not (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            |> Seq.collect (fun path ->
                let text = File.ReadAllText path

                [ if not (named path owner) then
                      yield! violations text
                  if not (named path launcher) then
                      yield! launches text
                  yield! singleArgumentFullPaths text ]
                |> List.map (fun (line, pattern) -> $"{Path.GetRelativePath(root, path)}:{line}: {pattern}"))
            |> List.ofSeq

        Assert.True(found.IsEmpty, String.concat Environment.NewLine found)
        Assert.NotEmpty(violations (File.ReadAllText owner))

    // In-process callers (BuildRequest.ofProcess) keep their accepted input: a relative manifest
    // resolves against their own directory, as before the request routing (R51).
    [<Fact; Trait("Category", "Native")>]
    member _.``an in-process build accepts a manifest relative to the process directory``() =
        let root = Helpers.testArtifactRoot "relative-manifest"
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"relative\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { return 42; }")

        let relative =
            Path.GetRelativePath(Environment.CurrentDirectory, Path.Combine(root, "buk.toml"))

        Assert.False(Path.IsPathRooted relative, relative)

        match Service.build relative (Path.Combine(root, "out")) with
        | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error failure -> failwithf "the relative manifest did not build: %A" failure

    // A compile host runs for many requests: a toolset installed, updated or removed while it runs
    // is seen by its next link, as by a fresh process (ruling R46).
    [<Fact>]
    member _.``the MSVC runtime pair is observed per link, never kept for the process``() =
        let root = Helpers.testArtifactRoot "msvc-toolsets"

        let msvc =
            Path.Combine(root, "Microsoft Visual Studio", "2022", "BuildTools", "VC", "Tools", "MSVC")

        let install version =
            let directory = Path.Combine(msvc, version, "lib", "x64")
            Directory.CreateDirectory directory |> ignore

            [ "libcmt.lib"; "libvcruntime.lib" ]
            |> List.map (fun name ->
                let path = Path.Combine(directory, name)
                File.WriteAllBytes(path, [| 1uy |])
                path)

        let observed () =
            CompilationHost.stackProbeLibraryPathsIn [ root ]

        Assert.Empty(observed ())
        let older = install "14.38.33130"
        Assert.Equal<string list>(older, observed ())
        let newer = install "14.40.33807"
        Assert.Equal<string list>(newer, observed ())
        Directory.Delete(Path.Combine(msvc, "14.40.33807"), true)
        Assert.Equal<string list>(older, observed ())
        Directory.Delete(Path.Combine(msvc, "14.38.33130"), true)
        Assert.Empty(observed ())

    [<Fact>]
    member _.``the request temporary directory follows the platform rule over the request``() =
        Assert.Equal(Path.GetTempPath(), BuildRequest.temporaryDirectory (BuildRequest.ofProcess ()))

        if OperatingSystem.IsWindows() then
            let directory = @"C:\work\client"
            Assert.Equal(@"C:\work\client\t\", BuildRequest.temporaryDirectory (request directory [ "TMP", "t" ]))

            Assert.Equal(
                @"D:\temp\",
                BuildRequest.temporaryDirectory (request directory [ "TMP", ""; "TEMP", @"D:\temp" ])
            )

            Assert.Equal(@"E:\home\", BuildRequest.temporaryDirectory (request directory [ "USERPROFILE", @"E:\home" ]))

            Assert.Equal(
                Environment.GetFolderPath Environment.SpecialFolder.Windows + @"\",
                BuildRequest.temporaryDirectory (request directory [])
            )
        else
            Assert.Equal("/tmp/", BuildRequest.temporaryDirectory (request "/work" []))
            Assert.Equal("/scratch/", BuildRequest.temporaryDirectory (request "/work" [ "TMPDIR", "/scratch" ]))

    [<Fact>]
    member _.``an environment snapshot rejects a name that repeats under the platform comparer``() =
        Assert.True(Result.isError (BuildRequest.environment [ "A", "1"; "A", "2" ]))
        Assert.True(Result.isError (BuildRequest.environment [ "", "1" ]))

        let variables = BuildRequest.environment [ "Path", "x" ] |> Helpers.get

        Assert.Equal(OperatingSystem.IsWindows(), variables.ContainsKey "PATH")

    // PERF-PRODUCTS-001 R55: a process block may hold `Path` and `PATH`; the snapshot keeps, for
    // each name distinct under the platform comparer, the value the OS lookup returns (the first
    // entry in the block) under the ordinally first spelling, whatever order the names come in.
    [<Fact>]
    member _.``the process snapshot follows the OS lookup whatever the enumeration order``() =
        let block = [ "Path", "first"; "PATH", "second"; "Other", "x" ]

        let lookup (name: string) =
            block
            |> List.tryFind (fun (candidate, _) -> BuildRequest.environmentComparer.Equals(candidate, name))
            |> Option.map snd
            |> Option.toObj

        let snapshot names =
            BuildRequest.snapshotOf names lookup
            |> Seq.map (fun entry -> entry.Key, entry.Value)
            |> Seq.sort
            |> List.ofSeq

        let expected =
            if OperatingSystem.IsWindows() then
                [ "Other", "x"; "PATH", "first" ]
            else
                [ "Other", "x"; "PATH", "second"; "Path", "first" ]

        for names in
            [ [ "Path"; "PATH"; "Other" ]
              [ "PATH"; "Path"; "Other" ]
              [ "Other"; "PATH"; "Path" ] ] do
            Assert.Equal<(string * string) list>(expected, snapshot names)

    [<Fact>]
    member _.``path arguments join the request directory without normalization``() =
        if OperatingSystem.IsWindows() then
            let client = request @"C:\work\client" []
            let resolve = BuildRequest.resolvePath client
            Assert.Equal(@"C:\work\client\app\buk.toml", resolve @"app\buk.toml")
            Assert.Equal(@"C:\work\client\..\other\b.", resolve @"..\other\b.")
            Assert.Equal(@"C:\root\buk.toml", resolve @"\root\buk.toml")
            Assert.Equal(@"D:\abs\buk.toml", resolve @"D:\abs\buk.toml")
            Assert.Equal(@"\\server\share\buk.toml", resolve @"\\server\share\buk.toml")
            // A drive-relative path depends on a per-drive directory no request carries (R27).
            Assert.True(BuildRequest.isDriveRelative "D:buk.toml")
            Assert.True(BuildRequest.isDriveRelative "D:")
            Assert.False(BuildRequest.isDriveRelative @"D:\buk.toml")
            Assert.Equal("D:buk.toml", resolve "D:buk.toml")
            Assert.Equal("", resolve "")
            Assert.Equal("  ", resolve "  ")
        else
            let resolve = BuildRequest.resolvePath (request "/work/client" [])
            Assert.Equal("/work/client/app/buk.toml", resolve "app/buk.toml")
            Assert.Equal("/abs/buk.toml", resolve "/abs/buk.toml")
            Assert.False(BuildRequest.isDriveRelative "D:buk.toml")

    [<Fact>]
    member _.``only path-valued arguments are resolved``() =
        let resolved arguments =
            match CommandLine.parse arguments with
            | CommandLine.Run invocation ->
                let mapped = CommandLine.resolvePaths (fun value -> "R/" + value) invocation
                mapped.Positionals, mapped.Options |> Map.toList
            | other -> failwithf "unexpected parse %A" other

        Assert.Equal(
            ([ "R/app.toml" ], [ "--out", "R/out"; "--profile", "o2"; "--report", "R/r.json" ]),
            resolved
                [| "build"
                   "app.toml"
                   "--out"
                   "out"
                   "--profile"
                   "o2"
                   "--report"
                   "r.json" |]
        )

        Assert.Equal(
            ([ "R/m.toml" ], [ "--native-link-evidence", "R/link.json"; "--out", "R/out" ]),
            resolved [| "build"; "m.toml"; "--out"; "out"; "--native-link-evidence"; "link.json" |]
        )

        Assert.Equal(
            ([ "R/m.toml" ], [ "--edit-member", "Main.f"; "--edit-source", "R/e.buk"; "--out", "R/o.json" ]),
            resolved
                [| "measure"
                   "session"
                   "m.toml"
                   "--out"
                   "o.json"
                   "--requests"
                   "--edit-member"
                   "Main.f"
                   "--edit-source"
                   "e.buk" |]
        )

        Assert.Equal(([ "api"; "R/a.toml"; "R/b.toml" ], []), resolved [| "explain"; "api"; "a.toml"; "b.toml" |])
        Assert.Equal(([ "ownership"; "R/m.toml" ], []), resolved [| "explain"; "ownership"; "m.toml" |])
        Assert.Equal(([ "check"; "R/m.toml" ], []), resolved [| "facts"; "check"; "m.toml" |])

        Assert.Equal(
            ([ "R/m.toml"; "Buk.Std.Kernel" ], [ "--target", "x86_64-pc-windows-msvc" ]),
            resolved
                [| "authority"
                   "grant"
                   "m.toml"
                   "Buk.Std.Kernel"
                   "--target"
                   "x86_64-pc-windows-msvc" |]
        )

        Assert.Equal(
            ([ "R/root"; "report.json" ], []),
            resolved [| "numeric-policy"; "verify-inputs"; "root"; "report.json" |]
        )

        Assert.Equal(
            ([ "R/h.h" ], [ "--link", "native"; "--module", "M"; "--out", "R/m.buk" ]),
            resolved
                [| "ffi"
                   "bindgen"
                   "h.h"
                   "--module"
                   "M"
                   "--link"
                   "native"
                   "--out"
                   "m.buk" |]
        )

    [<Fact>]
    member _.``a command runs in the request directory and writes to the request writers``() =
        let root = Helpers.tempSourcePackage Helpers.canonical
        use output = new StringWriter()
        use error = new StringWriter()

        let command arguments =
            { BuildRequest.ofProcess () with
                Arguments = arguments
                WorkingDirectory = root
                Output = output
                Error = error
                Warnings = RequestWarnings error }

        Assert.Equal(Ok 0, Program.execute (command [ "resolve"; "buk.toml" ]) |> Result.mapError string)
        let printed = output.ToString().TrimEnd()
        Assert.StartsWith(root, printed)
        Assert.True(File.Exists printed)
        Assert.Equal("", error.ToString())

        output.GetStringBuilder().Clear() |> ignore

        Assert.Equal(Ok 0, Program.execute (command [ "--help" ]) |> Result.mapError string)
        Assert.Equal(CommandLine.usage + Environment.NewLine, output.ToString())

        Assert.Equal(
            Ok Program.UsageExitCode,
            Program.execute (command [ "build"; "buk.toml" ]) |> Result.mapError string
        )

        Assert.StartsWith("bukc: 'build' requires '--out'", error.ToString())

    [<Fact>]
    member _.``a child process receives exactly the request environment and directory``() =
        let directory = Helpers.testArtifactRoot "request-child"
        let probe = "probe-" + Guid.NewGuid().ToString("N")

        let variables =
            if OperatingSystem.IsWindows() then
                [ "SystemRoot", Environment.GetEnvironmentVariable "SystemRoot"
                  "PATH", Environment.SystemDirectory
                  "BUK_REQUEST_PROBE", probe ]
            else
                [ "PATH", "/usr/bin:/bin"; "BUK_REQUEST_PROBE", probe ]

        let client = request directory variables

        let start =
            if OperatingSystem.IsWindows() then
                ProcessStartInfo("cmd.exe", "/d /c set & cd")
            else
                ProcessStartInfo("/bin/sh", "-c \"env; pwd\"")

        let captured = ChildProcess.run client start
        Assert.Equal(0, captured.ExitCode)

        let lines =
            captured.StandardOutput.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
            |> List.ofArray

        Assert.Contains($"BUK_REQUEST_PROBE={probe}", lines)
        Assert.Equal(directory, List.last lines)

        let names =
            lines
            |> List.filter (fun line -> line.IndexOf '=' > 0)
            |> List.map (fun line -> line.Substring(0, line.IndexOf '='))

        // The shell may define its own variables (PROMPT, PWD, SHLVL, _); none of the
        // compiler process's own variables reach the child.
        for name in [ "USERNAME"; "USER"; "HOME"; "USERPROFILE"; "TEMP"; "TMP" ] do
            if not (List.exists (fun (variable, _) -> variable = name) variables) then
                Assert.DoesNotContain(name, names)

    // PERF-PRODUCTS-001 R55: a child reads an empty, closed standard input on every route, never
    // the compiler's own.
    [<Fact>]
    member _.``a child process reads an empty standard input``() =
        let directory = Helpers.testArtifactRoot "request-stdin"

        let start =
            if OperatingSystem.IsWindows() then
                ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sort.exe"))
            else
                ProcessStartInfo("/bin/cat")

        let captured =
            ChildProcess.run (request directory [ "PATH", Environment.GetEnvironmentVariable "PATH" ]) start

        Assert.Equal(0, captured.ExitCode)
        Assert.Equal("", captured.StandardOutput.Trim())

    [<Fact>]
    member _.``a bare program name is searched in the request PATH``() =
        let directory = Helpers.testArtifactRoot "request-path"
        let tools = Path.Combine(directory, "tools")
        Directory.CreateDirectory tools |> ignore
        let name = "buk-request-tool-" + Guid.NewGuid().ToString("N")
        let file = if OperatingSystem.IsWindows() then name + ".exe" else name
        File.WriteAllText(Path.Combine(tools, file), "")

        if not (OperatingSystem.IsWindows()) then
            File.SetUnixFileMode(
                Path.Combine(tools, file),
                UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
            )

        let client = request directory [ "PATH", tools ]
        Assert.Equal(Some(Path.Combine(tools, file)), ChildProcess.resolve client name)
        Assert.Equal(None, ChildProcess.resolve (request directory [ "PATH", directory ]) name)

        // Not found: the message Process.Start itself gives for the same name and directory.
        let missing = "buk-no-such-tool-" + Guid.NewGuid().ToString("N")

        let expected =
            Assert.Throws<Win32Exception>(fun () ->
                Process.Start(ProcessStartInfo(missing, UseShellExecute = false, WorkingDirectory = directory))
                |> ignore)

        let actual =
            Assert.Throws<Win32Exception>(fun () -> ChildProcess.run client (ProcessStartInfo missing) |> ignore)

        Assert.Equal(expected.Message, actual.Message)
        Assert.Equal(expected.NativeErrorCode, actual.NativeErrorCode)

    // The Linux linker search (PERF-VERIFY-001 T3.15): the request PATH alone, in process, so a
    // PATH without `which` still finds clang and a working-directory file never wins.
    [<Fact>]
    member _.``a PATH search reads only the request PATH``() =
        let directory = Helpers.testArtifactRoot "request-search"
        let tools = Path.Combine(directory, "tools")
        Directory.CreateDirectory tools |> ignore
        let name = "buk-search-tool-" + Guid.NewGuid().ToString("N")

        for path in [ Path.Combine(directory, name); Path.Combine(tools, name) ] do
            File.WriteAllText(path, "")

            if not (OperatingSystem.IsWindows()) then
                File.SetUnixFileMode(
                    path,
                    UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
                )

        Assert.Equal(
            Some(Path.Combine(tools, name)),
            ChildProcess.searchPathFor (request directory [ "PATH", "tools" ]) name
        )

        Assert.Equal(
            None,
            ChildProcess.searchPathFor (request directory [ "PATH", Path.Combine(directory, "none") ]) name
        )

    // S5-R64: an associated parent supplies its console even when every stream is redirected;
    // a detached parent keeps hidden children. Launch consumes the captured request input.
    [<Theory; InlineData(false); InlineData(true)>]
    member _.``a child process uses captured console association and redirects all streams``(parentHasConsole: bool) =
        let directory = Helpers.testArtifactRoot "request-console"

        let program = if OperatingSystem.IsWindows() then "cmd.exe" else "/bin/sh"

        let variables =
            if OperatingSystem.IsWindows() then
                [ "SystemRoot", Environment.GetEnvironmentVariable "SystemRoot"
                  "PATH", Environment.SystemDirectory ]
            else
                [ "PATH", "/usr/bin:/bin" ]

        let start =
            ProcessStartInfo(program, UseShellExecute = true, CreateNoWindow = parentHasConsole)

        let client =
            { request directory variables with
                ParentHasConsole = parentHasConsole }

        ChildProcess.prepare client start
        Assert.Equal(not parentHasConsole, start.CreateNoWindow)
        Assert.False(start.UseShellExecute)
        Assert.True(start.RedirectStandardInput)
        Assert.True(start.RedirectStandardOutput)
        Assert.True(start.RedirectStandardError)
        Assert.Equal(directory, start.WorkingDirectory)

    [<Fact>]
    member _.``console snapshots distinguish absence and unavailable APIs without reading on other platforms``() =
        let mutable calls = 0

        let observe () =
            calls <- calls + 1
            1n

        Assert.False(BuildRequest.consoleAssociation false observe)
        Assert.Equal(0, calls)
        Assert.True(BuildRequest.consoleAssociation true observe)
        Assert.Equal(1, calls)
        Assert.False(BuildRequest.consoleAssociation true (fun () -> 0n))
        Assert.False(BuildRequest.consoleAssociation true (fun () -> raise (DllNotFoundException "unavailable")))
        Assert.False(BuildRequest.consoleAssociation true (fun () -> raise (EntryPointNotFoundException "unavailable")))

        let problem =
            Assert.Throws<InvalidOperationException>(fun () ->
                BuildRequest.consoleAssociation true (fun () -> raise (InvalidOperationException "invariant"))
                |> ignore)

        Assert.Equal("invariant", problem.Message)

    [<Theory; InlineData(false, false); InlineData(true, false); InlineData(true, true)>]
    member _.``Windows associated and detached parents launch children from their captured console snapshot``
        (associated: bool, detach: bool)
        =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "console-observation"
            let script = Path.Combine(root, "observe.ps1")

            File.WriteAllText(
                script,
                """
param([string]$Compiler, [switch]$Leaf, [switch]$Detach)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class BukConsoleProbe {
    [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll")] public static extern bool FreeConsole();
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
}
'@
$window = [BukConsoleProbe]::GetConsoleWindow()
if ($Leaf) {
    [Console]::Error.Write('console-probe-stderr')
    [pscustomobject]@{
        Associated = $window -ne [IntPtr]::Zero
        Visible = [BukConsoleProbe]::IsWindowVisible($window)
        OutputRedirected = [Console]::IsOutputRedirected
        EmptyInput = [Console]::In.ReadToEnd() -eq ''
    } | ConvertTo-Json -Compress
    exit 0
}
$assembly = [Reflection.Assembly]::LoadFrom($Compiler)
$request = [Buk.Compiler.BuildRequestModule]::ofProcess()
$before = $window -ne [IntPtr]::Zero
$visible = [BukConsoleProbe]::IsWindowVisible($window)
if ($Detach -and -not [BukConsoleProbe]::FreeConsole()) { throw 'FreeConsole failed' }
$after = [BukConsoleProbe]::GetConsoleWindow() -ne [IntPtr]::Zero
$start = [Diagnostics.ProcessStartInfo]::new([Environment]::ProcessPath)
$start.WindowStyle = if ($Detach) { [Diagnostics.ProcessWindowStyle]::Hidden } else { [Diagnostics.ProcessWindowStyle]::Normal }
foreach ($argument in @('-NoProfile', '-File', $PSCommandPath, '-Leaf')) { $start.ArgumentList.Add($argument) }
# The isolated parent invokes the same compiled ChildProcess owner, whose type is internal.
$run = $assembly.GetType('Buk.Compiler.ChildProcess', $true).GetMethod('run',
    [Reflection.BindingFlags]'Public,NonPublic,Static')
$captured = $run.Invoke($null, @($request, $start))
$properties = [Reflection.BindingFlags]'Public,NonPublic,Instance'
$childExit = $run.ReturnType.GetProperty('ExitCode', $properties).GetValue($captured)
$childError = $run.ReturnType.GetProperty('StandardError', $properties).GetValue($captured)
$childOutput = $run.ReturnType.GetProperty('StandardOutput', $properties).GetValue($captured)
if ($childExit -ne 0) { throw "actual child failed: $childExit $childError $childOutput" }
[pscustomobject]@{
    ParentAssociated = $before
    ParentVisible = $visible
    ParentOutputRedirected = [Console]::IsOutputRedirected
    Snapshot = $request.ParentHasConsole
    AfterDetach = $after
    ChildCreateNoWindow = $start.CreateNoWindow
    ChildExit = $childExit
    ChildError = $childError
    Child = $childOutput | ConvertFrom-Json
} | ConvertTo-Json -Compress
            """
            )

            let start = ProcessStartInfo("pwsh", WindowStyle = ProcessWindowStyle.Hidden)

            for argument in
                [ "-NoProfile"
                  "-File"
                  script
                  "-Compiler"
                  typeof<BuildRequest>.Assembly.Location ] do
                start.ArgumentList.Add argument

            if detach then
                start.ArgumentList.Add "-Detach"

            use cancellation = new Threading.CancellationTokenSource(TimeSpan.FromSeconds 60.0)
            let parentRequest = BuildRequest.ofProcess ()

            let request =
                { parentRequest with
                    ParentHasConsole = associated
                    Cancellation = cancellation.Token }

            let result =
                if associated then
                    // A hidden console shell supplies a real console before PowerShell starts;
                    // CreateNoWindow=false alone does not establish that fixture precondition.
                    let output = Path.Combine(root, "parent-output.json")
                    let errors = Path.Combine(root, "parent-error.txt")
                    let quote (value: string) = "\"" + value + "\""
                    let pwsh = ChildProcess.resolve parentRequest "pwsh" |> Option.get

                    let arguments =
                        quote pwsh
                        + " -NoProfile -File "
                        + quote script
                        + " -Compiler "
                        + quote typeof<BuildRequest>.Assembly.Location
                        + (if detach then " -Detach" else "")
                        + " > "
                        + quote output
                        + " 2> "
                        + quote errors

                    let shell =
                        ProcessStartInfo(
                            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                            "/d /s /c \"" + arguments + "\"",
                            UseShellExecute = true,
                            WindowStyle = ProcessWindowStyle.Hidden
                        )

                    use child = ChildProcess.start cancellation.Token shell

                    try
                        Assert.True(child.WaitForExit(60000), "the hidden console observer timed out")

                        { CapturedProcess.ExitCode = child.ExitCode
                          StandardOutput = File.ReadAllText output
                          StandardError = File.ReadAllText errors
                          ProcessorTime = None }
                    finally
                        if not child.HasExited then
                            child.Kill true
                else
                    ChildProcess.run request start

            Assert.True(result.ExitCode = 0, result.StandardError + result.StandardOutput)
            Assert.Equal("", result.StandardError)
            File.WriteAllText(Path.Combine(root, "observed.json"), result.StandardOutput)
            use document = System.Text.Json.JsonDocument.Parse result.StandardOutput
            let report = document.RootElement
            Assert.Equal(associated, report.GetProperty("ParentAssociated").GetBoolean())
            Assert.Equal(associated, report.GetProperty("Snapshot").GetBoolean())
            Assert.True(report.GetProperty("ParentOutputRedirected").GetBoolean())
            Assert.Equal(associated && not detach, report.GetProperty("AfterDetach").GetBoolean())
            Assert.Equal(not associated, report.GetProperty("ChildCreateNoWindow").GetBoolean())
            Assert.Equal(0, report.GetProperty("ChildExit").GetInt32())
            Assert.Equal("console-probe-stderr", report.GetProperty("ChildError").GetString())
            let child = report.GetProperty("Child")

            if not detach then
                Assert.Equal(associated, child.GetProperty("Associated").GetBoolean())

            Assert.True(child.GetProperty("OutputRedirected").GetBoolean())
            Assert.True(child.GetProperty("EmptyInput").GetBoolean())

            if not parentRequest.ParentHasConsole then
                Assert.False(report.GetProperty("ParentVisible").GetBoolean())

            if not parentRequest.ParentHasConsole || detach then
                Assert.False(child.GetProperty("Visible").GetBoolean())

        else
            // Non-Windows has no Windows association observation or native-execution claim.
            Assert.False(BuildRequest.ofProcess().ParentHasConsole)

    // PERF-VERIFY-001 R49: only Linux ETXTBSY is a retryable start failure.
    [<Fact>]
    member _.``only a Linux text-file-busy start failure is retried``() =
        let busy = Win32Exception ChildProcess.TextFileBusy
        Assert.True(ChildProcess.textFileBusy false busy)
        Assert.False(ChildProcess.textFileBusy true busy)
        Assert.False(ChildProcess.textFileBusy false (Win32Exception 2))
        Assert.False(ChildProcess.textFileBusy false (IOException "busy"))
        Assert.Equal(8, ChildProcess.StartAttempts)

        // Attempts counted through an injected launch: a persistent ETXTBSY is tried exactly
        // StartAttempts times and then propagates; any other failure, or Windows, once.
        let attempts windows (failure: exn) =
            let mutable count = 0

            let launch (_: ProcessStartInfo) : Process =
                count <- count + 1
                raise failure

            let raised =
                Assert.ThrowsAny<exn>(fun () ->
                    ChildProcess.startWith windows launch Threading.CancellationToken.None (ProcessStartInfo "absent")
                    |> ignore)

            Assert.Same(failure, raised)
            count

        Assert.Equal(ChildProcess.StartAttempts, attempts false (Win32Exception ChildProcess.TextFileBusy))
        Assert.Equal(1, attempts true (Win32Exception ChildProcess.TextFileBusy))
        Assert.Equal(1, attempts false (Win32Exception 2))
        Assert.Equal(1, attempts false (IOException "busy"))

    // The Linux regression: an executable with a live writer fails to start with ETXTBSY (as a
    // just-written output does while a concurrently forked child still holds its descriptor);
    // ChildProcess.start retries until the writer is gone and the program runs.
    [<Fact>]
    member _.``a start retries while the executable is still open for writing``() =
        if not (OperatingSystem.IsWindows()) then
            let program = Path.Combine(Helpers.testArtifactRoot "start-busy", "busy.sh")
            File.WriteAllText(program, "#!/bin/sh\nexit 7\n")

            File.SetUnixFileMode(program, UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)

            let writer =
                new FileStream(program, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)

            let info () =
                ProcessStartInfo(program, UseShellExecute = false)

            let direct =
                Assert.Throws<Win32Exception>(fun () -> Process.Start(info ()) |> ignore)

            Assert.Equal(ChildProcess.TextFileBusy, direct.NativeErrorCode)

            // A dedicated thread, so a busy thread pool cannot outlast the bounded retry.
            let release =
                Threading.Thread(fun () ->
                    Threading.Thread.Sleep 150
                    writer.Dispose())

            release.Start()
            use child = ChildProcess.start Threading.CancellationToken.None (info ())
            child.WaitForExit()
            release.Join()
            Assert.Equal(7, child.ExitCode)
