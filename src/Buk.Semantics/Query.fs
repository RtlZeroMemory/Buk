// What this file is:
// Typed query caching, cancellable request generations and opt-in nested timing.
// What it does:
// Retains successful query values/dependencies and publishes only the current request.
// Why and how:
// QueryRequests serializes generation transitions; QueryExecutor owns a separate mutable
// dependency cache whose evaluations must be serialized by its caller. Measurement spans
// reuse that same owner so phase timing cannot invent a second query graph or change keys.
// Request-work traces are captured and replayed by the same owner, so a product reused
// across requests charges the same budgets as recomputing it. A distinct charge counts at
// most once per request under its identity, both when made and when replayed, so work that
// one request performs once (one admission of an imported bundle) is charged once however
// many consumers or replayed traces name it.
// Successful queries retain their own charge runs and child demands. New requests replay each
// current product once; equal-fingerprint cutoffs resolve current child work. An observing parent
// cannot retain a handled outer failure, whose outcome has no stable fingerprint.
// Capacity depends on the program, never on how finely the compiler partitions its work
// (decision QC1, ruling R79): an Internal query (the compile driver's own phase, file and later
// body queries, bounded by the source and package limits and the host's memory ceiling) counts
// toward no query limit; a Demand query counts toward MaxEvaluations, MaxRetainedQueries and
// MaxDepth, whose depth counts Demand queries only. Internal nesting is bounded by construction
// (a fixed phase chain per package, packages nested at most MaxLoadDepth deep), so an Internal
// query must never nest by data-dependent recursion: body and function chains are scheduled
// iteratively, and re-entrant semantic or Meta demands are Demand queries. A capacity crossing names its
// key with a trailing content hash abbreviated to 16 hex digits (decision DK1); the key itself
// keeps the full hash.
// An executor created `retained` serves the sequence of requests of one workspace (a compile
// host's, PERF-IDENTITY-001 T4.9): only there do the families that keep products across requests
// (the binder's Body, the MIR families) key and record them, and `RetainCurrent` ends each request
// with an iterative sweep that keeps exactly the products the request reached and whose demands are
// still current (rulings R79, R119). `Nested` runs a request inside a request on the same executor
// (a candidate of a session), with its own demand scope and budgets, and restores the parent's
// reached set, work and capacity afterwards (R97, R113). A result marked transient is returned but
// never cached, and its work folds into the nearest query that declared a transient scope (R95).
// A query that owns its stage's work (`ownsWork`) names every capacity crossing inside it, whether
// a nested product was computed or reused, so a crossing's key never depends on reuse (DK1, R123).
// `Release(preserveStatistics)` drops every product, dependency and backing of a failed workspace
// while keeping its terminal statistics.

namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Diagnostics
open System.Threading
open Buk.Base

type QueryKey<'result> = private QueryKey of string

// QueryKey gives callers a result-typed name; cache identity also includes the CLR
// result type, preventing an equal spelling with another type from being unboxed as it.
[<RequireQualifiedAccess>]
module QueryKey =
    let create<'result> value : QueryKey<'result> = QueryKey value
    let value (QueryKey value) = value

[<Struct>]
type private QueryIdentity = { Name: string; ResultType: Type }

// The key text a capacity crossing reports (decision DK1): a key ending in `@` and a full
// SHA-256 hex digest shows its first 16 digits; every other key shows as it is.
[<RequireQualifiedAccess>]
module private CapacityKey =
    let private digest = 64
    let private shown = 16

    let display (name: string) =
        let at = name.LastIndexOf '@'

        if
            at >= 0
            && name.Length = at + 1 + digest
            && name |> Seq.skip (at + 1) |> Seq.forall Uri.IsHexDigit
        then
            name.Substring(0, at + 1 + shown)
        else
            name

type CacheDisposition =
    | Hit
    | Recomputed
    | Cutoff
    | FailedRun
    | CancelledRun
    | CycleRun
    | CapacityRun

/// Which query limits count a query (decision QC1, ruling R79). `Demand` counts toward
/// MaxEvaluations, MaxRetainedQueries and MaxDepth (the depth of Demand queries on the stack);
/// `Internal`, set only by the compile driver for its own phases, member files and bodies,
/// counts toward none and must never nest by data-dependent recursion.
[<RequireQualifiedAccess>]
type QueryAccounting =
    | Demand
    | Internal

/// How a query takes a transient child result (PERF-IDENTITY-001 T4.8, ruling R95). A compute
/// that read or wrote state owned by an enclosing computation (a shared verification catalog)
/// calls `QueryExecutor.MarkTransient`: its value is returned but never cached, and its work is
/// folded into its parent's own work. The query that owns that state's lifetime declares `Scope`
/// and stays cacheable; a query in between declares `Propagate` and becomes transient itself;
/// any other parent (`Refuse`, the default) fails closed, since a cacheable parent that kept a
/// transient child's work would replay an order-dependent charge.
[<RequireQualifiedAccess>]
type QueryTransience =
    | Refuse
    | Propagate
    | Scope

type QueryError<'error> =
    | Cancelled
    | Cycle of string list
    | Failed of 'error
    | Capacity of QueryCapacity

exception private QueryWorkCapacityExceeded of QueryCapacity

[<RequireQualifiedAccess>]
module QueryWork =
    /// Whether `error` is a stage-work capacity failure raised by `QueryExecutor.CheckWork`: a
    /// request outcome, which a caller that records other exceptions must let propagate.
    let isCapacityExceeded (error: exn) =
        match error with
        | QueryWorkCapacityExceeded _ -> true
        | _ -> false

    /// Raises a capacity outcome a nested Internal query returned, so the enclosing computation
    /// stops exactly as the work check that crossed it would have stopped it.
    let raiseCapacity (capacity: QueryCapacity) : 'T =
        raise (QueryWorkCapacityExceeded capacity)

type QueryStatistics =
    { Evaluations: int64
      ExecutedQueries: int64
      CacheHits: int64
      Cutoffs: int64
      RequestEvaluations: int64
      RequestWork: Map<string, int64>
      CacheEntries: int
      StaleEntries: int
      DirtyEntries: int
      ActiveObservations: int
      DependencyEdges: int
      RetainedBackingGenerations: int
      LastCapacity: QueryCapacity option }

type QueryRecord =
    { Key: string
      Dependencies: string list
      Fingerprint: ContentHash option
      BackingGeneration: Guid option
      Disposition: CacheDisposition
      Why: string
      InclusiveMilliseconds: float
      ExclusiveMilliseconds: float
      FingerprintMilliseconds: float
      AllocatedBytes: int64
      EvaluationCount: int64 }

// PhaseRecord is query-adjacent accounting, not a cache key. Inclusive time includes
// nested children; exclusive time subtracts those children and must not be summed
// with them into a fake total. CallCount accumulates repeated spans of the same name.
type PhaseRecord =
    { Name: string
      InclusiveMilliseconds: float
      ExclusiveMilliseconds: float
      FingerprintMilliseconds: float
      AllocatedBytes: int64
      CallCount: int64
      Disposition: string }

// WorkCharge is one ordered run of request-work charges observed by CaptureWork.
// Consecutive unit charges (CheckWork) of one limit coalesce into a run whose Amount
// equals its Calls; any other charge stays a single call. Keeping order and unit runs
// lets ReplayWork latch the same first capacity crossing a recomputation would. Distinct
// names a charge made through ChargeDistinctWork: it is always recorded, and it accumulates
// only the first time its limit and identity occur in a request.
type WorkCharge =
    { Limit: string
      Maximum: int
      Amount: int64
      Calls: int64
      Distinct: string option }

