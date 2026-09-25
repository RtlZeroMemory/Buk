// What this file is:
// NativeBuild.
// What it does:
// Native build, package, archive and opt-in nested timing of that path.
// Why and how:
// Uses one build implementation, deterministic package ordering and existing staging/process cleanup behavior.
// A root that fails to bind without authority it requested reports PRJ032 instead of the cascade.
// Child processes (linker, measured executable) drain both output pipes concurrently through ChildProcess.
// Measurement reuses CompilationWork's QueryExecutor so package, render and link costs are not confused with session queryBaseline.
// buk.lock is written only by `resolve` and the build-routed `build` and `package`; the `--locked` modes verify it and measurement ignores it, never rewriting it.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Json
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax


module internal NativeBuild =
    open CompilationHost
    open SourceFreeDependencies
    open SourceFreeCompilationHost
    open PackageCompilation
    open NumericPolicyService

    let private loaderProfile profile =
        Abi.loaderProfile profile |> Result.mapError InfrastructureFailure

    let private hardwareIdentity () =
        let processor = Environment.GetEnvironmentVariable "PROCESSOR_IDENTIFIER"

        let processor =
            if String.IsNullOrWhiteSpace processor then
                "unknown"
            else
                processor

        let architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
        $"{Environment.OSVersion.VersionString};arch={architecture};processor={processor}"

    // libraries is the library compilation memo: production routes pass the process-wide
    // LibraryCompilationMemo.shared; an isolated memo changes reuse, never the build result.
    let private buildRootMeasured
        libraries
        (session: Result<CompilerSession * string, CompilerFailure>)
        refreshLock
        outputDirectory
        measure
        =
        session
        |> Result.bind (fun (session, linker) ->
            try
                if refreshLock && Loader.verifyLock session.Snapshot |> Result.isError then
                    Loader.writeLock session.Snapshot |> ignore

                let outputRoot = Path.GetFullPath outputDirectory

                let staging =
                    Path.Combine(Path.GetTempPath(), "buk-build-" + Guid.NewGuid().ToString("N"))

                Directory.CreateDirectory staging |> ignore

                use stagingCleanup =
                    { new IDisposable with
                        member _.Dispose() =
                            try
                                Directory.Delete(staging, true)
                            with _ ->
                                () }

                let work =
                    compilationWorkMeasured session.Cancellation session.Queries.Limits measure

                let compiled, loadDirectDependencies, compileDependency =
                    libraryCompiler libraries work session.Snapshot staging

                let compiledDependencies =
                    work.Queries.Measure(
                        "compile-dependencies",
                        fun () ->
                            session.Snapshot.Dependencies
                            |> List.fold
                                (fun state (_, dependency) ->
                                    state
                                    |> Result.bind (fun () -> compileDependency dependency |> Result.map ignore))
                                (Ok())
                    )

                compiledDependencies
                |> Result.bind (fun () -> loadDirectDependencies session.Snapshot.Dependencies)
                |> Result.bind (sourceFreeImports work session.Snapshot session.Snapshot)
                |> Result.bind (fun imports ->
                    querySourceFree work (fun () ->
                        work.Queries.Measure(
                            "compile-consumer",
                            fun () ->
                                compileSourceFreeModules
                                    work
                                    session.Snapshot.Manifest.Name
                                    (FfiBindgen.authenticate session.Snapshot)
                                    (FfiBindgen.authenticateTrusted session.Snapshot)
                                    (FfiBindgen.authenticateCanonicalStd session.Snapshot)
                                    session.Snapshot.Profile
                                    (ToolchainObservation.create session.Snapshot.ToolchainIdentity)
                                    true
                                    None
                                    session.Snapshot.Target
                                    session.Snapshot.Sources
                                    imports
                        ))
                    |> Result.mapError (
                        sourceFreeFailure
                        >> function
                            | UserDiagnostics diagnostics ->
                                UserDiagnostics(
                                    FfiBindgen.explainMissingAuthority session.Snapshot session.Snapshot diagnostics
                                )
                            | failure -> failure
                    )
                    |> Result.bind (fun compilation ->
                        let dependencyObjects =
                            compiled.Values
                            |> Seq.map _.ObjectPath
                            |> Seq.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                            |> Seq.toList

                        Directory.CreateDirectory outputRoot |> ignore
                        let stem = session.Snapshot.Manifest.Name

                        let objectPath =
                            Path.Combine(outputRoot, stem + (if OperatingSystem.IsWindows() then ".obj" else ".o"))

                        let executablePath =
                            Path.Combine(outputRoot, stem + (if OperatingSystem.IsWindows() then ".exe" else ""))

                        File.WriteAllBytes(objectPath, compilation.Artifact.ObjectBytes)

                        let publishedObjects =
                            dependencyObjects
                            |> List.map (fun source ->
                                let target = Path.Combine(outputRoot, Path.GetFileName source)
                                File.Copy(source, target, true)

                                File.Copy(
                                    Path.ChangeExtension(source, ".bki"),
                                    Path.ChangeExtension(target, ".bki"),
                                    true
                                )

                                target)

                        let linked =
                            resolveNativePlan session.Snapshot
                            |> Result.mapError InfrastructureFailure
                            |> Result.bind (fun (nativeInputs, nativeOrder, runtime) ->
                                work.Queries.Measure(
                                    "link-plan",
                                    fun () ->
                                        CompilationHost.createLinkPlanManyWithNativeAccounted
                                            (Some work.Queries)
                                            session.Snapshot.Target
                                            linker
                                            (objectPath :: publishedObjects)
                                            executablePath
                                            nativeInputs
                                            nativeOrder
                                            runtime
                                        |> Result.mapError InfrastructureFailure
                                ))
                            |> Result.bind (fun plan ->
                                work.Queries.Measure(
                                    "link-verify",
                                    fun () ->
                                        CompilationHost.verifyLinkPlanForToolchain
                                            session.Snapshot.ToolchainIdentity
                                            plan
                                        |> Result.mapError InfrastructureFailure
                                ))
                            |> Result.bind (fun verifiedPlan ->
                                let plan = LinkPlan.value verifiedPlan
                                let start = ProcessStartInfo(plan.LinkerPath)

                                for argument in plan.Arguments do
                                    start.ArgumentList.Add argument

                                work.Queries.Measure(
                                    "link-execute",
                                    fun () ->
                                        let linked = ChildProcess.run start

                                        if linked.ExitCode <> 0 then
                                            Error(
                                                InfrastructureFailure
                                                    $"LNK006 linker failed ({linked.ExitCode}): {linked.StandardOutput}{linked.StandardError}"
                                            )
                                        else
                                            Ok()
                                )
                                |> Result.map (fun () ->
                                    for payload in plan.Runtime.Payloads do
                                        let destination = Path.GetFullPath(payload.Destination, outputRoot)
                                        let directory = Path.GetDirectoryName destination

                                        if not (String.IsNullOrEmpty directory) then
                                            Directory.CreateDirectory directory |> ignore

                                        File.Copy(payload.SourcePath, destination, true)

                                    let hirText =
                                        work.Queries.Measure("render-hir", fun () -> Hir.dump compilation.Hir)

                                    let mirText =
                                        work.Queries.Measure("render-mir", fun () -> Pipeline.dump compilation.Mir)

                                    { ExecutablePath = executablePath
                                      ObjectPath = objectPath
                                      Bound = compilation.ProjectionBound
                                      HirText = hirText
                                      MirText = mirText
                                      RawLlvmText = compilation.Artifact.RawLlvmText
                                      LlvmText = compilation.Artifact.LlvmText
                                      CodegenIdentity = compilation.Artifact.CodegenIdentity },
                                    work.Queries))

                        linked))
            with problem ->
                Error(InfrastructureFailure $"CMP001 {problem}"))

    // Root failures leave the build in the root package's member-file coordinates.
    let buildWithSessionMeasured libraries session refreshLock outputDirectory measure =
        buildRootMeasured libraries session refreshLock outputDirectory measure
        |> Result.mapError (fun failure ->
            match session with
            | Ok(root: CompilerSession, _) -> CompilerFailure.localize root.Snapshot.Sources failure
            | Error _ -> failure)

    let buildWithSession (session: Result<CompilerSession * string, CompilerFailure>) refreshLock outputDirectory =
        buildWithSessionMeasured LibraryCompilationMemo.shared session refreshLock outputDirectory false
        |> Result.map fst

    let buildWithOptimization profile manifestPath outputDirectory =
        loaderProfile profile
        |> Result.bind (fun selected ->
            buildWithSession
                (createSessionWithLoaderProfile
                    System.Threading.CancellationToken.None
                    QueryLimits.defaults
                    manifestPath
                    selected)
                true
                outputDirectory)

    let build manifestPath outputDirectory =
        buildWithOptimization "baseline" manifestPath outputDirectory

    let resolvePackagesWithOptimization profile manifestPath =
        loaderProfile profile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile
                System.Threading.CancellationToken.None
                QueryLimits.defaults
                manifestPath
                selected)
        |> Result.map (fun (session, _) -> Loader.writeLock session.Snapshot)

    let resolvePackages manifestPath =
        resolvePackagesWithOptimization "baseline" manifestPath

    // The one locked-mode owner: the session whose lock equals the resolved graph byte for
    // byte (PRJ023 missing, PRJ024 stale). Nothing is written, so a stale lock is reported,
    // never repaired; `resolve --locked` stops here and `build --locked` builds the session.
    let private lockedSession profile manifestPath =
        loaderProfile profile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile
                System.Threading.CancellationToken.None
                QueryLimits.defaults
                manifestPath
                selected)
        |> Result.bind (fun ((session, _) as resolved) ->
            Loader.verifyLock session.Snapshot
            |> Result.map (fun path -> resolved, path)
            |> Result.mapError (List.map (projectDiagnostic Project) >> UserDiagnostics))

    let verifyLockWithOptimization profile manifestPath =
        lockedSession profile manifestPath |> Result.map snd

    let verifyLock manifestPath =
        verifyLockWithOptimization "baseline" manifestPath

    let buildLockedWithOptimization profile manifestPath outputDirectory =
        lockedSession profile manifestPath
        |> Result.bind (fun (resolved, _) -> buildWithSession (Ok resolved) false outputDirectory)

    let buildLocked manifestPath outputDirectory =
        buildLockedWithOptimization "baseline" manifestPath outputDirectory

    let packageWithOptimization profile manifestPath archivePath =
        loaderProfile profile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile
                System.Threading.CancellationToken.None
                QueryLimits.defaults
                manifestPath
                selected)
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Manifest.Kind <> "executable" then
                Error(InfrastructureFailure "PKG001 only executable products can be packaged")
            else
                let staging =
                    Path.Combine(Path.GetTempPath(), "buk-package-" + Guid.NewGuid().ToString("N"))

                try
                    try
                        buildWithSession (Ok resolved) true staging
                        |> Result.bind (fun artifact ->
                            let output = Path.GetFullPath archivePath
                            let directory = Path.GetDirectoryName output

                            if not (String.IsNullOrEmpty directory) then
                                Directory.CreateDirectory directory |> ignore

                            let temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp"

                            try
                                let writeArchive () =
                                    use stream =
                                        new FileStream(
                                            temporary,
                                            FileMode.CreateNew,
                                            FileAccess.Write,
                                            FileShare.None,
                                            4096,
                                            FileOptions.WriteThrough
                                        )

                                    do
                                        use archive = new ZipArchive(stream, ZipArchiveMode.Create, true)
                                        let timestamp = DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero)

                                        let entry executable (name: string) =
                                            let entry =
                                                archive.CreateEntry(name.Replace('\\', '/'), CompressionLevel.Optimal)

                                            entry.LastWriteTime <- timestamp

                                            entry.ExternalAttributes <-
                                                (if executable then 0o100755 else 0o100644) <<< 16

                                            entry

                                        let addContent executable name (content: ReadOnlyMemory<byte>) =
                                            use destination = (entry executable name).Open()
                                            destination.Write(content.Span)

                                        let addFile executable name path =
                                            use destination = (entry executable name).Open()
                                            use source = File.OpenRead path
                                            source.CopyTo destination

                                        addContent false "buk.toml" session.Snapshot.ManifestContent

                                        addContent
                                            false
                                            "buk.lock"
                                            (ReadOnlyMemory<byte>(Loader.lockBytes session.Snapshot))

                                        Directory.GetFiles(staging, "*", SearchOption.AllDirectories)
                                        |> Array.filter (fun path ->
                                            let extension = Path.GetExtension path
                                            extension <> ".obj" && extension <> ".o" && extension <> ".bki")
                                        |> Array.sortWith (fun left right ->
                                            StringComparer.Ordinal.Compare(left, right))
                                        |> Array.iter (fun path ->
                                            addFile
                                                (Path.GetFullPath path = Path.GetFullPath artifact.ExecutablePath)
                                                ("bin/" + Path.GetRelativePath(staging, path))
                                                path)

                                    stream.Flush(true)

                                writeArchive ()
                                File.Move(temporary, output, true)
                                Ok output
                            finally
                                if File.Exists temporary then
                                    File.Delete temporary)
                    with problem ->
                        Error(InfrastructureFailure $"PKG002 {problem.Message}")
                finally
                    if Directory.Exists staging then
                        Directory.Delete(staging, true))

    let package manifestPath archivePath =
        packageWithOptimization "baseline" manifestPath archivePath

    let measureNativeWithOptimization (profile: string) manifestPath outputDirectory jsonPath =
        let mutable profileName = "invalid"
        let proc = Process.GetCurrentProcess()
        proc.Refresh()
        let cpuStarted = proc.TotalProcessorTime
        let allocatedStarted = GC.GetTotalAllocatedBytes true
        let wall = Stopwatch.StartNew()
        let load = Stopwatch.StartNew()

        let session =
            loaderProfile profile
            |> Result.bind (fun selected ->
                profileName <- if selected = "release" then "baseline" else selected

                createSessionWithLoaderProfileMeasured
                    System.Threading.CancellationToken.None
                    QueryLimits.defaults
                    manifestPath
                    selected
                    true)

        let loadMilliseconds = load.Elapsed.TotalMilliseconds
        let mutable observedObjectBytes = 0L
        let mutable observedExecutableBytes = 0L
        let mutable observedRawLlvmChars = 0
        let mutable observedLlvmChars = 0
        let mutable observedExitCode: int option = None
        let mutable correctnessIdentity = "not-executed-by-compiler-measurement"
        let mutable observedRuntimeWallMilliseconds: float option = None
        let mutable observedRuntimeProcessCpuMilliseconds: float option = None

        let write outcome failure codegenIdentity (queries: QueryExecutor option) =
            wall.Stop()
            proc.Refresh()

            let phases, records, counters =
                match queries with
                | Some executor ->
                    executor.PhaseRecords() |> List.map measurePhase |> List.toArray,
                    executor.Records() |> List.map measureQuery |> List.toArray,
                    measureCounters (executor.Counters())
                | None -> [||], [||], [||]

            writeMeasureSample
                jsonPath
                { SchemaVersion = "buk.measure.v1"
                  Mode = "native"
                  Manifest = Path.GetFullPath manifestPath
                  Profile = profileName
                  CodegenIdentity = codegenIdentity
                  CorrectnessIdentity = correctnessIdentity
                  ExecutionExitCode = observedExitCode
                  MeasuredObjectBytes = observedObjectBytes
                  MeasuredExecutableBytes = observedExecutableBytes
                  MeasuredRawLlvmChars = observedRawLlvmChars
                  MeasuredLlvmChars = observedLlvmChars
                  MeasuredAssemblyBytes = 0L
                  WarmupCount = 0
                  RepetitionCount = 1
                  NoisePolicy = "single cold compiler invocation followed by one fresh runtime execution"
                  HardwareIdentity = hardwareIdentity ()
                  Outcome = outcome
                  Failure = failure
                  WallMilliseconds = wall.Elapsed.TotalMilliseconds
                  LoadMilliseconds = loadMilliseconds
                  ProcessCpuMilliseconds = (proc.TotalProcessorTime - cpuStarted).TotalMilliseconds
                  RuntimeWallMilliseconds = observedRuntimeWallMilliseconds
                  RuntimeProcessCpuMilliseconds = observedRuntimeProcessCpuMilliseconds
                  PeakWorkingSetBytes = proc.PeakWorkingSet64
                  GcAllocatedBytes = GC.GetTotalAllocatedBytes true - allocatedStarted
                  GcAllocatedBytesLimitation = "Managed allocations only; LLVM and linker native memory are excluded."
                  MeasurementEnabled = true
                  Phases = phases
                  Queries = records
                  Counters = counters }

        match session with
        | Error failure ->
            write "error" (compilerFailureText failure) "" None
            Error failure
        | Ok resolved ->
            // A measurement never writes the lock: measured manifests are often tracked fixtures.
            match buildWithSessionMeasured LibraryCompilationMemo.shared (Ok resolved) false outputDirectory true with
            | Ok(artifact, queries) ->
                let evidenceDirectory = Path.GetDirectoryName(Path.GetFullPath jsonPath)

                let evidenceStem =
                    Path.Combine(evidenceDirectory, Path.GetFileNameWithoutExtension jsonPath)

                Directory.CreateDirectory evidenceDirectory |> ignore
                File.WriteAllText(evidenceStem + ".raw.ll", artifact.RawLlvmText)
                File.WriteAllText(evidenceStem + ".optimized.ll", artifact.LlvmText)
                observedObjectBytes <- FileInfo(artifact.ObjectPath).Length
                observedExecutableBytes <- FileInfo(artifact.ExecutablePath).Length
                observedRawLlvmChars <- artifact.RawLlvmText.Length
                observedLlvmChars <- artifact.LlvmText.Length

                let start =
                    ProcessStartInfo(
                        artifact.ExecutablePath,
                        WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath manifestPath)
                    )

                let runtimeWall = Stopwatch.StartNew()
                let child = ChildProcess.run start
                runtimeWall.Stop()
                observedExitCode <- Some child.ExitCode
                observedRuntimeWallMilliseconds <- Some runtimeWall.Elapsed.TotalMilliseconds
                observedRuntimeProcessCpuMilliseconds <- child.ProcessorTime |> Option.map _.TotalMilliseconds
                correctnessIdentity <- $"exit:{child.ExitCode}"
                write "ok" "" artifact.CodegenIdentity (Some queries)
                Ok artifact.ExecutablePath
            | Error failure ->
                write "error" (compilerFailureText failure) "" None
                Error failure

    let measureNative manifestPath outputDirectory jsonPath =
        measureNativeWithOptimization "baseline" manifestPath outputDirectory jsonPath
