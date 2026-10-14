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
open System.Security.Cryptography
open System.Text.Json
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

    // Every nested DTO has public immutable getters; transport the owning snapshot directly.
    let portableLink (observation: NativeLinkObservation) = observation

    let captureLink output action =
        Directory.CreateDirectory output |> ignore
        let observations = ResizeArray<NativeLinkObservation>()

        let record (observation: NativeLinkObservation) =
            observations.Add observation

            File.WriteAllText(
                Path.Combine(output, "native-link-" + observation.State + ".json"),
                JsonSerializer.Serialize(portableLink observation, JsonSerializerOptions(WriteIndented = true))
            )

        let result, observerFailures = Service.withNativeLinkObserver output record action

        File.WriteAllText(
            Path.Combine(output, "native-link-evidence.json"),
            JsonSerializer.Serialize(
                observations |> Seq.map portableLink |> Seq.toArray,
                JsonSerializerOptions(WriteIndented = true)
            )
        )

        if not observerFailures.IsEmpty then
            File.WriteAllText(
                Path.Combine(output, "native-observer-errors.log"),
                observerFailures |> List.map string |> String.concat Environment.NewLine
            )

            match result with
            | Ok _ ->
                raise (AggregateException("native link observation failed after a successful build", observerFailures))
            | Error _ -> ()

        result

    /// Reads the single producer's actual order and preserves opaque FFI inputs separately.
    let linkedObservation (path: string) =
        let rows =
            JsonSerializer.Deserialize<NativeLinkObservation array>(File.ReadAllText path)

        rows
        |> Array.rev
        |> Array.find (fun row -> row.State = "completed" || row.State = "receipt-reused")

    /// Captures and later rechecks native evidence; a caller runs the returned check after execution.
    let recordRuntimeInstrumentation (mode: string) (linkEvidence: string) (executable: string) (directory: string) =
        let observation = linkedObservation linkEvidence
        Assert.Contains("|" + mode + "|", observation.CodegenIdentity)
        Assert.NotEmpty observation.Objects

        let hashFile path =
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes path)).ToLowerInvariant()

        let sourceRoot = Helpers.repositoryRoot AppContext.BaseDirectory

        let images () =
            [ Convert
                  .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CompilerBuildIdentity.currentPhysicalImage ())))
                  .ToLowerInvariant()
              hashFile typeof<NativeStartupInfo>.Assembly.Location
              hashFile observation.LinkerPath
              for driver in
                  [ "tests/Buk.Tests/NativeSupport.fs"
                    "tests/Buk.Tests/LinkReceiptTests.fs"
                    "tests/Buk.Tests/RuntimeOracleTests.fs"
                    "tests/Buk.Tests/CorpusTests.fs"
                    "tests/Buk.Tests/BorrowMatrixArtifact.fs"
                    "tests/Buk.Tests/BorrowMatrixToolTests.fs"
                    "tools/borrow-matrix.ps1" ] do
                  hashFile (Path.Combine(sourceRoot, driver)) ]

        let objects () =
            observation.Objects
            |> List.map (fun row -> row.PublishedPath, hashFile row.PublishedPath)

        let nativeInputs () =
            [ for input in observation.NativeInputs do
                  for path in input.Path |> Option.toList do
                      yield path, hashFile path
              for library in observation.SystemLibraries do
                  yield library.Path, hashFile library.Path
              for library in observation.SdkLibraries do
                  for path in library.Path |> Option.toList do
                      yield path, hashFile path
              for payload in observation.RuntimePayloads do
                  yield payload.SourcePath, hashFile payload.SourcePath
                  yield payload.DeployedPath, hashFile payload.DeployedPath ]

        let beforeInputs = nativeInputs ()
        let before = objects ()
        let beforeImages = images ()
        let beforeExecutable = hashFile executable
        let evidenceHash = hashFile linkEvidence
        Assert.Equal(Some beforeExecutable, observation.ExecutableSha256)

        for row in observation.Objects do
            Assert.Equal<string>(row.PublishedSha256, hashFile row.PublishedPath)
            Assert.Equal<string>(row.PublishedSha256, row.LinkedSha256)

        // Each Buk package links as one native partition set (`stem.<partition>.ext`); its
        // support partition carries the instrumentation anchor, its bucket partitions none.
        let bukObjects =
            observation.Objects
            |> List.filter (fun row ->
                not (
                    observation.NativeInputs
                    |> List.exists (fun input -> input.Kind = "object" && input.Path = Some row.PublishedPath)
                ))
            |> List.map _.PublishedPath

        let partitionSet (path: string) =
            let stem = Path.GetFileNameWithoutExtension path
            let dot = stem.LastIndexOf '.'

            if dot > 0 && (NativeObjects.partitionIndex (stem.Substring(dot + 1))).IsSome then
                Path.Combine(Path.GetDirectoryName path, stem.Substring(0, dot)), stem.Substring(dot + 1)
            else
                path, "support"

        for set, members in bukObjects |> List.groupBy (partitionSet >> fst) do
            let nonEmpty = members |> List.exists (fun path -> FileInfo(path).Length > 0L)

            if nonEmpty then
                Assert.True(
                    members
                    |> List.exists (fun path ->
                        snd (partitionSet path) = "support"
                        && Encoding.ASCII
                            .GetString(File.ReadAllBytes path)
                            .Contains(RuntimeInstrumentation.anchor mode, StringComparison.Ordinal)),
                    "Buk partition set lacks captured instrumentation anchor: " + set
                )

        for input in observation.NativeInputs do
            match input.Path with
            | Some path -> Assert.Equal(Some(hashFile path), input.CurrentSha256)
            | None -> ()

        for library in observation.SystemLibraries do
            Assert.Equal<string>(library.RecordedSha256, library.CurrentSha256)
            Assert.Equal<string>(library.CurrentSha256, hashFile library.Path)

        for occurrence, library in observation.SdkLibraries |> List.indexed do
            Assert.Equal(occurrence, library.Occurrence)

            match library.Path with
            | Some path ->
                Assert.Equal(library.RecordedSha256, library.CurrentSha256)
                Assert.Equal(Some(hashFile path), library.CurrentSha256)
            | None -> ()

        for payload in observation.RuntimePayloads do
            Assert.Equal<string>(payload.RecordedSha256, payload.SourceSha256)
            Assert.Equal<string>(payload.RecordedSha256, hashFile payload.SourcePath)
            Assert.Equal<string>(payload.RecordedSha256, hashFile payload.DeployedPath)

            if observation.State = "receipt-reused" then
                Assert.Equal(Some payload.RecordedSha256, payload.DeployedSha256)

        let save boundary currentInputs currentObjects currentImages currentExecutable =
            File.WriteAllText(
                Path.Combine(directory, "runtime-instrumentation-" + boundary + ".json"),
                JsonSerializer.Serialize(
                    {| instrumentation = mode
                       codegenIdentity = observation.CodegenIdentity
                       linkEvidenceSha256 = evidenceHash
                       nativeFiles = currentInputs
                       objects = currentObjects
                       physicalImages = currentImages
                       executableSha256 = currentExecutable
                       nativeLink = portableLink observation |},
                    JsonSerializerOptions(WriteIndented = true)
                )
            )

        save "before" beforeInputs before beforeImages beforeExecutable

        fun () ->
            let afterInputs = nativeInputs ()
            let after = objects ()
            let afterImages = images ()
            let afterExecutable = hashFile executable
            save "after" afterInputs after afterImages afterExecutable
            Assert.True((beforeInputs = afterInputs), "native SDK/FFI/payload files changed during execution")
            Assert.Equal<string>(evidenceHash, hashFile linkEvidence)
            Assert.True((before = after), "native object bytes changed during execution")

            Assert.True(
                (beforeImages = afterImages),
                "native physical compiler/test/driver bytes changed during execution"
            )

            Assert.Equal<string>(beforeExecutable, afterExecutable)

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
        let objectPaths = NativeObjects.write objectPath objects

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
