// What this file is:
// NativeBuild.
// What it does:
// Native build, package, archive and opt-in nested timing of that path.
// Why and how:
// Uses one build implementation, deterministic package ordering and existing staging/process cleanup behavior.
// Measurement reuses CompilationWork's QueryExecutor so package, render and link costs are not confused with session queryBaseline.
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

    let buildWithSessionMeasured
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
                    libraryCompiler work session.Snapshot staging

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
                                    (Some session.BorrowDiagnostics)
                                    session.Snapshot.Manifest.Name
                                    (FfiBindgen.authenticate session.Snapshot)
                                    (FfiBindgen.authenticateTrusted session.Snapshot)
                                    (FfiBindgen.authenticateCanonicalStd session.Snapshot)
                                    true
                                    None
                                    session.Snapshot.Target
                                    (Text.fileId session.Snapshot.EntrySource)
                                    (Text.bytes session.Snapshot.EntrySource)
                                    imports
                        ))
                    |> Result.mapError sourceFreeFailure
                    |> Result.bind (fun compilation ->
                        let dependencyObjects =
                            compiled.Values
                            |> Seq.map (fun (_, objectPath, _, _) -> objectPath)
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
                                        CompilationHost.verifyLinkPlan plan |> Result.mapError InfrastructureFailure
                                ))
                            |> Result.bind (fun verifiedPlan ->
                                let plan = LinkPlan.value verifiedPlan
                                let start = ProcessStartInfo(plan.LinkerPath)
                                start.UseShellExecute <- false
                                start.RedirectStandardOutput <- true
                                start.RedirectStandardError <- true

                                for argument in plan.Arguments do
                                    start.ArgumentList.Add argument

                                work.Queries.Measure(
                                    "link-execute",
                                    fun () ->
                                        use childProcess = Process.Start start
                                        let standardOutput = childProcess.StandardOutput.ReadToEnd()
                                        let standardError = childProcess.StandardError.ReadToEnd()
                                        childProcess.WaitForExit()

                                        if childProcess.ExitCode <> 0 then
                                            Error(
                                                InfrastructureFailure
                                                    $"LNK006 linker failed ({childProcess.ExitCode}): {standardOutput}{standardError}"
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
                                      LlvmText = compilation.Artifact.LlvmText },
                                    work.Queries))

                        linked))
            with problem ->
                Error(InfrastructureFailure $"CMP001 {problem}"))

    let buildWithSession (session: Result<CompilerSession * string, CompilerFailure>) refreshLock outputDirectory =
        buildWithSessionMeasured session refreshLock outputDirectory false
        |> Result.map fst

    let build manifestPath outputDirectory =
        buildWithSession (createSession manifestPath) true outputDirectory

    let resolvePackages manifestPath =
        createSession manifestPath
        |> Result.map (fun (session, _) -> Loader.writeLock session.Snapshot)

    let buildLocked manifestPath outputDirectory =
        createSession manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            Loader.verifyLock session.Snapshot
            |> Result.mapError (List.map (projectDiagnostic Project) >> UserDiagnostics)
            |> Result.bind (fun _ -> buildWithSession (Ok resolved) false outputDirectory))

    let package manifestPath archivePath =
        createSession manifestPath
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

    let measureNative manifestPath outputDirectory jsonPath =
        let proc = Process.GetCurrentProcess()
        proc.Refresh()
        let cpuStarted = proc.TotalProcessorTime
        let allocatedStarted = GC.GetTotalAllocatedBytes true
        let wall = Stopwatch.StartNew()
        let load = Stopwatch.StartNew()
        let session = createSession manifestPath
        let loadMilliseconds = load.Elapsed.TotalMilliseconds

        let write outcome failure (queries: QueryExecutor option) =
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
                  Outcome = outcome
                  Failure = failure
                  WallMilliseconds = wall.Elapsed.TotalMilliseconds
                  LoadMilliseconds = loadMilliseconds
                  ProcessCpuMilliseconds = (proc.TotalProcessorTime - cpuStarted).TotalMilliseconds
                  PeakWorkingSetBytes = proc.PeakWorkingSet64
                  GcAllocatedBytes = GC.GetTotalAllocatedBytes true - allocatedStarted
                  GcAllocatedBytesLimitation = "Managed allocations only; LLVM and linker native memory are excluded."
                  MeasurementEnabled = true
                  Phases = phases
                  Queries = records
                  Counters = counters }

        match session with
        | Error failure ->
            write "error" (compilerFailureText failure) None
            Error failure
        | Ok resolved ->
            match buildWithSessionMeasured (Ok resolved) true outputDirectory true with
            | Ok(artifact, queries) ->
                write "ok" "" (Some queries)
                Ok artifact.ExecutablePath
            | Error failure ->
                write "error" (compilerFailureText failure) None
                Error failure
