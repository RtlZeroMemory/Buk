// What this file is:
// LibraryCompilationMemo, the process-lifetime content-addressed memo of compiled package products.
// What it does:
// Derives a LibraryKey from every input that determines one compiled library artifact and retains the
// exact library .bki or executable physical-policy receipt, backend object bytes and request-work trace of a successful compilation.
// Later builds in this process reuse them through a bounded LRU in which concurrent requests for one
// key compile it once.
// Why and how:
// Native builds recompiled every unchanged Std dependency from source. Projection trust is the
// process-ephemeral signer, so only bytes produced and verified by this process are reusable in
// memory. The memo keeps private copies and never exposes them: PackageCompilation writes fresh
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
// process's trust. Diagnostic verification and the store are read from each work's request.
// Executable reuse additionally requires an enabled store and exact physical policy;
// NativeBuild prepares current consumer imports and retains ordinary lazy semantic inspection.
// Its role `import-facts` retains the per-bundle import facts (SourceFreeCompilationHost.BundleImportFacts)
// and selection indexes (SourceFreeDependencies.BundleSelectionIndex) of exact admissions for later
// consumers in this process. Products, import facts and selection indexes are separate tables of the
// one SingleFlightLru mechanism under the memo's capacity and bypass policy.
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
          Object: byte array }

    type private PackageProduct =
        { Receipt: LibraryArtifactStore.Receipt
          Object: byte array }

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

    /// Bounded LRU tables of retained compilations and per-bundle import facts; Capacity 0
    /// disables retention and gating. Stores maps a request's store configuration key to the
    /// enabled persistent tier it selects.
    type LibraryMemo =
        private
            { Capacity: int
              Lock: obj
              Products: SingleFlightLru.Table<LibraryArtifact>
              Facts: SingleFlightLru.Table<SourceFreeCompilationHost.BundleImportFacts>
              Indexes: SingleFlightLru.Table<SourceFreeDependencies.BundleSelectionIndex>
              Admissions: ImportAdmission.Cache
              Wires: SourceFreeDependencies.WireMemo
              Stores: Dictionary<string, LibraryArtifactStore.Store> }

    let create capacity =
        if capacity < 0 then
            invalidArg (nameof capacity) "library memo capacity cannot be negative"

        { Capacity = capacity
          Lock = obj ()
          Products = SingleFlightLru.create capacity
          Facts = SingleFlightLru.create capacity
          Indexes = SingleFlightLru.create capacity
          Admissions = ImportAdmission.createCache capacity (int64 QueryLimits.defaults.MaxImportedBytes)
          Wires = SourceFreeDependencies.createWireMemo (int64 QueryLimits.defaults.MaxImportedBytes) 32768 1048576
          Stores = Dictionary<string, LibraryArtifactStore.Store>(StringComparer.Ordinal) }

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

        field "schema" "buk.library-memo.v4"
        field "compiler" CompilerBuildIdentity.value.Value
        field "compiler-image" CompilerBuildIdentity.physicalImage.Value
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

        field
            "llvm-verify-each"
            (BuildRequest.variable "BUK_LLVM_VERIFY_EACH" work.Request
             |> Option.ofObj
             |> Option.defaultValue "")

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
    let materialize artifact bundlePath objectPath =
        match artifact.Product.Receipt with
        | LibraryArtifactStore.LibraryInterface bundle -> IO.File.WriteAllBytes(bundlePath, bundle)
        | LibraryArtifactStore.ExecutableCompilation _
        | LibraryArtifactStore.LinkCompletion _ -> invalidArg (nameof artifact) "expected library receipt"

        IO.File.WriteAllBytes(objectPath, artifact.Product.Object)

    let private retain (product: PackageProduct) work shares =
        let receipt =
            match product.Receipt with
            | LibraryArtifactStore.LibraryInterface bundle -> LibraryArtifactStore.LibraryInterface(Array.copy bundle)
            | LibraryArtifactStore.ExecutableCompilation _
            | LibraryArtifactStore.LinkCompletion _ as receipt -> receipt

        { Product =
            { Receipt = receipt
              Object = Array.copy product.Object }
          Work = work
          Shares = shares
          Interface =
            lazy
                (match receipt with
                 | LibraryArtifactStore.LibraryInterface bundle ->
                     Projection.imageOfBytes bundle |> Result.bind Projection.imageInterfaceVector
                 | LibraryArtifactStore.ExecutableCompilation _ -> Error(Malformed "executable receipt")
                 | LibraryArtifactStore.LinkCompletion _ -> Error(Malformed "link receipt")) }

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
         | LibraryArtifactStore.Link -> "link-")
        + suffix

    // Diagnostic pass verification must execute, including on a reused dependency.
    let private diagnosticVerification (request: BuildRequest) = BuildRequest.verifyEachPass request

    /// Each work owns its outcomes and handles; only exact immutable admissions are shared.
    /// Diagnostic verification bypasses process reuse through the same policy as products.
    let attachAdmissions memo (work: CompilationWork) =
        ImportAdmission.attachCache
            work.Imports
            (if diagnosticVerification work.Request then
                 None
             else
                 Some memo.Admissions)

    /// Stable wire and per-bundle import-fact reuse follow the host's existing
    /// retention/diagnostic policy; diagnostic verification is read from the request.
    let importReuse memo (request: BuildRequest) : SourceFreeCompilationHost.ImportReuse =
        if memo.Capacity = 0 || diagnosticVerification request then
            SourceFreeCompilationHost.noImportReuse
        else
            { Wires = Some memo.Wires
              Facts = Some memo.Facts
              Indexes = Some memo.Indexes }

    // Compiles under a work capture and publishes the verified product to the store, if any.
    // A publication failure is recorded and never fails the build that produced the product.
    // The aggregate mir-work counter that work attribution observes.
    let private mirWorkTotal (work: CompilationWork) () =
        work.Queries.RequestWorkTotal "mir-work"

    // Publishes a retained artifact (its receipt, object and recorded trace) to `store`; a
    // failure is counted and never fails the request.
    let private publish (work: CompilationWork) role key store (artifact: LibraryArtifact) =
        match
            work.Queries.Measure(
                (telemetry role "store-publish"),
                fun () ->
                    LibraryArtifactStore.publish
                        store
                        key
                        { LibraryArtifactStore.Receipt = artifact.Product.Receipt
                          LibraryArtifactStore.Object = artifact.Product.Object
                          LibraryArtifactStore.Work = artifact.Work }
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

            match store with
            | Some store when not (diagnosticVerification work.Request) -> publish work role key store artifact
            | _ -> ()

            artifact)

    // Produces an artifact on an in-memory miss: a stored entry that admitStored re-admits under
    // this process's trust is served with its recorded trace replayed; anything else compiles.
    // Spans library-store-hit/-miss/-rejected/-disabled and counters naming the rejection or
    // disabling reason record the disposition.
    let private serve (work: CompilationWork) runQuery (artifact: LibraryArtifact) =
        let replay () =
            runQuery (fun () ->
                work.Queries.ReplayWork(work.Cancellation, artifact.Work)
                |> CompilerFailure.ofQueryResult
                |> Result.map (fun () -> artifact.Product))
            |> Result.map (fun _ -> artifact)

        if work.BoundAggregateWork then
            work.Attribution.Replay(artifact.Shares, mirWorkTotal work, replay)
        else
            replay ()

    let private produce memo (work: CompilationWork) role owner key admitStored runQuery prepare compile =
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
                    fun () -> LibraryArtifactStore.lookup store role key
                )
            with
            | LibraryArtifactStore.Miss ->
                work.Queries.Measure(
                    (telemetry role "store-miss"),
                    fun () -> compileAndPublish work role owner key (Some store) runQuery prepare compile
                )
            | LibraryArtifactStore.Rejected reason -> rejected reason
            | LibraryArtifactStore.Hit entry ->
                match work.Queries.Measure((telemetry role "store-admit"), fun () -> admitStored entry.Receipt) with
                | Error reason -> rejected reason
                | Ok receipt ->
                    work.Queries.Measure(
                        (telemetry role "store-hit"),
                        fun () ->
                            retain
                                { Receipt = receipt
                                  Object = entry.Object }
                                entry.Work
                                []
                            |> serve work runQuery
                    )

    // An in-memory hit serves a request whose enabled store may lack the entry (a host request
    // with another store than the producer's): the retained artifact is published there, so the
    // host leaves the same store contents as a one-shot build and `prepare` through the host
    // fills the request's store (PERF-PRODUCTS-001 R53).
    let private publishServed memo (work: CompilationWork) role key (artifact: LibraryArtifact) =
        match storeFor memo work with
        | Some(LibraryArtifactStore.Enabled store) when not (LibraryArtifactStore.contains store role key) ->
            publish work role key store artifact
        | _ -> ()

    /// Returns the retained compilation for key or produces it once.
    ///
    /// Callers of one key serialize on its gate: the first produces while later callers
    /// wait (cancellably) and then hit. Producing consults the attached persistent store,
    /// whose entries admitStored must re-admit (returning the admitted bundle bytes or a
    /// rejection reason), and otherwise runs compile. Only a successful product is retained
    /// and published, so a failure, cancellation or capacity outcome belongs to its own
    /// request and the next caller compiles again. A hit replays the producer's request-work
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
        if diagnosticVerification work.Request then
            work.Queries.Measure(
                (telemetry role "cache-disabled"),
                fun () -> compileAndPublish work role owner key None runQuery prepare compile
            )
        elif memo.Capacity = 0 then
            work.Queries.Measure(
                (telemetry role "cache-disabled"),
                fun () -> produce memo work role owner key admitStored runQuery prepare compile
            )
        else
            SingleFlightLru.obtain
                memo.Products
                work.Cancellation
                (fun wait -> work.Queries.Measure((telemetry role "cache-wait"), wait))
                key
                (fun artifact ->
                    work.Queries.Measure(
                        (telemetry role "cache-hit"),
                        fun () ->
                            serve work runQuery artifact
                            |> Result.map (fun served ->
                                publishServed memo work role key served
                                served)
                    ))
                (fun () ->
                    work.Queries.Measure(
                        (telemetry role "cache-miss"),
                        fun () -> produce memo work role owner key admitStored runQuery prepare compile
                    ))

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
            (fun compute -> compute ())
            (fun () -> Ok())
            (fun () ->
                compile ()
                |> Result.map (fun product ->
                    { Receipt = LibraryArtifactStore.LibraryInterface product.Bundle
                      Object = product.Object }))

    /// Root reuse is opt-in with the host's authenticated persistent store. In-process
    /// semantic test hosts and aggregate sessions retain the ordinary compilation route.
    let executableReuseEnabled memo work =
        match storeFor memo work with
        | Some(LibraryArtifactStore.Enabled _) when not (diagnosticVerification work.Request) -> true
        | _ -> false

    /// The persistent store that completed-link receipts (decision XR1) use: the same enabled
    /// store and policy as executable reuse, so in-process hosts, aggregate sessions and
    /// diagnostic verification always link.
    let linkStore memo work =
        match storeFor memo work with
        | Some(LibraryArtifactStore.Enabled store) when not (diagnosticVerification work.Request) -> Some store
        | _ -> None

    /// An executable object's startup and physical policy differ from a library's. The closure's
    /// vectors are those of the imports this build admitted, so the key binds every direct and
    /// transitive admitted image whose preparation a receipt replaces.
    let executableKey root work authorities closure codegenIdentity =
        let complete =
            key root work root authorities closure |> keyValue |> ContentHash.value

        let diagnosticVerification =
            BuildRequest.variable "BUK_LLVM_VERIFY_EACH" work.Request

        LibraryKey(
            ContentHash.ofString (
                "buk.executable-memo.v4\n"
                + complete
                + "\n"
                + codegenIdentity
                + "\n"
                + diagnosticVerification
            )
        )

    let obtainExecutable memo work key codegenIdentity prepare compile =
        let runQuery compute =
            work.Queries.Evaluate(
                QueryKey.create "ExecutableCompilation",
                work.Cancellation,
                compute,
                (fun (product: PackageProduct) -> ContentHash.ofBytes product.Object)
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
                      Object = artifact.ObjectBytes }))
        |> Result.map (fun artifact ->
            match artifact.Product.Receipt with
            | LibraryArtifactStore.ExecutableCompilation receipt ->
                { ObjectBytes = Array.copy artifact.Product.Object
                  Inspection = None
                  LlvmTextRenderCount = 0
                  CodegenIdentity = receipt.CodegenIdentity }
            | _ -> invalidOp "executable memo returned a library receipt")

    /// Number of retained artifacts, for bounded-retention checks.
    let count memo = SingleFlightLru.count memo.Products
