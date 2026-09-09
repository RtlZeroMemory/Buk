// What this file is:
// CompilationHost.
// What it does:
// Compiler request and process trust setup
// Why and how:
// Keeps fresh QueryExecutor work and process-scoped signer/trust lifetimes separate; maps domain failures at host boundaries.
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


module internal CompilationHost =

    type CompilationWork =
        { Cancellation: System.Threading.CancellationToken
          Queries: QueryExecutor
          BoundAggregateWork: bool }

    let compilationWork cancellation limits =
        { Cancellation = cancellation
          Queries = QueryExecutor(limits)
          BoundAggregateWork = false }

    let checkMirWork work () =
        // Aggregate entry points charge the shared request counter. Other callers
        // retain cancellation-only checks; this flag is not complete work accounting
        // for every source-free route.
        if work.BoundAggregateWork then
            work.Queries.CheckWork(work.Cancellation, "mir-work", work.Queries.Limits.MaxMirWork)
        else
            work.Cancellation.ThrowIfCancellationRequested()

    let checkInferenceWork work () =
        work.Queries.CheckWork(work.Cancellation, "inference-work", work.Queries.Limits.MaxInferenceWork)

    let localProjectionSigner, localProjectionTrust =
        ProjectionAuthority.createEphemeral ()

    let projectionCohort = ProjectionCohort.current

    let sourceFreeFailure =
        function
        | ConsumerDiagnostics diagnostics -> UserDiagnostics diagnostics
        | ConsumerCancelled -> CompilationCancelled
        | ConsumerCapacity capacity -> CompilationCapacity capacity
        | problem -> InfrastructureFailure $"{problem}"

    let consumerFailure =
        function
        | UserDiagnostics diagnostics -> ConsumerDiagnostics diagnostics
        | InfrastructureFailure message -> ConsumerVerification message
        | CompilationCancelled -> ConsumerCancelled
        | CompilationCapacity capacity -> ConsumerCapacity capacity

    let projectDiagnostic category (problem: ProjectError) : Diagnostic =
        { Id = problem.Id
          Category = category
          Stage = "project"
          FileId = None
          Range = None
          Message = problem.Message
          Related = []
          Notes = [] }

    let projectFailure (problems: ProjectError list) =
        let capacity =
            problems
            |> List.tryPick (fun problem ->
                match problem.Kind with
                | ProjectErrorKind.Capacity value -> Some value
                | _ -> None)

        if
            problems
            |> List.exists (fun problem -> problem.Kind = ProjectErrorKind.Cancelled)
        then
            CompilationCancelled
        elif capacity.IsSome then
            CompilationCapacity capacity.Value
        elif
            problems
            |> List.exists (fun problem -> problem.Kind = ProjectErrorKind.Infrastructure)
        then
            problems
            |> List.map (fun problem -> $"{problem.Id} {problem.Message}")
            |> String.concat Environment.NewLine
            |> InfrastructureFailure
        else
            problems
            |> List.map (fun problem ->
                let category =
                    match problem.Kind with
                    | ProjectErrorKind.Unsupported -> Unsupported
                    | ProjectErrorKind.Manifest
                    | ProjectErrorKind.Input -> Project
                    | ProjectErrorKind.Infrastructure
                    | ProjectErrorKind.Cancelled
                    | ProjectErrorKind.Capacity _ -> Infrastructure

                projectDiagnostic category problem)
            |> UserDiagnostics

    let findLinker () =
        let windows = OperatingSystem.IsWindows()

        let start =
            ProcessStartInfo((if windows then "where.exe" else "which"), (if windows then "lld-link.exe" else "clang"))

        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
        start.UseShellExecute <- false
        use childProcess = Process.Start start
        let output = childProcess.StandardOutput.ReadToEnd()
        childProcess.WaitForExit()

        if childProcess.ExitCode = 0 then
            output.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.tryHead
        else
            None

    let toolchainIdentity linker =
        // Native requests repeatedly fingerprint the linker. Stream its bytes so
        // each request does not allocate a linker-sized object on the managed heap.
        use linkerStream = File.OpenRead linker

        let linkerHash =
            System.Security.Cryptography.SHA256.HashData linkerStream
            |> Convert.ToHexString
            |> fun hash -> hash.ToLowerInvariant()

        $"dotnet-10.0.303|llvm-20.1.2|linker:{linkerHash}"

    let dependencyTarget target hash dependency =
        if not (Target.isAdmitted target) then
            Error(WrongTarget $"BKI502 target '{target.Triple}' is not admitted")
        else
            Projection.loadTarget hash target.Triple dependency.Bundle
            |> Result.bind (fun overlay ->
                if overlay.PointerBits <> 64 then
                    Error(VerificationFailed "BKI219 target pointer width disagrees with the admitted ABI")
                else
                    Ok overlay)

    let createSessionWithPolicy cancellation limits manifestPath =
        match Target.admittedHost (), findLinker () with
        | Error problem, _ -> Error(UserDiagnostics [ projectDiagnostic Unsupported problem ])
        | _, None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
        | Ok target, Some linker ->
            let toolchain = toolchainIdentity linker

            match Loader.loadWithPolicy cancellation limits manifestPath target "release" toolchain with
            | Ok snapshot -> Ok(CompilerSession(snapshot, QueryExecutor(limits), cancellation), Path.GetFullPath linker)
            | Error problems -> Error(projectFailure problems)

    let createSession manifestPath =
        createSessionWithPolicy System.Threading.CancellationToken.None QueryLimits.defaults manifestPath

    let stackProbeLibraryPath =
        lazy
            ([ Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
               Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) ]
             |> Seq.filter Directory.Exists
             |> Seq.collect (fun root ->
                 let visualStudio = Path.Combine(root, "Microsoft Visual Studio")

                 if Directory.Exists visualStudio then
                     Directory.EnumerateFiles(visualStudio, "libcmt.lib", SearchOption.AllDirectories)
                 else
                     Seq.empty)
             |> Seq.filter (fun path ->
                 path.EndsWith(Path.Combine("lib", "x64", "libcmt.lib"), StringComparison.OrdinalIgnoreCase))
             |> Seq.sortDescending
             |> Seq.tryHead)

    let compilerRuntimePath linkerPath =
        let root =
            Directory.GetParent(Path.GetDirectoryName(Path.GetFullPath linkerPath)).FullName

        let clangRoot = Path.Combine(root, "lib", "clang")

        if Directory.Exists clangRoot then
            Directory.EnumerateDirectories clangRoot
            |> Seq.sortDescending
            |> Seq.collect (fun version ->
                [ Path.Combine(version, "lib", "windows", "clang_rt.builtins-x86_64.lib")
                  Path.Combine(version, "lib", "windows", "libclang_rt.builtins-x86_64.a") ])
            |> Seq.tryFind File.Exists
        else
            None

    let systemLibraryPaths () =
        let root =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Windows Kits",
                "10",
                "Lib"
            )

        let versionRoot =
            if Directory.Exists root then
                Directory.EnumerateDirectories root
                |> Seq.sortDescending
                |> Seq.tryFind (fun version -> File.Exists(Path.Combine(version, "um", "x64", "kernel32.lib")))
                |> Option.defaultValue root
            else
                root

        [ "kernel32.lib"; "shell32.lib" ]
        |> List.map (fun library -> Path.Combine(versionRoot, "um", "x64", library))

    let private sdkLibraryPath name =
        let root =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Windows Kits",
                "10",
                "Lib"
            )

        if Directory.Exists root then
            Directory.EnumerateDirectories root
            |> Seq.sortDescending
            |> Seq.collect (fun version ->
                [ Path.Combine(version, "um", "x64", name)
                  Path.Combine(version, "ucrt", "x64", name) ])
            |> Seq.tryFind File.Exists
        else
            None

    // Discovery runs once per original create/verify observation point. Only the
    // Visual Studio stack-probe search remains process-lazy; SDK occurrences are
    // observed individually, including repeats, and stop at the first invalid input.
    let private resolvedSystemLibraries (target: TargetIdentity) linker =
        if target.Triple = "x86_64-pc-windows-msvc" then
            (compilerRuntimePath linker |> Option.toList)
            @ (stackProbeLibraryPath.Value |> Option.toList)
            @ systemLibraryPaths ()
        else
            []

    let private resolvedSdkLibraries captureHashes (target: TargetIdentity) inputs order =
        let byId =
            inputs
            |> List.map (fun (input: NativeLinkInput) -> input.Id, input)
            |> Map.ofList

        let libraries = ResizeArray<ResolvedSdkLibrary>()
        let mutable stopped = false

        for item in order do
            let ids =
                match item with
                | NativeInput id
                | NativeWholeArchive id -> [ id ]
                | NativeGroup ids -> ids

            for id in ids do
                if not stopped then
                    match LinkPlan.nativeInput byId id with
                    | Error _ -> stopped <- true
                    | Ok input ->
                        match input.Kind, input.Path, input.SdkName with
                        | (StaticArchive | ImportLibrary | ObjectFile), Some path, None ->
                            // Preserve malformed-path exceptions before later discovery.
                            Path.GetFullPath path |> ignore
                        | SystemLibrary, None, Some name when target.Triple <> "x86_64-unknown-linux-gnu" ->
                            let path = sdkLibraryPath name

                            let identity =
                                if captureHashes then
                                    path |> Option.map (File.ReadAllBytes >> ContentHash.ofBytes)
                                else
                                    None

                            libraries.Add
                                { InputId = id
                                  SdkName = name
                                  Path = path
                                  Identity = identity }

                            stopped <- path.IsNone
                        | _ -> ()

        List.ofSeq libraries

    let createLinkPlanManyWithNative target linker objects output inputs order runtime =
        // System discovery/hashing precedes runtime normalization as before. SDK
        // discovery follows successful normalization; hashing records the selected
        // SDK bytes for the same pre-launch freshness check as file-native inputs.
        let system = resolvedSystemLibraries target linker
        let hashes = system |> List.map (File.ReadAllBytes >> ContentHash.ofBytes)

        LinkPlan.canonicalRuntimePlan runtime
        |> Result.bind (fun runtime ->
            let sdk = resolvedSdkLibraries true target inputs order

            LinkPlan.createManyWithNative
                { SystemLibraryPaths = system
                  SystemLibraryHashes = hashes
                  SdkLibraries = sdk }
                target
                linker
                objects
                output
                inputs
                order
                runtime)

    let createLinkPlanMany target linker objects output =
        createLinkPlanManyWithNative target linker objects output [] [] { Payloads = [] }
        |> Result.defaultWith invalidOp

    let createLinkPlan target linker objectPath output =
        createLinkPlanMany target linker [ objectPath ] output

    let verifyLinkPlan (plan: LinkPlan) =
        // Rediscover selected paths at verification, but do not hash eagerly: the
        // lower admission checks bytes at their original first-error position.
        let system = resolvedSystemLibraries plan.Target plan.LinkerPath
        let sdk = resolvedSdkLibraries false plan.Target plan.NativeInputs plan.NativeOrder

        LinkPlan.verify
            { SystemLibraryPaths = system
              SystemLibraryHashes = plan.SystemLibraryHashes
              SdkLibraries = sdk }
            plan
