// What this file is:
// CompilationHost.
// What it does:
// Compiler request and process trust setup, including measured CompilationWork admission; each
// CompilationWork owns its session's ImportAdmission table.
// Why and how:
// Keeps fresh QueryExecutor work and process-scoped signer/trust lifetimes separate; maps domain failures at host boundaries.
// The process's one projection signer is created lazily, on the first seal, reseal or admission that needs it.
// Opt-in measurement reuses that work executor so native/package spans share one accounting owner.
// Each CompilationWork carries its BuildRequest. Native discovery observes the request's directory and PATH
// (Linux: an in-process PATH search once per (directory, PATH) value); every toolchain and link-input
// identity comes from ToolchainFileLease (LK1), and a link holds its files' read-share handles until it ends.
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

/// How a native build measures its request's work: not at all, with per-query statistics, or with
/// statistics in aggregate mode, where every MIR and verification check charges the request's
/// `mir-work` and `verify-work` counters as the numeric-policy inventory does. Aggregate is the
/// test seam of PERF-IDENTITY-001 ruling R92 Q4 (AUDIT B6a): it sets the existing
/// `BoundAggregateWork` flag, so a comparator can prove reuse charges what a clean build charges.
[<RequireQualifiedAccess>]
type internal WorkMeasure =
    | Unmeasured
    | Measured
    | Aggregate

