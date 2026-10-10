// What this file is:
// CompilationHost.
// What it does:
// Compiler request and process trust setup, including measured CompilationWork admission; each
// CompilationWork owns its session's ImportAdmission table.
// Why and how:
// Keeps fresh QueryExecutor work and process-scoped signer/trust lifetimes separate; maps domain failures at host boundaries.
// Opt-in measurement reuses that work executor so native/package spans share one accounting owner.
// Native discovery observes current paths; one bounded live-file lease amortizes linker hashing without weakening prelaunch checks.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Json
open System.Runtime.InteropServices
open Microsoft.Win32.SafeHandles
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax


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
            Cancellation: System.Threading.CancellationToken
            Queries: QueryExecutor
            BoundAggregateWork: bool
            /// Bundles admitted in this session; each is admitted once and shared by its consumers.
            Imports: ImportAdmission.Session
            /// Per-(package, target) attribution of aggregate mir-work (aggregate sessions only).
            Attribution: WorkAttribution
        }

    let compilationWorkMeasured cancellation limits measure =
        { Cancellation = cancellation
          Queries = QueryExecutor(limits, measure = measure)
          BoundAggregateWork = false
          Imports = ImportAdmission.create ()
          Attribution = WorkAttribution() }

    let compilationWork cancellation limits =
        compilationWorkMeasured cancellation limits false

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
        | ConsumerInvariant problem -> CompilerInvariantFailure problem
        | problem -> InfrastructureFailure $"{problem}"

    let consumerFailure =
        function
        | UserDiagnostics diagnostics
        | PackageDiagnostics(_, diagnostics) -> ConsumerDiagnostics diagnostics
        | InfrastructureFailure message -> ConsumerVerification message
        | CompilerInvariantFailure problem -> ConsumerInvariant problem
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

    let private discoverLinker () =
        if OperatingSystem.IsWindows() then
            findWindowsLinker (Directory.GetCurrentDirectory()) (Environment.GetEnvironmentVariable "PATH")
        else
            let located = ChildProcess.run (ProcessStartInfo("which", "clang"))

            if located.ExitCode = 0 then
                located.StandardOutput.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                |> Array.tryHead
            else
                None

    let findLinker () = discoverLinker ()

    let toolchainIdentity linker =
        // Native requests repeatedly fingerprint the linker. Stream its bytes so
        // each request does not allocate a linker-sized object on the managed heap.
        use linkerStream = File.OpenRead linker

        let linkerHash = ContentHash.ofStream linkerStream |> ContentHash.value

        Abi.toolchainIdentity linkerHash

    let toolchainObservation linker =
        ToolchainObservation.create (toolchainIdentity linker)

    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type private FileIdentity =
        { Volume: uint64
          Low: uint64
          High: uint64 }

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool private GetFileInformationByHandleEx(
        SafeFileHandle handle,
        int informationClass,
        FileIdentity& information,
        uint32 size
    )

    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)>]
    extern uint32 private GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint32 size, uint32 flags)

    let private localFileIdentity linker (stream: FileStream) =
        if not (OperatingSystem.IsWindows()) then
            None
        else
            let supplied = Path.GetFullPath linker

            let supplied =
                if supplied.StartsWith("\\\\?\\", StringComparison.Ordinal) then
                    supplied.Substring 4
                else
                    supplied

            let path = StringBuilder(512)

            let length =
                GetFinalPathNameByHandleW(stream.SafeFileHandle, path, uint32 path.Capacity, 0u)

            let name = path.ToString()
            // Qualify local fixed drives only; unknown/remote providers hash freshly.
            // File ids identify the file, not its alternate data streams.
            if
                supplied.IndexOf(':', 2) >= 0
                || length = 0u
                || length >= uint32 path.Capacity
                || not (name.StartsWith("\\\\?\\", StringComparison.Ordinal))
                || name.Length < 7
                || name[5] <> ':'
                || name.IndexOf(':', 6) >= 0
            then
                None
            elif DriveInfo(Path.GetPathRoot(name.Substring 4)).DriveType <> DriveType.Fixed then
                None
            else
                let mutable identity = Unchecked.defaultof<FileIdentity>
                // FILE_ID_INFO: volume serial followed by a 128-bit file id.
                if
                    GetFileInformationByHandleEx(stream.SafeFileHandle, 18, &identity, 24u)
                    && (identity.Low <> 0UL || identity.High <> 0UL)
                then
                    Some identity
                else
                    None

    // A one-second absolute lease amortizes concurrent host requests. FileShare.Read
    // prevents byte mutation while the retained handle lives. A fresh handle/file-id
    // comparison observes PATH and junction changes; timestamps are never evidence.
    // Idle pins expire too, so a long-lived host does not prevent toolchain upgrades.
    type PinnedToolchainFingerprints() =
        let gate = obj ()
        let mutable retained: (FileIdentity * FileStream * string * int64) option = None
        let mutable disposed = false
        let mutable computations = 0

        let release () =
            retained |> Option.iter (fun (_, stream, _, _) -> stream.Dispose())
            retained <- None

        let expire () =
            match retained with
            | Some(_, _, _, started) when Stopwatch.GetElapsedTime(started) >= TimeSpan.FromSeconds 1.0 -> release ()
            | _ -> ()

        let timer = new Threading.Timer((fun _ -> lock gate expire), null, 100, 100)

        member _.Identity linker =
            let stream = File.OpenRead linker
            let mutable transferred = false

            try
                // Probe this private live handle outside the gate: a slow provider
                // must not prevent the timer from releasing an unrelated idle pin.
                let identity = localFileIdentity linker stream

                lock gate (fun () ->
                    if disposed then
                        raise (ObjectDisposedException "PinnedToolchainFingerprints")

                    expire ()

                    match identity, retained with
                    | Some current, Some(previous, _, value, _) when current = previous -> value
                    | _ ->
                        release ()

                        let value =
                            ContentHash.ofStream stream |> ContentHash.value |> Abi.toolchainIdentity

                        computations <- computations + 1

                        match identity with
                        | Some current ->
                            retained <- Some(current, stream, value, Stopwatch.GetTimestamp())
                            transferred <- true
                        | None -> ()

                        value)
            finally
                if not transferred then
                    stream.Dispose()

        member _.DigestComputations = lock gate (fun () -> computations)
        member _.Release() = lock gate release

        interface IDisposable with
            member _.Dispose() =
                timer.Dispose()

                lock gate (fun () ->
                    disposed <- true
                    release ())

    let private hostFingerprints = new PinnedToolchainFingerprints()

    let hostToolchainIdentity linker = hostFingerprints.Identity linker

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

    let private loadWorkspaceForLinker cancellation limits manifestPath loaderProfile target linker toolchain =
        match Loader.loadWithPolicy cancellation limits manifestPath target loaderProfile toolchain with
        | Ok snapshot -> Ok(snapshot, Path.GetFullPath linker)
        | Error problems -> Error(projectFailure problems)

    // The normal route delegates to the shared private helper after discovery;
    // qualification can supply an isolated host observation without changing
    // admission or launching it.
    let loadWorkspaceAtLinker cancellation limits manifestPath loaderProfile linker =
        match Target.admittedHost () with
        | Error problem -> Error(UserDiagnostics [ projectDiagnostic Unsupported problem ])
        | Ok target ->
            let linker = Path.GetFullPath linker

            loadWorkspaceForLinker
                cancellation
                limits
                manifestPath
                loaderProfile
                target
                linker
                (toolchainIdentity linker)

    let loadWorkspace cancellation limits manifestPath loaderProfile =
        match Target.admittedHost (), findLinker () with
        | Error problem, _ -> Error(UserDiagnostics [ projectDiagnostic Unsupported problem ])
        | _, None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
        | Ok target, Some linker ->
            loadWorkspaceForLinker
                cancellation
                limits
                manifestPath
                loaderProfile
                target
                linker
                (hostToolchainIdentity linker)

    // UserDiagnostics carry file ids, not text, and a request root's file ids name its member
    // files. Presentation re-resolves them through the same host loader route; an empty list
    // (no host target, linker or loadable graph) leaves callers with structural rendering.
    let rootDiagnosticSource manifestPath : DiagnosticSource list =
        match Target.admittedHost (), findLinker () with
        | Ok target, Some linker ->
            Loader.load manifestPath target "release" (hostToolchainIdentity linker)
            |> Result.map (fun snapshot -> Diagnostics.packageSources snapshot.Sources)
            |> Result.defaultValue []
        | _ -> []

    // Bounded MSVC layout search replaces AllDirectories enumeration of the
    // Visual Studio tree. The admitted x64 CRT is normally
    // VC/Tools/MSVC/<toolset>/lib/x64; onecore installations expose the same
    // runtime under lib/onecore/x64. Pick one highest toolset and keep its
    // runtime pair together; walking every VS file was hundreds of
    // milliseconds per fresh process.
    let stackProbeLibraryPaths =
        lazy
            ([ Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
               Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) ]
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
            @ stackProbeLibraryPaths.Value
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

    let createLinkPlanManyWithNativeAccounted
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

        let hashes =
            run "link-system-hash" (fun () -> system |> List.map (File.ReadAllBytes >> ContentHash.ofBytes))

        LinkPlan.canonicalRuntimePlan runtime
        |> Result.bind (fun runtime ->
            let sdk =
                run "link-sdk-discover" (fun () -> resolvedSdkLibraries true target inputs order)

            run "link-plan-create" (fun () ->
                let create =
                    match observation with
                    | Some observed -> LinkPlan.createManyWithNativeForToolchain observed
                    | None -> LinkPlan.createManyWithNative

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
        createLinkPlanManyWithNativeAccounted None None target linker objects output inputs order runtime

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

    let verifyLinkPlanForToolchain expectedToolchainIdentity plan =
        verifyLinkPlan plan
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
