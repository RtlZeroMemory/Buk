// What this file is:
// ImportAdmission, the compilation-session owner of admitted imported .bki bundles.
// What it does:
// Reads each imported bundle into one bounded private image, keys it by its admission identity (the
// image bytes, trust key, expected package and cohort) and admits it at most once per session. Every
// consumer of an admitted identity receives its own VerifiedBundle handle on the shared immutable
// admission, and the session charges its imported-bytes budget once per distinct identity.
// Why and how:
// A session that compiles several packages against the same dependencies (the numeric-policy
// qualifications, a native build's dependency graph) used to open, authenticate, decode and verify
// the same bundle for every consumer and to charge its bytes each time. Admission is a pure function
// of the identity's inputs within one compiler build, so an exactly matching identity is exactly
// valid for its consumer. Changed bytes change the identity and are admitted afresh, failures are
// never retained, and authority, target and profile stay consumer-side facts that each consumer
// applies to its own handle. The table lives only as long as its CompilationWork.
namespace Buk.Compiler

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal ImportAdmission =

    /// One compilation session's admitted bundles by admission identity.
    type Session =
        private
            { Lock: obj
              Admitted: Dictionary<ContentHash, AdmittedBundle> }

    let create () =
        { Lock = obj ()
          Admitted = Dictionary<ContentHash, AdmittedBundle>() }

    /// Number of distinct admissions the session retains.
    let count session =
        lock session.Lock (fun () -> session.Admitted.Count)

    let private admissionFailure (problem: BkiError) =
        InfrastructureFailure(sprintf "%A" problem)

    let private retained session identity =
        lock session.Lock (fun () ->
            match session.Admitted.TryGetValue identity with
            | true, admitted -> Some admitted
            | false, _ -> None)

    // Concurrent consumers of one identity may both admit it; both admissions are of the same
    // bytes under the same inputs, and every consumer continues from the first one published.
    let private publish session identity admitted =
        lock session.Lock (fun () ->
            match session.Admitted.TryGetValue identity with
            | true, existing -> existing
            | false, _ ->
                session.Admitted.Add(identity, admitted)
                admitted)

    /// Admits the bundle at path for one consumer and returns that consumer's own handle.
    ///
    /// The image is read once and its admission identity charged through charge (identity text,
    /// image length) before any reuse, so a session's budget counts each distinct admission once
    /// whether it is admitted here or reached through a replayed trace. A retained admission is
    /// served only for an identical identity; any other image is opened, authenticated and
    /// verified, and only a success is retained. Spans import-admission-hit/-miss record the
    /// disposition.
    let admit session (queries: QueryExecutor) charge trust package cohort path =
        Projection.readImage path
        |> Result.mapError admissionFailure
        |> Result.bind (fun image ->
            let inputs = Projection.admissionInputs trust package cohort image
            let identity = Projection.admissionIdentity inputs

            charge ("bki-admission:" + ContentHash.value identity) (Projection.imageLength image)
            |> Result.bind (fun () ->
                match retained session identity with
                | Some admitted -> queries.Measure("import-admission-hit", fun () -> Ok(Projection.consume admitted))
                | None ->
                    queries.Measure(
                        "import-admission-miss",
                        fun () ->
                            Projection.admit inputs
                            |> Result.mapError admissionFailure
                            |> Result.map (publish session identity >> Projection.consume)
                    )))
