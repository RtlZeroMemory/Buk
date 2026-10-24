// What this file is:
// NativeBuild.
// What it does:
// Native build, package, archive, library preparation (`bukc prepare`: compile library packages into
// the attached store without writing outputs) and opt-in nested timing of that path.
// Why and how:
// Uses one build implementation, deterministic package ordering and existing staging/process cleanup behavior.
// One outer native file lease also owns linker observations through complete root publication.
// Nested memo/driver consumers borrow its status; unqualified native images emit fresh and publish no physical receipts.
// Authenticated unchanged-root reuse requires full immutable import-content identity and replays
// completed preparation/physical work; authority brackets and linking remain ordinary, and semantic inspections share a captured lazy compilation.
// BuildOptions.Inspect asks for both LLVM texts up front: the build's one emission renders them (on an
// executable-store hit the captured inspection compile is that emission); without it no text is rendered.
// Published objects, interfaces and runtime payloads are written only when their bytes change (length,
// then SHA-256 of the existing file). The linker starts without LINK and _LINK_ (decision LK1b), so
// its verified arguments are everything it is told. A closed link plan (LinkPlan.closed) with an
// enabled store is keyed by every file the plan and its leases bind and everything the linker is
// told; when its completed-link receipt (decision XR1) matches and the existing executable and
// payloads hash equal to it, verification, the linker and the payload copies are skipped; any
// other build links build-private copies of its objects into a build-private executable, copies
// it into place and publishes a receipt of the bytes its own linker wrote and the leased payload
// sources it copied, so no other writer of the outputs can make a receipt match its files
// (PERF-PRODUCTS-001 R53). One per-output store lock spans the object writes, the receipt check,
// the link and the publication (R39). Admission, authority brackets and the physical compile
// always precede the receipt check.
// One single-request observation scope supplies immutable facts to explicit Service/CLI/test capture;
// absent observers add no hashing or IO and never alter the ordinary plan or receipt route.
// A root that fails to bind without authority it requested reports PRJ032 instead of the cascade.
// Child processes (linker, measured executable) drain both output pipes concurrently through ChildProcess
// and receive exactly the request's environment. Each entry has a request-taking `...For` form (Program,
// the compile host); the plain forms run as this process's request (BuildRequest.ofProcess).
// Measurement reuses CompilationWork's QueryExecutor so package, render and link costs are not confused with session queryBaseline.
// buk.lock is written only by `resolve` and the build-routed `build` and `package`; the `--locked` modes verify it and measurement ignores it, never rewriting it.
namespace Buk.Compiler

open System
open System.Collections.Concurrent
open System.Collections.Frozen
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

/// Immutable physical link facts; public getters also make explicit capture portable.
type NativeLinkObjectObservation =
    { PublishedPath: string
      LinkedPath: string
      PublishedSha256: string
      LinkedSha256: string }

type NativeLinkInputObservation =
    { Dependency: string
      Id: string
      Kind: string
      Path: string option
      RecordedSha256: string
      CurrentSha256: string option }

type NativeLinkOrderObservation = { Kind: string; InputIds: string list }

type NativeLinkSystemLibraryObservation =
    { Path: string
      RecordedSha256: string
      CurrentSha256: string }

type NativeLinkSdkLibraryObservation =
    { Occurrence: int
      InputId: string
      SdkName: string
      Path: string option
      RecordedSha256: string option
      CurrentSha256: string option }

type NativeLinkPayloadObservation =
    { Id: string
      SourcePath: string
      Destination: string
      DeployedPath: string
      Loader: string
      RecordedSha256: string
      SourceSha256: string
      DeployedSha256: string option }

