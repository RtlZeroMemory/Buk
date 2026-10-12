// What this file is:
// MirWork is the work capability of one MIR request and its per-function work traces
// (PERF-IDENTITY-001 T4.5, ruling R52).
// What it does:
// Charges one unit of mir-work or verify-work, captures the work a computation charges as a
// trace in the query engine's own format (`WorkCharge` runs, `QueryExecutor.CaptureWork`), and
// replays a captured trace (`QueryExecutor.ReplayWorkOrRaise`). A phase records one segment per
// function it computes, in the phase's canonical (serial) order, beside the admitted product.
// Why and how:
// A product reused instead of recomputed must charge exactly what recomputing charges (R11), so
// budgets and the first capacity crossing do not depend on reuse. The query executor stays the one
// trace owner: a segment is an executor capture and a reuse is an executor replay, in place, so
// the request's charge sequence equals the recomputation's. Segments never enter a fingerprint.
// Attribution is outermost: work a nested segment would charge (a body-wide product forced while
// one function's segment is open) belongs to the open segment. Work outside every segment is
// program work, counted only in the phase's whole trace.
namespace Buk.Mir

open System.Threading
open Buk.Base
open Buk.Semantics

/// Captures and replays request work in the query engine's trace format.
type IMirWorkCapture =
    abstract Capture<'T> : (unit -> 'T) -> 'T * WorkCharge list
    abstract Replay: WorkCharge list -> unit

