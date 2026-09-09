// What this file is:
// NativeBuild.
// What it does:
// Native build, package and archive operations
// Why and how:
// Uses one build implementation, deterministic package ordering and existing staging/process cleanup behavior.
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

    let buildWithSession (session: Result<CompilerSession * string, CompilerFailure>) refreshLock outputDirectory =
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

                let work = compilationWork session.Cancellation session.Queries.Limits

                let compiled, loadDirectDependencies, compileDependency =
                    libraryCompiler work session.Snapshot staging

                session.Snapshot.Dependencies
                |> List.fold
                    (fun state (_, dependency) ->
                        state
                        |> Result.bind (fun () -> compileDependency dependency |> Result.map ignore))
                    (Ok())
                |> Result.bind (fun () -> loadDirectDependencies session.Snapshot.Dependencies)
                |> Result.bind (sourceFreeImports session.Snapshot session.Snapshot)
                |> Result.bind (fun imports ->
                    querySourceFree work (fun () ->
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
                            imports)
                    |> Result.mapError sourceFreeFailure
                    |> Result.bind (fun compilation ->
                        let dependencyObjects =
                            compiled.Values
                            |> Seq.map (fun (_, objectPath, _) -> objectPath)
                            |> Seq.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                            |> Seq.toList

                        let dependencyBodies =
                            compiled.Values |> Seq.map (fun (_, _, mir) -> mir) |> Seq.toList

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

                        resolveNativePlan session.Snapshot
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun (nativeInputs, nativeOrder, runtime) ->
                            CompilationHost.createLinkPlanManyWithNative
                                session.Snapshot.Target
                                linker
                                (objectPath :: publishedObjects)
                                executablePath
                                nativeInputs
                                nativeOrder
                                runtime
                            |> Result.mapError InfrastructureFailure)
                        |> Result.bind (CompilationHost.verifyLinkPlan >> Result.mapError InfrastructureFailure)
                        |> Result.bind (fun verifiedPlan ->
                            let plan = LinkPlan.value verifiedPlan
                            let start = ProcessStartInfo(plan.LinkerPath)
                            start.UseShellExecute <- false
                            start.RedirectStandardOutput <- true
                            start.RedirectStandardError <- true

                            for argument in plan.Arguments do
                                start.ArgumentList.Add argument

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
                                for payload in plan.Runtime.Payloads do
                                    let destination = Path.GetFullPath(payload.Destination, outputRoot)
                                    let directory = Path.GetDirectoryName destination

                                    if not (String.IsNullOrEmpty directory) then
                                        Directory.CreateDirectory directory |> ignore

                                    File.Copy(payload.SourcePath, destination, true)

                                Ok
                                    { ExecutablePath = executablePath
                                      ObjectPath = objectPath
                                      Bound = compilation.ProjectionBound
                                      HirText = Hir.dump compilation.Hir
                                      MirText = Pipeline.dump compilation.Mir
                                      LlvmText = compilation.Artifact.LlvmText })))
            with problem ->
                Error(InfrastructureFailure $"CMP001 {problem}"))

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