// An active CaptureWork trace. The open unit run is kept in mutable fields so the
// hot CheckWork path extends it without allocating; it is flushed into Charges before
// any different charge and when the capture closes.
[<ReferenceEquality>]
type private WorkCapture =
    { Charges: ResizeArray<WorkCharge>
      mutable RunLimit: string
      mutable RunMaximum: int
      mutable RunCalls: int64 }

// A retained recipe separates a query's own charges from child demands. Children resolve
// their current recipe after a fingerprint cutoff; an unchanged value can have new work.
[<ReferenceEquality>]
type private QueryWorkTrace =
    { Owner: QueryIdentity
      OwnsWork: bool
      Steps: QueryWorkStep list }

and private QueryWorkStep =
    | Charges of WorkCharge list
    | Demand of QueryIdentity * ContentHash
    | RetainedDemand of QueryIdentity
    | ScopedWork of QueryIdentity * QueryWorkStep list

type private QueryWorkCapture =
    { OwnWork: WorkCapture
      Steps: ResizeArray<QueryWorkStep>
      mutable Cacheable: bool
      // Set by MarkTransient (ruling R95): the result is not cached and its steps fold into the
      // parent capture, whose Transience decides whether that is allowed.
      mutable Transient: bool
      Transience: QueryTransience }

type private QueryWorkReplayStep =
    | EnterWork of QueryWorkTrace
    | LeaveWork of QueryWorkTrace
    | ReplayStep of QueryWorkStep
    | EnterOwner of QueryIdentity
    | LeaveOwner

type private MeasurementSpan() =
    let timer = Stopwatch.StartNew()
    let startAllocated = GC.GetAllocatedBytesForCurrentThread()
    let mutable childMilliseconds = 0.0
    let mutable fingerprintMilliseconds = 0.0

    member _.InclusiveMilliseconds = timer.Elapsed.TotalMilliseconds
    member _.ChildMilliseconds = childMilliseconds
    member _.FingerprintMilliseconds = fingerprintMilliseconds

    member _.AllocatedBytes =
        let current = GC.GetAllocatedBytesForCurrentThread()

        if current >= startAllocated then
            current - startAllocated
        else
            0L

    member _.AddChild milliseconds =
        childMilliseconds <- childMilliseconds + milliseconds

    member _.AddFingerprint milliseconds =
        fingerprintMilliseconds <- fingerprintMilliseconds + milliseconds

type private CacheEntry =
    { Value: obj
      Fingerprint: ContentHash
      Generation: Guid
      Work: QueryWorkTrace }

type QueryRequestStatistics =
    { ActiveGenerations: int
      SupersededGenerations: int
      RetainedGenerations: int }

