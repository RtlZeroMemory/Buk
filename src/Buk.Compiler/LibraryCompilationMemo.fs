// What this file is:
// LibraryCompilationMemo, the process-lifetime content-addressed memo of compiled package products.
// What it does:
// Derives a LibraryKey from every input that determines one compiled library artifact and retains the
// exact library .bki or executable physical-policy receipt, immutable ordered object set and request-work trace of a successful compilation.
// Later builds in this process reuse them through a bounded LRU in which concurrent requests for one
// key compile it once.
// Why and how:
// Native builds recompiled every unchanged Std dependency from source. Projection trust is the
// process-ephemeral signer, so only bytes produced and verified by this process are reusable in
// memory. The memo keeps private bundle copies and shares sealed immutable native images:
// PackageCompilation writes fresh
// per-build files, and consumers still read and identify every bundle from those files. Its bounded
// ImportAdmission cache shares only exact successful immutable admissions, with fresh consumer
// handles and current work charging. A product hit skips only the producer's post-emission check of
// bytes that already passed it under the same trust. Failed, cancelled and capacity-limited
// compilations are never retained, and a hit replays the recorded request work so budgets and
// statistics match a recompilation. A CLI or compile-host request (BuildRequest.UserStore) uses
// the persistent LibraryArtifactStore its environment selects (decision OD4): an in-memory miss then
// consults it before compiling, a stored entry is re-admitted by the caller's admitStored under this
// process's trust before it is served, and a fresh compilation is published to it; an in-memory hit
// is published to a request store that lacks it (PERF-PRODUCTS-001 R53). Enabled stores
// are remembered by their configuration key, never by the first request. Aggregate-work sessions
// never use it, because their traces name admission identities that depend on the producing
// process's trust. The verification policy (a key field) and the store are read from each work's request.
// Executable reuse additionally requires an enabled store and exact physical policy;
// NativeBuild prepares current consumer imports and retains ordinary lazy semantic inspection.
// Its role `import-facts` retains the per-bundle import facts (SourceFreeCompilationHost.BundleImportFacts)
// and selection indexes (SourceFreeDependencies.BundleSelectionIndex) of exact admissions for later
// consumers in this process. Products, import facts and selection indexes are separate tables of the
// one SingleFlightLru mechanism under the memo's capacity and bypass policy. Its separate Layers
// table retains whole-closure immutable semantic preparations and frozen type-store backing;
// current admission, overlay, wire/handle reads and root authority still precede that lookup.
// Physical lookup, emission and publication borrow one verified native image scope;
// an incomplete/refused image cohort bypasses every native retained/disk product.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Text
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

