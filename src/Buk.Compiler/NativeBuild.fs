// What this file is:
// NativeBuild.
// What it does:
// Native build, package, archive and opt-in nested timing of that path.
// Why and how:
// Uses one build implementation, deterministic package ordering and existing staging/process cleanup behavior.
// Authenticated unchanged-root reuse requires full immutable import-content identity and replays
// completed preparation/physical work; authority brackets and linking remain ordinary, and semantic inspections share a captured lazy compilation.
// BuildOptions.Inspect asks for both LLVM texts up front: the build's one emission renders them (on an
// executable-store hit the captured inspection compile is that emission); without it no text is rendered.
// Published objects, interfaces and runtime payloads are written only when their bytes change (length,
// then SHA-256 of the existing file); the link itself always runs.
// A root that fails to bind without authority it requested reports PRJ032 instead of the cascade.
// Child processes (linker, measured executable) drain both output pipes concurrently through ChildProcess
// and receive exactly the request's environment. Each entry has a request-taking `...For` form (Program,
// the compile host); the plain forms run as this process's request (BuildRequest.ofProcess).
// Measurement reuses CompilationWork's QueryExecutor so package, render and link costs are not confused with session queryBaseline.
// buk.lock is written only by `resolve` and the build-routed `build` and `package`; the `--locked` modes verify it and measurement ignores it, never rewriting it.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Security.Cryptography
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

    let private hardwareIdentity request =
        let processor = BuildRequest.variable "PROCESSOR_IDENTIFIER" request

        let processor =
            if String.IsNullOrWhiteSpace processor then
                "unknown"
            else
                processor

        let architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
        $"{Environment.OSVersion.VersionString};arch={architecture};processor={processor}"

    let private fileHash (path: string) =
        use stream = File.OpenRead path
        SHA256.HashData stream

    // True when `destination` already holds `length` bytes whose SHA-256 is `hash ()`.
    let private holds (destination: string) (length: int64) (hash: unit -> byte array) =
        let existing = FileInfo destination

        existing.Exists && existing.Length = length && fileHash destination = hash ()

    // An unchanged output keeps its file (and last-write time); a missing or different one is
    // written in full, exactly as before.
    let private writeOutput (destination: string) (bytes: byte array) =
        if not (holds destination bytes.LongLength (fun () -> SHA256.HashData bytes)) then
            File.WriteAllBytes(destination, bytes)

    let private copyOutput (source: string) (destination: string) =
        if not (holds destination (FileInfo source).Length (fun () -> fileHash source)) then
            File.Copy(source, destination, true)

    // libraries is the library compilation memo: production routes pass the process-wide
    // LibraryCompilationMemo.shared; an isolated memo changes reuse, never the build result.
    let private buildRootMeasured
        libraries
        (options: BuildOptions)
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

                let outputRoot = Path.GetFullPath(outputDirectory, session.Request.WorkingDirectory)

                let staging =
                    Path.Combine(
                        BuildRequest.temporaryDirectory session.Request,
                        "buk-build-" + Guid.NewGuid().ToString("N")
                    )

                Directory.CreateDirectory staging |> ignore

                use stagingCleanup =
                    { new IDisposable with
                        member _.Dispose() =
                            try
                                Directory.Delete(staging, true)
                            with _ ->
                                () }

                let work = compilationWorkMeasured session.Request session.Queries.Limits measure

                let compiled, loadDependencyClosure, compileDependency, authorities =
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

                let authorityInputs () =
                    FfiBindgen.authorityInputs work.Cancellation work.Queries.Limits session.Snapshot

                compiledDependencies
                |> Result.bind (fun () -> authorities)
                |> Result.bind (fun authority ->
                    loadDependencyClosure session.Snapshot.Dependencies
                    |> Result.bind (sourceFreeImports work authority session.Snapshot)
                    |> Result.map (fun imports -> authority, imports))
                |> Result.bind (fun (authority, imports) ->
                    // Capture authority and admitted imports while staging exists. Inspection
                    // later uses these exact inputs, with its own work accounting, never files.
                    let rawAuthority, trustedAuthority, canonicalAuthority =
                        FfiBindgen.authoritiesFor authority session.Snapshot

                    let explainAuthority = FfiBindgen.explainWithCaptured authority session.Snapshot

                    let prepare (inspectionWork: CompilationWork) =
                        inspectionWork.Queries.Measure(
                            "sf-import-prepare",
                            fun () ->
                                prepareConsumerImports
                                    (LibraryCompilationMemo.wireMemo libraries inspectionWork.Request)
                                    inspectionWork.Queries
                                    session.Snapshot.Target
                                    imports
                        )
                        |> Result.mapError sourceFreeFailure

                    let compilePrepared inspectionWork consumer =
                        querySourceFree inspectionWork (fun () ->
                            inspectionWork.Queries.Measure(
                                "compile-consumer",
                                fun () ->
                                    compilePreparedSourceFreeModules
                                        inspectionWork
                                        session.Snapshot.Manifest.Name
                                        rawAuthority
                                        trustedAuthority
                                        canonicalAuthority
                                        session.Snapshot.Profile
                                        (ToolchainObservation.create session.Snapshot.ToolchainIdentity)
                                        true
                                        options.Inspect
                                        None
                                        session.Snapshot.Target
                                        session.Snapshot.Sources
                                        consumer
                            ))
                        |> Result.mapError (
                            sourceFreeFailure
                            >> function
                                | UserDiagnostics diagnostics -> UserDiagnostics(explainAuthority diagnostics)
                                | failure -> failure
                        )

                    let mutable produced = None

                    let compile inspectionWork =
                        prepare inspectionWork |> Result.bind (compilePrepared inspectionWork)

                    let compilePhysical consumer =
                        compilePrepared work consumer
                        |> Result.map (fun compilation ->
                            produced <- Some compilation
                            compilation.Artifact)

                    let compileFresh () =
                        prepare work |> Result.bind compilePhysical

                    let physical =
                        if LibraryCompilationMemo.executableReuseEnabled libraries work then
                            Abi.identityForLoaderProfile
                                session.Snapshot.Profile
                                session.Snapshot.Target
                                (ToolchainObservation.create session.Snapshot.ToolchainIdentity)
                            |> function
                                | Error _ ->
                                    // A speculative lookup must not outrank preparation diagnostics.
                                    compileFresh ()
                                | Ok identity ->
                                    let dependencies =
                                        session.Snapshot.Dependencies
                                        |> List.map (fun (alias, snapshot) ->
                                            alias, compiled[snapshot.ManifestPath].Key)

                                    let key =
                                        // Bind every direct and transitive immutable image. A library
                                        // key/public contract alone cannot prove its private capsules
                                        // or target companions equal the receipt's prepared inputs.
                                        let importedContents =
                                            work.Queries.Measure(
                                                "executable-import-identity",
                                                fun () ->
                                                    fst imports
                                                    |> List.map (fun (_, dependency) ->
                                                        Projection.physicalContentIdentity
                                                            work.Cancellation
                                                            dependency.Bundle)
                                            )

                                        LibraryCompilationMemo.executableKey
                                            session.Snapshot
                                            work
                                            authority
                                            dependencies
                                            importedContents
                                            identity

                                    LibraryCompilationMemo.obtainExecutable
                                        libraries
                                        work
                                        key
                                        identity
                                        (authorityBracketed
                                            authorityInputs
                                            (FfiBindgen.capturedInputs authority)
                                            (fun () -> prepare work))
                                        (fun consumer ->
                                            (authorityBracketed
                                                authorityInputs
                                                (FfiBindgen.capturedInputs authority)
                                                (fun () -> compilePhysical consumer)) ())
                        else
                            compileFresh ()

                    authorityBracketed authorityInputs (FfiBindgen.capturedInputs authority) (fun () -> physical) ()
                    |> Result.bind (fun artifact ->
                        let inspection =
                            lazy
                                (match produced with
                                 | Some compilation -> Ok compilation
                                 | None ->
                                     // One shared demand, fresh counters and captured inputs.
                                     try
                                         compile (compilationWork session.Request session.Queries.Limits)
                                         |> Result.mapError (CompilerFailure.localize session.Snapshot.Sources)
                                     with
                                     | :? OperationCanceledException -> Error CompilationCancelled
                                     | problem -> Error(InfrastructureFailure $"CMP001 {problem}"))

                        // Both texts come from the one inspecting emission: the physical compile's,
                        // or on an executable-store hit the inspection compile's.
                        let rawLlvmText, llvmText =
                            if options.Inspect then
                                let texts =
                                    inspection.Value
                                    |> Result.bind (fun compilation ->
                                        match compilation.Artifact.Inspection with
                                        | Some texts -> Ok texts
                                        | None ->
                                            Error(
                                                CompilerInvariantFailure
                                                    "an inspected compilation carries no LLVM text"
                                            ))

                                Some(texts |> Result.map _.RawLlvmText), Some(texts |> Result.map _.LlvmText)
                            else
                                None, None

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

                        writeOutput objectPath artifact.ObjectBytes

                        let publishedObjects =
                            dependencyObjects
                            |> List.map (fun source ->
                                let target = Path.Combine(outputRoot, Path.GetFileName source)
                                copyOutput source target

                                copyOutput
                                    (Path.ChangeExtension(source, ".bki"))
                                    (Path.ChangeExtension(target, ".bki"))

                                target)

                        // One link-duration lease: every toolchain file, native input and payload the
                        // plan observes stays open read-shared until linking and payload copies end.
                        use linkScope = ToolchainFileLease.hold ()

                        let linked =
                            resolveNativePlan session.Snapshot
                            |> Result.mapError InfrastructureFailure
                            |> Result.bind (fun (nativeInputs, nativeOrder, runtime) ->
                                work.Queries.Measure(
                                    "link-plan",
                                    fun () ->
                                        CompilationHost.createLinkPlanManyWithNativeAccounted
                                            linkScope.Identity
                                            (Some work.Queries)
                                            (Some(ToolchainObservation.create session.Snapshot.ToolchainIdentity))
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
                                // Toolchain and SDK records outlive the link; objects', native
                                // inputs' and payloads' end with it (ruling R46).
                                linkScope.Retain(
                                    plan.LinkerPath :: plan.SystemLibraryPaths
                                    @ (plan.SdkLibraries |> List.choose _.Path)
                                )

                                work.Queries.Measure(
                                    "link-verify",
                                    fun () ->
                                        CompilationHost.verifyLinkPlanForToolchain
                                            linkScope.Identity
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
                                        let linked = ChildProcess.run work.Request start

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

                                        copyOutput payload.SourcePath destination

                                    // The build's QueryExecutor is caller-serialized; the text lazies may
                                    // be forced on several threads, so their measurements take turns.
                                    let rendering = obj ()

                                    let render name (text: unit -> string) =
                                        lock rendering (fun () -> work.Queries.Measure(name, text))

                                    let hirText =
                                        lazy
                                            (inspection.Value
                                             |> Result.map (fun compilation ->
                                                 render "render-hir" (fun () -> Hir.dump compilation.Hir)))

                                    let mirText =
                                        lazy
                                            (inspection.Value
                                             |> Result.map (fun compilation ->
                                                 render "render-mir" (fun () -> Pipeline.dump compilation.Mir)))

                                    { ExecutablePath = executablePath
                                      ObjectPath = objectPath
                                      Bound = lazy (inspection.Value |> Result.map _.ProjectionBound)
                                      HirText = hirText
                                      MirText = mirText
                                      RawLlvmText = rawLlvmText
                                      LlvmText = llvmText
                                      CodegenIdentity = artifact.CodegenIdentity },
                                    work.Queries))

                        linked))
            with
            | :? OperationCanceledException -> Error CompilationCancelled
            | problem -> Error(InfrastructureFailure $"CMP001 {problem}"))

    // Root failures leave the build in the root package's member-file coordinates.
    let buildWithSessionMeasured libraries options session refreshLock outputDirectory measure =
        buildRootMeasured libraries options session refreshLock outputDirectory measure
        |> Result.mapError (fun failure ->
            match session with
            | Ok(root: CompilerSession, _) -> CompilerFailure.localize root.Snapshot.Sources failure
            | Error _ -> failure)

    let buildWithSession
        options
        (session: Result<CompilerSession * string, CompilerFailure>)
        refreshLock
        outputDirectory
        =
        buildWithSessionMeasured LibraryCompilationMemo.shared options session refreshLock outputDirectory false
        |> Result.map fst

    let private ordinary = { Inspect = false }

    // The one native build entry: plain and inspected builds differ only in `options`.
    let buildWithOptionsFor request options profile manifestPath outputDirectory =
        loaderProfile profile
        |> Result.bind (fun selected ->
            buildWithSession
                options
                (createSessionWithLoaderProfile request QueryLimits.defaults manifestPath selected)
                true
                outputDirectory)

    let buildWithOptions options profile manifestPath outputDirectory =
        buildWithOptionsFor (BuildRequest.ofProcess ()) options profile manifestPath outputDirectory

    let buildWithOptimization profile manifestPath outputDirectory =
        buildWithOptions ordinary profile manifestPath outputDirectory

    let build manifestPath outputDirectory =
        buildWithOptimization "baseline" manifestPath outputDirectory

    let buildInspectedWithOptimization profile manifestPath outputDirectory =
        buildWithOptions { Inspect = true } profile manifestPath outputDirectory

    let buildInspected manifestPath outputDirectory =
        buildInspectedWithOptimization "baseline" manifestPath outputDirectory

    let resolvePackagesFor request profile manifestPath =
        loaderProfile profile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile request QueryLimits.defaults manifestPath selected)
        |> Result.map (fun (session, _) -> Loader.writeLock session.Snapshot)

    let resolvePackagesWithOptimization profile manifestPath =
        resolvePackagesFor (BuildRequest.ofProcess ()) profile manifestPath

    let resolvePackages manifestPath =
        resolvePackagesWithOptimization "baseline" manifestPath

    // The one locked-mode owner: the session whose lock equals the resolved graph byte for
    // byte (PRJ023 missing, PRJ024 stale). Nothing is written, so a stale lock is reported,
    // never repaired; `resolve --locked` stops here and `build --locked` builds the session.
    let private lockedSession request profile manifestPath =
        loaderProfile profile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile request QueryLimits.defaults manifestPath selected)
        |> Result.bind (fun ((session, _) as resolved) ->
            Loader.verifyLock session.Snapshot
            |> Result.map (fun path -> resolved, path)
            |> Result.mapError (List.map (projectDiagnostic Project) >> UserDiagnostics))

    let verifyLockFor request profile manifestPath =
        lockedSession request profile manifestPath |> Result.map snd

    let verifyLockWithOptimization profile manifestPath =
        verifyLockFor (BuildRequest.ofProcess ()) profile manifestPath

    let verifyLock manifestPath =
        verifyLockWithOptimization "baseline" manifestPath

    let buildLockedFor request profile manifestPath outputDirectory =
        lockedSession request profile manifestPath
        |> Result.bind (fun (resolved, _) -> buildWithSession ordinary (Ok resolved) false outputDirectory)

    let buildLockedWithOptimization profile manifestPath outputDirectory =
        buildLockedFor (BuildRequest.ofProcess ()) profile manifestPath outputDirectory

    let buildLocked manifestPath outputDirectory =
        buildLockedWithOptimization "baseline" manifestPath outputDirectory

    let packageFor request profile manifestPath archivePath =
        loaderProfile profile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile request QueryLimits.defaults manifestPath selected)
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Manifest.Kind <> "executable" then
                Error(InfrastructureFailure "PKG001 only executable products can be packaged")
            else
                let staging =
                    Path.Combine(
                        BuildRequest.temporaryDirectory request,
                        "buk-package-" + Guid.NewGuid().ToString("N")
                    )

                try
                    try
                        buildWithSession ordinary (Ok resolved) true staging
                        |> Result.bind (fun artifact ->
                            let output = Path.GetFullPath(archivePath, request.WorkingDirectory)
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
                                                (Path.GetFullPath(path, request.WorkingDirectory) = Path.GetFullPath(
                                                    artifact.ExecutablePath,
                                                    request.WorkingDirectory
                                                ))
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

    let packageWithOptimization profile manifestPath archivePath =
        packageFor (BuildRequest.ofProcess ()) profile manifestPath archivePath

    let package manifestPath archivePath =
        packageWithOptimization "baseline" manifestPath archivePath

    // Reports observe the same native build owner. Ordinary builds neither render
    // diagnostic text nor execute the program; the harness runs its oracle later.
    let private reportBuild request (profile: string) ordinary locked manifestPath outputDirectory jsonPath =
        let operationId = Guid.NewGuid().ToString("N")
        let startedUtc = DateTimeOffset.UtcNow.ToString("O")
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

                createSessionWithLoaderProfileMeasured request QueryLimits.defaults manifestPath selected true)
            |> Result.bind (fun ((session, _) as resolved) ->
                if locked then
                    Loader.verifyLock session.Snapshot
                    |> Result.map (fun _ -> resolved)
                    |> Result.mapError (List.map (projectDiagnostic Project) >> UserDiagnostics)
                else
                    Ok resolved)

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

            let runtime = processRuntimeCounters ()

            writeMeasureSample
                jsonPath
                { SchemaVersion = "buk.measure.v2"
                  OperationId = operationId
                  StartedUtc = startedUtc
                  CompletedUtc = DateTimeOffset.UtcNow.ToString("O")
                  Mode = if ordinary then "build" else "native"
                  Manifest = Path.GetFullPath(manifestPath, request.WorkingDirectory)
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
                  NoisePolicy =
                    if ordinary then
                        "ordinary build with opt-in counters; process launch/publication timed by harness; runtime oracle outside timer"
                    else
                        "single cold compiler invocation followed by one fresh runtime execution"
                  HardwareIdentity = hardwareIdentity request
                  Outcome = outcome
                  Failure = failure
                  WallMilliseconds = wall.Elapsed.TotalMilliseconds
                  LoadMilliseconds = loadMilliseconds
                  ProcessCpuMilliseconds = (proc.TotalProcessorTime - cpuStarted).TotalMilliseconds
                  RuntimeWallMilliseconds = observedRuntimeWallMilliseconds
                  RuntimeProcessCpuMilliseconds = observedRuntimeProcessCpuMilliseconds
                  PeakWorkingSetBytes = proc.PeakWorkingSet64
                  GcAllocatedBytes = GC.GetTotalAllocatedBytes true - allocatedStarted
                  EstimatedManagedLiveBytes = GC.GetTotalMemory false
                  WorkingSetBytes = proc.WorkingSet64
                  PrivateMemoryBytes = proc.PrivateMemorySize64
                  GcAllocatedBytesLimitation = "Managed allocations only; LLVM and linker native memory are excluded."
                  JitCompiledMethods = runtime.JitCompiledMethods
                  JitMilliseconds = runtime.JitMilliseconds
                  GcGen0Collections = runtime.GcGen0Collections
                  GcGen1Collections = runtime.GcGen1Collections
                  GcGen2Collections = runtime.GcGen2Collections
                  GcPauseMilliseconds = runtime.GcPauseMilliseconds
                  MeasurementEnabled = true
                  Phases = phases
                  Queries = records
                  Counters = counters
                  SessionOperations = None }

        match session with
        | Error failure ->
            write "error" (compilerFailureText failure) "" None
            Error failure
        | Ok resolved ->
            // Diagnostic measurements preserve tracked locks; ordinary reports follow build lock policy.
            match
                buildWithSessionMeasured
                    LibraryCompilationMemo.shared
                    { Inspect = not ordinary }
                    (Ok resolved)
                    (ordinary && not locked)
                    outputDirectory
                    true
            with
            | Ok(artifact, queries) ->
                let evidenceDirectory =
                    Path.GetDirectoryName(Path.GetFullPath(jsonPath, request.WorkingDirectory))

                let evidenceStem =
                    Path.Combine(evidenceDirectory, Path.GetFileNameWithoutExtension jsonPath)

                Directory.CreateDirectory evidenceDirectory |> ignore
                observedObjectBytes <- FileInfo(artifact.ObjectPath).Length
                observedExecutableBytes <- FileInfo(artifact.ExecutablePath).Length

                let inspected =
                    match artifact.RawLlvmText, artifact.LlvmText with
                    | Some raw, Some optimized ->
                        raw
                        |> Result.bind (fun raw -> optimized |> Result.map (fun optimized -> Some(raw, optimized)))
                    | _ -> Ok None

                inspected
                |> Result.mapError (fun failure ->
                    write "error" (compilerFailureText failure) artifact.CodegenIdentity (Some queries)
                    failure)
                |> Result.bind (fun texts ->
                    match texts with
                    | None -> ()
                    | Some(raw, optimized) ->
                        File.WriteAllText(evidenceStem + ".raw.ll", raw)
                        File.WriteAllText(evidenceStem + ".optimized.ll", optimized)
                        observedRawLlvmChars <- raw.Length
                        observedLlvmChars <- optimized.Length

                    if not ordinary then

                        let start =
                            ProcessStartInfo(
                                artifact.ExecutablePath,
                                WorkingDirectory =
                                    Path.GetDirectoryName(Path.GetFullPath(manifestPath, request.WorkingDirectory))
                            )

                        let runtimeWall = Stopwatch.StartNew()
                        let child = ChildProcess.run request start
                        runtimeWall.Stop()
                        observedExitCode <- Some child.ExitCode
                        observedRuntimeWallMilliseconds <- Some runtimeWall.Elapsed.TotalMilliseconds
                        observedRuntimeProcessCpuMilliseconds <- child.ProcessorTime |> Option.map _.TotalMilliseconds
                        correctnessIdentity <- $"exit:{child.ExitCode}"

                    write "ok" "" artifact.CodegenIdentity (Some queries)
                    Ok artifact.ExecutablePath)
            | Error failure ->
                write "error" (compilerFailureText failure) "" None
                Error failure

    let buildReportedFor request profile locked manifestPath outputDirectory jsonPath =
        reportBuild request profile true locked manifestPath outputDirectory jsonPath

    let buildReported profile locked manifestPath outputDirectory jsonPath =
        buildReportedFor (BuildRequest.ofProcess ()) profile locked manifestPath outputDirectory jsonPath

    let measureNativeFor request profile manifestPath outputDirectory jsonPath =
        reportBuild request profile false false manifestPath outputDirectory jsonPath

    let measureNativeWithOptimization profile manifestPath outputDirectory jsonPath =
        measureNativeFor (BuildRequest.ofProcess ()) profile manifestPath outputDirectory jsonPath

    let measureNative manifestPath outputDirectory jsonPath =
        measureNativeWithOptimization "baseline" manifestPath outputDirectory jsonPath
