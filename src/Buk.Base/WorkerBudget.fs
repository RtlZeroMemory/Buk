// What this file is:
// WorkerBudget, the process-wide compiler worker ceiling.
// What it does:
// Counts physical workers, scopes their permits, schedules ordered batches and surrenders permits
// across physical waits.
// Why and how:
// Requests choose a width but share one ceiling. Thread-local permits cannot flow to child tasks;
// joins and waits release them. Parallel compiler tasks are demand-free (S5-R87, S5-R112): no
// worker waits on another query, so the budget owns no flight registry.
namespace Buk.Base

open System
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

        // A scope entered inside a surrendered wait takes a permit for itself only: its exit
        // surrenders it again, so the wait's restore leaves the waiter exactly one permit.
        let state, reacquired =
            match lease.Value with
            | Some state ->
                let reacquired = not state.Owned

                if reacquired then
                    acquire cancellation
                    state.Owned <- true

                state.Depth <- state.Depth + 1
                state, reacquired
            | None ->
                acquire cancellation
                let state = { Depth = 1; Owned = true }
                lease.Value <- Some state
                state, false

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

                    if (state.Depth = 0 || reacquired) && state.Owned then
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

    /// A physical wait surrenders the same permit and restores it before catch/finally resumes.
    /// Do not check cancellation after wait: it may have acquired a resource its caller must release.
    member _.Await(cancellation: CancellationToken, wait: unit -> 'T) : 'T =
        cancellation.ThrowIfCancellationRequested()
        surrender wait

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