type NativeLinkObservation =
    { State: string
      OutputPath: string
      LinkedOutputPath: string
      CodegenIdentity: string
      Objects: NativeLinkObjectObservation list
      NativeInputs: NativeLinkInputObservation list
      NativeOrder: NativeLinkOrderObservation list
      SystemLibraries: NativeLinkSystemLibraryObservation list
      SdkLibraries: NativeLinkSdkLibraryObservation list
      RuntimePayloads: NativeLinkPayloadObservation list
      Arguments: string list
      LinkerPath: string
      LinkerSha256: string
      ExitCode: int option
      StandardOutput: string option
      StandardError: string option
      ExecutableSha256: string option }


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
    let private writeOutput (destination: string) (bytes: ImmutableBytes) (hash: unit -> byte array) =
        if not (holds destination (int64 bytes.Length) hash) then
            use stream = File.Create destination
            stream.Write(bytes.AsSpan())

    // `hash` is the SHA-256 of `source`, computed at most once by its caller.
    let private copyHashedOutput (source: string) (hash: unit -> byte array) (destination: string) =
        if not (holds destination (FileInfo source).Length hash) then
            File.Copy(source, destination, true)

    let private copyOutput (source: string) (destination: string) =
        copyHashedOutput source (fun () -> fileHash source) destination

    // Variables the MSVC-compatible linker (lld-link, link.exe) prepends or appends to its
    // command line, including `@response` files that no plan verification or lease observes.
    let private linkerArgumentVariables = [ "LINK"; "_LINK_" ]

    // The linker's request: the build's request with the argument variables removed from its
    // environment (decision LK1b; names compare case-insensitively, as on Windows), so the verified
    // arguments (LNK006) are everything the linker is told.
    let internal linkerRequest (request: BuildRequest) =
        let environment = Dictionary<string, string>(BuildRequest.environmentComparer)

        for variable in request.Environment do
            if
                not (
                    linkerArgumentVariables
                    |> List.exists (fun name -> String.Equals(variable.Key, name, StringComparison.OrdinalIgnoreCase))
                )
            then
                environment.Add(variable.Key, variable.Value)

        { request with
            Environment =
                environment.ToFrozenDictionary(BuildRequest.environmentComparer) :> IReadOnlyDictionary<string, string> }

    // The one linker launch of a plan for a linker request: its path, canonical arguments and
    // exactly that request's environment, the block ChildProcess.run gives the linker. The receipt
    // key hashes this same start's environment (PERF-PRODUCTS-001 R16).
    let internal linkerStart (request: BuildRequest) (plan: LinkPlan) =
        let start = ProcessStartInfo(plan.LinkerPath)

        for argument in plan.Arguments do
            start.ArgumentList.Add argument

        start.Environment.Clear()

        for variable in request.Environment do
            start.Environment[variable.Key] <- variable.Value

        start

    /// Test hook: called with an event and the executable path on the receipt route
    /// ("output-lock-contended" when the per-output lock is found held, "linked" between a link
    /// and its receipt publication), so a test can interleave two builds deterministically.
    let mutable internal linkHook: string -> string -> unit = fun _ _ -> ()

    type private LinkObservationScope =
        { OutputRoot: string
          Claimed: int ref
          Record: (unit -> NativeLinkObservation) -> unit }

    let private linkObservationScope = AsyncLocal<LinkObservationScope option>()

    /// One build to this absolute output root claims the scope. Nested and concurrent requests
    /// to other outputs cannot inherit it; each request captures its observer once. Observer
    /// failures return separately after the action, without changing or replacing its result
    /// or exception. The caller can report those failures after a successful build.
    let internal withLinkObserver (outputRoot: string) record action =
        if not (Path.IsPathFullyQualified outputRoot) then
            invalidArg (nameof outputRoot) "a link observation scope requires an absolute output root"

        let failures = ConcurrentQueue<exn>()
        let previous = linkObservationScope.Value

        linkObservationScope.Value <-
            Some
                { OutputRoot = AbsolutePath.normalize outputRoot
                  Claimed = ref 0
                  Record =
                    fun snapshot ->
                        try
                            record (snapshot ())
                        with failure ->
                            failures.Enqueue failure }

        let result =
            try
                action ()
            finally
                linkObservationScope.Value <- previous

        result, (failures.ToArray() |> Array.toList)

    /// Explicit evidence transport for the same scoped observer; ordinary callers do no extra IO.
    let withLinkEvidence (outputRoot: string) (evidencePath: string) (action: unit -> Result<'T, CompilerFailure>) =
        let normalized =
            if
                not (Path.IsPathFullyQualified outputRoot)
                || not (Path.IsPathFullyQualified evidencePath)
            then
                Error(InfrastructureFailure "native evidence requires absolute output and evidence paths")
            else
                try
                    Ok(AbsolutePath.normalize outputRoot, AbsolutePath.normalize evidencePath)
                with
                | :? ArgumentException as error ->
                    Error(InfrastructureFailure $"native link evidence path: {error.Message}")
                | :? PathTooLongException as error ->
                    Error(InfrastructureFailure $"native link evidence path: {error.Message}")

        normalized
        |> Result.bind (fun (outputRoot, evidencePath) ->
            let observations = ResizeArray<NativeLinkObservation>()
            let result, failures = withLinkObserver outputRoot observations.Add action

            match result with
            | Error failure when observations.Count = 0 || not failures.IsEmpty -> Error failure
            | Ok _ when not failures.IsEmpty ->
                Error(
                    InfrastructureFailure(
                        "native link observer failed: "
                        + String.concat "; " (failures |> List.map _.Message)
                    )
                )
            | _ ->
                let written =
                    try
                        let protectedPaths =
                            [ for row in observations do
                                  yield row.OutputPath
                                  yield row.LinkedOutputPath
                                  yield row.LinkerPath

                                  for item in row.Objects do
                                      yield item.PublishedPath
                                      yield item.LinkedPath

                                  for input in row.NativeInputs do
                                      yield! input.Path |> Option.toList

                                  for library in row.SystemLibraries do
                                      yield library.Path

                                  for library in row.SdkLibraries do
                                      yield! library.Path |> Option.toList

                                  for payload in row.RuntimePayloads do
                                      yield payload.SourcePath
                                      yield payload.DeployedPath ]

                        if
                            protectedPaths
                            |> List.exists (fun path ->
                                BuildRequest.environmentComparer.Equals(
                                    AbsolutePath.normalize path,
                                    AbsolutePath.normalize evidencePath
                                ))
                        then
                            Error(InfrastructureFailure "native evidence cannot overwrite a linked input or output")
                        else
                            let directory = Path.GetDirectoryName evidencePath

                            if not (String.IsNullOrEmpty directory) then
                                Directory.CreateDirectory directory |> ignore

                            File.WriteAllText(
                                evidencePath,
                                JsonSerializer.Serialize(
                                    observations.ToArray(),
                                    JsonSerializerOptions(WriteIndented = true)
                                )
                            )

                            Ok()
                    with
                    | :? IOException as error ->
                        Error(InfrastructureFailure $"native link evidence IO: {error.Message}")
                    | :? UnauthorizedAccessException as error ->
                        Error(InfrastructureFailure $"native link evidence access: {error.Message}")
                    | :? ArgumentException as error ->
                        Error(InfrastructureFailure $"native link evidence path: {error.Message}")

                match result with
                | Error failure -> Error failure
                | Ok value -> written |> Result.map (fun () -> value))

    let private claimObserver (scope: LinkObservationScope option) (outputRoot: string) =
        scope
        |> Option.bind (fun scope ->
            if
                BuildRequest.environmentComparer.Equals(scope.OutputRoot, outputRoot)
                && Interlocked.CompareExchange(&scope.Claimed.contents, 1, 0) = 0
            then
                Some scope.Record
            else
                None)

    let private nativeKindName =
        function
        | SystemLibrary -> "system"
        | StaticArchive -> "static"
        | ImportLibrary -> "import"
        | DynamicLibrary -> "dynamic"
        | ObjectFile -> "object"
        | AppleFramework -> "framework"

    /// The completed-link receipt key (decision XR1) of a closed plan: everything the plan and
    /// the link scope's leases bind (every file a closed plan names) and everything the linker is
    /// told (its arguments and start environment). `identity` is the link scope's lease reader; the files the plan
    /// recorded at load (linker, native inputs, payload sources) are bound both by their
    /// recorded and by their current leased identity, so a file changed since load (which
    /// verification would refuse) can never match a receipt published after a verified link.
    let internal linkReceiptKey
        (identity: string -> ContentHash)
        (executableKey: ContentHash)
        (plan: LinkPlan)
        (objects: (string * byte array) list)
        (start: ProcessStartInfo)
        =
        let text = StringBuilder()

        // Length-prefixed fields keep the text unambiguous for any field content.
        let field (name: string) (value: string) =
            let value = if isNull value then "" else value

            text.Append(name).Append('=').Append(value.Length).Append(':').Append(value).Append('\n')
            |> ignore

        let optional value = value |> Option.defaultValue ""
        let hash = ContentHash.value

        field "schema" "buk.link-receipt.v1"
        field "compiler" CompilerBuildIdentity.value.Value
        field "compiler-image" CompilerBuildIdentity.physicalImage.Value
        field "executable-key" (hash executableKey)
        field "target" $"{plan.Target.Triple}|{plan.Target.DataLayout}|{plan.Target.LinkerKind}"
        field "entry" plan.EntrySymbol
        field "linker" start.FileName
        field "linker-recorded" (plan.LinkerIdentity |> Option.map hash |> optional)
        field "linker-current" (hash (identity plan.LinkerPath))

        for argument in start.ArgumentList do
            field "argument" argument

        for path, bytes in objects do
            field "object" path
            field "object-hash" (Convert.ToHexString(bytes).ToLowerInvariant())

        for path, expected in List.zip plan.SystemLibraryPaths plan.SystemLibraryHashes do
            field "system-library" path
            field "system-library-hash" (hash expected)

        for library in plan.SdkLibraries do
            field "sdk-input" library.InputId
            field "sdk-name" library.SdkName
            field "sdk-path" (optional library.Path)
            field "sdk-hash" (library.Identity |> Option.map hash |> optional)

        for input in plan.NativeInputs do
            field "native-dependency" input.Dependency
            field "native-id" input.Id
            field "native-kind" (nativeKindName input.Kind)
            field "native-path" (optional input.Path)
            field "native-sdk" (optional input.SdkName)
            field "native-recorded" (hash input.Identity)
            field "native-current" (input.Path |> Option.map (identity >> hash) |> optional)

        for item in plan.NativeOrder do
            match item with
            | NativeInput id -> field "order-input" id
            | NativeWholeArchive id -> field "order-whole-archive" id
            | NativeGroup ids ->
                field "order-group" (string ids.Length)

                for id in ids do
                    field "order-group-member" id

        for payload in plan.Runtime.Payloads do
            field "payload-id" payload.Id
            field "payload-source" payload.SourcePath
            field "payload-destination" payload.Destination
            field "payload-loader" payload.Loader
            field "payload-recorded" (hash payload.Identity)
            field "payload-current" (hash (identity payload.SourcePath))

        field "output" plan.OutputPath

        for name in
            start.Environment.Keys
            |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right)) do
            field "environment" name
            field "environment-value" start.Environment[name]

        ContentHash.ofString (text.ToString())

    // A receipt identity: the file's SHA-256, as the toolchain lease records file identities.
    let private fileIdentity (path: string) =
        use stream = File.OpenRead path
        ContentHash.ofStream stream

    // Project only immutable values. Arguments supply the actual object order; the plan's
    // published/staged pairs and resolved ObjectFile inputs witness each argument's origin.
    let private linkObservation state identity (published: LinkPlan) (linked: LinkPlan) start result =
        let arguments, linker =
            match start with
            | Some(start: ProcessStartInfo) -> Seq.toList start.ArgumentList, start.FileName
            | None -> linked.Arguments, linked.LinkerPath

        let paths =
            List.zip published.ObjectPaths linked.ObjectPaths
            @ (published.NativeInputs
               |> List.choose (fun input ->
                   match input.Kind, input.Path with
                   | ObjectFile, Some path ->
                       let path = AbsolutePath.normalize path
                       Some(path, path)
                   | _ -> None))

        let hash path = ContentHash.value (fileIdentity path)

        let objects =
            arguments
            |> List.choose (fun argument ->
                paths
                |> List.tryFind (fun (_, linkedPath) -> String.Equals(argument, linkedPath, StringComparison.Ordinal))
                |> Option.map (fun (publishedPath, linkedPath) ->
                    { PublishedPath = publishedPath
                      LinkedPath = linkedPath
                      PublishedSha256 = hash publishedPath
                      LinkedSha256 = hash linkedPath }))

        { State = state
          OutputPath = published.OutputPath
          LinkedOutputPath = linked.OutputPath
          CodegenIdentity = identity
          Objects = objects
          NativeInputs =
            published.NativeInputs
            |> List.map (fun input ->
                { Dependency = input.Dependency
                  Id = input.Id
                  Kind = nativeKindName input.Kind
                  Path = input.Path
                  RecordedSha256 = ContentHash.value input.Identity
                  CurrentSha256 = input.Path |> Option.map hash })
          NativeOrder =
            published.NativeOrder
            |> List.map (function
                | NativeInput id -> { Kind = "input"; InputIds = [ id ] }
                | NativeGroup ids -> { Kind = "group"; InputIds = ids }
                | NativeWholeArchive id ->
                    { Kind = "whole-archive"
                      InputIds = [ id ] })
          SystemLibraries =
            List.zip published.SystemLibraryPaths published.SystemLibraryHashes
            |> List.map (fun (path, expected) ->
                { Path = path
                  RecordedSha256 = ContentHash.value expected
                  CurrentSha256 = hash path })
          SdkLibraries =
            published.SdkLibraries
            |> List.mapi (fun occurrence library ->
                { Occurrence = occurrence
                  InputId = library.InputId
                  SdkName = library.SdkName
                  Path = library.Path
                  RecordedSha256 = library.Identity |> Option.map ContentHash.value
                  CurrentSha256 = library.Path |> Option.map hash })
          RuntimePayloads =
            published.Runtime.Payloads
            |> List.map (fun payload ->
                let destination =
                    Path.GetFullPath(payload.Destination, Path.GetDirectoryName published.OutputPath)

                { Id = payload.Id
                  SourcePath = payload.SourcePath
                  Destination = payload.Destination
                  DeployedPath = destination
                  Loader = payload.Loader
                  RecordedSha256 = ContentHash.value payload.Identity
                  SourceSha256 = hash payload.SourcePath
                  // Ordinary completion precedes deployment; reuse observes existing deployed bytes.
                  DeployedSha256 =
                    if File.Exists destination then
                        Some(hash destination)
                    else
                        None })
          Arguments = arguments
          LinkerPath = linker
          LinkerSha256 = hash linker
          ExitCode = result |> Option.map (fun (result: CapturedProcess) -> result.ExitCode)
          StandardOutput = result |> Option.map _.StandardOutput
          StandardError = result |> Option.map _.StandardError
          ExecutableSha256 =
            if
                (state = "completed" || state = "receipt-reused")
                && File.Exists linked.OutputPath
            then
                Some(hash linked.OutputPath)
            else
                None }

    // True when `path` is a plain file whose SHA-256 is `expected`.
    let private fileHolds (path: string) (expected: ContentHash) =
        try
            File.Exists path && fileIdentity path = expected
        with
        | :? IOException
        | :? UnauthorizedAccessException -> false

    let private recordObservation observer state identity published linked start result =
        observer
        |> Option.iter (fun record -> record (fun () -> linkObservation state identity published linked start result))

    // Both ordinary builds and source-free consumers launch through this one request-owned runner.
    let private executeLink request record (start: ProcessStartInfo) =
        let linked = ChildProcess.run request start
        record linked

        if linked.ExitCode <> 0 then
            Error(
                InfrastructureFailure
                    $"LNK006 linker failed ({linked.ExitCode}): {linked.StandardOutput}{linked.StandardError}"
            )
        else
            Ok()

    /// Physical instrumentation guard shared by prepared builds, the source-free link entry and
    /// hostile artifact tests. Under the oracle every emitted partition, support or bucket,
    /// carries the mode anchor (support defines or requires it, LlvmDeclarations.declareAbiAnchors;
    /// a bucket requires it, LlvmDeclarations.declarePartitionMode), so every non-empty Buk object
    /// must carry it (ORC002). An ordinary build refuses any Buk object that carries it (ORC003).
    /// Partition membership is irrelevant to the rule; an empty object carries no code.
    let internal verifyDependencyInstrumentation mode (objects: string seq) =
        let anchor =
            Encoding.ASCII.GetBytes(RuntimeInstrumentation.anchor RuntimeInstrumentation.poisonQuarantine)

        let carriesAnchor (path: string) =
            MemoryExtensions.IndexOf(ReadOnlySpan<byte>(File.ReadAllBytes path), ReadOnlySpan<byte>(anchor))
            >= 0

        let nonEmpty =
            objects |> Seq.filter (fun path -> FileInfo(path).Length > 0L) |> Seq.toList

        if mode = RuntimeInstrumentation.poisonQuarantine then
            match nonEmpty |> List.filter (carriesAnchor >> not) with
            | [] -> Ok()
            | missing ->
                Error(
                    InfrastructureFailure
                        $"""ORC002 dependency object lacks oracle identity: {String.concat ", " missing}"""
                )
        else
            match nonEmpty |> List.filter carriesAnchor with
            | [] -> Ok()
            | instrumented ->
                Error(
                    InfrastructureFailure
                        $"""ORC003 oracle-instrumented object in an ordinary build: {String.concat ", " instrumented}"""
                )

    /// Executes an already verified source-free plan; it never constructs an alternative plan.
    /// It is a named test-support entry (the source-free consumer harnesses); it admits the
    /// plan's Buk objects through the instrumentation guard itself, fail closed (BP-R18 M4).
    let linkVerifiedFor request identity (verified: VerifiedLinkPlan) =
        let plan = LinkPlan.value verified
        let outputRoot = AbsolutePath.normalize (Path.GetDirectoryName plan.OutputPath)
        let observer = claimObserver linkObservationScope.Value outputRoot

        let record state start result =
            recordObservation observer state identity plan plan start result

        let request = linkerRequest request
        use lease = ToolchainFileLease.hold ()

        let nativeObjects =
            plan.NativeInputs
            |> List.choose _.Path
            |> List.map AbsolutePath.normalize
            |> Set.ofList

        verifyDependencyInstrumentation
            (BuildRequest.runtimeInstrumentation request)
            (plan.ObjectPaths
             |> List.filter (fun path -> not (nativeObjects.Contains(AbsolutePath.normalize path))))
        |> Result.bind (fun () ->
            CompilationHost.verifyLinkPlanWith lease.Identity plan
            |> Result.mapError InfrastructureFailure)
        |> Result.bind (fun _ ->
            record "plan" None None
            let start = linkerStart request plan
            record "launch" (Some start) None

            executeLink request (fun result -> record "completed" (Some start) (Some result)) start
            |> Result.map (fun () ->
                for payload in plan.Runtime.Payloads do
                    let destination = Path.GetFullPath(payload.Destination, outputRoot)
                    let directory = Path.GetDirectoryName destination

                    if not (String.IsNullOrEmpty directory) then
                        Directory.CreateDirectory directory |> ignore

                    copyOutput payload.SourcePath destination

                plan.OutputPath))

    // The outputs a completed link left: the executable and each payload destination.
    let private payloadDestinations outputRoot (plan: LinkPlan) =
        plan.Runtime.Payloads
        |> List.map (fun payload -> payload.Destination, Path.GetFullPath(payload.Destination, outputRoot))

    /// True when the receipt for key exists, is authentic and the existing executable and
    /// payloads hash equal to it: the ordinary route would leave exactly these outputs.
    let private completedLink (work: CompilationWork) store key outputRoot (plan: LinkPlan) =
        let outcome =
            work.Queries.Measure(
                "link-store-lookup",
                fun () ->
                    if
                        CompilerBuildIdentity.nativeCurrent "link-lookup" work.NativeImages
                        |> Result.isError
                    then
                        Error "unqualified-native"
                    else
                        match LibraryArtifactStore.lookup store LibraryArtifactStore.Link key with
                        | LibraryArtifactStore.Miss -> Error "miss"
                        | LibraryArtifactStore.Rejected reason -> Error("rejected:" + reason)
                        | LibraryArtifactStore.Hit entry ->
                            match entry.Receipt with
                            | LibraryArtifactStore.LinkCompletion receipt ->
                                let destinations = payloadDestinations outputRoot plan

                                if
                                    receipt.Payloads |> List.map fst = (destinations |> List.map fst)
                                    && fileHolds plan.OutputPath receipt.Executable
                                    && List.forall2
                                        (fun (_, path) (_, expected) -> fileHolds path expected)
                                        destinations
                                        receipt.Payloads
                                    && (CompilerBuildIdentity.nativeCurrent "link-current" work.NativeImages
                                        |> Result.isOk)
                                then
                                    Ok()
                                else
                                    Error "outputs-changed"
                            | _ -> Error "rejected:role"
            )

        match outcome with
        | Ok() ->
            work.Queries.Count "link-store-hit"
            true
        | Error "miss" ->
            work.Queries.Count "link-store-miss"
            false
        | Error reason ->
            work.Queries.Count("link-store-" + reason)
            false

    /// Publishes the receipt of a link that just completed on the ordinary route: `executable` is
    /// the identity of the executable this build's linker wrote (its build-private staged file)
    /// and each payload's is the identity of the leased source this build copied, so no other
    /// writer of the outputs can make a receipt match its files (PERF-PRODUCTS-001 R53). A
    /// publication failure is counted and never fails the build.
    let private publishLinkReceipt (work: CompilationWork) store key executable (plan: LinkPlan) =
        work.Queries.Measure(
            "link-store-publish",
            fun () ->
                CompilerBuildIdentity.nativeCurrent "link-publish" work.NativeImages
                |> Result.bind (fun _ ->
                    LibraryArtifactStore.publish
                        store
                        key
                        { Receipt =
                            LibraryArtifactStore.LinkCompletion
                                { Executable = executable
                                  Payloads =
                                    plan.Runtime.Payloads
                                    |> List.map (fun payload -> payload.Destination, payload.Identity) }
                          Objects = []
                          Object = [||]
                          Work = [] })
        )
        |> function
            | Ok() -> ()
            | Error reason -> work.Queries.Count("link-store-publish-failed:" + reason)

    // libraries is the library compilation memo: production routes pass the process-wide
    // LibraryCompilationMemo.shared; an isolated memo changes reuse, never the build result.
    // The request's QueryExecutor accompanies every outcome once the request's work exists (a
    // failed build too), so its work totals and request statistics stay observable
    // (PERF-IDENTITY-001 R29); only a failure before the work exists carries none.
    let private buildRootMeasured
        libraries
        (options: BuildOptions)
        (session: Result<CompilerSession * string, CompilerFailure>)
        refreshLock
        outputDirectory
        measure
        =
        let observationScope = linkObservationScope.Value
        let started: QueryExecutor option ref = ref None
        // The request's executor: a compile host's retained executor of this workspace (T4.9), or a
        // request executor. Completion keeps the products a completed request reached.
        let mutable complete: bool -> bool -> unit = fun _ _ -> ()
        let mutable physicalCacheHit = false

        session
        |> Result.bind (fun (session, linker) ->
            let queries, completion =
                LibraryCompilationMemo.workspaceQueries
                    libraries
                    (String.Join(
                        "|",
                        [ "build"
                          PackageSources.manifest session.Snapshot.Sources
                          session.Snapshot.Profile ]
                    ))
                    session.Queries.Limits
                    (measure <> WorkMeasure.Unmeasured)

            complete <- completion

            compilationWorkOn session.Request queries
            |> Result.map (fun work ->
                let work =
                    { work with
                        BoundAggregateWork = (measure = WorkMeasure.Aggregate) }

                started.Value <- Some work.Queries
                work.Partitions.Value <- LibraryCompilationMemo.partitionCache libraries work
                session, linker, work))
        |> Result.bind (fun (session, linker, work) ->
            CompilerBuildIdentity.withNativeImages work.NativeImages (fun _ ->
                try
                    if refreshLock && Loader.verifyLock session.Snapshot |> Result.isError then
                        Loader.writeLock session.Snapshot |> ignore

                    let outputRoot = Path.GetFullPath(outputDirectory, session.Request.WorkingDirectory)

                    let observer = claimObserver observationScope outputRoot

                    let recordLink state identity published linked start result =
                        recordObservation observer state identity published linked start result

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

                    let authorities = captureAuthorities work session.Snapshot

                    let compiled, loadDependencyClosure, compileDependency =
                        libraryCompiler libraries work session.Snapshot staging authorities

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

                    // The root's preparation of one work's driver: the selection this build made, prepared
                    // for that work (the build's own, or an inspection's fresh accounting).
                    let selection = ref None

                    let rawAuthority, trustedAuthority, canonicalAuthority =
                        match authorities with
                        | Ok authority -> FfiBindgen.authoritiesFor authority session.Snapshot
                        | Error _ -> None, None, None

                    let driverFor (driverWork: CompilationWork) =
                        CompilationDriver(
                            driverWork.Queries,
                            driverWork.Cancellation,
                            DriverInputs.ofSnapshot
                                driverWork
                                session.Snapshot
                                session.Snapshot.Profile
                                session.Snapshot.ToolchainIdentity
                                [ "root"
                                  DriverImportIdentity.ofAuthorities
                                      "consumer"
                                      rawAuthority
                                      trustedAuthority
                                      canonicalAuthority ]
                                (fun _ ->
                                    match selection.Value with
                                    | None -> Error(CompilerInvariantFailure "root imports were not selected")
                                    | Some imports ->
                                        driverWork.Queries.Measure(
                                            "sf-import-prepare",
                                            fun () ->
                                                prepareConsumerImports
                                                    driverWork.Workers
                                                    (LibraryCompilationMemo.importReuse libraries)
                                                    driverWork.Cancellation
                                                    driverWork.Queries
                                                    session.Snapshot.Target
                                                    (rawAuthority, trustedAuthority, canonicalAuthority)
                                                    imports
                                        )
                                        |> Result.mapError sourceFreeFailure
                                        |> Result.map (fun consumer ->
                                            { DriverImportProduct.consumer
                                                  rawAuthority
                                                  trustedAuthority
                                                  canonicalAuthority
                                                  consumer with
                                                PresentBind =
                                                    fun rebind diagnostics ->
                                                        match authorities with
                                                        | Ok authority ->
                                                            FfiBindgen.explainWithCaptured
                                                                authority
                                                                session.Snapshot
                                                                (Some rebind)
                                                                diagnostics
                                                        | Error _ -> diagnostics })),
                            DriverRoute.consumer
                        )

                    let driver = driverFor work

                    compiledDependencies
                    |> Result.bind (fun () -> authorities)
                    |> Result.bind (fun authority ->
                        loadDependencyClosure session.Snapshot.Dependencies
                        |> Result.bind (fun dependencies ->
                            driver.Parse()
                            |> Result.bind (fun tree ->
                                sourceFreeImports work authority session.Snapshot tree dependencies))
                        |> Result.map (fun imports ->
                            selection.Value <- Some imports
                            authority, imports))
                    |> Result.bind (fun (authority, imports) ->
                        // Capture authority and admitted imports while staging exists. Inspection
                        // later uses these exact inputs, with its own work accounting, never files.
                        let explainAuthority =
                            FfiBindgen.explainWithCaptured authority session.Snapshot None

                        let prepare (driver: CompilationDriver) =
                            driver.Imports()
                            |> Result.bind (fun product ->
                                match product.Imports with
                                | ConsumerImports consumer -> Ok consumer
                                | LeafImports -> Error(CompilerInvariantFailure "a root has consumer imports"))

                        let compilePrepared (driverWork: CompilationWork) (driver: CompilationDriver) =
                            driverWork.Queries.Measure(
                                "compile-consumer",
                                fun () -> driver.Emitted(ExecutableShape, None, options.Inspect)
                            )
                            |> Result.mapError (
                                DriverFailure.consumer driver.Verification
                                >> sourceFreeFailure
                                >> function
                                    | UserDiagnostics diagnostics -> UserDiagnostics(explainAuthority diagnostics)
                                    | failure -> failure
                            )

                        let mutable produced = None

                        let compile inspectionWork =
                            let driver = driverFor inspectionWork
                            prepare driver |> Result.bind (fun _ -> compilePrepared inspectionWork driver)

                        let compilePhysical () =
                            compilePrepared work driver
                            |> Result.map (fun compilation ->
                                produced <- Some compilation
                                compilation.Artifact)

                        let compileFresh () =
                            prepare driver |> Result.bind (fun _ -> compilePhysical ())

                        let physical =
                            if LibraryCompilationMemo.executableReuseEnabled libraries work then
                                Abi.identityForLoaderProfile
                                    (BuildRequest.runtimeInstrumentation work.Request)
                                    session.Snapshot.Profile
                                    session.Snapshot.Target
                                    (ToolchainObservation.create session.Snapshot.ToolchainIdentity)
                                |> function
                                    | Error _ ->
                                        // A speculative lookup must not outrank preparation diagnostics.
                                        compileFresh () |> Result.map (fun artifact -> artifact, None)
                                    | Ok identity ->
                                        // Bind every direct and transitive image exactly as this build
                                        // admitted it: the imports follow the closure's load order, one
                                        // per member. A public contract alone cannot prove private
                                        // capsules or target companions equal the receipt's inputs.
                                        let key =
                                            work.Queries.Measure(
                                                "executable-cache-key",
                                                fun () ->
                                                    List.map2
                                                        (fun (alias, snapshot: WorkspaceSnapshot) (_, dependency) ->
                                                            if
                                                                StableKey.value (
                                                                    Projection.package dependency.Bundle
                                                                )
                                                                <> snapshot.Manifest.Name
                                                            then
                                                                invalidOp "admitted imports differ from the closure"

                                                            { LibraryCompilationMemo.Alias = alias
                                                              LibraryCompilationMemo.Snapshot = snapshot
                                                              LibraryCompilationMemo.Vector =
                                                                Projection.interfaceVector dependency.Bundle })
                                                        (dependencyClosure session.Snapshot.Dependencies)
                                                        (fst imports)
                                                    |> fun closure ->
                                                        LibraryCompilationMemo.executableKey
                                                            session.Snapshot
                                                            work
                                                            authority
                                                            closure
                                                            identity
                                            )

                                        LibraryCompilationMemo.obtainExecutable
                                            libraries
                                            work
                                            session.Snapshot.Manifest.Name
                                            key
                                            identity
                                            (authorityBracketed
                                                authorityInputs
                                                (FfiBindgen.capturedInputs authority)
                                                (fun () -> prepare driver))
                                            (fun _ ->
                                                (authorityBracketed
                                                    authorityInputs
                                                    (FfiBindgen.capturedInputs authority)
                                                    compilePhysical) ())
                                        |> Result.map (fun artifact -> artifact, Some key)
                            else
                                compileFresh () |> Result.map (fun artifact -> artifact, None)

                        authorityBracketed
                            authorityInputs
                            (FfiBindgen.capturedInputs authority)
                            (fun () -> physical)
                            ()
                        |> Result.bind (fun result ->
                            verifyDependencyInstrumentation
                                (BuildRequest.runtimeInstrumentation work.Request)
                                (compiled.Values |> Seq.collect _.ObjectPaths)
                            |> Result.map (fun () -> result))
                        |> Result.bind (fun (artifact, executableKey) ->
                            // Preparation can demand Parse/Imports even when the executable product
                            // serves the root whole. Those reaches do not replace semantic backing.
                            physicalCacheHit <- produced.IsNone

                            let inspection =
                                lazy
                                    (match produced with
                                     | Some compilation -> Ok compilation
                                     | None ->
                                         // One shared demand, fresh counters and captured inputs.
                                         try
                                             compilationWork session.Request session.Queries.Limits
                                             |> Result.bind compile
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
                                |> Seq.sortWith (fun left right ->
                                    StringComparer.Ordinal.Compare(left.BundlePath, right.BundlePath))
                                |> Seq.collect _.ObjectPaths
                                |> Seq.toList

                            Directory.CreateDirectory outputRoot |> ignore
                            let stem = session.Snapshot.Manifest.Name

                            let objectPath =
                                Path.Combine(
                                    outputRoot,
                                    stem + (if OperatingSystem.IsWindows() then ".obj" else ".o")
                                )

                            let executablePath =
                                Path.Combine(
                                    outputRoot,
                                    stem + (if OperatingSystem.IsWindows() then ".exe" else "")
                                )

                            // PERF-PRODUCTS-001 R39: with a receipt store, one per-output lock spans the
                            // object writes, the receipt check, the link, the payload copies and the
                            // receipt publication, so concurrent builds sharing the store take turns on
                            // the output (what a receipt records is the build's own link whatever other
                            // writers do, R53). A held lock is waited for (cancellable, R44); only a lock
                            // file that cannot be created at all leaves the build linking without a
                            // receipt.
                            let receiptStore =
                                match LibraryCompilationMemo.linkStore libraries work, executableKey with
                                | Some store, Some executableKey ->
                                    match
                                        LibraryArtifactStore.tryHoldOutput
                                            store
                                            executablePath
                                            work.Cancellation
                                            (fun () -> linkHook "output-lock-contended" executablePath)
                                    with
                                    | Some held -> Some(store, executableKey, held)
                                    | None ->
                                        work.Queries.Count "link-store-output-lock-unavailable"
                                        None
                                | _ -> None

                            use _outputLock =
                                { new IDisposable with
                                    member _.Dispose() =
                                        receiptStore |> Option.iter (fun (_, _, held) -> held.Dispose()) }

                            // Every linked object is hashed at most once: for its write-if-changed
                            // publication and, when a receipt applies, for the receipt key.
                            let rootObjects =
                                NativeObjects.entries artifact.Objects
                                |> List.map (fun object ->
                                    let path = NativeObjects.partitionPath objectPath object.PartitionKey

                                    let hash = lazy (Convert.FromHexString(ContentHash.value object.ImageIdentity))
                                    writeOutput path object.Image hash.Force
                                    path, hash, object.Image)

                            // Under the same output lock: root objects of an earlier partition set
                            // (`stem.<partition>.<ext>`) or the pre-partition `stem.<ext>` are no link
                            // input, so they leave the directory. Other files are never touched.
                            let currentObjects =
                                HashSet<string>(
                                    rootObjects |> Seq.map (fun (path, _, _) -> Path.GetFileName path),
                                    StringComparer.OrdinalIgnoreCase
                                )

                            let objectExtension = Path.GetExtension objectPath

                            for stale in Directory.EnumerateFiles(outputRoot, stem + ".*") |> Seq.toList do
                                let name = Path.GetFileName stale

                                let rootObject =
                                    name.EndsWith(objectExtension, StringComparison.OrdinalIgnoreCase)
                                    && (name.Length = stem.Length + objectExtension.Length
                                        || (name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)
                                            && name.Length > stem.Length + 1 + objectExtension.Length
                                            && NativeObjects.partitionIndex (
                                                name.Substring(
                                                    stem.Length + 1,
                                                    name.Length - stem.Length - 1 - objectExtension.Length
                                                )
                                               )
                                               |> Option.isSome))

                                if rootObject && not (currentObjects.Contains name) then
                                    File.Delete stale

                            // Interfaces follow explicit library records, never an object's extension.
                            for library in compiled.Values do
                                copyOutput
                                    library.BundlePath
                                    (Path.Combine(outputRoot, Path.GetFileName library.BundlePath))

                            let publishedObjects =
                                dependencyObjects
                                |> List.map (fun source ->
                                    let target = Path.Combine(outputRoot, Path.GetFileName source)
                                    let hash = lazy (fileHash source)
                                    copyHashedOutput source hash.Force target
                                    target, hash)

                            let linkedObjects =
                                (rootObjects |> List.map (fun (path, hash, _) -> path, hash)) @ publishedObjects

                            let result () =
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
                                  ObjectPaths = rootObjects |> List.map (fun (path, _, _) -> path)
                                  Bound = lazy (inspection.Value |> Result.map _.ProjectionBound)
                                  HirText = hirText
                                  MirText = mirText
                                  RawLlvmText = rawLlvmText
                                  LlvmText = llvmText
                                  CodegenIdentity = artifact.CodegenIdentity },
                                work.Queries

                            // The root's existing native lease also covers linker inputs and all
                            // completed-link/root publication. Nested memo/emission consumers
                            // borrow that same scope instead of releasing it before linking.
                            let linkScope =
                                match work.NativeImages.Value with
                                | Some scope -> scope.Lease
                                | None -> invalidOp "native build has no held file scope"

                            // The linker runs with the request's environment less LINK and _LINK_ (LK1b).
                            let linkRequest = linkerRequest work.Request

                            // The ordinary route: verification, the linker and the payload copies. The
                            // verified plan names the published outputs; the linker runs it relocated
                            // to build-private copies of the objects and a build-private executable,
                            // which is then copied into place (written only when its bytes change).
                            // The linked bytes do not depend on those paths (the msvc plan links
                            // /Brepro without debug information; the parity goldens were captured from
                            // direct links). Returns the staged executable's identity, the one file no
                            // other writer can touch (PERF-PRODUCTS-001 R53).
                            let link (plan: LinkPlan) =
                                work.Queries.Measure(
                                    "link-verify",
                                    fun () ->
                                        CompilationHost.verifyLinkPlanForToolchain
                                            linkScope.Identity
                                            session.Snapshot.ToolchainIdentity
                                            plan
                                        |> Result.mapError InfrastructureFailure
                                )
                                |> Result.bind (fun verifiedPlan ->
                                    let stagedLink = Path.Combine(staging, "link")
                                    Directory.CreateDirectory stagedLink |> ignore

                                    let stagedObjects =
                                        rootObjects
                                        |> List.map (fun (path, _, image) ->
                                            let staged = Path.Combine(stagedLink, Path.GetFileName path)
                                            use stream = File.Create staged
                                            stream.Write(image.AsSpan())
                                            staged)

                                    LinkPlan.relocate
                                        verifiedPlan
                                        (Path.Combine(stagedLink, Path.GetFileName executablePath))
                                        (stagedObjects @ dependencyObjects)
                                    |> Result.mapError InfrastructureFailure)
                                |> Result.bind (fun stagedPlan ->
                                    let staged = LinkPlan.value stagedPlan
                                    let start = linkerStart linkRequest staged
                                    recordLink "launch" artifact.CodegenIdentity plan staged (Some start) None

                                    work.Queries.Measure(
                                        "link-execute",
                                        fun () ->
                                            executeLink
                                                linkRequest
                                                (fun linked ->
                                                    recordLink
                                                        "completed"
                                                        artifact.CodegenIdentity
                                                        plan
                                                        staged
                                                        (Some start)
                                                        (Some linked))
                                                start
                                    )
                                    |> Result.map (fun () ->
                                        let linked = fileIdentity staged.OutputPath

                                        copyHashedOutput
                                            staged.OutputPath
                                            (fun () -> Convert.FromHexString(ContentHash.value linked))
                                            executablePath

                                        for payload in staged.Runtime.Payloads do
                                            let destination = Path.GetFullPath(payload.Destination, outputRoot)
                                            let directory = Path.GetDirectoryName destination

                                            if not (String.IsNullOrEmpty directory) then
                                                Directory.CreateDirectory directory |> ignore

                                            copyOutput payload.SourcePath destination

                                        linked))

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
                                                (Some(
                                                    ToolchainObservation.create session.Snapshot.ToolchainIdentity
                                                ))
                                                session.Snapshot.Target
                                                linker
                                                (linkedObjects |> List.map fst)
                                                executablePath
                                                nativeInputs
                                                nativeOrder
                                                runtime
                                            |> Result.mapError InfrastructureFailure
                                    ))
                                |> Result.bind (fun plan ->
                                    recordLink "plan" artifact.CodegenIdentity plan plan None None
                                    // Toolchain and SDK records outlive the link; objects', native
                                    // inputs' and payloads' end with it (PERF-PRODUCTS-001 R46).
                                    linkScope.Retain(
                                        plan.LinkerPath :: plan.SystemLibraryPaths
                                        @ (plan.SdkLibraries |> List.choose _.Path)
                                    )

                                    // Decision XR1: after admission, the authority brackets and the
                                    // physical compile above, a completed-link receipt whose outputs
                                    // still hash equal replaces verification, linking and payload
                                    // copies; anything else links and then publishes its receipt.
                                    let receipt =
                                        match receiptStore with
                                        | Some(store, executableKey, _) when
                                            LinkPlan.closed plan
                                            && (CompilerBuildIdentity.nativeCurrent "link-select" work.NativeImages
                                                |> Result.isOk)
                                            ->
                                            let objects =
                                                linkedObjects |> List.map (fun (path, hash) -> path, hash.Value)

                                            let key =
                                                work.Queries.Measure(
                                                    "link-receipt-key",
                                                    fun () ->
                                                        linkReceiptKey
                                                            linkScope.Identity
                                                            (LibraryCompilationMemo.keyValue executableKey)
                                                            plan
                                                            objects
                                                            (linkerStart linkRequest plan)
                                                )

                                            Some(store, key)
                                        | Some _ ->
                                            work.Queries.Count "link-store-open-plan"
                                            None
                                        | None -> None

                                    match receipt with
                                    | Some(store, key) when completedLink work store key outputRoot plan ->
                                        recordLink "receipt-reused" artifact.CodegenIdentity plan plan None None
                                        Ok()
                                    | _ ->
                                        link plan
                                        |> Result.map (fun executable ->
                                            receipt
                                            |> Option.iter (fun (store, key) ->
                                                linkHook "linked" executablePath
                                                publishLinkReceipt work store key executable plan)))
                                |> Result.map (fun () -> result ())

                            linked))
                with
                | :? OperationCanceledException -> Error CompilationCancelled
                | problem -> Error(InfrastructureFailure $"CMP001 {problem}")))
        |> fun outcome ->
            // A completed request (built, or rejected with source diagnostics) keeps its products;
            // cancellation, capacity and compiler or infrastructure failures drop them (HOST1).
            complete
                (match outcome with
                 | Ok _
                 | Error(UserDiagnostics _)
                 | Error(PackageDiagnostics _) -> true
                 | Error _ -> false)
                physicalCacheHit

            outcome
        |> Result.mapError (fun failure -> failure, started.Value)

    // Root failures leave the build in the root package's member-file coordinates. A failure
    // carries the request's QueryExecutor when the request's work exists (R29).
    let buildWithSessionMeasured libraries options session refreshLock outputDirectory measure =
        buildRootMeasured libraries options session refreshLock outputDirectory measure
        |> Result.mapError (fun (failure, queries) ->
            match session with
            | Ok(root: CompilerSession, _) -> CompilerFailure.localize root.Snapshot.Sources failure, queries
            | Error _ -> failure, queries)

    let buildWithSession
        options
        (session: Result<CompilerSession * string, CompilerFailure>)
        refreshLock
        outputDirectory
        =
        buildWithSessionMeasured
            LibraryCompilationMemo.shared
            options
            session
            refreshLock
            outputDirectory
            WorkMeasure.Unmeasured
        |> Result.map fst
        |> Result.mapError fst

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

    /// Compiles one library package and its dependency closure through the ordinary dependency
    /// route and writes no output. The process memo retains every compiled library and a host
    /// with an attached persistent store publishes it, so a later build of any root whose keys
    /// match (equal profile, toolchain, grant scopes and closure images) is served from the store
    /// (prepared Std, PERF-PRODUCTS-001 T2.4). Authority and admission run as in any build.
    let prepareFor request profile manifestPath =
        loaderProfile profile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile request QueryLimits.defaults manifestPath selected)
        |> Result.bind (fun (session, _) ->
            if session.Snapshot.Manifest.Kind <> "library" then
                Error(InfrastructureFailure "PRP001 only library packages can be prepared")
            else
                let staging =
                    Path.Combine(
                        BuildRequest.temporaryDirectory request,
                        "buk-prepare-" + Guid.NewGuid().ToString("N")
                    )

                Directory.CreateDirectory staging |> ignore

                try
                    compilationWork session.Request session.Queries.Limits
                    |> Result.bind (fun work ->
                        let _, _, compile =
                            libraryCompiler
                                LibraryCompilationMemo.shared
                                work
                                session.Snapshot
                                staging
                                (captureAuthorities work session.Snapshot)

                        compile session.Snapshot)
                    |> Result.map (fun _ -> $"prepared {session.Snapshot.Manifest.Name}")
                finally
                    try
                        Directory.Delete(staging, true)
                    with _ ->
                        ())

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
                    WorkMeasure.Measured
            with
            | Ok(artifact, queries) ->
                let evidenceDirectory =
                    Path.GetDirectoryName(Path.GetFullPath(jsonPath, request.WorkingDirectory))

                let evidenceStem =
                    Path.Combine(evidenceDirectory, Path.GetFileNameWithoutExtension jsonPath)

                Directory.CreateDirectory evidenceDirectory |> ignore
                observedObjectBytes <- artifact.ObjectPaths |> List.sumBy (fun path -> FileInfo(path).Length)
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

                    // A cancelled request ends the measured program (ChildProcess.run kills its
                    // tree) and fails as cancelled.
                    let executed =
                        if ordinary then
                            Ok()
                        else
                            let start =
                                ProcessStartInfo(
                                    artifact.ExecutablePath,
                                    WorkingDirectory =
                                        Path.GetDirectoryName(Path.GetFullPath(manifestPath, request.WorkingDirectory))
                                )

                            let runtimeWall = Stopwatch.StartNew()

                            try
                                let child = ChildProcess.run request start
                                runtimeWall.Stop()
                                observedExitCode <- Some child.ExitCode
                                observedRuntimeWallMilliseconds <- Some runtimeWall.Elapsed.TotalMilliseconds

                                observedRuntimeProcessCpuMilliseconds <-
                                    child.ProcessorTime |> Option.map _.TotalMilliseconds

                                correctnessIdentity <- $"exit:{child.ExitCode}"
                                Ok()
                            with :? OperationCanceledException ->
                                Error CompilationCancelled

                    match executed with
                    | Ok() ->
                        write "ok" "" artifact.CodegenIdentity (Some queries)
                        Ok artifact.ExecutablePath
                    | Error failure ->
                        write "error" (compilerFailureText failure) artifact.CodegenIdentity (Some queries)
                        Error failure)
            | Error(failure, _) ->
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
