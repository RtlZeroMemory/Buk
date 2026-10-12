// What this file is:
// WorkerBudget, the process-wide compiler worker ceiling and request-local single-flight owner.
// What it does:
// Counts physical workers, scopes their permits, schedules ordered batches and coordinates demands.
// Why and how:
// Requests choose a width but share one ceiling. Thread-local permits cannot flow to child tasks;
// joins release them. Single-flight dependencies do flow to children so wait cycles remain visible.
namespace Buk.Base

open System
open System.Collections.Generic
open System.Globalization
open System.Runtime.ExceptionServices
open System.Threading
open System.Threading.Tasks

type private WorkerLease =
    { mutable Depth: int
      mutable Owned: bool }

/// One counting owner; production callers use WorkerBudget.shared, tests may inject an isolated owner.
[<Sealed>]
type WorkerBudget internal (capacity: int) =
    let permits = new SemaphoreSlim(capacity, capacity)
    let lease = new ThreadLocal<WorkerLease option>(fun () -> None)
    let batchDepth = new ThreadLocal<int>(fun () -> 0)
    let mutable active = 0
    let mutable peak = 0

    let acquire cancellation =
        permits.Wait(cancellation: CancellationToken)
        let count = Interlocked.Increment(&active)
        let mutable observed = Volatile.Read(&peak)

        while count > observed
              && Interlocked.CompareExchange(&peak, count, observed) <> observed do
            observed <- Volatile.Read(&peak)

    let release () =
        Interlocked.Decrement(&active) |> ignore
        permits.Release() |> ignore

    // A surrounding scope must own its permit again before its catch/finally code resumes.
    // Restoration is uncancelable: cancellation of the waited work cannot leave that scope uncounted.
    let surrender action =
        match lease.Value with
        | Some state when state.Owned ->
            state.Owned <- false
            release ()

            try
                action ()
            finally
                acquire CancellationToken.None
                state.Owned <- true
        | _ -> action ()

    member _.Capacity = capacity
    member _.Active = Volatile.Read(&active)
    member _.Peak = Volatile.Read(&peak)

    /// Synchronous, same-thread scope. Inline nested work shares the physical worker's permit.
    member _.Acquire(cancellation: CancellationToken) : IDisposable =
        cancellation.ThrowIfCancellationRequested()

        let state =
            match lease.Value with
            | Some state ->
                if not state.Owned then
                    acquire cancellation
                    state.Owned <- true

                state.Depth <- state.Depth + 1
                state
            | None ->
                acquire cancellation
                let state = { Depth = 1; Owned = true }
                lease.Value <- Some state
                state

        let ownerThread = Environment.CurrentManagedThreadId
        let mutable disposed = false

        { new IDisposable with
            member _.Dispose() =
                if Environment.CurrentManagedThreadId <> ownerThread then
                    invalidOp "a worker permit must be disposed on its acquiring thread"

                if not disposed then
                    disposed <- true
                    state.Depth <- state.Depth - 1

                    if state.Depth = 0 then
                        lease.Value <- None

                        if state.Owned then
                            state.Owned <- false
                            release () }

    member this.Run(cancellation: CancellationToken, action: unit -> 'T) : 'T =
        use scope = this.Acquire cancellation
        action ()

    /// Workers return into canonical-index slots; domain failures remain values for the owning merge.
    member this.Map(jobs: int, cancellation: CancellationToken, inputs: 'T array, work: 'T -> 'U) : 'U array =
        if jobs <= 0 then
            invalidArg (nameof jobs) "worker jobs must be positive"

        cancellation.ThrowIfCancellationRequested()
        let results = Array.zeroCreate<'U> inputs.Length
        let failures = Array.zeroCreate<ExceptionDispatchInfo> inputs.Length
        let mutable next = -1

        let worker () =
            batchDepth.Value <- batchDepth.Value + 1

            try
                let mutable index = Interlocked.Increment(&next)

                while index < inputs.Length && not cancellation.IsCancellationRequested do
                    try
                        results[index] <- this.Run(cancellation, fun () -> work inputs[index])
                    with error ->
                        failures[index] <- ExceptionDispatchInfo.Capture error

                    index <- Interlocked.Increment(&next)
            finally
                batchDepth.Value <- batchDepth.Value - 1

        let width = min inputs.Length (min capacity jobs)

        if width = 1 || batchDepth.Value > 0 then
            // Nested batches execute inline; they cannot multiply the request's width.
            worker ()
        elif width > 1 then
            surrender (fun () ->
                let tasks = ResizeArray<Task>()
                let mutable launched = false

                try
                    for _ in 1..width do
                        tasks.Add(Task.Run(Action worker))

                    launched <- true
                finally
                    if launched then
                        Task.WhenAll(tasks).GetAwaiter().GetResult()
                    else
                        // A failed launch drains predecessors without replacing its primary failure.
                        try
                            Task.WhenAll(tasks).GetAwaiter().GetResult()
                        with _ ->
                            ())

        cancellation.ThrowIfCancellationRequested()

        match failures |> Array.tryFind (fun failure -> not (isNull failure)) with
        | Some failure -> failure.Throw()
        | None -> ()

        results

    /// A dependency wait gives up its physical permit; the dependency can use the freed slot.
    member _.Await(cancellation: CancellationToken, demanded: Task<'T>) : 'T =
        cancellation.ThrowIfCancellationRequested()
        surrender (fun () -> demanded.WaitAsync(cancellation).GetAwaiter().GetResult())

    member this.SingleFlight(comparer: IComparer<'K>, cycle: 'K list -> 'T) : WorkerSingleFlight<'K, 'T> =
        WorkerSingleFlight(this, comparer, cycle)

/// Request-scoped coordination, not retained query products. Domain owners construct cycle outcomes.
and [<Sealed>] WorkerSingleFlight<'K, 'T> internal (budget: WorkerBudget, comparer: IComparer<'K>, cycle: 'K list -> 'T)
    =
    let gate = obj ()
    let flights = SortedDictionary<'K, TaskCompletionSource<'T>>(comparer)
    let edges = SortedDictionary<'K, SortedDictionary<'K, int>>(comparer)
    let path = AsyncLocal<'K list>()

    let addEdge parent key =
        let children =
            match edges.TryGetValue parent with
            | true, children -> children
            | false, _ ->
                let children = SortedDictionary<'K, int>(comparer)
                edges.Add(parent, children)
                children

        match children.TryGetValue key with
        | true, count -> children[key] <- count + 1
        | false, _ -> children.Add(key, 1)

    let removeEdge parent key =
        let children = edges[parent]
        let count = children[key]

        if count = 1 then
            children.Remove key |> ignore
        else
            children[key] <- count - 1

        if children.Count = 0 then
            edges.Remove parent |> ignore

    // Breadth-first search uses sorted edges and no data-dependent recursion. The returned
    // closed cycle is rotated to its least key, preserving its real dependency direction.
    let findCycle parent key =
        let visited = SortedSet<'K>(comparer)
        let predecessors = SortedDictionary<'K, 'K>(comparer)
        let pending = Queue<'K>()
        visited.Add key |> ignore
        pending.Enqueue key
        let mutable found = false

        while pending.Count > 0 && not found do
            let current = pending.Dequeue()

            if comparer.Compare(current, parent) = 0 then
                found <- true
            else
                match edges.TryGetValue current with
                | false, _ -> ()
                | true, children ->
                    for child in children.Keys do
                        if visited.Add child then
                            predecessors.Add(child, current)
                            pending.Enqueue child

        if not found then
            None
        else
            let chain = ResizeArray<'K>()
            let mutable current = parent

            while comparer.Compare(current, key) <> 0 do
                chain.Add current
                current <- predecessors[current]

            chain.Add key
            let openCycle = chain |> Seq.rev |> Seq.toArray
            let mutable first = 0

            for index in 1 .. openCycle.Length - 1 do
                if comparer.Compare(openCycle[index], openCycle[first]) < 0 then
                    first <- index

            let rotated =
                Array.init openCycle.Length (fun index -> openCycle[(first + index) % openCycle.Length])

            Some(List.ofArray rotated @ [ rotated[0] ])

    member _.Demand(cancellation: CancellationToken, key: 'K, compute: unit -> 'T) : 'T =
        cancellation.ThrowIfCancellationRequested()
        let prior = if isNull (box path.Value) then [] else path.Value
        let parent = List.tryHead prior

        let flight, owns, attached, cycleKeys =
            lock gate (fun () ->
                let flight, owns =
                    match flights.TryGetValue key with
                    | true, flight -> flight, false
                    | false, _ ->
                        let flight =
                            TaskCompletionSource<'T>(TaskCreationOptions.RunContinuationsAsynchronously)

                        flights.Add(key, flight)
                        flight, true

                let attached = parent.IsSome && not flight.Task.IsCompleted

                let cycleKeys =
                    if attached then
                        let parent = parent.Value
                        addEdge parent key
                        findCycle parent key
                    else
                        None

                flight, owns, attached, cycleKeys)

        try
            match cycleKeys with
            | Some keys -> cycle keys
            | None when not owns -> budget.Await(cancellation, flight.Task)
            | None ->
                try
                    let result =
                        budget.Run(
                            cancellation,
                            fun () ->
                                path.Value <- key :: prior

                                try
                                    let value = compute ()
                                    cancellation.ThrowIfCancellationRequested()
                                    value
                                finally
                                    path.Value <- prior
                        )

                    flight.SetResult result
                    result
                with error ->
                    lock gate (fun () -> flights.Remove key |> ignore)
                    flight.SetException error
                    flight.Task.Exception |> ignore
                    reraise ()
        finally
            if attached then
                lock gate (fun () -> removeEdge parent.Value key)

[<RequireQualifiedAccess>]
module WorkerBudget =
    let create logicalProcessors configured =
        if logicalProcessors <= 0 then
            invalidArg (nameof logicalProcessors) "logical processor count must be positive"

        if configured <= 0 then
            invalidArg (nameof configured) "worker jobs must be positive"

        WorkerBudget(min logicalProcessors configured)

    let shared = create Environment.ProcessorCount Environment.ProcessorCount

    /// Option takes precedence over environment; unselected invalid values are irrelevant.
    let resolveJobs logicalProcessors defaultJobs (optionValue: string option) (environmentValue: string option) =
        let selected = Option.orElse environmentValue optionValue

        let configured =
            match selected with
            | None -> Ok defaultJobs
            | Some value ->
                match Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, count when count > 0 -> Ok count
                | _ -> Error "worker jobs must be a positive integer (--jobs or BUK_JOBS)"

        configured
        |> Result.bind (fun count ->
            if logicalProcessors <= 0 || count <= 0 then
                Error "worker jobs and logical processor count must be positive"
            else
                Ok(min logicalProcessors count))
