namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Threading
open Buk.Base

type QueryKey<'result> = private QueryKey of string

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

type QueryError<'error> =
    | Cancelled
    | Cycle of string list
    | Failed of 'error

type QueryRecord =
    { Key: string
      Dependencies: string list
      Fingerprint: ContentHash option
      Disposition: CacheDisposition
      Why: string }

type private CacheEntry =
    { Value: obj; Fingerprint: ContentHash }

type QueryExecutor() =
    let cache = Dictionary<QueryIdentity, CacheEntry>()
    let stale = Dictionary<QueryIdentity, CacheEntry>()
    let dependencies = Dictionary<QueryIdentity, HashSet<QueryIdentity>>()

    let reverseDependencies = Dictionary<QueryIdentity, HashSet<QueryIdentity>>()

    let observed = Dictionary<QueryIdentity, HashSet<QueryIdentity>>()
    let dirty = HashSet<QueryIdentity>()
    let records = Dictionary<QueryIdentity, QueryRecord>()
    let stack = ResizeArray<QueryIdentity>()

    let display (identity: QueryIdentity) = identity.Name

    let dependencyNames key =
        match dependencies.TryGetValue key with
        | true, values -> values |> Seq.map display |> Seq.sort |> Seq.toList
        | false, _ -> []

    let rec markDirty key =
        if dirty.Add key then
            match reverseDependencies.TryGetValue key with
            | true, parents ->
                for parent in parents |> Seq.toArray do
                    markDirty parent
            | false, _ -> ()

    let rec clearCleanDependents key =
        match reverseDependencies.TryGetValue key with
        | true, parents ->
            for parent in parents |> Seq.toArray do
                let hasDirtyDependency =
                    match dependencies.TryGetValue parent with
                    | true, values -> values |> Seq.exists dirty.Contains
                    | false, _ -> false

                if not hasDirtyDependency && dirty.Remove parent then
                    clearCleanDependents parent
        | false, _ -> ()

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

    member _.Invalidate<'T>(QueryKey name: QueryKey<'T>) =
        let key = { Name = name; ResultType = typeof<'T> }

        match cache.TryGetValue key with
        | true, entry ->
            cache.Remove key |> ignore
            stale[key] <- entry
        | false, _ -> ()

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

    member this.Evaluate<'T, 'error>
        (
            QueryKey name: QueryKey<'T>,
            cancellation: CancellationToken,
            compute: unit -> Result<'T, 'error>,
            fingerprint: 'T -> ContentHash
        ) =
        let key = { Name = name; ResultType = typeof<'T> }

        if stack.Count > 0 then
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
            records[key] <-
                { Key = name
                  Dependencies = []
                  Fingerprint = None
                  Disposition = CancelledRun
                  Why = "cancelled before execution" }

            Error Cancelled
        elif stack.Contains key then
            let start = stack.IndexOf key

            records[key] <-
                { Key = name
                  Dependencies = []
                  Fingerprint = None
                  Disposition = CycleRun
                  Why = "query cycle detected" }

            Error(Cycle((stack |> Seq.skip start |> Seq.map display |> Seq.toList) @ [ name ]))
        else
            match cache.TryGetValue key with
            | true, entry when not (dirty.Contains key) ->
                records[key] <-
                    { Key = name
                      Dependencies = dependencyNames key
                      Fingerprint = Some entry.Fingerprint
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
                        if cancellation.IsCancellationRequested then
                            Error Cancelled
                        else
                            match compute () with
                            | Error message -> Error(Failed message)
                            | Ok value when cancellation.IsCancellationRequested -> Error Cancelled
                            | Ok value -> Ok(value, fingerprint value)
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
                          Disposition =
                            match problem with
                            | Cancelled -> CancelledRun
                            | Cycle _ -> CycleRun
                            | Failed _ -> FailedRun
                          Why =
                            match problem with
                            | Cancelled -> "cancelled during execution"
                            | Cycle _ -> "query cycle detected"
                            | Failed _ -> "computation failed" }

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
                                Cutoff, "invalidated input produced unchanged fingerprint"
                            else
                                Recomputed, "invalidated input changed fingerprint"
                        | false, _ -> Recomputed, "cold query"

                    cache[key] <-
                        { Value = box value
                          Fingerprint = resultFingerprint }

                    records[key] <-
                        { Key = name
                          Dependencies = dependencyNames key
                          Fingerprint = Some resultFingerprint
                          Disposition = disposition
                          Why = why }

                    dirty.Remove key |> ignore

                    if disposition = Cutoff then
                        clearCleanDependents key

                    Ok value
