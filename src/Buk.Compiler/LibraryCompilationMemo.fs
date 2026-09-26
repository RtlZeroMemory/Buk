// What this file is:
// LibraryCompilationMemo, the process-lifetime content-addressed memo of dependency library compilations.
// What it does:
// Derives a LibraryKey from every input that determines one compiled library artifact and retains the
// exact verified .bki bytes, backend object bytes and request-work trace of a successful compilation.
// Later builds in this process reuse them through a bounded LRU in which concurrent requests for one
// key compile it once.
// Why and how:
// Native builds recompiled every unchanged Std dependency from source. Projection trust is the
// process-ephemeral signer, so only bytes produced and verified by this process are reusable in
// memory. The memo keeps private copies and never exposes them: PackageCompilation writes fresh
// per-build files, and consumers still admit every bundle through ProjectionBundle
// open/authenticate/verify from those files. A hit skips only the producer's post-emission check of
// bytes that already passed it under the same trust. Failed, cancelled and capacity-limited
// compilations are never retained, and a hit replays the recorded request work so budgets and
// statistics match a recompilation. A host may attach the persistent LibraryArtifactStore
// (decision OD4): an in-memory miss then consults it before compiling, a stored entry is
// re-admitted by the caller's admitStored under this process's trust before it is served, and a
// fresh compilation is published to it. Aggregate-work sessions never use it, because their traces
// name admission identities that depend on the producing process's trust.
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

    /// A retained compilation. Product arrays are private copies that never leave this module.
    type LibraryArtifact =
        private
            { Product: LibraryProduct
              Work: WorkCharge list }

    // One key's compilation gate and retained artifact. Users counts callers between
    // enter and leave; an unfilled slot is removed from the table by its last user, and
    // a filled slot stays until LRU eviction. All mutable fields change under the memo lock.
    type Slot =
        { Key: ContentHash
          Gate: SemaphoreSlim
          mutable Artifact: LibraryArtifact option
          mutable Recency: LinkedListNode<Slot> option
          mutable Users: int }

    /// A bounded LRU of retained compilations; Capacity 0 disables retention and gating.
    /// Store is the persistent tier a host attached, resolved on first use.
    type LibraryMemo =
        private
            { Capacity: int
              Lock: obj
              Slots: Dictionary<ContentHash, Slot>
              Recency: LinkedList<Slot>
              mutable Store: Lazy<LibraryArtifactStore.Configuration> option }

    let create capacity =
        if capacity < 0 then
            invalidArg (nameof capacity) "library memo capacity cannot be negative"

        { Capacity = capacity
          Lock = obj ()
          Slots = Dictionary<ContentHash, Slot>()
          Recency = LinkedList<Slot>()
          Store = None }

    /// Attaches the persistent tier. Hosts (the bukc CLI) attach it once before building;
    /// a memo without one never reads or writes persistent state.
    let attachStore memo (configuration: Lazy<LibraryArtifactStore.Configuration>) =
        lock memo.Lock (fun () -> memo.Store <- Some configuration)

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

    /// The process-wide memo used by every production build route.
    let shared =
        create (configuredCapacity (Environment.GetEnvironmentVariable "BUK_LIBRARY_CACHE_ENTRIES"))

    let keyValue (LibraryKey key) = key

    /// Attaches the configured per-user store to the process-wide memo. The configuration is
    /// resolved on first use; report receives the reason and repair message once when the key
    /// store makes the cache unavailable (not when a setting disabled it).
    let attachConfiguredStore (report: string -> string -> unit) =
        attachStore
            shared
            (lazy
                (let configuration = LibraryArtifactStore.configure ()

                 match configuration with
                 | LibraryArtifactStore.Disabled problem when problem.Reason <> "disabled-by-setting" ->
                     report problem.Reason problem.Message
                 | _ -> ()

                 configuration))

    // The dependency manifests the host resolved its assemblies from (bukc.deps.json), which pin
    // the LLVM and LLVMSharp package versions the backend loads. Without them the identity is
    // unique to this process, so nothing it keys can be reused by another process.
    let private dependencyManifests () =
        let files =
            match AppContext.GetData "APP_CONTEXT_DEPS_FILES" with
            | :? string as value ->
                value.Split(IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                |> Array.sort
            | _ -> [||]

        try
            if files.Length = 0 then
                "unavailable:" + Guid.NewGuid().ToString("N")
            else
                files
                |> Array.map (fun path -> ContentHash.ofBytes (IO.File.ReadAllBytes path) |> ContentHash.value)
                |> String.concat ";"
        with
        | :? IO.IOException
        | :? UnauthorizedAccessException -> "unavailable:" + Guid.NewGuid().ToString("N")

    // Each loaded compiler assembly contributes its module version id, and the host's
    // dependency manifests the native LLVM package identity. They are fixed for the process,
    // so they cannot change an in-process lookup; they make the key name the exact compiler
    // build that produced the artifact, which the persistent store relies on across processes.
    let private compilerBuild =
        lazy
            (([ typeof<ContentHash>
                typeof<SourceText>
                typeof<WorkspaceSnapshot>
                typeof<QueryExecutor>
                typeof<VerifiedCodegenReady>
                typeof<CodegenUnit>
                typeof<BackendArtifact>
                typeof<LibraryKey> ]
              |> List.map (fun marker ->
                  marker.Assembly.GetName().Name
                  + "="
                  + marker.Assembly.ManifestModule.ModuleVersionId.ToString("N")))
             @ [ "deps=" + dependencyManifests () ]
             |> String.concat ",")

    // Authority reaches library compilation only through these three root-scoped grants.
    // The key records their scope and omits the evidence receipt: the binder copies trusted
    // evidence into BoundModule.UnsafeOperations for unsafe-map reporting, and neither the
    // emitted bundle nor the object encodes it. Roots whose grants authorize the same scope
    // therefore share one compilation, while a missing, stale or different grant changes the
    // key; a library that fails without authority is never retained under any key.
    let private authorityScope root snapshot =
        [ FfiBindgen.authenticateIn root snapshot |> Option.map Ffi.rawFfiScope
          FfiBindgen.authenticateTrustedIn root snapshot |> Option.map Ffi.trustedScope
          FfiBindgen.authenticateCanonicalStdIn root snapshot
          |> Option.map Ffi.canonicalStdScope ]
        |> List.map (Option.defaultValue "none")

    /// Content-addresses one dependency library compilation from every input it reads.
    ///
    /// snapshot.Identity covers the manifest and entry-source bytes, dependency aliases and
    /// identities, resolved native inputs/order/payloads/resources, target triple, profile and
    /// toolchain. The key adds what that identity does not cover: the compiler build and
    /// projection cohort, the full target (data layout and linker kind), the root profile and
    /// toolchain that dependent compilation reads, the root-scoped authority grants, the
    /// request limits and aggregate-work mode that decide the recorded work trace, and each
    /// direct dependency's own key in declaration order, which carries transitive authority.
    /// Filesystem paths are excluded: they select inputs whose bytes are already covered and
    /// reach neither the emitted bundle nor the object, so an identical copy shares the entry.
    let key (root: WorkspaceSnapshot) (work: CompilationWork) (snapshot: WorkspaceSnapshot) dependencies =
        let text = StringBuilder()

        // Length-prefixed fields keep the text unambiguous for any field content.
        let field (name: string) (value: string) =
            text.Append(name).Append('=').Append(value.Length).Append(':').Append(value).Append('\n')
            |> ignore

        field "schema" "buk.library-memo.v2"
        field "compiler" compilerBuild.Value
        field "cohort" projectionCohort
        field "package" (ContentHash.value snapshot.Identity)
        field "target" $"{snapshot.Target.Triple}|{snapshot.Target.DataLayout}|{snapshot.Target.LinkerKind}"
        field "profile" snapshot.Profile
        field "toolchain" snapshot.ToolchainIdentity
        field "root-profile" root.Profile
        field "root-toolchain" root.ToolchainIdentity

        for scope in authorityScope root snapshot do
            field "authority" scope

        field "limits" (StructuralFingerprint.ofValue work.Queries.Limits |> ContentHash.value)
        field "aggregate-work" (string work.BoundAggregateWork)

        for alias, dependency in dependencies do
            field "dependency" (alias + "=" + ContentHash.value (keyValue dependency))

        LibraryKey(ContentHash.ofString (text.ToString()))

    /// Writes this build's own copies of the retained bundle and object.
    let materialize artifact bundlePath objectPath =
        IO.File.WriteAllBytes(bundlePath, artifact.Product.Bundle)
        IO.File.WriteAllBytes(objectPath, artifact.Product.Object)

    let private retain (product: LibraryProduct) work =
        { Product =
            { Bundle = Array.copy product.Bundle
              Object = Array.copy product.Object }
          Work = work }

    let private enter memo key =
        lock memo.Lock (fun () ->
            let slot =
                match memo.Slots.TryGetValue key with
                | true, slot -> slot
                | false, _ ->
                    let slot =
                        { Key = key
                          Gate = new SemaphoreSlim(1, 1)
                          Artifact = None
                          Recency = None
                          Users = 0 }

                    memo.Slots.Add(key, slot)
                    slot

            slot.Users <- slot.Users + 1
            slot)

    let private leave memo slot =
        lock memo.Lock (fun () ->
            slot.Users <- slot.Users - 1

            if slot.Users = 0 && slot.Artifact.IsNone then
                memo.Slots.Remove slot.Key |> ignore)

    // A hit refreshes recency. Reading under the memo lock orders it with eviction.
    let private touch memo slot =
        lock memo.Lock (fun () ->
            match slot.Artifact, slot.Recency with
            | Some artifact, Some node ->
                memo.Recency.Remove node
                memo.Recency.AddFirst node
                Some artifact
            | _ -> None)

    // Publication inserts the newest entry first and evicts from the tail. An evicted slot
    // with active users stays in the table unfilled; its last user removes it on leave.
    let private publish memo slot artifact =
        lock memo.Lock (fun () ->
            slot.Artifact <- Some artifact
            slot.Recency <- Some(memo.Recency.AddFirst slot)

            while memo.Recency.Count > memo.Capacity do
                let evicted = memo.Recency.Last.Value
                memo.Recency.RemoveLast()
                evicted.Artifact <- None
                evicted.Recency <- None

                if evicted.Users = 0 then
                    memo.Slots.Remove evicted.Key |> ignore)

    // The persistent tier for this request: none without an attached store or in an aggregate
    // session, otherwise the host's resolved configuration.
    let private storeFor memo (work: CompilationWork) =
        match lock memo.Lock (fun () -> memo.Store) with
        | Some configuration when not work.BoundAggregateWork -> Some configuration.Value
        | _ -> None

    // Compiles under a work capture and publishes the verified product to the store, if any.
    // A publication failure is recorded and never fails the build that produced the product.
    let private compileAndPublish
        (work: CompilationWork)
        key
        store
        (compile: unit -> Result<LibraryProduct, CompilerFailure>)
        =
        let product, charges = work.Queries.CaptureWork compile

        product
        |> Result.map (fun product ->
            let artifact = retain product charges

            match store with
            | Some store ->
                match
                    work.Queries.Measure(
                        "library-store-publish",
                        fun () ->
                            LibraryArtifactStore.publish
                                store
                                key
                                { LibraryArtifactStore.Bundle = artifact.Product.Bundle
                                  LibraryArtifactStore.Object = artifact.Product.Object
                                  LibraryArtifactStore.Work = charges }
                    )
                with
                | Ok() -> ()
                | Error reason -> work.Queries.Count("library-store-publish-failed:" + reason)
            | None -> ()

            artifact)

    // Produces an artifact on an in-memory miss: a stored entry that admitStored re-admits under
    // this process's trust is served with its recorded trace replayed; anything else compiles.
    // Spans library-store-hit/-miss/-rejected/-disabled and counters naming the rejection or
    // disabling reason record the disposition.
    let private produce memo (work: CompilationWork) key admitStored compile =
        match storeFor memo work with
        | None -> compileAndPublish work key None compile
        | Some(LibraryArtifactStore.Disabled problem) ->
            work.Queries.Count("library-store-disabled:" + problem.Reason)
            work.Queries.Measure("library-store-disabled", fun () -> compileAndPublish work key None compile)
        | Some(LibraryArtifactStore.Enabled store) ->
            let rejected reason =
                work.Queries.Count("library-store-rejected:" + reason)

                work.Queries.Measure(
                    "library-store-rejected",
                    fun () -> compileAndPublish work key (Some store) compile
                )

            match work.Queries.Measure("library-store-lookup", fun () -> LibraryArtifactStore.lookup store key) with
            | LibraryArtifactStore.Miss ->
                work.Queries.Measure("library-store-miss", fun () -> compileAndPublish work key (Some store) compile)
            | LibraryArtifactStore.Rejected reason -> rejected reason
            | LibraryArtifactStore.Hit entry ->
                match work.Queries.Measure("library-store-admit", fun () -> admitStored entry.Bundle) with
                | Error reason -> rejected reason
                | Ok bundle ->
                    work.Queries.Measure(
                        "library-store-hit",
                        fun () ->
                            work.Queries.ReplayWork(work.Cancellation, entry.Work)
                            |> CompilerFailure.ofQueryResult
                            |> Result.map (fun () ->
                                retain
                                    { Bundle = bundle
                                      Object = entry.Object }
                                    entry.Work)
                    )

    /// Returns the retained compilation for key or produces it once.
    ///
    /// Callers of one key serialize on its gate: the first produces while later callers
    /// wait (cancellably) and then hit. Producing consults the attached persistent store,
    /// whose entries admitStored must re-admit (returning the admitted bundle bytes or a
    /// rejection reason), and otherwise runs compile. Only a successful product is retained
    /// and published, so a failure, cancellation or capacity outcome belongs to its own
    /// request and the next caller compiles again. A hit replays the producer's request-work
    /// trace before it is served. Spans library-cache-hit/miss/wait/disabled record the
    /// in-memory disposition.
    let obtain
        memo
        (work: CompilationWork)
        (LibraryKey key)
        (admitStored: byte array -> Result<byte array, string>)
        (compile: unit -> Result<LibraryProduct, CompilerFailure>)
        =
        if memo.Capacity = 0 then
            work.Queries.Measure("library-cache-disabled", fun () -> produce memo work key admitStored compile)
        else
            let slot = enter memo key

            try
                work.Queries.Measure("library-cache-wait", fun () -> slot.Gate.Wait work.Cancellation)

                try
                    match touch memo slot with
                    | Some artifact ->
                        work.Queries.Measure(
                            "library-cache-hit",
                            fun () ->
                                work.Queries.ReplayWork(work.Cancellation, artifact.Work)
                                |> CompilerFailure.ofQueryResult
                                |> Result.map (fun () -> artifact)
                        )
                    | None ->
                        work.Queries.Measure(
                            "library-cache-miss",
                            fun () ->
                                produce memo work key admitStored compile
                                |> Result.map (fun artifact ->
                                    publish memo slot artifact
                                    artifact)
                        )
                finally
                    slot.Gate.Release() |> ignore
            finally
                leave memo slot

    /// Number of retained artifacts, for bounded-retention checks.
    let count memo =
        lock memo.Lock (fun () -> memo.Recency.Count)
