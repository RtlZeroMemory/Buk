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

[<RequireQualifiedAccess>]
type WorkerFlightResult<'T> =
    | Complete of 'T
    | NeedsCanonicalResolution

[<ReferenceEquality>]
type private WorkerFlight<'K, 'T> =
    { Key: 'K
      Completion: TaskCompletionSource<'T>
      Children: Dictionary<WorkerFlight<'K, 'T>, int>
      Parents: Dictionary<WorkerFlight<'K, 'T>, int>
      mutable Running: bool
      mutable Pending: bool }

type private WorkerDemandScope =
    { Canonical: bool
      mutable Live: bool
      mutable Active: int }

// Opaque synchronous dependency callbacks cannot return an unfinished T. This private,
// owner-matched signal unwinds them to Capture's typed outcome, never to a source diagnostic.
type private WorkerCycleInterrupted(owner: obj) =
    inherit Exception("unfinished cyclic compiler work")
    member _.Owner = owner

/// One counting owner; production callers use WorkerBudget.shared, tests may inject an isolated owner.
[<Sealed>]
type WorkerBudget internal (capacity: int) =
    let permits = new SemaphoreSlim(capacity, capacity)
    let lease = new ThreadLocal<WorkerLease option>(fun () -> None)
    let batchDepth = new ThreadLocal<int>(fun () -> 0)
    let canonicalDepth = AsyncLocal<int>()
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

    member internal this.RunCanonical(cancellation: CancellationToken, action: unit -> 'T) : 'T =
        this.Run(
            cancellation,
            fun () ->
                let prior = canonicalDepth.Value
                canonicalDepth.Value <- prior + 1

                try
                    action ()
                finally
                    canonicalDepth.Value <- prior
        )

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

        if width = 1 || batchDepth.Value > 0 || canonicalDepth.Value > 0 then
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

/// One request's unpublished flight coordination; the canonical caller owns domain publication.
and [<Sealed>] WorkerSingleFlight<'K, 'T> internal (budget: WorkerBudget, comparer: IComparer<'K>, cycle: 'K list -> 'T)
    =
    let gate = obj ()
    let owner = obj ()
    let flights = SortedDictionary<'K, WorkerFlight<'K, 'T>>(comparer)
    let scope = AsyncLocal<WorkerDemandScope option>()
    let path = AsyncLocal<WorkerFlight<'K, 'T> list>()
    let mutable captures = 0
    let mutable demands = 0
    let mutable resolving = false

    let interrupt () = raise (WorkerCycleInterrupted owner)

    let addEdge parent child =
        let add (entries: Dictionary<WorkerFlight<'K, 'T>, int>) key =
            match entries.TryGetValue key with
            | true, count -> entries[key] <- count + 1
            | false, _ -> entries.Add(key, 1)

        add parent.Children child
        add child.Parents parent

    let removeEdge parent child =
        let remove (entries: Dictionary<WorkerFlight<'K, 'T>, int>) key =
            let count = entries[key]

            if count = 1 then
                entries.Remove key |> ignore
            else
                entries[key] <- count - 1

        remove parent.Children child
        remove child.Parents parent

    // Edges name actual flight generations, not only keys: a failed flight's retiring
    // waiters cannot introduce an edge into a replacement flight with the same key.
    let findCycle parent child =
        let visited = HashSet<WorkerFlight<'K, 'T>>()
        let predecessors = Dictionary<WorkerFlight<'K, 'T>, WorkerFlight<'K, 'T>>()
        let pending = Queue<WorkerFlight<'K, 'T>>()
        visited.Add child |> ignore
        pending.Enqueue child
        let mutable found = false

        while pending.Count > 0 && not found do
            let current = pending.Dequeue()

            if obj.ReferenceEquals(current, parent) then
                found <- true
            elif current.Running then
                for next in
                    current.Children.Keys
                    |> Seq.sortWith (fun left right -> comparer.Compare(left.Key, right.Key)) do
                    if next.Running && visited.Add next then
                        predecessors.Add(next, current)
                        pending.Enqueue next

        if not found then
            None
        else
            let chain = ResizeArray<WorkerFlight<'K, 'T>>()
            let mutable current = parent

            while not (obj.ReferenceEquals(current, child)) do
                chain.Add current
                current <- predecessors[current]

            chain.Add child
            Some(chain |> Seq.rev |> Seq.toArray)

    let cycleKeys (nodes: WorkerFlight<'K, 'T> array) =
        let mutable first = 0

        for index in 1 .. nodes.Length - 1 do
            if comparer.Compare(nodes[index].Key, nodes[first].Key) < 0 then
                first <- index

        let rotated =
            Array.init nodes.Length (fun index -> nodes[(first + index) % nodes.Length].Key)

        List.ofArray rotated @ [ rotated[0] ]

    // One graph has forward edges and their reverse index. Mark only the cycle and
    // active consumers; independent completed children keep their full owning products.
    let markPending (nodes: seq<WorkerFlight<'K, 'T>>) =
        let pending = Queue<WorkerFlight<'K, 'T>>(nodes)
        let visited = HashSet<WorkerFlight<'K, 'T>>()

        while pending.Count > 0 do
            let current = pending.Dequeue()

            if visited.Add current then
                current.Pending <- true
                current.Completion.TrySetException(WorkerCycleInterrupted owner) |> ignore
                current.Completion.Task.Exception |> ignore

                for parent in current.Parents.Keys do
                    if parent.Running then
                        pending.Enqueue parent

    let activeScope () =
        lock gate (fun () ->
            match scope.Value with
            | Some current when current.Live ->
                current.Active <- current.Active + 1
                demands <- demands + 1
                current
            | _ -> invalidOp "a dependency demand requires a live Capture or Resolve scope")

    let demand (cancellation: CancellationToken) (key: 'K) (compute: unit -> 'T) =
        cancellation.ThrowIfCancellationRequested()
        let currentScope = activeScope ()
        let prior = if isNull (box path.Value) then [] else path.Value
        let parent = List.tryHead prior
        let mutable attached = None
        let mutable owned = None

        try
            try
                let flight, owns, detected =
                    lock gate (fun () ->
                        match parent with
                        | Some parent when parent.Pending && not currentScope.Canonical -> interrupt ()
                        | _ -> ()

                        let flight, owns =
                            match flights.TryGetValue key with
                            | true, flight when not (flight.Pending && currentScope.Canonical) -> flight, false
                            | _ ->
                                let flight =
                                    { Key = key
                                      Completion =
                                        TaskCompletionSource<'T>(TaskCreationOptions.RunContinuationsAsynchronously)
                                      Children = Dictionary()
                                      Parents = Dictionary()
                                      Running = true
                                      Pending = false }

                                flights[key] <- flight
                                owned <- Some flight
                                flight, true

                        let detected =
                            match parent with
                            | Some parent when not flight.Completion.Task.IsCompleted ->
                                addEdge parent flight
                                attached <- Some(parent, flight)
                                findCycle parent flight
                            | _ -> None

                        if not currentScope.Canonical then
                            match detected with
                            | Some nodes -> markPending nodes
                            | None when flight.Pending ->
                                match parent with
                                | Some parent -> markPending [ parent ]
                                | None -> ()
                            | None -> ()

                        flight, owns, detected)

                match detected with
                | Some nodes when currentScope.Canonical -> cycle (cycleKeys nodes)
                | _ when flight.Pending -> interrupt ()
                | _ when not owns -> budget.Await(cancellation, flight.Completion.Task)
                | _ ->
                    let result =
                        budget.Run(
                            cancellation,
                            fun () ->
                                path.Value <- flight :: prior

                                try
                                    compute ()
                                finally
                                    path.Value <- prior
                        )

                    lock gate (fun () ->
                        cancellation.ThrowIfCancellationRequested()

                        if not currentScope.Live then
                            invalidOp "a demand escaped its root scope"

                        if flight.Pending then
                            interrupt ()

                        if prior.IsEmpty && currentScope.Active <> 1 then
                            invalidOp "a root returned before its child demands drained"

                        flight.Running <- false
                        flight.Completion.SetResult result)

                    result
            with error ->
                match owned with
                | Some flight ->
                    lock gate (fun () ->
                        flight.Running <- false

                        if not flight.Pending then
                            match flights.TryGetValue key with
                            | true, present when obj.ReferenceEquals(present, flight) -> flights.Remove key |> ignore
                            | _ -> ()

                        flight.Completion.TrySetException error |> ignore
                        flight.Completion.Task.Exception |> ignore)
                | None -> ()

                reraise ()
        finally
            lock gate (fun () ->
                match attached with
                | Some(parent, child) -> removeEdge parent child
                | None -> ()

                currentScope.Active <- currentScope.Active - 1
                demands <- demands - 1)

    let startScope canonical =
        lock gate (fun () ->
            if scope.Value.IsSome then
                invalidOp "Capture and Resolve are root operations, not nested demands"

            if resolving || (canonical && (captures <> 0 || demands <> 0)) then
                invalidOp "canonical resolution requires drained captures and exclusive ownership"

            if canonical then
                resolving <- true
            else
                captures <- captures + 1

            let current =
                { Canonical = canonical
                  Live = true
                  Active = 0 }

            scope.Value <- Some current
            current)

    let finishScope current =
        lock gate (fun () ->
            current.Live <- false
            scope.Value <- None

            if current.Canonical then
                resolving <- false
            else
                captures <- captures - 1

            if current.Active <> 0 then
                invalidOp "a root scope closed with undrained child demands")

    member _.Demand(cancellation: CancellationToken, key: 'K, compute: unit -> 'T) : 'T =
        demand cancellation key compute

    /// Compute factories own fresh unpublished state. A cycle discards this attempt,
    /// including its prefix; the caller resolves it after every capture has drained.
    member _.Capture(cancellation: CancellationToken, key: 'K, compute: unit -> 'T) : WorkerFlightResult<'T> =
        cancellation.ThrowIfCancellationRequested()
        let current = startScope false

        try
            try
                WorkerFlightResult.Complete(demand cancellation key compute)
            with :? WorkerCycleInterrupted as signal when obj.ReferenceEquals(signal.Owner, owner) ->
                cancellation.ThrowIfCancellationRequested()
                WorkerFlightResult.NeedsCanonicalResolution
        finally
            finishScope current

    /// The existing canonical query owner supplies a new private factory and owns
    /// receipts/publication. This scope only resolves unfinished coordination.
    member _.Resolve(cancellation: CancellationToken, key: 'K, compute: unit -> 'T) : 'T =
        cancellation.ThrowIfCancellationRequested()
        let current = startScope true

        try
            budget.RunCanonical(cancellation, fun () -> demand cancellation key compute)
        finally
            finishScope current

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
