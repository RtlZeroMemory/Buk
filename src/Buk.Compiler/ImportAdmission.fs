// What this file is:
// ImportAdmission, the compilation-session owner of admitted imported .bki bundles.
// What it does:
// Reads each imported bundle into one bounded private image (or takes the image a producer already
// holds, admitImage), keys it by its admission identity (the image bytes, trust key, expected package
// and cohort) and admits it at most once per session. Every
// consumer of an admitted identity receives its own VerifiedBundle handle on the shared immutable
// admission, and the session charges its imported-bytes budget once per distinct identity.
// Why and how:
// A session that compiles several packages against the same dependencies (the numeric-policy
// qualifications, a native build's dependency graph) used to open, authenticate, decode and verify
// the same bundle for every consumer and to charge its bytes each time. Admission is a pure function
// of the identity's inputs within one compiler build, so an exactly matching identity is exactly
// valid for its consumer, and so is a rejection. Changed bytes change the identity and are admitted
// afresh, and authority, target and profile stay consumer-side facts that each consumer applies to
// its own handle. Request outcomes live with CompilationWork. LibraryCompilationMemo may attach a
// bounded process cache of successful immutable admissions; it retains no consumer handles or
// request state. Admission failures stay request-local, and every hit still charges current work.
namespace Buk.Compiler

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal ImportAdmission =

    type private Entry =
        { Admission: AdmittedBundle
          ImageBytes: int64
          Recency: LinkedListNode<ContentHash> }

    /// Successful exact admissions, bounded by entry count and total retained input bytes.
    /// Decoded immutable facts also live with each admission; this is not a heap-byte bound.
    type Cache =
        private
            { Capacity: int
              MaximumImageBytes: int64
              Lock: obj
              Entries: Dictionary<ContentHash, Entry>
              Recency: LinkedList<ContentHash>
              mutable ImageBytes: int64 }

    let createCache capacity maximumImageBytes =
        if capacity < 0 then
            invalidArg (nameof capacity) "admission cache capacity cannot be negative"

        if maximumImageBytes < 0L then
            invalidArg (nameof maximumImageBytes) "admission cache image bound cannot be negative"

        { Capacity = capacity
          MaximumImageBytes = maximumImageBytes
          Lock = obj ()
          Entries = Dictionary<ContentHash, Entry>()
          Recency = LinkedList<ContentHash>()
          ImageBytes = 0L }

    /// One compilation session's admission outcomes by admission identity.
    type Session =
        private
            { Lock: obj
              Outcomes: Dictionary<ContentHash, Result<AdmittedBundle, BkiError>>
              mutable Shared: Cache option }

    let create () =
        { Lock = obj ()
          Outcomes = Dictionary<ContentHash, Result<AdmittedBundle, BkiError>>()
          Shared = None }

    /// The library owner attaches its cache before this work starts admitting dependencies.
    let attachCache (session: Session) cache =
        lock session.Lock (fun () -> session.Shared <- cache)

    let private sharedCache (session: Session) =
        lock session.Lock (fun () -> session.Shared)

    let private touch (cache: Cache) (entry: Entry) =
        cache.Recency.Remove entry.Recency
        cache.Recency.AddLast entry.Recency
        entry.Admission

    let private sharedAdmission (cache: Cache option) identity =
        cache
        |> Option.bind (fun cache ->
            lock cache.Lock (fun () ->
                match cache.Entries.TryGetValue identity with
                | true, entry -> Some(touch cache entry)
                | _ -> None))

    // Admission and callbacks run outside both locks. Racing successful admissions publish
    // one immutable value, so distinct sessions also share that value's bounded capsule facts.
    let private publishShared (cache: Cache option) identity imageBytes admission =
        match cache with
        | None -> admission
        | Some cache ->
            lock cache.Lock (fun () ->
                match cache.Entries.TryGetValue identity with
                | true, entry -> touch cache entry
                | _ when cache.Capacity = 0 || imageBytes > cache.MaximumImageBytes -> admission
                | _ ->
                    while cache.Entries.Count >= cache.Capacity
                          || cache.ImageBytes > cache.MaximumImageBytes - imageBytes do
                        let oldest = cache.Recency.First
                        cache.ImageBytes <- cache.ImageBytes - cache.Entries[oldest.Value].ImageBytes
                        cache.Entries.Remove oldest.Value |> ignore
                        cache.Recency.RemoveFirst()

                    let recency = cache.Recency.AddLast identity

                    cache.Entries.Add(
                        identity,
                        { Admission = admission
                          ImageBytes = imageBytes
                          Recency = recency }
                    )

                    cache.ImageBytes <- cache.ImageBytes + imageBytes
                    admission)

    /// Number of successful admissions the session retains.
    let count (session: Session) =
        lock session.Lock (fun () -> session.Outcomes.Values |> Seq.filter Result.isOk |> Seq.length)

    let private admissionFailure (problem: BkiError) =
        InfrastructureFailure(sprintf "%A" problem)

    let private retained (session: Session) identity =
        lock session.Lock (fun () ->
            match session.Outcomes.TryGetValue identity with
            | true, outcome -> Some outcome
            | false, _ -> None)

    // Concurrent consumers of one identity may both admit it; both outcomes are of the same
    // bytes under the same inputs, and every consumer continues from the first one published.
    let private publish (session: Session) identity outcome =
        lock session.Lock (fun () ->
            match session.Outcomes.TryGetValue identity with
            | true, existing -> existing
            | false, _ ->
                session.Outcomes.Add(identity, outcome)
                outcome)

    /// Admits one bounded bundle image for one consumer and returns that consumer's own handle.
    ///
    /// The image's admission identity is charged through charge (identity text, image length)
    /// before any reuse, so a session's budget counts each distinct admission once whether it is
    /// admitted here or reached through a replayed trace. An identity is admitted at most once per
    /// session: admission is a function of the identity's inputs, so its outcome, a shared
    /// admission or its rejection, is exactly the outcome for every later consumer of that
    /// identity. Any other image is opened, authenticated and verified afresh. Spans
    /// import-admission-hit/-shared-hit/-miss record the disposition. Cross-request reuse
    /// keeps only successful admissions, and consume always creates a fresh observation set.
    let admitImage session (queries: QueryExecutor) charge trust package cohort image =
        let inputs = Projection.admissionInputs trust package cohort image
        let identity = Projection.admissionIdentity inputs

        charge ("bki-admission:" + ContentHash.value identity) (Projection.imageLength image)
        |> Result.bind (fun () ->
            let outcome =
                match retained session identity with
                | Some outcome -> queries.Measure("import-admission-hit", fun () -> outcome)
                | None ->
                    let cache = sharedCache session

                    match sharedAdmission cache identity with
                    | Some admission ->
                        queries.Measure("import-admission-shared-hit", fun () -> Ok admission)
                        |> publish session identity
                    | None ->
                        queries.Measure(
                            "import-admission-miss",
                            fun () ->
                                Projection.admit inputs
                                |> Result.map (publishShared cache identity (Projection.imageLength image))
                                |> publish session identity
                        )

            outcome |> Result.mapError admissionFailure |> Result.map Projection.consume)

    /// Reads the bundle at path once into a bounded image and admits it through admitImage.
    let admit session queries charge trust package cohort path =
        Projection.readImage path
        |> Result.mapError admissionFailure
        |> Result.bind (admitImage session queries charge trust package cohort)