module internal CompilationHost =

    /// The aggregate mir-work of one compiled (package, target) inside a retained compilation:
    /// the amount charged for it and how many times it was charged.
    type WorkAttributionShare =
        { Package: string
          Target: string
          MirWork: int64
          Charges: int64 }

    /// One (package, target) row of a session's aggregate mir-work: the work of compiling it
    /// (own) and the work replayed for it from retained compilations, with the charge count.
    type WorkAttributionRow =
        { Package: string
          Target: string
          OwnMirWork: int64
          ReplayedMirWork: int64
          Charges: int64 }

    // An open compilation of one owner: the counter at entry, the work of nested
    // compilations and replays, and their shares (merged into the owner's retained shares).
    type private WorkAttributionFrame =
        { Owner: struct (string * string)
          Start: int64
          mutable Nested: int64
          Shares: Dictionary<struct (string * string), struct (int64 * int64)> }

    /// Attributes the aggregate mir-work counter to the (package, target) whose compilation
    /// charged it. The library memo opens a frame around each fresh compilation (own work is
    /// its counter delta minus nested frames and replays) and re-enters the retained shares of
    /// a replayed compilation, so own + replayed over all rows equals every charge made inside
    /// the memo. Caller-serialized like the QueryExecutor it observes.
    [<Sealed>]
    type WorkAttribution() =
        let rows = Dictionary<struct (string * string), struct (int64 * int64 * int64)>()

        let frames = Stack<WorkAttributionFrame>()
        let mutable exact = true

        let add (shares: Dictionary<_, _>) owner amount charges =
            let struct (previousAmount, previousCharges) =
                match shares.TryGetValue owner with
                | true, value -> value
                | false, _ -> struct (0L, 0L)

            shares[owner] <- struct (previousAmount + amount, previousCharges + charges)

        let row owner own replayed charges =
            let struct (previousOwn, previousReplayed, previousCharges) =
                match rows.TryGetValue owner with
                | true, value -> value
                | false, _ -> struct (0L, 0L, 0L)

            rows[owner] <- struct (previousOwn + own, previousReplayed + replayed, previousCharges + charges)

        let nest inclusive (shares: WorkAttributionShare list) =
            if frames.Count > 0 then
                let parent = frames.Peek()
                parent.Nested <- parent.Nested + inclusive

                for share in shares do
                    add parent.Shares (struct (share.Package, share.Target)) share.MirWork share.Charges

        let leave (current: unit -> int64) frame =
            frames.Pop() |> ignore
            let inclusive = current () - frame.Start
            let own = inclusive - frame.Nested
            row frame.Owner own 0L 1L
            add frame.Shares frame.Owner own 1L

            let shares =
                frame.Shares
                |> Seq.map (fun pair ->
                    let struct (package, target) = pair.Key
                    let struct (amount, charges) = pair.Value

                    ({ Package = package
                       Target = target
                       MirWork = amount
                       Charges = charges }
                    : WorkAttributionShare))
                |> Seq.sortBy (fun share -> share.Package, share.Target)
                |> Seq.toList

            nest inclusive shares
            shares

        /// Runs one fresh compilation of (package, target) and returns its value with the
        /// shares a later replay of its retained trace re-enters.
        member _.Compile(package: string, target: string, current: unit -> int64, compute: unit -> 'T) =
            let frame =
                { Owner = struct (package, target)
                  Start = current ()
                  Nested = 0L
                  Shares = Dictionary() }

            frames.Push frame
            let mutable left = false

            try
                let value = compute ()
                left <- true
                value, leave current frame
            finally
                if not left then
                    leave current frame |> ignore

        /// Runs the replay of a retained compilation and charges its shares as replayed work.
        /// A replay that charged other than its shares (a capacity stop) makes the table inexact.
        member _.Replay(shares: WorkAttributionShare list, current: unit -> int64, compute: unit -> 'T) =
            let start = current ()
            let value = compute ()
            let inclusive = current () - start

            if inclusive <> (shares |> List.sumBy _.MirWork) then
                exact <- false

            for share in shares do
                row (struct (share.Package, share.Target)) 0L share.MirWork share.Charges

            nest inclusive shares
            value

        /// False when some replay charged other than its retained shares.
        member _.Exact = exact

        member _.Rows() : WorkAttributionRow list =
            rows
            |> Seq.map (fun pair ->
                let struct (package, target) = pair.Key
                let struct (own, replayed, charges) = pair.Value

                ({ Package = package
                   Target = target
                   OwnMirWork = own
                   ReplayedMirWork = replayed
                   Charges = charges }
                : WorkAttributionRow))
            |> Seq.sortBy (fun row -> row.Package, row.Target)
            |> Seq.toList

    type CompilationWork =
        {
            /// The request this work compiles for; every environment, directory, temporary-path
            /// and child-process input of the compilation is read from it.
            Request: BuildRequest
            /// One process-wide counting owner and this request's scheduling width.
            Workers: WorkerBudget
            Jobs: int
            /// The request's verification policy (BUK_VERIFY, decision VC1), parsed once when the
            /// work is created; every phase, key and backend switch of this work reads it here.
            Verification: VerificationPolicy
            /// The shadow records this work's drivers wrote (VerificationShadow).
            ShadowFindings: ShadowFindingCount
            Queries: QueryExecutor
            BoundAggregateWork: bool
            /// Bundles admitted in this session; each is admitted once and shared by its consumers.
            Imports: ImportAdmission.Session
            /// Per-(package, target) attribution of aggregate mir-work (aggregate sessions only).
            Attribution: WorkAttribution
            /// Borrowed native image authority only during the owning held file scope.
            NativeImages: NativeImageScope option ref
            /// The per-partition object cache of the owning physical route, when
            /// this work compiles under a library store; semantic routes keep None.
            Partitions: NativePartitionCache option ref
        }

        /// The request's cancellation token.
        member work.Cancellation = work.Request.Cancellation

    /// The work of one request; an invalid BUK_VERIFY is the request's error (the same text on
    /// every route), never a default policy.
    let compilationWorkOn (request: BuildRequest) (queries: QueryExecutor) =
        BuildRequest.verification request
        |> Result.bind (fun verification -> BuildRequest.jobs request |> Result.map (fun jobs -> verification, jobs))
        |> Result.mapError InfrastructureFailure
        |> Result.map (fun (verification, jobs) ->
            { Request = request
              Workers = request.Workers
              Jobs = jobs
              Verification = verification
              ShadowFindings = ShadowFindingCount()
              Queries = queries
              BoundAggregateWork = false
              Imports = ImportAdmission.create ()
              Attribution = WorkAttribution()
              NativeImages = ref None
              Partitions = ref None })

    let compilationWorkMeasured (request: BuildRequest) limits measure =
        compilationWorkOn request (QueryExecutor(limits, measure = measure))

    let compilationWork request limits =
        compilationWorkMeasured request limits false

    let checkMirWork work () =
        // Aggregate entry points charge the shared request counter. Other callers
        // retain cancellation-only checks; this flag is not complete work accounting
        // for every source-free route.
        if work.BoundAggregateWork then
            work.Queries.CheckWork(work.Cancellation, "mir-work", work.Queries.Limits.MaxMirWork)
        else
            work.Cancellation.ThrowIfCancellationRequested()

    /// The work of the checks Production skips (decision VC1): charged to its own counter
    /// `verify-work`, capped at MaxMirWork, so a verification policy never changes mir-work or a
    /// capacity outcome (ruling R7). Mirrors checkMirWork's aggregate rule.
    let checkVerifyWork work () =
        if work.BoundAggregateWork then
            work.Queries.CheckWork(work.Cancellation, "verify-work", work.Queries.Limits.MaxMirWork)
        else
            work.Cancellation.ThrowIfCancellationRequested()

    let checkInferenceWork work () =
        work.Queries.CheckWork(work.Cancellation, "inference-work", work.Queries.Limits.MaxInferenceWork)

    /// The body execution of a request on one executor (T5.2): the canonical check and
    /// the canonical replay of worker charges stay on the calling thread's evaluation;
    /// workers record against the same `inference-work` limit and never touch the executor.
    let bodyExecutionOn
        (queries: QueryExecutor)
        cancellation
        (workers: WorkerBudget)
        (jobs: int)
        (checkWork: unit -> unit)
        : BodyExecutionInputs =
        { Workers = workers
          Jobs = jobs
          Cancellation = cancellation
          CheckWork = checkWork
          WorkerWork = BodyExecutionInputs.workerWork "inference-work" queries.Limits.MaxInferenceWork cancellation
          ReplayWork = fun charges -> queries.ReplayWorkOrRaise(cancellation, charges) }

    /// The body execution of one compilation work.
    let bodyExecution (work: CompilationWork) =
        bodyExecutionOn work.Queries work.Cancellation work.Workers work.Jobs (checkInferenceWork work)

    // Times this process ran the projection authority's factory (at most once).
    let private projectionAuthorityCreations = ref 0

    // The process's one projection signer and its trust (decision R6 of PERF-PRODUCTS-001):
    // created under the lazy value's lock by the first seal, reseal or admission of a bundle
    // this process signs, so a process whose requests seal nothing never generates the key.
    let private projectionAuthority =
        lazy
            (Threading.Interlocked.Increment projectionAuthorityCreations |> ignore
             ProjectionAuthority.createEphemeral ())

    /// The process's projection signer, created on first demand.
    let projectionSigner () = fst projectionAuthority.Value

    /// The trust of the process's projection signer; demanding it creates the signer.
    let projectionTrust () = snd projectionAuthority.Value

    /// Whether this process has created its projection signer.
    let projectionSignerCreated () = projectionAuthority.IsValueCreated

    /// How many projection signers this process created (0 or 1).
    let projectionSignerCreations () = projectionAuthorityCreations.Value

    let projectionCohort = ProjectionCohort.current

    let sourceFreeFailure =
        function
        | ConsumerDiagnostics diagnostics -> UserDiagnostics diagnostics
        | ConsumerCancelled -> CompilationCancelled
        | ConsumerCapacity capacity -> CompilationCapacity capacity
        | ConsumerInvariant problem -> CompilerInvariantFailure problem
        | ConsumerRequest problem -> InfrastructureFailure problem
        | problem -> InfrastructureFailure $"{problem}"

    let consumerFailure =
        function
        | UserDiagnostics diagnostics
        | PackageDiagnostics(_, diagnostics) -> ConsumerDiagnostics diagnostics
        | InfrastructureFailure message -> ConsumerVerification message
        | CompilerInvariantFailure problem -> ConsumerInvariant problem
        | CompilationCancelled -> ConsumerCancelled
        | CompilationCapacity capacity -> ConsumerCapacity capacity

    /// A failure creating a request's work on the source-free route: the request error keeps the
    /// session route's text (ConsumerRequest).
    let consumerRequestFailure =
        function
        | InfrastructureFailure problem -> ConsumerRequest problem
        | failure -> consumerFailure failure

    let projectDiagnostic category (problem: ProjectError) : Diagnostic =
        { Id = problem.Id
          Category = category
          Stage = "project"
          FileId = None
          Range = None
          Message = problem.Message
          Related = []
          Fixes = []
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

    // where.exe searches the current directory, then PATH. Resolve the fixed
    // executable name directly, observing the current PATH and files each time.
    let findWindowsLinker currentDirectory (searchPath: string) =
        seq {
            yield currentDirectory

            if not (isNull searchPath) then
                yield! searchPath.Split(';')
        }
        |> Seq.tryPick (fun directory ->
            try
                let path =
                    Path.GetFullPath(Path.Combine(directory.Trim('"'), "lld-link.exe"), currentDirectory)

                if File.Exists path then Some path else None
            with
            | :? ArgumentException
            | :? NotSupportedException
            | :? PathTooLongException -> None)

    // The PATH search runs once per (directory, PATH) value in a process once it finds clang; Windows
    // resolves the fixed name directly. A failed lookup is not remembered, so clang installed
    // later is found. The directory is part of the key because a relative PATH entry, and a
    // relative answer, resolve against it.
    let private linuxLinkers =
        Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal)

    /// The linker found for `searchPath`: the cached one, else `locate ()`, cached only when found.
    let internal memoizedLinker
        (cache: Collections.Concurrent.ConcurrentDictionary<string, string>)
        (searchPath: string)
        (locate: unit -> string option)
        =
        match cache.TryGetValue searchPath with
        | true, linker -> Some linker
        | false, _ -> locate () |> Option.map (fun linker -> cache.GetOrAdd(searchPath, linker))

    /// The native linker of `request`: lld-link from its directory and PATH on Windows, the
    /// first executable clang on its PATH elsewhere (what `which` finds, searched in process: a
    /// request PATH without `which` itself still finds its linker, PERF-VERIFY-001 T3.15).
    let findLinker (request: BuildRequest) =
        if OperatingSystem.IsWindows() then
            findWindowsLinker request.WorkingDirectory (BuildRequest.variable "PATH" request)
        else
            let searchPath =
                BuildRequest.variable "PATH" request |> Option.ofObj |> Option.defaultValue ""

            memoizedLinker linuxLinkers (request.WorkingDirectory + "\n" + searchPath) (fun () ->
                ChildProcess.searchPathFor request "clang")

    // The one toolchain identity route: the linker's leased SHA-256 (LK1).
    let toolchainIdentity linker =
        ToolchainFileLease.identity linker |> ContentHash.value |> Abi.toolchainIdentity

    let toolchainObservation linker =
        ToolchainObservation.create (toolchainIdentity linker)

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

    let private loadWorkspaceForLinker
        (request: BuildRequest)
        limits
        manifestPath
        loaderProfile
        target
        linker
        toolchain
        =
        // In-process callers (BuildRequest.ofProcess) may name a manifest relative to their directory.
        let manifestPath = BuildRequest.resolvePath request manifestPath

        match Loader.loadWithPolicy request.Cancellation limits manifestPath target loaderProfile toolchain with
        | Ok snapshot -> Ok(snapshot, linker)
        | Error problems -> Error(projectFailure problems)

    // The normal route delegates to the shared private helper after discovery;
    // qualification can supply an isolated host observation without changing
    // admission or launching it.
    let loadWorkspaceAtLinker (request: BuildRequest) limits manifestPath loaderProfile linker =
        match Target.admittedHost () with
        | Error problem -> Error(UserDiagnostics [ projectDiagnostic Unsupported problem ])
        | Ok target ->
            let linker = Path.GetFullPath(linker, request.WorkingDirectory)

            loadWorkspaceForLinker request limits manifestPath loaderProfile target linker (toolchainIdentity linker)

    let loadWorkspace (request: BuildRequest) limits manifestPath loaderProfile =
        match Target.admittedHost (), findLinker request with
        | Error problem, _ -> Error(UserDiagnostics [ projectDiagnostic Unsupported problem ])
        | _, None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
        | Ok target, Some linker ->
            loadWorkspaceForLinker request limits manifestPath loaderProfile target linker (toolchainIdentity linker)

    // UserDiagnostics carry file ids, not text, and a request root's file ids name its member
    // files. Presentation re-resolves them through the same host loader route; an empty list
    // (no host target, linker or loadable graph) leaves callers with structural rendering.
    let rootDiagnosticSource (request: BuildRequest) manifestPath : DiagnosticSource list =
        match Target.admittedHost (), findLinker request with
        | Ok target, Some linker ->
            Loader.load (BuildRequest.resolvePath request manifestPath) target "release" (toolchainIdentity linker)
            |> Result.map (fun snapshot -> Diagnostics.packageSources snapshot.Sources)
            |> Result.defaultValue []
        | _ -> []

    // Bounded MSVC layout search replaces AllDirectories enumeration of the
    // Visual Studio tree. The admitted x64 CRT is normally
    // VC/Tools/MSVC/<toolset>/lib/x64; onecore installations expose the same
    // runtime under lib/onecore/x64. Pick one highest toolset and keep its
    // runtime pair together; walking every VS file was hundreds of
    // milliseconds per fresh process. The bounded walk is observed on every
    // link (never kept for the process): a compile host must see a toolset
    // installed, updated or removed while it runs, as a fresh process would.
    /// The MSVC static CRT pair of the highest toolset under `roots` (Program Files directories).
    let stackProbeLibraryPathsIn (roots: string list) =
        (roots
         |> Seq.filter Directory.Exists
         |> Seq.collect (fun root ->
             let visualStudio = Path.Combine(root, "Microsoft Visual Studio")

             if Directory.Exists visualStudio then
                 Directory.EnumerateDirectories visualStudio
                 |> Seq.collect (fun edition ->
                     Directory.EnumerateDirectories edition
                     |> Seq.collect (fun sku ->
                         let msvc = Path.Combine(sku, "VC", "Tools", "MSVC")

                         if Directory.Exists msvc then
                             Directory.EnumerateDirectories msvc

                         else
                             Seq.empty))
             else
                 Seq.empty)
         |> Seq.sortWith (fun left right ->
             let parseVersion (path: string) =
                 match Version.TryParse(Path.GetFileName path) with
                 | true, value -> value
                 | false, _ -> Version(0, 0)

             let byVersion = (parseVersion right).CompareTo(parseVersion left)

             if byVersion <> 0 then
                 byVersion
             else
                 StringComparer.Ordinal.Compare(right, left))
         |> Seq.tryPick (fun version ->
             let normalCrt = Path.Combine(version, "lib", "x64")
             let oneCoreCrt = Path.Combine(version, "lib", "onecore", "x64")

             [ [ Path.Combine(normalCrt, "libcmt.lib")
                 Path.Combine(normalCrt, "libvcruntime.lib") ]
               [ Path.Combine(oneCoreCrt, "libcmt.lib")
                 Path.Combine(oneCoreCrt, "libvcruntime.lib") ] ]
             |> List.tryFind (List.forall File.Exists))
         |> function
             | Some paths -> paths
             | None -> [])

    let private stackProbeLibraryPaths () =
        stackProbeLibraryPathsIn
            [ Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
              Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) ]

    let compilerRuntimePath linkerPath =
        let root =
            Directory.GetParent(Path.GetDirectoryName(AbsolutePath.normalize linkerPath)).FullName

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
        // Float remainder, rounding and fused multiply-add may become C library calls.
        // They come from the self-initialising ucrtbase.dll (import library): Buk's own
        // entry point never runs the static CRT's initialisation, so a static libucrt
        // routine that reports a domain error (for example fmod(x, 0)) would touch
        // uninitialised per-thread CRT state.
        |> fun libraries -> libraries @ [ Path.Combine(versionRoot, "ucrt", "x64", "ucrt.lib") ]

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

    // Discovery runs once per original create/verify observation point. The
    // Visual Studio CRT probe stays process-lazy; it walks only MSVC toolset
    // lib/x64 paths. SDK occurrences are observed individually, including
    // repeats, and stop at the first invalid input.
    let private resolvedSystemLibraries (target: TargetIdentity) linker =
        if target.Triple = "x86_64-pc-windows-msvc" then
            (compilerRuntimePath linker |> Option.toList)
            @ stackProbeLibraryPaths ()
            @ systemLibraryPaths ()
        else
            []

    // `identity` is the lease reader when hashes are captured (plan creation), None at verification.
    let private resolvedSdkLibraries (identity: (string -> ContentHash) option) (target: TargetIdentity) inputs order =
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
                            AbsolutePath.normalize path |> ignore
                        | SystemLibrary, None, Some name when target.Triple <> "x86_64-unknown-linux-gnu" ->
                            let path = sdkLibraryPath name

                            let identity = identity |> Option.bind (fun identity -> path |> Option.map identity)

                            libraries.Add
                                { InputId = id
                                  SdkName = name
                                  Path = path
                                  Identity = identity }

                            stopped <- path.IsNone
                        | _ -> ()

        List.ofSeq libraries

    // `identity` is the ToolchainFileLease reader of this link: a held scope's in a build.
    let createLinkPlanManyWithNativeAccounted
        (identity: string -> ContentHash)
        (queries: QueryExecutor option)
        (observation: ToolchainObservation option)
        target
        linker
        objects
        output
        inputs
        order
        runtime
        =
        // System discovery/hashing precedes runtime normalization as before. SDK
        // discovery follows successful normalization; hashing records the selected
        // SDK bytes for the same pre-launch freshness check as file-native inputs.
        let run name compute =
            match queries with
            | Some executor -> executor.Measure(name, compute)
            | None -> compute ()

        let system =
            run "link-system-discover" (fun () -> resolvedSystemLibraries target linker)

        let hashes = run "link-system-hash" (fun () -> system |> List.map identity)

        LinkPlan.canonicalRuntimePlan runtime
        |> Result.bind (fun runtime ->
            let sdk =
                run "link-sdk-discover" (fun () -> resolvedSdkLibraries (Some identity) target inputs order)

            run "link-plan-create" (fun () ->
                let create =
                    match observation with
                    | Some observed -> LinkPlan.createManyWithNativeForToolchain observed
                    | None -> LinkPlan.createManyWithNative identity

                create
                    { SystemLibraryPaths = system
                      SystemLibraryHashes = hashes
                      SdkLibraries = sdk }
                    target
                    linker
                    objects
                    output
                    inputs
                    order
                    runtime))

    let createLinkPlanManyWithNative target linker objects output inputs order runtime =
        createLinkPlanManyWithNativeAccounted
            ToolchainFileLease.identity
            None
            None
            target
            linker
            objects
            output
            inputs
            order
            runtime

    let createLinkPlanMany target linker objects output =
        createLinkPlanManyWithNative target linker objects output [] [] { Payloads = [] }
        |> Result.defaultWith invalidOp

    let createLinkPlan target linker objectPath output =
        createLinkPlanMany target linker [ objectPath ] output

    let internal verifyLinkPlanWith identity (plan: LinkPlan) =
        // Rediscover selected paths at verification, but do not hash eagerly: the
        // lower admission checks bytes at their original first-error position.
        let system = resolvedSystemLibraries plan.Target plan.LinkerPath
        let sdk = resolvedSdkLibraries None plan.Target plan.NativeInputs plan.NativeOrder

        LinkPlan.verify
            identity
            { SystemLibraryPaths = system
              SystemLibraryHashes = plan.SystemLibraryHashes
              SdkLibraries = sdk }
            plan

    let verifyLinkPlan plan =
        verifyLinkPlanWith ToolchainFileLease.identity plan

    let verifyLinkPlanForToolchain identity expectedToolchainIdentity plan =
        verifyLinkPlanWith identity plan
        |> Result.bind (fun verified ->
            let actual = LinkPlan.value verified

            if LinkPlan.matchesToolchainIdentity expectedToolchainIdentity actual then
                Ok verified
            else
                Error "LNK013 linker identity differs from the admitted toolchain")

    let measureJsonOptions () =
        JsonSerializerOptions(WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase)

    let measureQuery (record: QueryRecord) : MeasureQueryV1 =
        { Key = record.Key
          Dependencies = record.Dependencies
          Fingerprint = record.Fingerprint |> Option.map ContentHash.value
          Disposition = string record.Disposition
          Why = record.Why
          InclusiveMilliseconds = record.InclusiveMilliseconds
          ExclusiveMilliseconds = record.ExclusiveMilliseconds
          FingerprintMilliseconds = record.FingerprintMilliseconds
          AllocatedBytes = record.AllocatedBytes
          EvaluationCount = record.EvaluationCount }

    let measurePhase (record: PhaseRecord) : MeasurePhaseV1 =
        { Name = record.Name
          InclusiveMilliseconds = record.InclusiveMilliseconds
          ExclusiveMilliseconds = record.ExclusiveMilliseconds
          FingerprintMilliseconds = record.FingerprintMilliseconds
          AllocatedBytes = record.AllocatedBytes
          CallCount = record.CallCount
          Disposition = record.Disposition }

    let measureCounters (values: (string * int64) list) =
        values
        |> List.map (fun (name, value) -> { Name = name; Value = value })
        |> List.toArray

    /// JIT and GC counters of this process since it started (absolute values, not deltas).
    type ProcessRuntimeCounters =
        { JitCompiledMethods: int64
          JitMilliseconds: float
          GcGen0Collections: int
          GcGen1Collections: int
          GcGen2Collections: int
          GcPauseMilliseconds: float }

    let processRuntimeCounters () : ProcessRuntimeCounters =
        { JitCompiledMethods = System.Runtime.JitInfo.GetCompiledMethodCount false
          JitMilliseconds = (System.Runtime.JitInfo.GetCompilationTime false).TotalMilliseconds
          GcGen0Collections = GC.CollectionCount 0
          GcGen1Collections = GC.CollectionCount 1
          GcGen2Collections = GC.CollectionCount 2
          GcPauseMilliseconds = GC.GetTotalPauseDuration().TotalMilliseconds }

    let writeMeasureSample (path: string) (sample: MeasureSampleV1) =
        let directory = Path.GetDirectoryName path

        if not (String.IsNullOrEmpty directory) then
            Directory.CreateDirectory directory |> ignore

        File.WriteAllText(path, JsonSerializer.Serialize(sample, measureJsonOptions ()))

    let compilerFailureText failure =
        match failure with
        | UserDiagnostics diagnostics
        | PackageDiagnostics(_, diagnostics) ->
            diagnostics
            |> Diagnostics.order
            |> List.map Diagnostics.render
            |> String.concat Environment.NewLine
        | InfrastructureFailure message -> message
        | CompilerInvariantFailure message -> $"internal compiler error: {message}"
        | CompilationCancelled -> "compilation cancelled"
        | CompilationCapacity capacity -> $"{capacity.Limit} limit {capacity.Maximum} exceeded at {capacity.Key}"