// QueryRequests owns concurrent generation admission and publication. Cancellation runs
// outside the gate because callbacks may re-enter; each Run removes/disposes its own source.
type QueryRequests<'result>(?limits: QueryLimits) =
    let limits = defaultArg limits QueryLimits.defaults
    let gate = obj ()
    let active = Dictionary<Guid, CancellationTokenSource>()
    let mutable current = Guid.Empty
    let mutable published: (Guid * 'result) option = None
    let mutable closed = false

    let cancel (source: CancellationTokenSource) =
        try
            source.Cancel()
        with :? ObjectDisposedException ->
            ()

    let clear close =
        let sources =
            lock gate (fun () ->
                closed <- closed || close
                current <- Guid.Empty
                published <- None
                active.Values |> Seq.toArray)

        let errors = ResizeArray<exn>()

        for source in sources do
            try
                cancel source
            with error ->
                errors.Add error

        if errors.Count > 0 then
            raise (AggregateException(errors).Flatten())

    member _.Limits = limits
    member _.Latest = lock gate (fun () -> published |> Option.map snd)

    member _.Statistics() =
        lock gate (fun () ->
            { ActiveGenerations = active.Count
              SupersededGenerations = active.Keys |> Seq.filter ((<>) current) |> Seq.length
              RetainedGenerations =
                active.Count
                + (match published with
                   | Some(id, _) when not (active.ContainsKey id) -> 1
                   | _ -> 0) })

    member _.Release() = clear false

    member _.Run(cancellation: CancellationToken, compute: CancellationToken -> 'result) =
        let id = Guid.NewGuid()

        let previous, admission =
            lock gate (fun () ->
                let previous =
                    match active.TryGetValue current with
                    | true, source -> Some source
                    | _ -> None

                // Even a rejected admission supersedes the previous generation and clears
                // publication. Superseded computations remain counted until their finally exits.
                current <- id
                published <- None

                if closed then
                    previous, Error Cancelled
                elif active.Count >= limits.MaxRequestGenerations then
                    previous,
                    Error(
                        Capacity
                            { Key = "requests"
                              Limit = "request-generations"
                              Maximum = limits.MaxRequestGenerations
                              Observed = int64 active.Count + 1L }
                    )
                else
                    let source = CancellationTokenSource.CreateLinkedTokenSource cancellation
                    active.Add(id, source)
                    previous, Ok source)

        match admission with
        | Error problem ->
            previous |> Option.iter cancel
            Error problem
        | Ok source ->
            try
                try
                    previous |> Option.iter cancel
                    source.Token.ThrowIfCancellationRequested()
                    let result = compute source.Token

                    lock gate (fun () ->
                        if not closed && current = id && not source.IsCancellationRequested then
                            published <- Some(id, result)
                            Ok result
                        else
                            Error Cancelled)
                with :? OperationCanceledException when source.IsCancellationRequested ->
                    Error Cancelled
            finally
                lock gate (fun () -> active.Remove id |> ignore)
                source.Dispose()

    interface IDisposable with
        member _.Dispose() = clear true

// QueryExecutor is a caller-serialized cache, not a parallel evaluator. Successful values
// and committed dependency edges survive requests; failed runs retain records, not successes.
// `retained`: the executor serves a sequence of requests of one workspace (a compile host's,
// PERF-IDENTITY-001 T4.9), so the families that keep products across requests (the binder's
// `Body`) record what reuse needs; a request executor records nothing for them.
type QueryExecutor(?limits: QueryLimits, ?measure: bool, ?retained: bool) =
    let limits = defaultArg limits QueryLimits.defaults
    let measure = defaultArg measure false
    let retained = defaultArg retained false
    let mutable evaluations = 0L
    let mutable executedQueries = 0L
    let mutable cacheHits = 0L
    let mutable cutoffs = 0L
    let mutable requestEvaluations = 0L
    let mutable lastCapacity = None
    let requestWork = Dictionary<string, int64>()
    let cache = Dictionary<QueryIdentity, CacheEntry>()
    let stale = Dictionary<QueryIdentity, CacheEntry>()
    let dependencies = Dictionary<QueryIdentity, HashSet<QueryIdentity>>()

    let reverseDependencies = Dictionary<QueryIdentity, HashSet<QueryIdentity>>()

    let observed = Dictionary<QueryIdentity, HashSet<QueryIdentity>>()
    let dirty = HashSet<QueryIdentity>()
    let records = Dictionary<QueryIdentity, QueryRecord>()
    // Internal-class identities (QC1) never consume a request scope's retention budget.
    let internalKeys = HashSet<QueryIdentity>()
    // The outer scope preserves ordinary retained-record accounting across BeginRequest.
    // Each Nested scope counts only its own Demand identities, including cached child traces.
    let demandScopes = ResizeArray<HashSet<QueryIdentity>>()
    do demandScopes.Add(HashSet())
    let phases = Dictionary<string, PhaseRecord>(StringComparer.Ordinal)
    let counters = Dictionary<string, int64>(StringComparer.Ordinal)
    let spanStack = ResizeArray<MeasurementSpan>()
    // Active CaptureWork traces, innermost last. They live only for their compute call.
    let workCaptures = ResizeArray<WorkCapture * HashSet<QueryWorkTrace>>()
    let queryWorkCaptures = ResizeArray<QueryWorkCapture>()
    let appliedQueryWork = HashSet<QueryWorkTrace>(HashIdentity.Reference)
    let mutable replayingQueryWork = false
    // The Internal-class identities the current request demanded successfully: what a retained
    // executor keeps for the next request (RetainCurrent).
    let reachedInternal = HashSet<QueryIdentity>()
    // The last ordinary request's backing and its outer-request checkpoint. Cache-served
    // requests may keep that generation, but their own reached products never extend it.
    let retainedBacking = HashSet<QueryIdentity>()
    let requestBacking = HashSet<QueryIdentity>()
    // Limit and identity of every distinct charge accumulated in the current request.
    let distinctWork = HashSet<struct (string * string)>()

    let isUnitRun (charge: WorkCharge) =
        charge.Distinct.IsNone && charge.Amount = charge.Calls

    let flushRun (capture: WorkCapture) =
        if capture.RunCalls > 0L then
            capture.Charges.Add
                { Limit = capture.RunLimit
                  Maximum = capture.RunMaximum
                  Amount = capture.RunCalls
                  Calls = capture.RunCalls
                  Distinct = None }

            capture.RunCalls <- 0L

    let recordCapture (capture: WorkCapture) limit maximum amount calls distinct =
        if Option.isNone distinct && amount = calls then
            if
                not (
                    capture.RunCalls > 0L
                    && capture.RunLimit = limit
                    && capture.RunMaximum = maximum
                )
            then
                flushRun capture
                capture.RunLimit <- limit
                capture.RunMaximum <- maximum

            capture.RunCalls <- capture.RunCalls + calls
        else
            flushRun capture

            capture.Charges.Add
                { Limit = limit
                  Maximum = maximum
                  Amount = amount
                  Calls = calls
                  Distinct = distinct }

    // Explicit captures observe all work, including nested queries and replay. A query
    // records only its own charges: each child contributes a demand, never a flattened copy.
    let recordWork limit maximum amount calls distinct =
        if not replayingQueryWork then
            for capture, _ in workCaptures do
                recordCapture capture limit maximum amount calls distinct

        if not replayingQueryWork && queryWorkCaptures.Count > 0 then
            recordCapture queryWorkCaptures[queryWorkCaptures.Count - 1].OwnWork limit maximum amount calls distinct

    let flushQueryWork capture =
        flushRun capture.OwnWork

        if capture.OwnWork.Charges.Count > 0 then
            capture.Steps.Add(Charges(List.ofSeq capture.OwnWork.Charges))
            capture.OwnWork.Charges.Clear()

    let recordDemand trace fingerprint cacheable =
        if queryWorkCaptures.Count > 0 then
            let parent = queryWorkCaptures[queryWorkCaptures.Count - 1]
            flushQueryWork parent

            match fingerprint with
            | Some fingerprint when cacheable -> parent.Steps.Add(Demand(trace.Owner, fingerprint))
            // Outer failures have no stable outcome fingerprint. A caller that handles one
            // still returns its value, but it and its observing ancestors cannot cache it.
            | _ -> parent.Cacheable <- false

    // A transient child's steps become its parent's own (ruling R95): the parent replays them as
    // its own work and records no demand of the uncached child. Only a declared scope or a
    // propagating parent may take them; a completed transient under any other parent is a
    // compiler invariant failure.
    let foldTransient (trace: QueryWorkTrace) completed =
        if queryWorkCaptures.Count = 0 then
            if completed then
                invalidOp $"transient query '{trace.Owner.Name}' has no enclosing scope"
        else
            let parent = queryWorkCaptures[queryWorkCaptures.Count - 1]

            match parent.Transience with
            | QueryTransience.Scope -> ()
            | QueryTransience.Propagate -> parent.Transient <- true
            | QueryTransience.Refuse ->
                if completed then
                    invalidOp
                        $"transient query '{trace.Owner.Name}' returned to a parent that declares no transient scope"

            flushQueryWork parent

            // Folding discards the transient value, not the demand that consumed retention.
            if not (internalKeys.Contains trace.Owner) then
                parent.Steps.Add(RetainedDemand trace.Owner)

            if trace.OwnsWork then
                parent.Steps.Add(ScopedWork(trace.Owner, trace.Steps))
            else
                parent.Steps.AddRange trace.Steps

            if not completed then
                parent.Cacheable <- false

    let currentWork key fingerprint =
        match cache.TryGetValue key with
        | true, entry when not (dirty.Contains key) && entry.Fingerprint = fingerprint -> entry.Work
        | _ -> invalidOp "retained query work has no current matching child"

    // A receipt capture can start after a child already ran in this request. Observe the
    // child's recipe once within that capture even when request accounting already charged it.
    // Internal replay then changes totals only; it must not flatten a second copy into receipts.
    let observeRetainedWork (cancellation: CancellationToken) trace =
        for capture, seen in workCaptures do
            let pending = Stack<QueryWorkReplayStep>()
            pending.Push(EnterWork trace)

            while pending.Count > 0 do
                cancellation.ThrowIfCancellationRequested()

                match pending.Pop() with
                | EnterWork trace when seen.Contains trace -> ()
                | EnterWork trace ->
                    pending.Push(LeaveWork trace)

                    for step in List.rev trace.Steps do
                        pending.Push(ReplayStep step)
                | LeaveWork trace -> seen.Add trace |> ignore
                | ReplayStep(Charges charges) ->
                    for charge in charges do
                        cancellation.ThrowIfCancellationRequested()
                        recordCapture capture charge.Limit charge.Maximum charge.Amount charge.Calls charge.Distinct
                | ReplayStep(Demand(key, fingerprint)) -> pending.Push(EnterWork(currentWork key fingerprint))
                | ReplayStep(RetainedDemand _) -> ()
                | ReplayStep(ScopedWork(_, steps)) ->
                    for step in List.rev steps do
                        pending.Push(ReplayStep step)
                | EnterOwner _
                | LeaveOwner -> ()

    let emptyTiming record : QueryRecord =
        { record with
            InclusiveMilliseconds = 0.0
            ExclusiveMilliseconds = 0.0
            FingerprintMilliseconds = 0.0
            AllocatedBytes = 0L
            EvaluationCount = 1L }

    let queryRecord keyName deps fp gen disp why =
        emptyTiming
            { Key = keyName
              Dependencies = deps
              Fingerprint = fp
              BackingGeneration = gen
              Disposition = disp
              Why = why
              InclusiveMilliseconds = 0.0
              ExclusiveMilliseconds = 0.0
              FingerprintMilliseconds = 0.0
              AllocatedBytes = 0L
              EvaluationCount = 1L }

    let enterSpan () =
        if measure then
            spanStack.Add(MeasurementSpan())

    let exitSpan () =
        if measure && spanStack.Count > 0 then
            let span = spanStack[spanStack.Count - 1]
            let inclusive = span.InclusiveMilliseconds
            spanStack.RemoveAt(spanStack.Count - 1)

            if spanStack.Count > 0 then
                spanStack[spanStack.Count - 1].AddChild inclusive

    let timedFingerprint fingerprint value =
        if not measure || spanStack.Count = 0 then
            fingerprint value
        else
            let timer = Stopwatch.StartNew()
            let result = fingerprint value
            timer.Stop()
            spanStack[spanStack.Count - 1].AddFingerprint timer.Elapsed.TotalMilliseconds
            result

    let publishRecord key (record: QueryRecord) =
        let timed =
            if measure && spanStack.Count > 0 then
                let span = spanStack[spanStack.Count - 1]

                { record with
                    InclusiveMilliseconds = span.InclusiveMilliseconds
                    ExclusiveMilliseconds = max 0.0 (span.InclusiveMilliseconds - span.ChildMilliseconds)
                    FingerprintMilliseconds = span.FingerprintMilliseconds
                    AllocatedBytes = span.AllocatedBytes
                    EvaluationCount = 1L }
            else
                emptyTiming record

        if not (internalKeys.Contains key) then
            demandScopes[demandScopes.Count - 1].Add key |> ignore

        if measure then
            match records.TryGetValue key with
            | true, previous ->
                records[key] <-
                    { timed with
                        InclusiveMilliseconds = previous.InclusiveMilliseconds + timed.InclusiveMilliseconds
                        ExclusiveMilliseconds = previous.ExclusiveMilliseconds + timed.ExclusiveMilliseconds
                        FingerprintMilliseconds = previous.FingerprintMilliseconds + timed.FingerprintMilliseconds
                        AllocatedBytes = previous.AllocatedBytes + timed.AllocatedBytes
                        EvaluationCount = previous.EvaluationCount + timed.EvaluationCount }
            | false, _ -> records[key] <- timed
        else
            records[key] <- timed

    let publishPhase name disposition =
        if measure && spanStack.Count > 0 then
            let span = spanStack[spanStack.Count - 1]

            let record =
                { Name = name
                  InclusiveMilliseconds = span.InclusiveMilliseconds
                  ExclusiveMilliseconds = max 0.0 (span.InclusiveMilliseconds - span.ChildMilliseconds)
                  FingerprintMilliseconds = span.FingerprintMilliseconds
                  AllocatedBytes = span.AllocatedBytes
                  CallCount = 1L
                  Disposition = disposition }

            match phases.TryGetValue name with
            | true, previous ->
                phases[name] <-
                    { record with
                        InclusiveMilliseconds = previous.InclusiveMilliseconds + record.InclusiveMilliseconds
                        ExclusiveMilliseconds = previous.ExclusiveMilliseconds + record.ExclusiveMilliseconds
                        FingerprintMilliseconds = previous.FingerprintMilliseconds + record.FingerprintMilliseconds
                        AllocatedBytes = previous.AllocatedBytes + record.AllocatedBytes
                        CallCount = previous.CallCount + 1L }
            | false, _ -> phases[name] <- record

    let backingGeneration key =
        match cache.TryGetValue key, stale.TryGetValue key with
        | (true, entry), _
        | _, (true, entry) -> Some entry.Generation
        | _ -> None

    let stack = ResizeArray<QueryIdentity>()
    // A phase declares its stage-work owner independently of finer family queries (DK1).
    // Compute and ordered replay enter the same scopes; unowned queries keep their own key.
    let workOwners = ResizeArray<QueryIdentity>()

    let retentionCapacity (key: QueryIdentity) =
        let demanded = demandScopes[demandScopes.Count - 1]

        let activeUnrecorded =
            stack
            |> Seq.filter (fun active -> not (demanded.Contains active || internalKeys.Contains active))
            |> Seq.length

        if
            not (demanded.Contains key || stack.Contains key)
            && demanded.Count + activeUnrecorded >= limits.MaxRetainedQueries
        then
            Some
                { Key = CapacityKey.display key.Name
                  Limit = "retained-queries"
                  Maximum = limits.MaxRetainedQueries
                  Observed = int64 demanded.Count + int64 activeUnrecorded + 1L }
        else
            None

    // Work replay reaches identities without new Evaluate calls. Count retention only;
    // evaluation/depth semantics still belong to actual calls, including their cache hits.
    let replayDemand key =
        if internalKeys.Contains key then
            None
        else
            match retentionCapacity key with
            | Some capacity -> Some capacity
            | None ->
                demandScopes[demandScopes.Count - 1].Add key |> ignore
                None

    // Count Evaluate attempts (including hits), active query depth and retained identities.
    // In-flight unrecorded keys count toward retention; these are query-level bounds,
    // not bounds on arbitrary compute/fingerprint callbacks.
    // Internal queries (QC1, R79) count toward no limit; depth counts the Demand queries active.
    let capacity (accounting: QueryAccounting) (key: QueryIdentity) =
        let name = CapacityKey.display key.Name
        let demand = accounting = QueryAccounting.Demand

        let depth = stack |> Seq.filter (internalKeys.Contains >> not) |> Seq.length

        if demand && requestEvaluations > int64 limits.MaxEvaluations then
            Some
                { Key = name
                  Limit = "evaluations"
                  Maximum = limits.MaxEvaluations
                  Observed = requestEvaluations }
        elif demand && depth >= limits.MaxDepth then
            Some
                { Key = name
                  Limit = "depth"
                  Maximum = limits.MaxDepth
                  Observed = int64 depth + 1L }
        elif demand then
            retentionCapacity key
        else
            None

    let display (identity: QueryIdentity) = identity.Name

    let dependencyNames key =
        match dependencies.TryGetValue key with
        | true, values -> values |> Seq.map display |> Seq.sort |> Seq.toList
        | false, _ -> []

    let markDirty key =
        let pending = Stack<QueryIdentity>()
        pending.Push key

        while pending.Count > 0 do
            let key = pending.Pop()

            if dirty.Add key then
                match reverseDependencies.TryGetValue key with
                | true, parents ->
                    for parent in parents do
                        pending.Push parent
                | false, _ -> ()

    // A sibling's cutoff cannot erase another dependency's changed fingerprint. Restore
    // a retained parent only when every demand still has the fingerprint it observed.
    let clearCleanDependents key =
        let pending = Stack<QueryIdentity>()
        pending.Push key

        while pending.Count > 0 do
            let key = pending.Pop()

            match reverseDependencies.TryGetValue key with
            | true, parents ->
                for parent in parents do
                    match cache.TryGetValue parent with
                    | true, entry ->
                        let steps = Stack<QueryWorkStep>(entry.Work.Steps)
                        let mutable unchanged = true

                        while unchanged && steps.Count > 0 do
                            match steps.Pop() with
                            | Charges _
                            | RetainedDemand _ -> ()
                            | ScopedWork(_, children) ->
                                for child in children do
                                    steps.Push child
                            | Demand(dependency, fingerprint) ->
                                unchanged <-
                                    match cache.TryGetValue dependency with
                                    | true, child -> not (dirty.Contains dependency) && child.Fingerprint = fingerprint
                                    | false, _ -> false

                        if unchanged && dirty.Remove parent then
                            pending.Push parent
                    | false, _ -> ()
            | false, _ -> ()

    // Replace edges only after successful evaluation: remove old reverse links first,
    // then install this run's observations. Failed observations remain diagnostic records.
    let commitDependencies key values =
        match dependencies.TryGetValue key with
        | true, previous ->
            for dependency in previous do
                match reverseDependencies.TryGetValue dependency with
                | true, parents -> parents.Remove key |> ignore
                | false, _ -> ()
        | false, _ -> ()

        dependencies[key] <- values

        for dependency in values do
            let parents =
                match reverseDependencies.TryGetValue dependency with
                | true, existing -> existing
                | false, _ ->
                    let created = HashSet<QueryIdentity>()
                    reverseDependencies[dependency] <- created
                    created

            parents.Add key |> ignore

    member _.Limits = limits

    member _.CheckCapacity(limit, maximum, observed) =
        if stack.Count = 0 then
            invalidOp "stage capacity must be checked during query evaluation"

        if lastCapacity.IsNone && observed > int64 maximum then
            lastCapacity <-
                Some
                    { Key =
                        CapacityKey.display (
                            if workOwners.Count > 0 then
                                workOwners[workOwners.Count - 1].Name
                            else
                                stack[stack.Count - 1].Name
                        )
                      Limit = limit
                      Maximum = maximum
                      Observed = observed }

        match lastCapacity with
        | Some capacity -> Error(Capacity capacity)
        | None -> Ok()

    member private this.AccumulateWork(limit, maximum, amount: int64) =
        let previous =
            match requestWork.TryGetValue limit with
            | true, value -> value
            | false, _ -> 0L

        // Saturate accumulation instead of wrapping. The first capacity failure stays
        // latched until BeginRequest, so catching a work exception cannot admit a result.
        let total = previous + min amount (System.Int64.MaxValue - previous)
        requestWork[limit] <- total
        this.CheckCapacity(limit, maximum, total)

    member this.ChargeWork(limit, maximum, amount: int64) =
        if stack.Count = 0 then
            invalidOp "stage work must be charged during query evaluation"

        if amount < 0L then
            invalidArg (nameof amount) "stage work cannot be negative"

        recordWork limit maximum amount 1L None
        this.AccumulateWork(limit, maximum, amount)

    // A repeated distinct charge adds nothing; it still reports a capacity crossing already
    // latched in this request, exactly as an ordinary zero-amount charge would.
    member private this.AccumulateDistinctWork(limit, maximum, identity: string, amount: int64) =
        if distinctWork.Add(struct (limit, identity)) then
            this.AccumulateWork(limit, maximum, amount)
        else
            this.AccumulateWork(limit, maximum, 0L)

    /// Charges amount to limit at most once per request for identity. Every call is recorded
    /// by active CaptureWork traces, so a replayed trace charges the identity exactly when the
    /// replaying request has not yet charged it, whichever request first produced the trace.
    member this.ChargeDistinctWork(limit, maximum, identity: string, amount: int64) =
        if stack.Count = 0 then
            invalidOp "stage work must be charged during query evaluation"

        if amount < 0L then
            invalidArg (nameof amount) "stage work cannot be negative"

        recordWork limit maximum amount 1L (Some identity)
        this.AccumulateDistinctWork(limit, maximum, identity, amount)

    /// Runs compute while recording, in order, the request work it charges to this executor.
    /// The trace is returned only when compute returns; exceptions discard it.
    member _.CaptureWork<'T>(compute: unit -> 'T) =
        let capture =
            { Charges = ResizeArray<WorkCharge>()
              RunLimit = ""
              RunMaximum = 0
              RunCalls = 0L }

        let retained = capture, HashSet<QueryWorkTrace>(HashIdentity.Reference)
        workCaptures.Add retained

        let value =
            try
                compute ()
            finally
                workCaptures.Remove retained |> ignore

        flushRun capture
        value, List.ofSeq capture.Charges

    /// Charges a captured trace to the current request in its original order. A unit run
    /// stops at the first unit beyond its maximum, exactly where the original CheckWork
    /// calls would have latched capacity, so the reported limit and observed total match a
    /// recomputation that starts from the same request totals.
    member this.ReplayWork(cancellation: CancellationToken, charges: WorkCharge list) =
        if stack.Count = 0 then
            invalidOp "stage work must be replayed during query evaluation"

        cancellation.ThrowIfCancellationRequested()

        charges
        |> List.fold
            (fun state charge ->
                state
                |> Result.bind (fun () ->
                    recordWork charge.Limit charge.Maximum charge.Amount charge.Calls charge.Distinct

                    match charge.Distinct with
                    | Some identity ->
                        this.AccumulateDistinctWork(charge.Limit, charge.Maximum, identity, charge.Amount)
                    | None ->
                        let amount =
                            if isUnitRun charge then
                                let previous =
                                    match requestWork.TryGetValue charge.Limit with
                                    | true, value -> value
                                    | false, _ -> 0L

                                min charge.Amount (max 1L (int64 charge.Maximum - previous + 1L))
                            else
                                charge.Amount

                        this.AccumulateWork(charge.Limit, charge.Maximum, amount)))
            (Ok())

    member private this.ReplayQueryWork(cancellation: CancellationToken, trace: QueryWorkTrace) =
        let previousDepth = stack.Count
        let previousOwners = workOwners.Count
        let previousReplay = replayingQueryWork
        let pending = Stack<QueryWorkReplayStep>()
        let mutable result = Ok()
        pending.Push(EnterWork trace)
        observeRetainedWork cancellation trace
        replayingQueryWork <- true

        try
            while pending.Count > 0 && Result.isOk result do
                cancellation.ThrowIfCancellationRequested()

                match pending.Pop() with
                | EnterWork trace ->
                    match replayDemand trace.Owner with
                    | Some capacity ->
                        lastCapacity <- Some capacity
                        result <- Error(Capacity capacity)
                    | None when appliedQueryWork.Contains trace -> ()
                    | None ->
                        stack.Add trace.Owner

                        if trace.OwnsWork then
                            workOwners.Add trace.Owner

                        pending.Push(LeaveWork trace)

                        for step in List.rev trace.Steps do
                            pending.Push(ReplayStep step)
                | LeaveWork trace ->
                    appliedQueryWork.Add trace |> ignore
                    stack.RemoveAt(stack.Count - 1)

                    if trace.OwnsWork then
                        workOwners.RemoveAt(workOwners.Count - 1)
                | ReplayStep(Charges charges) -> result <- this.ReplayWork(cancellation, charges)
                | ReplayStep(Demand(key, fingerprint)) -> pending.Push(EnterWork(currentWork key fingerprint))
                | ReplayStep(RetainedDemand key) ->
                    match replayDemand key with
                    | Some capacity ->
                        lastCapacity <- Some capacity
                        result <- Error(Capacity capacity)
                    | None -> ()
                | ReplayStep(ScopedWork(owner, steps)) ->
                    pending.Push LeaveOwner

                    for step in List.rev steps do
                        pending.Push(ReplayStep step)

                    pending.Push(EnterOwner owner)
                | EnterOwner owner -> workOwners.Add owner
                | LeaveOwner -> workOwners.RemoveAt(workOwners.Count - 1)

            cancellation.ThrowIfCancellationRequested()
            result
        finally
            if stack.Count > previousDepth then
                stack.RemoveRange(previousDepth, stack.Count - previousDepth)

            if workOwners.Count > previousOwners then
                workOwners.RemoveRange(previousOwners, workOwners.Count - previousOwners)

            replayingQueryWork <- previousReplay

    /// Marks the evaluating query's result transient (ruling R95): it is returned but not cached,
    /// and its work folds into its parent (see QueryTransience).
    member _.MarkTransient() =
        if queryWorkCaptures.Count = 0 then
            invalidOp "only an evaluating query can be marked transient"

        queryWorkCaptures[queryWorkCaptures.Count - 1].Transient <- true

    member this.CheckWork(cancellation: CancellationToken, limit, maximum) =
        cancellation.ThrowIfCancellationRequested()

        match this.ChargeWork(limit, maximum, 1L) with
        | Ok() -> ()
        | Error(Capacity capacity) -> raise (QueryWorkCapacityExceeded capacity)
        | Error _ -> invalidOp "stage work returned an unexpected query failure"

    /// ReplayWork for a reused product computed in place of its recomputation: a crossing aborts
    /// the computation exactly as the recomputation's CheckWork would, at the same first unit
    /// (PERF-IDENTITY-001 T4.5, ruling R57).
    member this.ReplayWorkOrRaise(cancellation: CancellationToken, charges: WorkCharge list) =
        match this.ReplayWork(cancellation, charges) with
        | Ok() -> ()
        | Error(Capacity capacity) -> raise (QueryWorkCapacityExceeded capacity)
        | Error _ -> invalidOp "replayed stage work returned an unexpected query failure"

    member _.Invalidate<'T>(QueryKey name: QueryKey<'T>) =
        if stack.Count <> 0 then
            invalidOp "query inputs cannot be invalidated during evaluation"

        let key = { Name = name; ResultType = typeof<'T> }

        match cache.TryGetValue key with
        | true, entry ->
            cache.Remove key |> ignore
            stale[key] <- entry
        | false, _ -> ()

        if records.ContainsKey key then
            markDirty key

    member _.Dependencies<'T>(QueryKey name: QueryKey<'T>) =
        let key = { Name = name; ResultType = typeof<'T> }
        dependencyNames key

    /// Observes only an already completed, current value. It neither demands nor
    /// replays work; callers must recheck any facts carried to another snapshot.
    member _.TryPeekCompleted<'T>(QueryKey name: QueryKey<'T>) : 'T option =
        let key = { Name = name; ResultType = typeof<'T> }

        match cache.TryGetValue key with
        | true, entry when not (dirty.Contains key) -> Some(unbox<'T> entry.Value)
        | _ -> None

    member _.Record<'T>(QueryKey name: QueryKey<'T>) =
        let key = { Name = name; ResultType = typeof<'T> }

        match records.TryGetValue key with
        | true, value -> Some value
        | false, _ -> None

    member _.Records() =
        records.Values |> Seq.sortBy _.Key |> Seq.toList

    // Reset per-request work/capacity only; cache, stale backing and dependency records
    // live until invalidation/recomputation or Release. Lifetime statistics also remain.
    member _.BeginRequest() =
        if stack.Count <> 0 then
            invalidOp "query request cannot restart during evaluation"

        requestEvaluations <- 0L
        lastCapacity <- None
        requestWork.Clear()
        distinctWork.Clear()
        appliedQueryWork.Clear()
        reachedInternal.Clear()
        requestBacking.Clear()
        requestBacking.UnionWith retainedBacking

    /// The current request's accumulated work of one limit (0 when nothing was charged).
    member _.RequestWorkTotal(limit: string) =
        match requestWork.TryGetValue limit with
        | true, value -> value
        | false, _ -> 0L

    member _.Statistics() =
        { Evaluations = evaluations
          ExecutedQueries = executedQueries
          CacheHits = cacheHits
          Cutoffs = cutoffs
          RequestEvaluations = requestEvaluations
          RequestWork = requestWork |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq
          CacheEntries = cache.Count
          StaleEntries = stale.Count
          DirtyEntries = dirty.Count
          ActiveObservations = observed.Count
          DependencyEdges = dependencies.Values |> Seq.sumBy _.Count
          RetainedBackingGenerations =
            Seq.append cache.Values stale.Values
            |> Seq.map _.Generation
            |> Seq.distinct
            |> Seq.length
          LastCapacity = lastCapacity }

    /// Ends a request of an executor retained across requests (a compile host's workspace,
    /// PERF-IDENTITY-001 T4.9): keeps only the Internal-class products this request reached whose
    /// whole dependency closure is Internal and reached, so the next request starts with the last
    /// snapshot's products and no Demand-class record (its query capacity equals a fresh
    /// executor's). A root served whole from the physical cache may preserve the last ordinary
    /// request's backing as well: its parse/import demands do not replace a semantic generation.
    /// Only that checkpoint and current reaches survive, never prior cache-served generations
    /// or nested-only candidates. Everything else, stale backing included, is released.
    member _.RetainCurrent(?preservePrevious: bool) =
        if stack.Count <> 0 then
            invalidOp "query backing cannot be swept during evaluation"

        let kept = HashSet<QueryIdentity>()
        let refused = HashSet<QueryIdentity>()
        let preservePrevious = defaultArg preservePrevious false
        let eligible = HashSet<QueryIdentity>(reachedInternal)

        if preservePrevious then
            eligible.UnionWith requestBacking

        // Internal closure depth is not evaluation depth (QC1): use an explicit postorder
        // stack. Accepted/refused nodes are memoized across roots; an active back edge refuses
        // its cycle and ancestors, while independent eligible children can still survive.
        let visiting = HashSet<QueryIdentity>()
        let pending = Stack<QueryIdentity * bool>()

        for root in eligible do
            pending.Push(root, false)

            while pending.Count <> 0 do
                let key, finish = pending.Pop()

                if finish then
                    visiting.Remove key |> ignore

                    let complete =
                        match dependencies.TryGetValue key with
                        | true, children -> children |> Seq.forall kept.Contains
                        | false, _ -> true

                    if not (refused.Contains key) && complete then
                        kept.Add key |> ignore
                    else
                        refused.Add key |> ignore
                elif not (kept.Contains key || refused.Contains key) then
                    if
                        not (eligible.Contains key)
                        || not (internalKeys.Contains key)
                        || not (cache.ContainsKey key)
                        || dirty.Contains key
                        || not (visiting.Add key)
                    then
                        refused.Add key |> ignore
                    else
                        pending.Push(key, true)

                        match dependencies.TryGetValue key with
                        | true, children ->
                            for child in children do
                                pending.Push(child, false)
                        | false, _ -> ()

        for key in Seq.toList cache.Keys do
            if not (kept.Contains key) then
                cache.Remove key |> ignore

        stale.Clear()
        dirty.Clear()
        observed.Clear()

        for key in Seq.toList dependencies.Keys do
            if not (kept.Contains key) then
                dependencies.Remove key |> ignore

        reverseDependencies.Clear()

        for KeyValue(parent, children) in dependencies do
            for child in children do
                match reverseDependencies.TryGetValue child with
                | true, parents -> parents.Add parent |> ignore
                | false, _ -> reverseDependencies[child] <- HashSet [ parent ]

        for key in Seq.toList records.Keys do
            if not (kept.Contains key) then
                records.Remove key |> ignore

        internalKeys.IntersectWith kept

        for scope in demandScopes do
            scope.Clear()

        if preservePrevious then
            retainedBacking.IntersectWith kept
        else
            retainedBacking.Clear()
            retainedBacking.UnionWith kept

        requestBacking.Clear()
        reachedInternal.Clear()

    /// Clears the request statistics a retained executor reports per request (phase spans and
    /// counters, ruling R10), before its next request.
    member _.ResetStatistics() =
        if stack.Count <> 0 then
            invalidOp "query statistics cannot be reset during evaluation"

        phases.Clear()
        counters.Clear()

    /// Runs `request` as a request nested in the current one (ruling R97: a session's repair
    /// candidate demanding through its parent's executor): it shares the cache, but has its own
    /// statistics, counters, phase records, work and capacity accounting under the executor's
    /// limits, and what it reaches is not reached by the current request, so an entry only it
    /// reached is swept at the current request's end (RetainCurrent). The current request's
    /// accounting is restored unchanged afterwards. A nested request starts outside every
    /// evaluation, capture and measurement span.
    member _.Nested(request: unit -> 'T) : 'T =
        if stack.Count <> 0 || workCaptures.Count <> 0 || queryWorkCaptures.Count <> 0 then
            invalidOp "a nested query request cannot start during evaluation"

        let savedEvaluations = requestEvaluations
        let savedCapacity = lastCapacity
        let savedWork = Seq.toArray requestWork
        let savedDistinct = Seq.toArray distinctWork
        let savedApplied = Seq.toArray appliedQueryWork
        let savedReached = Seq.toArray reachedInternal
        let savedBacking = Seq.toArray requestBacking
        let savedPhases = Seq.toArray phases
        let savedCounters = Seq.toArray counters
        let savedSpans = Seq.toArray spanStack

        let clear () =
            requestEvaluations <- 0L
            lastCapacity <- None
            requestWork.Clear()
            distinctWork.Clear()
            appliedQueryWork.Clear()
            reachedInternal.Clear()
            phases.Clear()
            counters.Clear()
            spanStack.Clear()

        demandScopes.Add(HashSet())
        clear ()

        try
            request ()
        finally
            demandScopes.RemoveAt(demandScopes.Count - 1)
            clear ()
            requestEvaluations <- savedEvaluations
            lastCapacity <- savedCapacity

            for KeyValue(key, value) in savedWork do
                requestWork[key] <- value

            distinctWork.UnionWith savedDistinct
            appliedQueryWork.UnionWith savedApplied
            reachedInternal.UnionWith savedReached
            requestBacking.Clear()
            requestBacking.UnionWith savedBacking

            for KeyValue(key, value) in savedPhases do
                phases[key] <- value

            for KeyValue(key, value) in savedCounters do
                counters[key] <- value

            spanStack.AddRange savedSpans

    /// Releases every product, dependency and work-replay reference. A completed failed
    /// workspace may keep only its terminal accounting for the caller's observation (R29/R123).
    member this.Release(?preserveStatistics: bool) =
        if stack.Count <> 0 then
            invalidOp "query backing cannot be released during evaluation"

        cache.Clear()
        stale.Clear()
        dependencies.Clear()
        reverseDependencies.Clear()
        observed.Clear()
        dirty.Clear()
        let preserveStatistics = defaultArg preserveStatistics false

        if not preserveStatistics then
            phases.Clear()
            counters.Clear()

        spanStack.Clear()
        records.Clear()
        internalKeys.Clear()
        retainedBacking.Clear()
        requestBacking.Clear()

        for scope in demandScopes do
            scope.Clear()

        reachedInternal.Clear()
        appliedQueryWork.Clear()
        distinctWork.Clear()

        if not preserveStatistics then
            this.BeginRequest()

    member _.MeasureEnabled = measure

    /// Whether this executor is retained across the requests of one workspace (T4.9).
    member _.Retained = retained

    member _.PhaseRecords() =
        phases.Values |> Seq.sortBy _.Name |> Seq.toList

    member _.Counters() =
        counters
        |> Seq.map (fun pair -> pair.Key, pair.Value)
        |> Seq.sortBy fst
        |> Seq.toList

    member _.Count(name: string, amount: int64) =
        if measure then
            match counters.TryGetValue name with
            | true, value -> counters[name] <- value + amount
            | false, _ -> counters[name] <- amount

    member this.Count(name: string) = this.Count(name, 1L)

    member _.Measure<'T>(name: string, compute: unit -> 'T) =
        if not measure then
            compute ()
        else
            enterSpan ()

            let mutable disposition = "completed"

            try
                try
                    compute ()
                with
                | :? OperationCanceledException ->
                    disposition <- "cancelled"
                    reraise ()
                | _ ->
                    disposition <- "exception"
                    reraise ()
            finally
                publishPhase name disposition
                exitSpan ()

    member this.Evaluate<'T, 'error>
        (
            QueryKey name: QueryKey<'T>,
            cancellation: CancellationToken,
            compute: unit -> Result<'T, 'error>,
            fingerprint: 'T -> ContentHash,
            ?accounting: QueryAccounting,
            ?transience: QueryTransience,
            ?current: 'T -> bool,
            ?ownsWork: bool
        ) =
        let key = { Name = name; ResultType = typeof<'T> }
        let accounting = defaultArg accounting QueryAccounting.Demand
        let transience = defaultArg transience QueryTransience.Refuse
        let ownsWork = defaultArg ownsWork false
        // A retained value whose key names only part of its inputs (a body product validated
        // against its request's sharing, FRONT2) is reused only while `current` accepts it;
        // otherwise it is recomputed exactly like an invalidated entry.
        let accepted (entry: CacheEntry) =
            match current with
            | Some check -> check (unbox<'T> entry.Value)
            | None -> true

        if accounting = QueryAccounting.Internal && internalKeys.Add key then
            for scope in demandScopes do
                scope.Remove key |> ignore

        evaluations <- evaluations + 1L

        if accounting = QueryAccounting.Demand then
            requestEvaluations <- requestEvaluations + 1L

        let exceeded = lastCapacity |> Option.orElseWith (fun () -> capacity accounting key)

        if stack.Count > 0 && exceeded.IsNone then
            let parent = stack[stack.Count - 1]

            let edges =
                match observed.TryGetValue parent with
                | true, value -> value
                | false, _ ->
                    let value = HashSet<QueryIdentity>()
                    observed[parent] <- value
                    value

            edges.Add key |> ignore

        enterSpan ()

        let mutable successfulDemand = false

        try
            if cancellation.IsCancellationRequested then
                // A cached record from another scope does not admit a canceled demand
                // whose current retention budget already refused it.
                if
                    exceeded.IsNone
                    || demandScopes[demandScopes.Count - 1].Contains key
                    || (internalKeys.Contains key && records.ContainsKey key)
                then
                    publishRecord
                        key
                        (queryRecord name [] None (backingGeneration key) CancelledRun "cancelled before execution")

                Error Cancelled
            elif exceeded.IsSome then
                lastCapacity <- exceeded
                Error(Capacity exceeded.Value)
            elif stack.Contains key then
                let start = stack.IndexOf key

                publishRecord key (queryRecord name [] None (backingGeneration key) CycleRun "query cycle detected")

                Error(Cycle((stack |> Seq.skip start |> Seq.map display |> Seq.toList) @ [ name ]))
            else
                match cache.TryGetValue key with
                | true, entry when not (dirty.Contains key) && accepted entry ->
                    let replayed =
                        try
                            this.ReplayQueryWork(cancellation, entry.Work)
                        with :? OperationCanceledException when cancellation.IsCancellationRequested ->
                            Error Cancelled

                    recordDemand entry.Work (Some entry.Fingerprint) (Result.isOk replayed)

                    publishRecord
                        key
                        (queryRecord
                            name
                            (dependencyNames key)
                            (Some entry.Fingerprint)
                            (Some entry.Generation)
                            (match replayed with
                             | Ok() -> Hit
                             | Error Cancelled -> CancelledRun
                             | Error _ -> CapacityRun)
                            (match replayed with
                             | Ok() -> "successful cache entry"
                             | Error _ -> "retained query work refused"))

                    match replayed with
                    | Ok() ->
                        successfulDemand <- true

                        if accounting = QueryAccounting.Internal then
                            reachedInternal.Add key |> ignore

                        cacheHits <- cacheHits + 1L
                        Ok(unbox<'T> entry.Value)
                    | Error Cancelled -> Error Cancelled
                    | Error(Capacity capacity) -> Error(Capacity capacity)
                    | Error _ -> invalidOp "retained query work returned an unexpected failure"
                | _ ->
                    match cache.TryGetValue key with
                    | true, entry ->
                        cache.Remove key |> ignore
                        stale[key] <- entry
                    | false, _ -> ()

                    observed[key] <- HashSet<QueryIdentity>()
                    stack.Add key

                    if ownsWork then
                        workOwners.Add key

                    let capture =
                        { OwnWork =
                            { Charges = ResizeArray()
                              RunLimit = ""
                              RunMaximum = 0
                              RunCalls = 0L }
                          Steps = ResizeArray()
                          Cacheable = true
                          Transient = false
                          Transience = transience }

                    queryWorkCaptures.Add capture
                    let mutable workTrace = Unchecked.defaultof<QueryWorkTrace>
                    let mutable completedFingerprint = None

                    let computed =
                        try
                            try
                                if cancellation.IsCancellationRequested then
                                    Error Cancelled
                                else
                                    executedQueries <- executedQueries + 1L

                                    match compute () with
                                    | _ when cancellation.IsCancellationRequested -> Error Cancelled
                                    | _ when lastCapacity.IsSome -> Error(Capacity lastCapacity.Value)
                                    | Error message -> Error(Failed message)
                                    | Ok value ->
                                        let resultFingerprint = timedFingerprint fingerprint value

                                        if cancellation.IsCancellationRequested then
                                            Error Cancelled
                                        elif lastCapacity.IsSome then
                                            Error(Capacity lastCapacity.Value)
                                        else
                                            completedFingerprint <- Some resultFingerprint
                                            Ok(value, resultFingerprint)
                            with
                            | :? OperationCanceledException when cancellation.IsCancellationRequested -> Error Cancelled
                            | QueryWorkCapacityExceeded capacity ->
                                if cancellation.IsCancellationRequested then
                                    Error Cancelled
                                else
                                    Error(Capacity capacity)
                            | _ ->
                                let edges = observed[key] |> Seq.map display |> Seq.sort |> Seq.toList
                                observed.Remove key |> ignore

                                publishRecord
                                    key
                                    (queryRecord
                                        name
                                        edges
                                        None
                                        (backingGeneration key)
                                        FailedRun
                                        "computation raised an exception")

                                reraise ()
                        finally
                            stack.RemoveAt(stack.Count - 1)

                            if ownsWork then
                                workOwners.RemoveAt(workOwners.Count - 1)

                            queryWorkCaptures.RemoveAt(queryWorkCaptures.Count - 1)
                            flushQueryWork capture

                            workTrace <-
                                { Owner = key
                                  OwnsWork = ownsWork
                                  Steps = List.ofSeq capture.Steps }

                            appliedQueryWork.Add workTrace |> ignore

                            for _, seen in workCaptures do
                                seen.Add workTrace |> ignore

                            if capture.Transient then
                                foldTransient workTrace completedFingerprint.IsSome
                            else
                                recordDemand workTrace completedFingerprint capture.Cacheable

                    match computed with
                    | Error problem ->
                        let edges = observed[key] |> Seq.map display |> Seq.sort |> Seq.toList
                        observed.Remove key |> ignore

                        publishRecord
                            key
                            (queryRecord
                                name
                                edges
                                None
                                (backingGeneration key)
                                (match problem with
                                 | Cancelled -> CancelledRun
                                 | Cycle _ -> CycleRun
                                 | Failed _ -> FailedRun
                                 | Capacity _ -> CapacityRun)
                                (match problem with
                                 | Cancelled -> "cancelled during execution"
                                 | Cycle _ -> "query cycle detected"
                                 | Failed _ -> "computation failed"
                                 | Capacity _ -> "query request capacity exceeded"))

                        Error problem
                    | Ok(value, resultFingerprint) ->
                        let edges = observed[key]
                        observed.Remove key |> ignore
                        commitDependencies key edges

                        let disposition, why =
                            match capture.Cacheable, stale.TryGetValue key with
                            | false, _ ->
                                stale.Remove key |> ignore
                                Recomputed, "successful query observed an uncached child failure"
                            | true, (true, previous) ->
                                stale.Remove key |> ignore

                                if previous.Fingerprint = resultFingerprint then
                                    cutoffs <- cutoffs + 1L
                                    Cutoff, "invalidated input produced unchanged fingerprint"
                                else
                                    Recomputed, "invalidated input changed fingerprint"
                            | true, (false, _) -> Recomputed, "cold query"

                        // Even a fingerprint cutoff stores the new value and backing generation.
                        // The cutoff permits clean parent reuse; it does not reuse stale objects.
                        // A transient result is never cached (ruling R95).
                        if capture.Cacheable && not capture.Transient then
                            cache[key] <-
                                { Value = box value
                                  Fingerprint = resultFingerprint
                                  Generation = Guid.NewGuid()
                                  Work = workTrace }

                        publishRecord
                            key
                            (queryRecord
                                name
                                (dependencyNames key)
                                (Some resultFingerprint)
                                (backingGeneration key)
                                disposition
                                why)

                        if capture.Transient then dirty.Remove key |> ignore
                        elif capture.Cacheable then dirty.Remove key |> ignore
                        else markDirty key

                        if disposition = Cutoff then
                            clearCleanDependents key

                        successfulDemand <- true

                        if accounting = QueryAccounting.Internal then
                            reachedInternal.Add key |> ignore

                        Ok value
        finally
            if not successfulDemand && queryWorkCaptures.Count > 0 then
                queryWorkCaptures[queryWorkCaptures.Count - 1].Cacheable <- false

            exitSpan ()


    /// Evaluates a compiler-internal family query whose compute cannot fail at the source level
    /// (PERF-IDENTITY-001 T4.8): its value, with cancellation and capacity raised exactly as the
    /// recomputation's own CheckWork raises them, so a family query is transparent to its caller.
    member this.EvaluateOrRaise<'T>
        (
            key: QueryKey<'T>,
            cancellation: CancellationToken,
            compute: unit -> 'T,
            fingerprint: 'T -> ContentHash,
            accounting: QueryAccounting,
            transience: QueryTransience
        ) : 'T =
        match
            this.Evaluate<'T, string>(
                key,
                cancellation,
                (fun () -> Ok(compute ())),
                fingerprint,
                accounting,
                transience
            )
        with
        | Ok value -> value
        | Error Cancelled -> raise (OperationCanceledException cancellation)
        | Error(Capacity capacity) -> raise (QueryWorkCapacityExceeded capacity)
        | Error(Cycle cycle) -> invalidOp ("family query cycle: " + String.concat " -> " cycle)
        | Error(Failed message) -> invalidOp message
