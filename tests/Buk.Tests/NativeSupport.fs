// What this file is:
// NativeSupport owns COFF symbol inspection, published-consumer linking, Windows native probe compilation and
// launching a native executable without a standard-input handle.
// What it does:
// Inspects emitted symbols, links a Buk object with extra native objects, compiles clang/llvm-lib probes, starts a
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
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Xunit

type internal NativeCoffSymbol = { Name: string; Section: int16 }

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
    /// One COFF symbol-table reader for emitted images; auxiliary records are not symbols.
    let coffSymbolTable (bytes: byte array) =
        let pointer = BitConverter.ToInt32(bytes, 8)
        let count = BitConverter.ToInt32(bytes, 12)
        let strings = pointer + count * 18
        let symbols = ResizeArray<NativeCoffSymbol>()
        let mutable index = 0

        while index < count do
            let offset = pointer + index * 18

            let name =
                if BitConverter.ToInt32(bytes, offset) = 0 then
                    let start = strings + BitConverter.ToInt32(bytes, offset + 4)
                    let finish = Array.IndexOf(bytes, 0uy, start)
                    Encoding.UTF8.GetString(bytes, start, finish - start)
                else
                    Encoding.UTF8.GetString(bytes, offset, 8).TrimEnd(char 0)

            symbols.Add
                { Name = name
                  Section = BitConverter.ToInt16(bytes, offset + 12) }

            index <- index + 1 + int bytes[offset + 17]

        List.ofSeq symbols

    let coffSymbols path =
        File.ReadAllBytes path |> coffSymbolTable |> List.map _.Name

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

    // Synthetic payloads for memo/store tests, which do not execute native code.
    let syntheticObjects bytes =
        [ "support"; "bucket-000" ]
        |> List.map (fun key ->
            let image = ImmutableBytes.ofArray bytes

            { PartitionKey = key
              CodegenIdentity = ContentHash.ofString (key + ":" + ContentHash.value (ContentHash.ofBytes bytes))
              ImageIdentity = NativeObjects.imageIdentity image
              Image = image
              CleanupWork = [] })
        |> NativeObjects.createSet
        |> Helpers.get

    let writeObjects (objectPath: string) objects =
        NativeObjects.entries objects
        |> List.map (fun object ->
            let path =
                Path.Combine(
                    Path.GetDirectoryName objectPath,
                    Path.GetFileNameWithoutExtension objectPath
                    + "."
                    + object.PartitionKey
                    + Path.GetExtension objectPath
                )

            use stream = File.Create path
            stream.Write(object.Image.AsSpan())
            path)

    let packageObjects (directory: string) (package: string) (extension: string) =
        let prefix = package + "."

        let objects =
            Directory.GetFiles(directory, prefix + "*" + extension)
            |> Array.choose (fun path ->
                let stem = Path.GetFileNameWithoutExtension path
                let key = stem.Substring prefix.Length
                NativeObjects.partitionIndex key |> Option.map (fun index -> index, path))
            |> Array.sortBy fst
            |> Array.map snd
            |> Array.toList

        Assert.NotEmpty objects
        objects

    let objectIdentity paths =
        paths
        |> List.map (fun path ->
            use stream = File.OpenRead path
            ContentHash.ofStream stream)
        |> StructuralFingerprint.ofValue

    let assertObjects expected actual =
        let expected = NativeObjects.entries expected
        let actual = NativeObjects.entries actual
        Assert.Equal<string list>(expected |> List.map _.PartitionKey, actual |> List.map _.PartitionKey)

        List.iter2 (fun left right -> Assert.Equal<byte>(left.Image.ToArray(), right.Image.ToArray())) expected actual

    let linkPublishedConsumer (artifact: BuildArtifact) (objects: NativeObjectSet) additionalObjects directory =
        Directory.CreateDirectory directory |> ignore
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(directory, "consumer" + extension)
        let objectPaths = writeObjects objectPath objects

        let dependencyObjects =
            Directory.GetFiles(Path.GetDirectoryName artifact.ObjectPaths.Head, "*" + extension)
            |> Array.filter (fun path ->
                artifact.ObjectPaths
                |> List.forall (fun root -> Path.GetFullPath path <> Path.GetFullPath root))
            |> Array.toList

        Assert.All(artifact.ObjectPaths, fun path -> Assert.True(File.Exists path))
        Assert.NotEmpty dependencyObjects
        let executable = Path.Combine(directory, "consumer.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                (Target.admittedHost () |> Helpers.get)
                (Helpers.nativeLinker ())
                (objectPaths @ dependencyObjects @ additionalObjects)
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

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath "clang.exe",
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"--target={triple}"; "-c"; nativePath; "-o"; nativeObject ]
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let errors = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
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

        use archiver = Process.Start archiveStart
        let archiveError = archiver.StandardError.ReadToEnd()
        archiver.WaitForExit()
        Assert.True(archiver.ExitCode = 0, archiveError)
        nativeObject, nativeArchive