/// The MIR query families of one request (PERF-IDENTITY-001 T4.8): on an executor retained across
/// a workspace's requests (a compile host's, T4.9), a family product is an executor query keyed by
/// the compile unit, a stable function key and its input hash, whose work the executor captures and
/// replays on reuse (R11). Products are kept only for a later request, so a request executor and
/// work outside a request compute every product in place and never spell its key (rulings R93 and
/// K2: no retention cost where nothing is retained).
type IMirFamilies =
    /// The executor's existing retention decision. Identity preparation and read logs are
    /// required only when a product can survive this request.
    abstract Retained: bool

    /// The product of `key`: reused when the executor retains it, else computed. `key` (and the
    /// input hash it spells) and `fingerprint` are evaluated only when products are retained.
    /// `current`, when supplied, validates the stored snapshot's captured facts before Query's
    /// existing replay/cutoff. In-place work invokes none of these retained callbacks.
    abstract Product<'T> :
        key: (unit -> string) * compute: (unit -> 'T) * fingerprint: ('T -> ContentHash) * ?current: ('T -> bool) -> 'T

    /// Declares the product being computed transient: it read or wrote state its scope owns
    /// (a shared verification catalog), so it is returned but never retained (ruling R95). A
    /// product computed in place is retained by nothing, so there it declares nothing.
    abstract MarkTransient: unit -> unit
    /// A deterministic request statistic (ruling R10), never a work charge.
    abstract Count: string -> unit

/// The work capability of one MIR request: one unit of mir-work (`Check`), one unit of the
/// verify-work Production skips (`CheckVerify`, decision VC1), trace capture and replay, and the
/// request's query families.
type MirWork =
    {
        Check: unit -> unit
        CheckVerify: unit -> unit
        Traces: IMirWorkCapture
        Families: IMirFamilies
        /// The compile unit's target triple. Family keys read `<Family>:<package>@<target>/...`
        /// (ruling R101): work receipts and their attribution are per (package, target), so a
        /// target-independent body compiled for two targets in one request is two products, each
        /// charged by its own compile.
        Unit: string
    }

/// Who a segment's work belongs to: one function's product (by its stable key, R52), or a named
/// program-wide product.
type MirWorkOwner =
    | FunctionWork of FunctionKey
    | ProgramWork of string

type MirWorkSegment =
    { Owner: MirWorkOwner
      Charges: WorkCharge list }

/// One phase's work: its whole trace and its segments in canonical order.
type MirWorkTrace =
    { Phase: WorkCharge list
      Segments: MirWorkSegment list }

/// The segments one phase records (outermost attribution).
type MirWorkRecorder =
    private
        { Work: MirWork
          Segments: ResizeArray<MirWorkSegment>
          mutable Open: bool }

[<RequireQualifiedAccess>]
module MirWork =
    /// The work of a request served by `queries`: the given charges, captured and replayed by the
    /// executor (a replay that crosses capacity raises exactly as the recomputation's charge).
    // Families that compute every product in place (`count` receives the request statistics).
    let private inPlace count =
        { new IMirFamilies with
            member _.Retained = false

            member _.Product<'T>(_: unit -> string, compute: unit -> 'T, _: 'T -> ContentHash, ?current: 'T -> bool) =
                ignore current
                compute ()

            member _.MarkTransient() = ()
            member _.Count name = count name }

    /// The work of a request served by `queries`: the given charges, captured and replayed by the
    /// executor (a replay that crosses capacity raises exactly as the recomputation's charge). The
    /// families keep products only when `queries` is retained across requests; a request executor
    /// computes them in place, charging exactly the same work.
    let ofExecutor (queries: QueryExecutor) (cancellation: CancellationToken) unit check checkVerify =
        { Unit = unit
          Check = check
          CheckVerify = checkVerify
          Traces =
            { new IMirWorkCapture with
                member _.Capture<'T>(compute: unit -> 'T) = queries.CaptureWork compute

                member _.Replay charges =
                    queries.ReplayWorkOrRaise(cancellation, charges) }
          Families =
            if queries.Retained then
                { new IMirFamilies with
                    member _.Retained = queries.Retained

                    member _.Product<'T>
                        (key: unit -> string, compute: unit -> 'T, fingerprint: 'T -> ContentHash, ?current: 'T -> bool)
                        =
                        queries.EvaluateOrRaise(
                            QueryKey.create<'T> (key ()),
                            cancellation,
                            compute,
                            fingerprint,
                            QueryAccounting.Internal,
                            QueryTransience.Propagate,
                            ?current = current
                        )

                    member _.MarkTransient() = queries.MarkTransient()
                    member _.Count name = queries.Count name }
            else
                inPlace queries.Count }

    /// Work outside a request (tests and tools): the given charges; traces are empty.
    let unmetered check checkVerify =
        { Unit = ""
          Check = check
          CheckVerify = checkVerify
          Traces =
            { new IMirWorkCapture with
                member _.Capture<'T>(compute: unit -> 'T) = compute (), []
                member _.Replay _ = () }
          Families = inPlace ignore }

    let empty = { Phase = []; Segments = [] }

    let private record recorder owner charges =
        recorder.Segments.Add { Owner = owner; Charges = charges }

    /// Runs `compute` as `owner`'s segment and returns its value and the charges it made. The
    /// charges are always captured (the executor's captures nest), so a product computed inside
    /// another segment still replays exactly; the segment is recorded only at the outermost level
    /// (outermost attribution), where nested work belongs to the open segment.
    let segmentWithCharges (recorder: MirWorkRecorder) owner (compute: unit -> 'T) =
        if recorder.Open then
            recorder.Work.Traces.Capture compute
        else
            recorder.Open <- true

            try
                let value, charges = recorder.Work.Traces.Capture compute
                record recorder owner charges
                value, charges
            finally
                recorder.Open <- false

    let segment recorder owner (compute: unit -> 'T) =
        segmentWithCharges recorder owner compute |> fst

    /// Charges a reused product's captured segment in place of recomputing it and records it
    /// (inside an open segment, the charges are that segment's).
    let replay (recorder: MirWorkRecorder) owner (charges: WorkCharge list) =
        recorder.Work.Traces.Replay charges

        if not recorder.Open then
            record recorder owner charges

    /// Runs one phase with a fresh recorder and returns its value and trace.
    let phase (work: MirWork) (compute: MirWorkRecorder -> 'T) =
        let recorder =
            { Work = work
              Segments = ResizeArray()
              Open = false }

        let value, charges = work.Traces.Capture(fun () -> compute recorder)

        value,
        { Phase = charges
          Segments = List.ofSeq recorder.Segments }

    /// The work capability a phase's recorder serves.
    let work (recorder: MirWorkRecorder) = recorder.Work
