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
