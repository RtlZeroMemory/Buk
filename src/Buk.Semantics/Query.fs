// What this file is:
// Typed query caching and cancellable request generations.
// What it does:
// Retains successful query values/dependencies and publishes only the current request.
// Why and how:
// QueryRequests serializes generation transitions; QueryExecutor owns a separate mutable
// dependency cache whose evaluations must be serialized by its caller.

namespace Buk.Semantics

open System
open System.Collections.Generic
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

type CacheDisposition =
    | Hit
    | Recomputed
    | Cutoff
    | FailedRun
    | CancelledRun
    | CycleRun
    | CapacityRun

type QueryError<'error> =
    | Cancelled
    | Cycle of string list
    | Failed of 'error
    | Capacity of QueryCapacity

exception private QueryWorkCapacityExceeded of QueryCapacity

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
      Why: string }

type private CacheEntry =
    { Value: obj
      Fingerprint: ContentHash
      Generation: Guid }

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
type QueryExecutor(?limits: QueryLimits) =
    let limits = defaultArg limits QueryLimits.defaults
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

    let backingGeneration key =
        match cache.TryGetValue key, stale.TryGetValue key with
        | (true, entry), _
        | _, (true, entry) -> Some entry.Generation
        | _ -> None

    let stack = ResizeArray<QueryIdentity>()

    // Count Evaluate attempts (including hits), active query depth and retained identities.
    // In-flight unrecorded keys count toward retention; these are query-level bounds,
    // not bounds on arbitrary compute/fingerprint callbacks.
    let capacity (key: QueryIdentity) =
        let name = key.Name

        let activeUnrecorded =
            stack |> Seq.filter (records.ContainsKey >> not) |> Seq.length

        if requestEvaluations > int64 limits.MaxEvaluations then
            Some
                { Key = name
                  Limit = "evaluations"
                  Maximum = limits.MaxEvaluations
                  Observed = requestEvaluations }
        elif stack.Count >= limits.MaxDepth then
            Some
                { Key = name
                  Limit = "depth"
                  Maximum = limits.MaxDepth
                  Observed = int64 stack.Count + 1L }
        elif
            not (records.ContainsKey key || stack.Contains key)
            && records.Count + activeUnrecorded >= limits.MaxRetainedQueries
        then
            Some
                { Key = name
                  Limit = "retained-queries"
                  Maximum = limits.MaxRetainedQueries
                  Observed = int64 records.Count + int64 activeUnrecorded + 1L }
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

    // An unchanged dependency fingerprint can restore an existing cached parent only
    // when none of its dependencies remain dirty. Other dirty paths must still recompute.
    let clearCleanDependents key =
        let pending = Stack<QueryIdentity>()
        pending.Push key

        while pending.Count > 0 do
            let key = pending.Pop()

            match reverseDependencies.TryGetValue key with
            | true, parents ->
                for parent in parents do
                    let hasDirtyDependency =
                        match dependencies.TryGetValue parent with
                        | true, values -> values |> Seq.exists dirty.Contains
                        | false, _ -> false

                    if cache.ContainsKey parent && not hasDirtyDependency && dirty.Remove parent then
                        pending.Push parent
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
                    { Key = stack[stack.Count - 1].Name
                      Limit = limit
                      Maximum = maximum
                      Observed = observed }

        match lastCapacity with
        | Some capacity -> Error(Capacity capacity)
        | None -> Ok()

    member this.ChargeWork(limit, maximum, amount: int64) =
        if stack.Count = 0 then
            invalidOp "stage work must be charged during query evaluation"

        if amount < 0L then
            invalidArg (nameof amount) "stage work cannot be negative"

        let previous =
            match requestWork.TryGetValue limit with
            | true, value -> value
            | false, _ -> 0L

        // Saturate accumulation instead of wrapping. The first capacity failure stays
        // latched until BeginRequest, so catching a work exception cannot admit a result.
        let total = previous + min amount (System.Int64.MaxValue - previous)
        requestWork[limit] <- total
        this.CheckCapacity(limit, maximum, total)

    member this.CheckWork(cancellation: CancellationToken, limit, maximum) =
        cancellation.ThrowIfCancellationRequested()

        match this.ChargeWork(limit, maximum, 1L) with
        | Ok() -> ()
        | Error(Capacity capacity) -> raise (QueryWorkCapacityExceeded capacity)
        | Error _ -> invalidOp "stage work returned an unexpected query failure"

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

    member this.Release() =
        if stack.Count <> 0 then
            invalidOp "query backing cannot be released during evaluation"

        cache.Clear()
        stale.Clear()
        dependencies.Clear()
        reverseDependencies.Clear()
        observed.Clear()
        dirty.Clear()
        records.Clear()
        this.BeginRequest()

    member this.Evaluate<'T, 'error>
        (
            QueryKey name: QueryKey<'T>,
            cancellation: CancellationToken,
            compute: unit -> Result<'T, 'error>,
            fingerprint: 'T -> ContentHash
        ) =
        let key = { Name = name; ResultType = typeof<'T> }

        evaluations <- evaluations + 1L
        requestEvaluations <- requestEvaluations + 1L
        let exceeded = lastCapacity |> Option.orElseWith (fun () -> capacity key)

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

        if cancellation.IsCancellationRequested then
            if exceeded.IsNone || records.ContainsKey key then
                records[key] <-
                    { Key = name
                      Dependencies = []
                      Fingerprint = None
                      BackingGeneration = backingGeneration key
                      Disposition = CancelledRun
                      Why = "cancelled before execution" }

            Error Cancelled
        elif exceeded.IsSome then
            lastCapacity <- exceeded
            Error(Capacity exceeded.Value)
        elif stack.Contains key then
            let start = stack.IndexOf key

            records[key] <-
                { Key = name
                  Dependencies = []
                  Fingerprint = None
                  BackingGeneration = backingGeneration key
                  Disposition = CycleRun
                  Why = "query cycle detected" }

            Error(Cycle((stack |> Seq.skip start |> Seq.map display |> Seq.toList) @ [ name ]))
        else
            match cache.TryGetValue key with
            | true, entry when not (dirty.Contains key) ->
                cacheHits <- cacheHits + 1L

                records[key] <-
                    { Key = name
                      Dependencies = dependencyNames key
                      Fingerprint = Some entry.Fingerprint
                      BackingGeneration = Some entry.Generation
                      Disposition = Hit
                      Why = "successful cache entry" }

                Ok(unbox<'T> entry.Value)
            | _ ->
                match cache.TryGetValue key with
                | true, entry ->
                    cache.Remove key |> ignore
                    stale[key] <- entry
                | false, _ -> ()

                observed[key] <- HashSet<QueryIdentity>()
                stack.Add key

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
                                    let resultFingerprint = fingerprint value

                                    if cancellation.IsCancellationRequested then
                                        Error Cancelled
                                    elif lastCapacity.IsSome then
                                        Error(Capacity lastCapacity.Value)
                                    else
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

                            records[key] <-
                                { Key = name
                                  Dependencies = edges
                                  Fingerprint = None
                                  BackingGeneration = backingGeneration key
                                  Disposition = FailedRun
                                  Why = "computation raised an exception" }

                            reraise ()
                    finally
                        stack.RemoveAt(stack.Count - 1)

                match computed with
                | Error problem ->
                    let edges = observed[key] |> Seq.map display |> Seq.sort |> Seq.toList
                    observed.Remove key |> ignore

                    records[key] <-
                        { Key = name
                          Dependencies = edges
                          Fingerprint = None
                          BackingGeneration = backingGeneration key
                          Disposition =
                            match problem with
                            | Cancelled -> CancelledRun
                            | Cycle _ -> CycleRun
                            | Failed _ -> FailedRun
                            | Capacity _ -> CapacityRun
                          Why =
                            match problem with
                            | Cancelled -> "cancelled during execution"
                            | Cycle _ -> "query cycle detected"
                            | Failed _ -> "computation failed"
                            | Capacity _ -> "query request capacity exceeded" }

                    Error problem
                | Ok(value, resultFingerprint) ->
                    let edges = observed[key]
                    observed.Remove key |> ignore
                    commitDependencies key edges

                    let disposition, why =
                        match stale.TryGetValue key with
                        | true, previous ->
                            stale.Remove key |> ignore

                            if previous.Fingerprint = resultFingerprint then
                                cutoffs <- cutoffs + 1L
                                Cutoff, "invalidated input produced unchanged fingerprint"
                            else
                                Recomputed, "invalidated input changed fingerprint"
                        | false, _ -> Recomputed, "cold query"

                    // Even a fingerprint cutoff stores the new value and backing generation.
                    // The cutoff permits clean parent reuse; it does not reuse stale objects.
                    cache[key] <-
                        { Value = box value
                          Fingerprint = resultFingerprint
                          Generation = Guid.NewGuid() }

                    records[key] <-
                        { Key = name
                          Dependencies = dependencyNames key
                          Fingerprint = Some resultFingerprint
                          BackingGeneration = backingGeneration key
                          Disposition = disposition
                          Why = why }

                    dirty.Remove key |> ignore

                    if disposition = Cutoff then
                        clearCleanDependents key

                    Ok value