module internal LibraryCompilationMemo =
    open CompilationHost

    /// Content address of one library compilation; `key` documents the covered inputs.
    type LibraryKey = private LibraryKey of ContentHash

    /// A freshly compiled library exactly as its producer emitted and verified it.
    type LibraryProduct =
        { Bundle: byte array
          Objects: NativeObjectSet }

    type private PackageProduct =
        { Receipt: LibraryArtifactStore.Receipt
          Objects: NativeObjectSet }

    /// A retained compilation. Product arrays are private copies that never leave this module.
    type LibraryArtifact =
        private
            {
                Product: PackageProduct
                Work: WorkCharge list
                /// Aggregate mir-work of Work by compiled (package, target), re-entered on replay.
                Shares: WorkAttributionShare list
                /// A library receipt's interface vector, a pure function of its retained image.
                Interface: Lazy<Result<InterfaceVector, BkiError>>
            }

    /// One package of a compilation's transitive dependency closure, in the closure's load
    /// order, with the interface vector of the image this build admits for it.
    type ClosureMember =
        { Alias: string
          Snapshot: WorkspaceSnapshot
          Vector: InterfaceVector }

    type private WorkspaceKey =
        { Identity: string
          Limits: QueryLimits
          Measure: bool }

    /// The retained executors of a compile host's workspaces (PERF-IDENTITY-001 T4.9): per
    /// workspace key the executor holding the last completed request's products, most recently
    /// used first, at most Capacity of them. Retention is off (Capacity 0) until a host enables it.
    type private Workspaces =
        { mutable Capacity: int
          Entries: LinkedList<WorkspaceKey * QueryExecutor>
          Busy: HashSet<WorkspaceKey> }

    /// Bounded LRU tables of retained compilations and per-bundle import facts; Capacity 0
    /// disables retention and gating. Stores maps a request's store configuration key to the
    /// enabled persistent tier it selects. Workspaces retains a host's per-workspace executors.
    type LibraryMemo =
        private
            { Capacity: int
              Lock: obj
              Products: SingleFlightLru.Table<LibraryArtifact>
              Facts: SingleFlightLru.Table<SourceFreeCompilationHost.BundleImportFacts>
              Indexes: SingleFlightLru.Table<SourceFreeDependencies.BundleSelectionIndex>
              Layers: SingleFlightLru.Table<SourceFreeCompilationHost.ConsumerImportLayer>
              Admissions: ImportAdmission.Cache
              Wires: SourceFreeDependencies.WireMemo
              Stores: Dictionary<string, LibraryArtifactStore.Store>
              Workspaces: Workspaces }

    let create capacity =
        if capacity < 0 then
            invalidArg (nameof capacity) "library memo capacity cannot be negative"

        { Capacity = capacity
          Lock = obj ()
          Products = SingleFlightLru.create capacity
          Facts = SingleFlightLru.create capacity
          Indexes = SingleFlightLru.create capacity
          Layers = SingleFlightLru.create capacity
          Admissions = ImportAdmission.createCache capacity (int64 QueryLimits.defaults.MaxImportedBytes)
          Wires = SourceFreeDependencies.createWireMemo (int64 QueryLimits.defaults.MaxImportedBytes) 32768 1048576
          Stores = Dictionary<string, LibraryArtifactStore.Store>(StringComparer.Ordinal)
          Workspaces =
            { Capacity = 0
              Entries = LinkedList()
              Busy = HashSet() } }

    let defaultCapacity = 64

    // BUK_LIBRARY_CACHE_ENTRIES tunes only reuse, never compilation results. Unset uses the
    // default; a nonnegative integer sets the entry bound and 0 disables the memo. Any other
    // value also disables it: a malformed setting must not silently enable retention.
    let configuredCapacity (value: string) =
        if String.IsNullOrWhiteSpace value then
            defaultCapacity
        else
            match
                Int32.TryParse(
                    value.Trim(),
                    Globalization.NumberStyles.None,
                    Globalization.CultureInfo.InvariantCulture
                )
            with
            | true, entries -> entries
            | false, _ -> 0

    /// The process-wide memo used by every production build route. Its capacity is a process
    /// input (PERF-PRODUCTS-001 R28): a compile host keeps the value of the environment it started with.
    let shared =
        create (configuredCapacity (BuildRequest.variable "BUK_LIBRARY_CACHE_ENTRIES" (BuildRequest.ofProcess ())))

    let keyValue (LibraryKey key) = key

    // Authority reaches library compilation only through these three root-scoped grants.
    // The key records their scope and omits the evidence receipt: the binder copies trusted
    // evidence into BoundModule.UnsafeOperations for unsafe-map reporting, and neither the
    // emitted bundle nor the object encodes it. Roots whose grants authorize the same scope
    // therefore share one compilation, while a missing, stale or different grant changes the
    // key; a library that fails without authority is never retained under any key.
    let private authorityScope authorities snapshot =
        let raw, trusted, canonical = FfiBindgen.authoritiesFor authorities snapshot

        [ raw |> Option.map Ffi.rawFfiScope
          trusted |> Option.map Ffi.trustedScope
          canonical |> Option.map Ffi.canonicalStdScope ]
        |> List.map (Option.defaultValue "none")

    /// Content-addresses one dependency library compilation from every input it reads.
    ///
    /// snapshot.OwnIdentity covers the manifest and entry-source bytes, dependency aliases,
    /// resolved native inputs/order/payloads/resources, target triple, profile and toolchain. The
    /// key adds the compiler build and projection cohort, the full target (data layout and
    /// linker kind), the root profile and toolchain that dependent compilation reads, the
    /// root-scoped authority grants, the request limits and aggregate-work mode that decide the
    /// recorded work trace, and the transitive dependency closure in load order (which fixes the
    /// imported catalogs' allocation order): each member's alias, package, admitted interface
    /// vector and authority scope (decision ECUT1). Dependencies enter by their produced images,
    /// not their inputs, so an edit that leaves a dependency's image unchanged hits here; their
    /// sources reach only failure diagnostics, which are never retained.
    /// Filesystem paths are excluded: they select inputs whose bytes are already covered and
    /// reach neither the emitted bundle nor the object, so an identical copy shares the entry.
    let key
        (root: WorkspaceSnapshot)
        (work: CompilationWork)
        (snapshot: WorkspaceSnapshot)
        authorities
        (closure: ClosureMember list)
        =
        let text = StringBuilder()

        // Length-prefixed fields keep the text unambiguous for any field content.
        let field (name: string) (value: string) =
            text.Append(name).Append('=').Append(value.Length).Append(':').Append(value).Append('\n')
            |> ignore

        field "schema" "buk.library-memo.v5"
        field "compiler" CompilerBuildIdentity.value.Value
        field "compiler-image" CompilerBuildIdentity.physicalImage.Value

        field
            "native-image"
            (match CompilerBuildIdentity.nativeCurrent "memo-key" work.NativeImages with
             | Ok identity -> ContentHash.value identity
             | _ -> "unqualified-native")

        field "host-dependencies" CompilerBuildIdentity.hostDependencies.Value
        field "cohort" projectionCohort
        field "package" (ContentHash.value snapshot.OwnIdentity)
        field "target" $"{snapshot.Target.Triple}|{snapshot.Target.DataLayout}|{snapshot.Target.LinkerKind}"
        field "profile" snapshot.Profile
        field "toolchain" snapshot.ToolchainIdentity
        field "root-profile" root.Profile
        field "root-toolchain" root.ToolchainIdentity

        for scope in authorityScope authorities snapshot do
            field "authority" scope

        field "limits" (StructuralFingerprint.ofValue work.Queries.Limits |> ContentHash.value)
        field "aggregate-work" (string work.BoundAggregateWork)

        // Products of different verification policies never share an entry (ruling R6).
        field "verification" (VerificationPolicy.name work.Verification)

        for closureMember in closure do
            let vector = closureMember.Vector
            field "closure" closureMember.Alias
            field "closure-package" closureMember.Snapshot.Manifest.Name
            field "closure-public-contract" (ContentHash.value vector.PublicContract)
            field "closure-implementation" (ContentHash.value vector.Implementation)
            field "closure-companion" (ContentHash.value vector.Companion)
            field "closure-tooling" (ContentHash.value vector.Tooling)
            field "closure-codegen" (ContentHash.value vector.Codegen)

            for scope in authorityScope authorities closureMember.Snapshot do
                field "closure-authority" scope

        LibraryKey(ContentHash.ofString (text.ToString()))

    /// Writes this build's own copies of the retained bundle and object.
    let materialize artifact bundlePath (objectPath: string) =
        match artifact.Product.Receipt with
        | LibraryArtifactStore.LibraryInterface bundle -> IO.File.WriteAllBytes(bundlePath, bundle)
        | LibraryArtifactStore.ExecutableCompilation _
        | LibraryArtifactStore.NativePartition _
        | LibraryArtifactStore.LinkCompletion _ -> invalidArg (nameof artifact) "expected library receipt"

        NativeObjects.entries artifact.Product.Objects
        |> List.map (fun object ->
            let path =
                IO.Path.Combine(
                    IO.Path.GetDirectoryName objectPath,
                    IO.Path.GetFileNameWithoutExtension objectPath
                    + "."
                    + object.PartitionKey
                    + IO.Path.GetExtension objectPath
                )

            use stream = IO.File.Create path
            stream.Write(object.Image.AsSpan())
            path)

    let private retain (product: PackageProduct) work shares =
        let receipt =
            match product.Receipt with
            | LibraryArtifactStore.LibraryInterface bundle -> LibraryArtifactStore.LibraryInterface(Array.copy bundle)
            | LibraryArtifactStore.ExecutableCompilation _
            | LibraryArtifactStore.NativePartition _
            | LibraryArtifactStore.LinkCompletion _ as receipt -> receipt

        { Product =
            { Receipt = receipt
              Objects = product.Objects }
          Work = work
          Shares = shares
          Interface =
            lazy
                (match receipt with
                 | LibraryArtifactStore.LibraryInterface bundle ->
                     Projection.imageOfBytes bundle |> Result.bind Projection.imageInterfaceVector
                 | LibraryArtifactStore.ExecutableCompilation _ -> Error(Malformed "executable receipt")
                 | LibraryArtifactStore.LinkCompletion _ -> Error(Malformed "link receipt")
                 | LibraryArtifactStore.NativePartition _ -> Error(Malformed "partition receipt")) }

    /// The interface vector of a retained library's admitted image, computed once per artifact.
    let interfaceVector (artifact: LibraryArtifact) = artifact.Interface.Value

    // Distinct store configurations a memo keeps; a host that sees more starts over.
    let private storeConfigurations = 16

    // The persistent tier for this request: none outside the CLI and the host (UserStore) or in
    // an aggregate session, otherwise the store its environment selects. Only an enabled store
    // is remembered (by its configuration key); a disabled one is resolved again by every use,
    // and its reason is printed once per request.
    let private storeFor memo (work: CompilationWork) =
        if work.BoundAggregateWork || not work.Request.UserStore then
            None
        else
            let key = LibraryArtifactStore.configurationKey work.Request

            match lock memo.Lock (fun () -> memo.Stores.TryGetValue key) with
            | true, store -> Some(LibraryArtifactStore.Enabled store)
            | false, _ ->
                let configuration = LibraryArtifactStore.configure work.Request

                match configuration with
                | LibraryArtifactStore.Enabled store ->
                    lock memo.Lock (fun () ->
                        if memo.Stores.Count >= storeConfigurations then
                            memo.Stores.Clear()

                        memo.Stores[LibraryArtifactStore.storeConfigurationKey work.Request store] <- store)
                | LibraryArtifactStore.Disabled problem when problem.Reason <> "disabled-by-setting" ->
                    work.Request.Warnings.Once(
                        "persistent-library-cache",
                        $"warning: persistent library cache disabled ({problem.Reason}): {problem.Message}"
                    )
                | LibraryArtifactStore.Disabled _ -> ()

                Some configuration

    let private telemetry role suffix =
        (match role with
         | LibraryArtifactStore.Library -> "library-"
         | LibraryArtifactStore.Executable -> "executable-"
         | LibraryArtifactStore.Link -> "link-"
         | LibraryArtifactStore.Partition -> "partition-")
        + suffix

    /// Each work owns its outcomes and handles; only exact immutable admissions are shared
    /// (CC1). The verification policy does not bypass them: Paranoid bypasses MIR reuse facts and
    /// certificates only, and its products are keyed by the policy (ruling R6).
    let attachAdmissions memo (work: CompilationWork) =
        ImportAdmission.attachCache work.Imports (Some memo.Admissions)

    /// Stable wire and per-bundle import-fact reuse follow the host's retention policy.
    let importReuse memo : SourceFreeCompilationHost.ImportReuse =
        if memo.Capacity = 0 then
            SourceFreeCompilationHost.noImportReuse
        else
            { Wires = Some memo.Wires
              Facts = Some memo.Facts
              Indexes = Some memo.Indexes
              Layers = Some memo.Layers }

    // Compiles under a work capture and publishes the verified product to the store, if any.
    // A publication failure is recorded and never fails the build that produced the product.
    // The aggregate mir-work counter that work attribution observes.
    let private mirWorkTotal (work: CompilationWork) () =
        work.Queries.RequestWorkTotal "mir-work"

    // A root receipt authenticates ordered references; every image and its actual cleanup
    // work must be independently authenticated before a stored native product can be served.
    let private nativeCheck (site: string) (work: CompilationWork) =
        CompilerBuildIdentity.nativeCurrent site work.NativeImages |> Result.map ignore

    /// The stored leaf identity: the sliced partition identity bound to the
    /// native image identity (never to an owning root).
    let leafStoreIdentity nativeIdentity slicedIdentity =
        ContentHash.ofString (
            "buk.native-leaf.v2\n"
            + ContentHash.value nativeIdentity
            + "\n"
            + ContentHash.value slicedIdentity
        )

    /// The per-partition emission cache over this memo's store (T5.5). Every
    /// load and publish rechecks the held native scope at its own site; a
    /// refused or unheld scope is simply a miss / a skipped publish, and the
    /// backend re-emits. The store resolves lazily per use.
    let partitionCache memo (work: CompilationWork) : NativePartitionCache option =
        Some
            { Load =
                fun slicedIdentity ->
                    match CompilerBuildIdentity.nativeCurrent "partition-load" work.NativeImages with
                    | Error _ -> None
                    | Ok nativeIdentity ->
                        match storeFor memo work with
                        | None
                        | Some(LibraryArtifactStore.Disabled _) -> None
                        | Some(LibraryArtifactStore.Enabled store) ->
                            let stored = leafStoreIdentity nativeIdentity slicedIdentity

                            match LibraryArtifactStore.lookup store LibraryArtifactStore.Partition stored with
                            | LibraryArtifactStore.Hit entry ->
                                match entry.Receipt with
                                | LibraryArtifactStore.NativePartition receipt when receipt.CodegenIdentity = stored ->
                                    let image = ImmutableBytes.ofArray entry.Object

                                    if receipt.ImageIdentity = NativeObjects.imageIdentity image then
                                        Some
                                            { PartitionKey = receipt.PartitionKey
                                              CodegenIdentity = slicedIdentity
                                              ImageIdentity = receipt.ImageIdentity
                                              Image = image
                                              CleanupWork = receipt.CleanupWork }
                                    else
                                        None
                                | _ -> None
                            | _ -> None
              // The memo's publishObjects, under the memo-retain gate, is the
              // only store writer for leaves; an emission-time write would
              // bypass retainability. Fresh leaves reach the store through
              // that owner with the same root-independent identity.
              Publish = fun _ -> () }

    let private loadObjects work store (references: NativeObjectReference list) =
        let count = references.Length - 1

        let expected =
            if count >= 1 && count <= 256 && (count &&& (count - 1)) = 0 then
                "support" :: [ for index in 0 .. count - 1 -> $"bucket-{index:D3}" ]
            else
                []

        if expected.IsEmpty || references |> List.map _.PartitionKey <> expected then
            Error "native-membership"
        else
            let objects = ResizeArray<NativePartitionObject>()
            let mutable failure = None

            for reference in references do
                if failure.IsNone then
                    match nativeCheck "memo-store-leaf" work with
                    | Error reason -> failure <- Some("native-current:" + reason)
                    | Ok() ->
                        match
                            LibraryArtifactStore.lookup store LibraryArtifactStore.Partition reference.CodegenIdentity
                        with
                        | LibraryArtifactStore.Hit entry ->
                            match entry.Receipt with
                            | LibraryArtifactStore.NativePartition receipt when
                                receipt.PartitionKey = reference.PartitionKey
                                && receipt.CodegenIdentity = reference.CodegenIdentity
                                && receipt.ImageIdentity = reference.ImageIdentity
                                ->
                                objects.Add
                                    { PartitionKey = receipt.PartitionKey
                                      CodegenIdentity = receipt.CodegenIdentity
                                      ImageIdentity = receipt.ImageIdentity
                                      Image = ImmutableBytes.ofArray entry.Object
                                      CleanupWork = receipt.CleanupWork }
                            | _ -> failure <- Some "native-reference"
                        | LibraryArtifactStore.Miss -> failure <- Some "native-missing"
                        | LibraryArtifactStore.Rejected reason -> failure <- Some("native-" + reason)

            match failure with
            | Some reason -> Error reason
            | None ->
                let objects = List.ofSeq objects

                EmissionPlan.checkCleanupWork (objects |> List.map _.CleanupWork)
                |> Result.bind (fun () -> NativeObjects.createSet objects)

    let private publishObjects work store objects =
        let mutable failure = None

        for object in NativeObjects.entries objects do
            if failure.IsNone then
                let entry: LibraryArtifactStore.Entry =
                    { Receipt =
                        LibraryArtifactStore.NativePartition
                            { PartitionKey = object.PartitionKey
                              CodegenIdentity = object.CodegenIdentity
                              ImageIdentity = object.ImageIdentity
                              CleanupWork = object.CleanupWork }
                      Objects = []
                      Object = object.Image.ToArray()
                      Work = [] }

                // A leaf is content-addressed: an entry this process already authenticated
                // (its lookup served this emission) or wrote is not rewritten (INT-4).
                if LibraryArtifactStore.isCurrent store LibraryArtifactStore.Partition object.CodegenIdentity then
                    work.Queries.Count "partition-store-current"
                else
                    match
                        nativeCheck "memo-publish-leaf" work
                        |> Result.bind (fun () -> LibraryArtifactStore.publish store object.CodegenIdentity entry)
                    with
                    | Ok() -> work.Queries.Count "partition-store-published"
                    | Error reason -> failure <- Some reason

        match failure with
        | Some reason -> Error reason
        | None -> Ok()

    // Publishes a retained artifact (its receipt, object and recorded trace) to `store`; a
    // failure is counted and never fails the request.
    let private publish (work: CompilationWork) role key store (artifact: LibraryArtifact) =
        match
            work.Queries.Measure(
                (telemetry role "store-publish"),
                fun () ->
                    publishObjects work store artifact.Product.Objects
                    |> Result.bind (fun () ->
                        nativeCheck "memo-publish-root" work
                        |> Result.bind (fun () ->
                            LibraryArtifactStore.publish
                                store
                                key
                                { LibraryArtifactStore.Receipt = artifact.Product.Receipt
                                  LibraryArtifactStore.Objects = NativeObjects.references artifact.Product.Objects
                                  LibraryArtifactStore.Object = [||]
                                  LibraryArtifactStore.Work = artifact.Work }))
            )
        with
        | Ok() -> ()
        | Error reason -> work.Queries.Count((telemetry role "store-publish-failed:") + reason)

    let private compileAndPublish
        (work: CompilationWork)
        role
        owner
        key
        store
        runQuery
        prepare
        (compile: 'prepared -> Result<PackageProduct, CompilerFailure>)
        =
        // Preparation retains its diagnostic priority over product-query capacity.
        // The one capture includes preparation and ordinary compilation on a miss.
        let findings = work.ShadowFindings.Value

        let capture () =
            work.Queries.CaptureWork(fun () ->
                prepare ()
                |> Result.bind (fun prepared -> runQuery (fun () -> compile prepared)))

        // An aggregate session attributes the captured mir-work to the compiled owner.
        let (product, charges), shares =
            match owner with
            | Some(package, target) when work.BoundAggregateWork ->
                work.Attribution.Compile(package, target, mirWorkTotal work, capture)
            | _ -> capture (), []

        product
        |> Result.map (fun product ->
            let artifact = retain product charges shares
            // A Shadow compilation that wrote records is neither stored nor memoized, so a later
            // Shadow request compiles again and writes its records (PERF-VERIFY-001 F4).
            let retainable =
                work.ShadowFindings.Value = findings
                && (nativeCheck "memo-retain" work |> Result.isOk)

            match store with
            | Some store when retainable -> publish work role key store artifact
            | _ -> ()

            artifact, retainable && (nativeCheck "memo-retained" work |> Result.isOk))

    // Produces an artifact on an in-memory miss: a stored entry that admitStored re-admits under
    // this process's trust is served with its recorded trace replayed; anything else compiles.
    // Spans library-store-hit/-miss/-rejected/-disabled and counters naming the rejection or
    // disabling reason record the disposition.
    let private serve (work: CompilationWork) runQuery (artifact: LibraryArtifact) fresh =
        let mutable served = artifact

        let replay () =
            runQuery (fun () ->
                if nativeCheck "memo-replay" work |> Result.isOk then
                    work.Queries.ReplayWork(work.Cancellation, artifact.Work)
                    |> CompilerFailure.ofQueryResult
                    |> Result.map (fun () -> artifact.Product)
                else
                    fresh ()
                    |> Result.map (fun actual ->
                        served <- actual
                        actual.Product))
            |> Result.map (fun _ -> served)

        if nativeCheck "memo-serve" work |> Result.isError then
            fresh ()
        elif work.BoundAggregateWork then
            work.Attribution.Replay(artifact.Shares, mirWorkTotal work, replay)
        else
            replay ()

    let private produce memo (work: CompilationWork) role owner key admitStored runQuery prepare compile =
        let fresh () =
            compileAndPublish work role owner key None (fun compute -> compute ()) prepare compile

        let freshArtifact () = fresh () |> Result.map fst

        if nativeCheck "memo-produce" work |> Result.isError then
            fresh ()
        else
            match storeFor memo work with
            | None -> compileAndPublish work role owner key None runQuery prepare compile
            | Some(LibraryArtifactStore.Disabled problem) ->
                work.Queries.Count((telemetry role "store-disabled:") + problem.Reason)

                work.Queries.Measure(
                    (telemetry role "store-disabled"),
                    fun () -> compileAndPublish work role owner key None runQuery prepare compile
                )
            | Some(LibraryArtifactStore.Enabled store) ->
                let rejected reason =
                    work.Queries.Count((telemetry role "store-rejected:") + reason)

                    work.Queries.Measure(
                        (telemetry role "store-rejected"),
                        fun () -> compileAndPublish work role owner key (Some store) runQuery prepare compile
                    )

                match
                    work.Queries.Measure(
                        (telemetry role "store-lookup"),
                        fun () ->
                            match nativeCheck "memo-store-lookup" work with
                            | Ok() -> LibraryArtifactStore.lookup store role key
                            | Error reason -> LibraryArtifactStore.Rejected("native-current:" + reason)
                    )
                with
                | LibraryArtifactStore.Miss ->
                    work.Queries.Measure(
                        (telemetry role "store-miss"),
                        fun () -> compileAndPublish work role owner key (Some store) runQuery prepare compile
                    )
                | LibraryArtifactStore.Rejected reason -> rejected reason
                | LibraryArtifactStore.Hit entry ->
                    match
                        work.Queries.Measure(
                            (telemetry role "store-admit"),
                            fun () ->
                                admitStored entry.Receipt
                                |> Result.bind (fun receipt ->
                                    loadObjects work store entry.Objects
                                    |> Result.map (fun objects -> receipt, objects))
                        )
                    with
                    | Error reason -> rejected reason
                    | Ok(receipt, objects) ->
                        work.Queries.Measure(
                            (telemetry role "store-hit"),
                            fun () ->
                                retain { Receipt = receipt; Objects = objects } entry.Work []
                                |> fun artifact -> serve work runQuery artifact freshArtifact
                                |> Result.map (fun artifact ->
                                    artifact, nativeCheck "memo-store-serve" work |> Result.isOk)
                        )

    // An in-memory hit serves a request whose enabled store may lack the entry (a host request
    // with another store than the producer's): the retained artifact is published there, so the
    // host leaves the same store contents as a one-shot build and `prepare` through the host
    // fills the request's store (PERF-PRODUCTS-001 R53).
    let private publishServed memo (work: CompilationWork) role key (artifact: LibraryArtifact) =
        match nativeCheck "memo-publish-served" work with
        | Error _ -> ()
        | Ok() ->
            match storeFor memo work with
            | Some(LibraryArtifactStore.Enabled store) when
                not (LibraryArtifactStore.contains store role key)
                || (NativeObjects.entries artifact.Product.Objects
                    |> List.exists (fun object ->
                        not (LibraryArtifactStore.contains store LibraryArtifactStore.Partition object.CodegenIdentity)))
                ->
                publish work role key store artifact
            | _ -> ()

    /// Returns the retained compilation for key or produces it once.
    ///
    /// Callers of one key serialize on its gate: the first produces while later callers
    /// wait (cancellably) and then hit. Producing consults the attached persistent store,
    /// whose entries admitStored must re-admit (returning the admitted bundle bytes or a
    /// rejection reason), and otherwise runs compile. Only a successful product is retained
    /// and published, so a failure, cancellation or capacity outcome belongs to its own
    /// request and the next caller compiles again; so does a Shadow compilation that wrote
    /// records. A hit replays the producer's request-work
    /// trace before it is served, and is published to the request's enabled store when that
    /// store lacks it. Spans library-cache-hit/miss/wait/disabled record the in-memory
    /// disposition.
    let private obtainProduct
        memo
        (work: CompilationWork)
        role
        owner
        (LibraryKey key)
        (admitStored: LibraryArtifactStore.Receipt -> Result<LibraryArtifactStore.Receipt, string>)
        runQuery
        prepare
        (compile: 'prepared -> Result<PackageProduct, CompilerFailure>)
        =
        // This is the physical-product owner for both libraries and roots. Its
        // one held scope covers lookup, actual native emission, global cleanup
        // admission and all leaf/root publication, including an in-memory hit.
        CompilerBuildIdentity.withNativeImages work.NativeImages (fun native ->
            match native with
            | Error _ ->
                work.Queries.Count(telemetry role "cache-unqualified-native")

                compileAndPublish work role owner key None (fun compute -> compute ()) prepare compile
                |> Result.map fst
            | Ok nativeIdentity ->
                let key =
                    ContentHash.ofString (
                        "buk.native-root.v1\n"
                        + ContentHash.value key
                        + "\n"
                        + ContentHash.value nativeIdentity
                    )

                let runQuery = runQuery key

                let physicalCompile prepared =
                    compile prepared
                    |> Result.bind (fun product ->
                        // The sliced partition identity binds every emission
                        // read; the stored leaf identity additionally binds
                        // the native image identity, never the owning root,
                        // so leaves are reusable across roots (T5.5).
                        NativeObjects.entries product.Objects
                        |> List.map (fun object ->
                            { object with
                                CodegenIdentity = leafStoreIdentity nativeIdentity object.CodegenIdentity })
                        |> NativeObjects.createSet
                        |> Result.mapError InfrastructureFailure
                        |> Result.map (fun objects -> { product with Objects = objects }))

                let fresh () =
                    compileAndPublish work role owner key None (fun compute -> compute ()) prepare compile
                    |> Result.map fst

                if memo.Capacity = 0 then
                    work.Queries.Measure(
                        (telemetry role "cache-disabled"),
                        fun () -> produce memo work role owner key admitStored runQuery prepare physicalCompile
                    )
                    |> Result.map fst
                else
                    SingleFlightLru.obtainWhere
                        memo.Products
                        work.Cancellation
                        (fun wait ->
                            work.Queries.Measure(
                                (telemetry role "cache-wait"),
                                fun () -> work.Workers.Await(work.Cancellation, wait)
                            ))
                        key
                        (fun artifact ->
                            work.Queries.Measure(
                                (telemetry role "cache-hit"),
                                fun () ->
                                    serve work runQuery artifact fresh
                                    |> Result.map (fun served ->
                                        publishServed memo work role key served
                                        served)
                            ))
                        (fun () ->
                            work.Queries.Measure(
                                (telemetry role "cache-miss"),
                                fun () ->
                                    produce memo work role owner key admitStored runQuery prepare physicalCompile
                            )))

    /// Library admission remains the ordinary reseal/verify route. Owner is the compiled
    /// (package, target) that an aggregate session's work attribution charges.
    let obtain memo work owner key admitStored (compile: unit -> Result<LibraryProduct, CompilerFailure>) =
        obtainProduct
            memo
            work
            LibraryArtifactStore.Library
            (Some owner)
            key
            (function
            | LibraryArtifactStore.LibraryInterface bytes ->
                admitStored bytes |> Result.map LibraryArtifactStore.LibraryInterface
            | _ -> Error "role")
            (fun _ compute -> compute ())
            (fun () -> Ok())
            (fun () ->
                compile ()
                |> Result.map (fun product ->
                    { Receipt = LibraryArtifactStore.LibraryInterface product.Bundle
                      Objects = product.Objects }))

    /// Root reuse is opt-in with the host's authenticated persistent store. In-process
    /// semantic test hosts and aggregate sessions retain the ordinary compilation route.
    let executableReuseEnabled memo (work: CompilationWork) =
        match CompilerBuildIdentity.nativeCurrent "memo-executable-reuse" work.NativeImages with
        | Ok _ ->
            match storeFor memo work with
            | Some(LibraryArtifactStore.Enabled _) -> true
            | _ -> false
        | _ -> false

    /// The persistent store that completed-link receipts (decision XR1) use: the same enabled
    /// store and policy as executable reuse, so in-process hosts and aggregate sessions always
    /// link.
    let linkStore memo (work: CompilationWork) =
        match CompilerBuildIdentity.nativeCurrent "memo-link-store" work.NativeImages with
        | Ok _ ->
            match storeFor memo work with
            | Some(LibraryArtifactStore.Enabled store) -> Some store
            | _ -> None
        | _ -> None

    /// An executable object's startup and physical policy differ from a library's. The closure's
    /// vectors are those of the imports this build admitted, so the key binds every direct and
    /// transitive admitted image whose preparation a receipt replaces.
    let executableKey root work authorities closure codegenIdentity =
        let complete =
            key root work root authorities closure |> keyValue |> ContentHash.value

        // The complete key already binds the verification policy.
        LibraryKey(ContentHash.ofString ("buk.executable-memo.v5\n" + complete + "\n" + codegenIdentity))

    // The executable's query key follows decision DK1: `ExecutableCompilation:<package>@<memo key>`.
    let obtainExecutable memo work (package: string) key codegenIdentity prepare compile =
        let runQuery identity compute =
            work.Queries.Evaluate(
                QueryKey.create (DriverKey.name "ExecutableCompilation" package (ContentHash.value identity)),
                work.Cancellation,
                compute,
                (fun (product: PackageProduct) -> NativeObjects.identity product.Objects),
                current =
                    (fun _ ->
                        CompilerBuildIdentity.nativeCurrent "executable-current" work.NativeImages
                        |> Result.isOk),
                publish =
                    (fun () ->
                        CompilerBuildIdentity.nativeCurrent "executable-publish" work.NativeImages
                        |> Result.isOk)
            )
            |> CompilerFailure.ofQueryResult

        obtainProduct
            memo
            work
            LibraryArtifactStore.Executable
            None
            key
            (function
            | LibraryArtifactStore.ExecutableCompilation receipt as value when receipt.CodegenIdentity = codegenIdentity ->
                Ok value
            | _ -> Error "physical-receipt")
            runQuery
            prepare
            (fun prepared ->
                compile prepared
                |> Result.map (fun (artifact: BackendArtifact) ->
                    { Receipt =
                        LibraryArtifactStore.ExecutableCompilation { CodegenIdentity = artifact.CodegenIdentity }
                      Objects = artifact.Objects }))
        |> Result.map (fun artifact ->
            match artifact.Product.Receipt with
            | LibraryArtifactStore.ExecutableCompilation receipt ->
                { Objects = artifact.Product.Objects
                  Inspection = None
                  LlvmTextRenderCount = 0
                  CodegenIdentity = receipt.CodegenIdentity }
            | _ -> invalidOp "executable memo returned a library receipt")

    /// Number of retained artifacts, for bounded-retention checks.
    let count memo = SingleFlightLru.count memo.Products

    /// The number of workspaces a compile host retains by default (T4.9).
    let defaultWorkspaces = 4

    /// Retains the executors of up to `capacity` workspaces in this context (a compile host's
    /// process context, or a test's retained context; R30). 0 turns retention off and releases
    /// every retained executor.
    let retainWorkspaces memo capacity =
        if capacity < 0 then
            invalidArg (nameof capacity) "workspace capacity cannot be negative"

        lock memo.Lock (fun () ->
            memo.Workspaces.Capacity <- capacity

            while memo.Workspaces.Entries.Count > capacity do
                let _, queries = memo.Workspaces.Entries.Last.Value
                memo.Workspaces.Entries.RemoveLast()
                queries.Release())

    /// The workspaces this context retains, most recently used first (for tests).
    let retainedWorkspaces memo =
        lock memo.Lock (fun () -> memo.Workspaces.Entries |> Seq.map (fst >> _.Identity) |> Seq.toList)

    /// The executor of one request of a workspace and its completion. With retention on, the
    /// workspace's retained executor (or a new retained one) starts the request; `complete true`
    /// (a request that completed, with or without source diagnostics) keeps only the products it
    /// reached and makes the workspace most recently used, evicting the least recently used one
    /// beyond the capacity; `complete false` (cancellation, capacity, a compiler or infrastructure
    /// failure) drops the workspace's executor. The second completion argument explicitly names
    /// a root physical-cache hit: it preserves the last semantic generation as well as this
    /// request's reached products, without accumulating previous cache-served snapshots (R110).
    /// A workspace already serving a request, and every
    /// request with retention off, gets a request executor and keeps nothing. The key names the
    /// workspace and every executor input (limits, measurement); ruling R74 keeps the limits in
    /// it, so a product is replayed only under the limits it was captured with.
    let workspaceQueries memo (workspace: string) (limits: QueryLimits) measure =
        let key =
            { Identity = workspace
              Limits = limits
              Measure = measure }

        let retained =
            lock memo.Lock (fun () ->
                if memo.Workspaces.Capacity = 0 || not (memo.Workspaces.Busy.Add key) then
                    None
                else
                    let existing =
                        memo.Workspaces.Entries |> Seq.tryFind (fun (candidate, _) -> candidate = key)

                    existing |> Option.iter (memo.Workspaces.Entries.Remove >> ignore)

                    Some(
                        existing
                        |> Option.map snd
                        |> Option.defaultWith (fun () -> QueryExecutor(limits, measure, true))
                    ))

        match retained with
        | None -> QueryExecutor(limits, measure), (fun _ _ -> ())
        | Some queries ->
            queries.ResetStatistics()
            queries.BeginRequest()

            let complete succeeded physicalCacheHit =
                lock memo.Lock (fun () ->
                    memo.Workspaces.Busy.Remove key |> ignore

                    if succeeded && memo.Workspaces.Capacity > 0 then
                        queries.RetainCurrent(preservePrevious = physicalCacheHit)
                        memo.Workspaces.Entries.AddFirst((key, queries)) |> ignore

                        while memo.Workspaces.Entries.Count > memo.Workspaces.Capacity do
                            let _, evicted = memo.Workspaces.Entries.Last.Value
                            memo.Workspaces.Entries.RemoveLast()
                            evicted.Release()
                    else
                        queries.Release(preserveStatistics = true))

            queries, complete
