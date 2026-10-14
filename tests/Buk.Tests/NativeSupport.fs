// What this file is:
// NativeSupport owns published-consumer linking, Windows native probe compilation and
// launching a native executable without a standard-input handle.
// What it does:
// Links a Buk object with extra native objects, compiles clang/llvm-lib probes, starts a
// child whose standard input is closed (POSIX `<&-`, Windows a NULL handle), and runs one
// through the host shell with a single redirection (write-only or directory stdin).
// Why and how:
// Native execution tests share this host-side machinery; keeping it out of any one
// test class lets those classes run as separate xUnit collections without copying
// linker argument construction into each domain file.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text
open System.Security.Cryptography
open System.Text.Json
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Xunit

// Win32 STARTUPINFOW and PROCESS_INFORMATION, for starting a child with NULL
// standard handles; .NET Process always supplies inherited handles instead.
[<Struct; StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)>]
type internal NativeStartupInfo =
    val mutable Size: int
    val mutable Reserved: nativeint
    val mutable Desktop: nativeint
    val mutable Title: nativeint
    val mutable X: int
    val mutable Y: int
    val mutable Width: int
    val mutable Height: int
    val mutable CharacterWidth: int
    val mutable CharacterHeight: int
    val mutable FillAttribute: int
    val mutable Flags: int
    val mutable ShowWindow: int16
    val mutable ReservedCount: int16
    val mutable ReservedBytes: nativeint
    val mutable StandardInput: nativeint
    val mutable StandardOutput: nativeint
    val mutable StandardError: nativeint

[<Struct; StructLayout(LayoutKind.Sequential)>]
type internal NativeProcessInformation =
    val mutable Process: nativeint
    val mutable Thread: nativeint
    val mutable ProcessId: int
    val mutable ThreadId: int

module internal NativeProcessApi =
    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)>]
    extern bool CreateProcessW(
        string applicationName,
        StringBuilder commandLine,
        nativeint processAttributes,
        nativeint threadAttributes,
        bool inheritHandles,
        uint32 creationFlags,
        nativeint environment,
        string currentDirectory,
        NativeStartupInfo& startupInfo,
        NativeProcessInformation& processInformation
    )

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern uint32 WaitForSingleObject(nativeint handle, uint32 milliseconds)

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool GetExitCodeProcess(nativeint handle, uint32& exitCode)

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool CloseHandle(nativeint handle)

