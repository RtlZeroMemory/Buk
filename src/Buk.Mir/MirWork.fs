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
// Parallel dispatch (PERF-PARALLEL-001 T5.3, ruling S5-R74): the request's worker budget and job
// width travel on this same record for both the retained and the one-shot executor routes. The
// executor, its query families and trace replay stay on the calling thread; a worker receives a
// narrowed copy whose charges record into its own QueryWorkRecorder and whose families refuse.
// `mapCanonical` replays the recorded charges on the caller in canonical input order, so capacity,
// work totals and the first failure equal the serial execution for every job count. A worker
// records a unit charge exactly when the serial check charges one (`ChargesWork`): a
// cancellation-only check stays cancellation-only on a worker, so dispatch never invents work
// the serial execution does not charge (integration defect INT-1).
namespace Buk.Mir

open System
open System.Runtime.ExceptionServices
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
        /// The request's execution transport (S5-R74): the shared process worker ceiling, this
        /// request's job width and its cancellation. Present on both executor routes; job width 1
        /// keeps every phase on the caller with the original charges.
        Workers: WorkerBudget
        Jobs: int
        Cancellation: CancellationToken
        /// The (limit, maximum) each unit charge records under, mir-work then verify-work. A
        /// worker's recorder charges these exact limits so the caller's canonical replay decides
        /// capacity where the serial charge would have.
        MirLimit: string * int
        VerifyLimit: string * int
        /// Whether the unit checks charge the request's work counters at all. A physical compile
        /// outside an aggregate session checks cancellation only (CompilationHost.checkMirWork),
        /// so its serial execution charges no mir-work; a worker must then record none either,
        /// or the caller's canonical replay would invent charges at width (INT-1).
        ChargesWork: bool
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
    /// computes them in place, charging exactly the same work. `chargesWork` states whether
    /// `check`/`checkVerify` charge the request's work counters; the caller that supplies the
    /// checks is the one owner of that fact, so workers record exactly what they charge (INT-1).
    let ofExecutor
        (queries: QueryExecutor)
        (cancellation: CancellationToken)
        unit
        (chargesWork: bool)
        check
        checkVerify
        =
        { Unit = unit
          Workers = WorkerBudget.shared
          Jobs = 1
          Cancellation = cancellation
          MirLimit = "mir-work", queries.Limits.MaxMirWork
          VerifyLimit = "verify-work", queries.Limits.MaxMirWork
          ChargesWork = chargesWork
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

    /// Work outside a request (tests and tools): the given charges; traces are empty. Job width 1
    /// keeps the given charges on the caller exactly; a caller may widen the record's Jobs field
    /// to dispatch, accepting recorder charges in place of its own.
    let unmetered check checkVerify =
        { Unit = ""
          Workers = WorkerBudget.shared
          Jobs = 1
          Cancellation = CancellationToken.None
          MirLimit = "mir-work", Int32.MaxValue
          VerifyLimit = "verify-work", Int32.MaxValue
          ChargesWork = true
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

    // The narrowed work one worker receives: charges record into its own recorder under the
    // request's exact limits, captures and replays stay inside that recorder, and the executor
    // families refuse (products are published only on the caller, ruling S5-R74).
    let internal workerWork (work: MirWork) (recorder: QueryWorkRecorder) =
        let record charges =
            for charge in charges do
                recorder.Record(charge.Limit, charge.Maximum, charge.Amount, charge.Calls, charge.Distinct)

        let charge (limit, maximum) () =
            work.Cancellation.ThrowIfCancellationRequested()

            if work.ChargesWork then
                recorder.Record(limit, maximum, 1L, 1L, None)

        { work with
            Check = charge work.MirLimit
            CheckVerify = charge work.VerifyLimit
            Traces =
                { new IMirWorkCapture with
                    member _.Capture<'T>(compute: unit -> 'T) =
                        let before = recorder.Take()

                        try
                            let value = compute ()
                            let inner = recorder.Take()
                            record (before @ inner)
                            value, inner
                        with error ->
                            record (before @ recorder.Take())
                            raise error

                    member _.Replay charges = record charges }
            Families =
                { new IMirFamilies with
                    member _.Retained = false

                    member _.Product<'T>(_: unit -> string, _: unit -> 'T, _: 'T -> ContentHash, ?current: 'T -> bool) =
                        ignore current
                        invalidOp "MIR query families are caller-only; a parallel task cannot demand a product"

                    member _.MarkTransient() =
                        invalidOp "MIR query families are caller-only; a parallel task cannot mark a product transient"

                    member _.Count _ =
                        invalidOp "MIR query families are caller-only; a parallel task cannot count a statistic" } }

    /// Runs `task` over `inputs` under the request's worker budget at its job width and returns
    /// the results in input order. At width 1 (or for a single input) the tasks run on the caller
    /// with the original work, unchanged. Otherwise each task charges a private recorder; the
    /// caller then replays every task's charges in canonical input order and only then surfaces
    /// its result or rethrows its failure, so the first capacity crossing, the first failure,
    /// work totals and results equal the serial execution for every job count. A task must be
    /// pure apart from its charges: it receives the narrowed worker work above and may read only
    /// state frozen before dispatch.
    let mapCanonical (work: MirWork) (inputs: 'T list) (task: MirWork -> 'T -> 'U) : 'U list =
        if work.Jobs <= 1 || inputs.Length < 2 then
            inputs |> List.map (task work)
        else
            let outcomes =
                work.Workers.Map(
                    work.Jobs,
                    work.Cancellation,
                    Array.ofList inputs,
                    fun input ->
                        let recorder = QueryWorkRecorder()

                        let result =
                            try
                                Ok(task (workerWork work recorder) input)
                            with error ->
                                Error(ExceptionDispatchInfo.Capture error)

                        result, recorder.Take()
                )

            [ for result, charges in outcomes do
                  work.Traces.Replay charges

                  match result with
                  | Ok value -> yield value
                  | Error failure -> failure.Throw() ]

/// One speculative task's outcome and the charges it recorded, not yet replayed.
type MirWorkSpeculation<'T> =
    { Outcome: Choice<'T, ExceptionDispatchInfo>
      Charges: WorkCharge list }

[<RequireQualifiedAccess>]
module MirWorkSpeculation =
    /// Runs `task` over `inputs` like `MirWork.mapCanonical` but replays nothing: each outcome
    /// (a value or its captured failure) travels with its recorded charges. The caller validates
    /// each outcome against the serial state it would have read, replays an accepted outcome's
    /// charges through `work.Traces.Replay` in canonical input order, and discards a rejected
    /// outcome's charges before recomputing it serially, so accepted work is charged exactly
    /// once and discarded speculation is never charged (T5.3 contract batches).
    let map (work: MirWork) (inputs: 'T list) (task: MirWork -> 'T -> 'U) : MirWorkSpeculation<'U> list =
        let runOne input =
            let recorder = QueryWorkRecorder()

            let outcome =
                try
                    Choice1Of2(task (MirWork.workerWork work recorder) input)
                with error ->
                    Choice2Of2(ExceptionDispatchInfo.Capture error)

            { Outcome = outcome
              Charges = recorder.Take() }

        if work.Jobs <= 1 || inputs.Length < 2 then
            inputs |> List.map runOne
        else
            work.Workers.Map(work.Jobs, work.Cancellation, Array.ofList inputs, runOne)
            |> List.ofArray