module internal NativeSupport =
    // Corpus and matrix select one immutable suite request before parallel compilation.
    // Other native fixtures choose their own policy and do not share a mutable setting.
    let private suiteOracleRequest =
        lazy
            (BuildRequest.ofProcess ()
             |> BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1")

    let oracleRequest () = suiteOracleRequest.Value

    let hasRuntimeOracleViolation (stderr: string) =
        stderr.Replace("\r\n", "\n").Split('\n')
        |> Array.exists (fun line -> line = RuntimeInstrumentation.violationMarker)

    /// Captures actual emitted mode and ordered object bytes before a corpus/matrix launch.
    /// A native source-free object without this mode is failed evidence, never silent reuse.
    let recordRuntimeInstrumentation
        (mode: string)
        (objectPaths: string list)
        (executable: string)
        (directory: string)
        =
        let anchor = RuntimeInstrumentation.anchor mode

        let hash bytes =
            Convert.ToHexString(SHA256.HashData(bytes: byte array)).ToLowerInvariant()

        let objects =
            objectPaths
            |> List.map (fun path ->
                let bytes = File.ReadAllBytes path

                Assert.True(
                    bytes.Length = 0
                    || Encoding.ASCII.GetString(bytes).Contains(anchor, StringComparison.Ordinal),
                    $"native object {path} lacks {mode} anchor"
                )

                {| path = path; sha256 = hash bytes |})

        let evidence =
            {| instrumentation = mode
               objects = objects
               executable = executable
               executableSha256 = hash (File.ReadAllBytes executable) |}

        File.WriteAllText(
            Path.Combine(directory, "runtime-instrumentation.json"),
            JsonSerializer.Serialize(evidence, JsonSerializerOptions(WriteIndented = true))
        )

    // Runs an argument-free executable through the host shell with one redirection
    // (cmd.exe on Windows, /bin/sh elsewhere) in `directory`; returns its exit code.
    let runWithShellRedirection (executable: string) (redirection: string) (directory: string) =
        let start =
            if OperatingSystem.IsWindows() then
                ProcessStartInfo(
                    "cmd.exe",
                    $"/d /c \"\"{executable}\" {redirection}\"",
                    UseShellExecute = false,
                    WorkingDirectory = directory
                )
            else
                let start =
                    ProcessStartInfo("/bin/sh", UseShellExecute = false, WorkingDirectory = directory)

                [ "-c"; $"exec \"$0\" {redirection}"; executable ]
                |> List.iter start.ArgumentList.Add

                start

        use child = Process.Start start

        if not (child.WaitForExit(TimeSpan.FromMinutes 2.0)) then
            child.Kill true
            failwith $"{executable} did not exit within two minutes with {redirection}"

        child.ExitCode

    // Runs an argument-free executable with its standard input closed and returns
    // its exit code; its output handles are closed too.
    let runWithClosedStandardInput (executable: string) =
        if OperatingSystem.IsWindows() then
            let useStandardHandles = 0x100
            let infinite = 0xFFFFFFFFu
            let mutable startup = NativeStartupInfo()
            startup.Size <- Marshal.SizeOf<NativeStartupInfo>()
            startup.Flags <- useStandardHandles
            let mutable information = NativeProcessInformation()
            let commandLine = StringBuilder("\"" + executable + "\"")

            let created =
                NativeProcessApi.CreateProcessW(
                    executable,
                    commandLine,
                    0n,
                    0n,
                    false,
                    0u,
                    0n,
                    null,
                    &startup,
                    &information
                )

            Assert.True(created, $"CreateProcessW failed: {Marshal.GetLastWin32Error()}")

            try
                NativeProcessApi.WaitForSingleObject(information.Process, infinite) |> ignore
                let mutable exitCode = 0u
                Assert.True(NativeProcessApi.GetExitCodeProcess(information.Process, &exitCode))
                int exitCode
            finally
                NativeProcessApi.CloseHandle information.Thread |> ignore
                NativeProcessApi.CloseHandle information.Process |> ignore
        else
            let start = ProcessStartInfo("/bin/sh", UseShellExecute = false)
            [ "-c"; "exec \"$0\" <&-"; executable ] |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            child.WaitForExit()
            child.ExitCode

    let linkPublishedConsumer (artifact: BuildArtifact) (objectBytes: byte array) additionalObjects directory =
        Directory.CreateDirectory directory |> ignore
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(directory, "consumer" + extension)
        File.WriteAllBytes(objectPath, objectBytes)

        let dependencyObjects =
            Directory.GetFiles(Path.GetDirectoryName artifact.ObjectPath, "*" + extension)
            |> Array.filter (fun path -> Path.GetFullPath path <> Path.GetFullPath artifact.ObjectPath)
            |> Array.toList

        Assert.True(File.Exists artifact.ObjectPath)
        Assert.NotEmpty dependencyObjects
        let executable = Path.Combine(directory, "consumer.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                (Target.admittedHost () |> Helpers.get)
                (Helpers.nativeLinker ())
                (objectPath :: dependencyObjects @ additionalObjects)
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        let start =
            ProcessStartInfo(
                plan.LinkerPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        plan.Arguments |> List.iter start.ArgumentList.Add
        use link = Process.Start start
        let output = link.StandardOutput.ReadToEnd()
        let error = link.StandardError.ReadToEnd()
        link.WaitForExit()
        Assert.True(link.ExitCode = 0, output + error)
        executable

    let compileWindowsProbe triple directory (native: string) =
        let nativePath = Path.Combine(directory, "probe.c")
        let nativeObject = Path.Combine(directory, "probe.obj")
        File.WriteAllText(nativePath, native)

        let hash path =
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes path)).ToLowerInvariant()

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath "clang.exe",
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"--target={triple}"; "-c"; nativePath; "-o"; nativeObject ]
        |> List.iter start.ArgumentList.Add

        let compilerIdentity = hash start.FileName
        use compiler = Process.Start start
        let errors = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        let compilerIdentityAfter = hash start.FileName

        File.WriteAllText(
            Path.Combine(directory, "native-c-command.json"),
            JsonSerializer.Serialize(
                {| tool = start.FileName
                   toolSha256Before = compilerIdentity
                   toolSha256After = compilerIdentityAfter
                   arguments = Seq.toList start.ArgumentList
                   exitCode = compiler.ExitCode
                   stderr = errors
                   objectSha256 =
                    if File.Exists nativeObject then
                        Some(hash nativeObject)
                    else
                        None |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

        Assert.Equal(compilerIdentity, compilerIdentityAfter)
        Assert.True(compiler.ExitCode = 0, errors)
        let nativeArchive = Path.Combine(directory, "probe.lib")

        let archiveStart =
            ProcessStartInfo(
                Helpers.executableOnPath "llvm-lib.exe",
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"/out:{nativeArchive}"; nativeObject ]
        |> List.iter archiveStart.ArgumentList.Add

        let archiveIdentity = hash archiveStart.FileName
        use archiver = Process.Start archiveStart
        let archiveError = archiver.StandardError.ReadToEnd()
        archiver.WaitForExit()
        let archiveIdentityAfter = hash archiveStart.FileName

        File.WriteAllText(
            Path.Combine(directory, "native-archive-command.json"),
            JsonSerializer.Serialize(
                {| tool = archiveStart.FileName
                   toolSha256Before = archiveIdentity
                   toolSha256After = archiveIdentityAfter
                   arguments = Seq.toList archiveStart.ArgumentList
                   exitCode = archiver.ExitCode
                   stderr = archiveError
                   archiveSha256 =
                    if File.Exists nativeArchive then
                        Some(hash nativeArchive)
                    else
                        None |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

        Assert.Equal(archiveIdentity, archiveIdentityAfter)
        Assert.True(archiver.ExitCode = 0, archiveError)
        nativeObject, nativeArchive
