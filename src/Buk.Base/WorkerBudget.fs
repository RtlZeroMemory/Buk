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

[<RequireQualifiedAccess>]
type WorkerFlightStep<'K, 'T> =
    | Complete of 'T
    | Demand of WorkerFlightDemand<'K, 'T>

and WorkerFlightTask<'K, 'T> =
    { Advance: 'T option -> WorkerFlightStep<'K, 'T>
      Dispose: unit -> unit }

/// A live parent issues this opaque, single-use suspension; only its root driver consumes it.
and [<Sealed>] WorkerFlightDemand<'K, 'T>
    internal
    (
        owner: obj,
        root: obj,
        parent: obj,
        cancellation: CancellationToken,
        key: 'K,
        create: unit -> WorkerFlightTask<'K, 'T>
    ) =
    let mutable root = root
    let mutable parent = parent
    let mutable factory = Some create
    member internal _.Owner = owner
    member internal _.Root = root
    member internal _.Parent = parent
    member internal _.Cancellation = cancellation
    member internal _.Key = key
    member internal _.Factory = factory

    member internal _.Discard() =
        root <- null
        parent <- null
        factory <- None

[<ReferenceEquality>]
type private WorkerFlight<'K, 'T> =
    { Key: 'K
      Completion: TaskCompletionSource<'T>
      Children: Dictionary<WorkerFlight<'K, 'T>, int>
      Parents: Dictionary<WorkerFlight<'K, 'T>, int>
      Issued: HashSet<WorkerFlightDemand<'K, 'T>>
      mutable Running: bool
      mutable Closing: bool
      mutable Pending: bool }

type private WorkerDemandScope =
    { Canonical: bool
      mutable Live: bool
      Issued: HashSet<obj> }

type private WorkerFlightFrame<'K, 'T> =
    { Flight: WorkerFlight<'K, 'T>
      Owns: bool
      Cancellation: CancellationToken
      Path: WorkerFlight<'K, 'T> list
      Attached: (WorkerFlight<'K, 'T> * WorkerFlight<'K, 'T>) option
      Cycle: 'K list option
      mutable Factory: (unit -> WorkerFlightTask<'K, 'T>) option
      mutable Task: WorkerFlightTask<'K, 'T> option
      mutable Input: 'T option
      mutable ResumeEdge: (WorkerFlight<'K, 'T> * WorkerFlight<'K, 'T>) option }

// Faulted pending promises interrupt waiters at this owner's typed Capture boundary.
type private WorkerCycleInterrupted(owner: obj) =
    inherit Exception("unfinished cyclic compiler work")
    member _.Owner = owner

/// One counting owner; production callers use WorkerBudget.shared, tests may inject an isolated owner.
[<Sealed>]
type WorkerBudget internal (capacity: int) =
    // Logical root entry spans registries and budget instances. Children inherit the marker
    // even after their parent closes; independent external execution contexts stay concurrent.
    static let flightRoot = AsyncLocal<bool>()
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

    member internal _.EnterFlightRoot() : IDisposable =
        let prior = flightRoot.Value

        if prior then
            invalidOp "a flight root cannot be nested inside an inherited flight scope"

        flightRoot.Value <- true
        let mutable disposed = false

        { new IDisposable with
            member _.Dispose() =
                if not disposed then
                    disposed <- true
                    flightRoot.Value <- prior }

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

    /// A physical wait surrenders the same permit and restores it before catch/finally resumes.
    /// Do not check cancellation after wait: it may have acquired a resource its caller must release.
    member _.Await(cancellation: CancellationToken, wait: unit -> 'T) : 'T =
        cancellation.ThrowIfCancellationRequested()
        surrender wait

    /// A dependency wait uses that same suspension owner and the task's cancellable wait.
    member this.Await(cancellation: CancellationToken, demanded: Task<'T>) : 'T =
        this.Await(cancellation, fun () -> demanded.WaitAsync(cancellation).GetAwaiter().GetResult())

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

    let validate current (frame: WorkerFlightFrame<'K, 'T>) (rootCancellation: CancellationToken) =
        rootCancellation.ThrowIfCancellationRequested()
        frame.Cancellation.ThrowIfCancellationRequested()

        lock gate (fun () ->
            if not current.Live then
                invalidOp "a demand escaped its root scope"

            if frame.Flight.Pending then
                interrupt ())

    let invoke (frame: WorkerFlightFrame<'K, 'T>) cancellation action =
        budget.Run(
            cancellation,
            fun () ->
                let prior = path.Value
                path.Value <- frame.Path

                try
                    action ()
                finally
                    path.Value <- prior
        )

    // Creating a frame does no user work. Its edge remains live until the result resumes
    // the parent or cleanup unwinds it; frames, rather than CLR calls, hold dependency depth.
    let createFlight current cancellation key create parent prior =
        lock gate (fun () ->
            let flight, owns =
                match flights.TryGetValue key with
                | true, flight when not (flight.Pending && current.Canonical) -> flight, false
                | _ ->
                    let flight =
                        { Key = key
                          Completion = TaskCompletionSource<'T>(TaskCreationOptions.RunContinuationsAsynchronously)
                          Children = Dictionary()
                          Parents = Dictionary()
                          Issued = HashSet()
                          Running = true
                          Closing = false
                          Pending = false }

                    flights[key] <- flight
                    flight, true

            let attached, detected =
                match parent with
                | Some parent when not flight.Completion.Task.IsCompleted ->
                    addEdge parent flight
                    Some(parent, flight), findCycle parent flight
                | _ -> None, None

            if not current.Canonical then
                match detected with
                | Some nodes -> markPending nodes
                | None when flight.Pending ->
                    match parent with
                    | Some parent -> markPending [ parent ]
                    | None -> ()
                | None -> ()

            { Flight = flight
              Owns = owns
              Cancellation = cancellation
              Path = flight :: prior
              Attached = attached
              Cycle =
                if current.Canonical then
                    Option.map cycleKeys detected
                else
                    None
              Factory = if owns then Some create else None
              Task = None
              Input = None
              ResumeEdge = None })

    let attachDemand current frame (request: WorkerFlightDemand<'K, 'T>) =
        lock gate (fun () ->
            if
                isNull (box request)
                || not (obj.ReferenceEquals(request.Owner, owner))
                || not (obj.ReferenceEquals(request.Root, current))
                || not (obj.ReferenceEquals(request.Parent, frame.Flight))
                || not current.Live
            then
                invalidOp "a demand descriptor requires its issuing live parent and owner"

            match request.Factory with
            | None -> invalidOp "a demand descriptor can be consumed only once"
            | Some create ->
                request.Cancellation.ThrowIfCancellationRequested()
                frame.Flight.Issued.Remove request |> ignore
                current.Issued.Remove(box request) |> ignore
                request.Discard()
                createFlight current request.Cancellation request.Key create (Some frame.Flight) frame.Path)

    let discardIssued current (flight: WorkerFlight<'K, 'T>) =
        for request in flight.Issued do
            current.Issued.Remove(box request) |> ignore
            request.Discard()

        flight.Issued.Clear()

    let disposeFrame frame =
        match frame.Task with
        | Some task ->
            // Consume ownership before calling cleanup, including when cleanup itself throws.
            frame.Task <- None
            invoke frame CancellationToken.None task.Dispose
        | None -> ()

    let detachFrame frame =
        match frame.Attached with
        | Some(parent, child) -> removeEdge parent child
        | None -> ()

        match frame.ResumeEdge with
        | Some(parent, child) -> removeEdge parent child
        | None -> ()

        frame.ResumeEdge <- None

    let finishFrame current frame (rootCancellation: CancellationToken) value =
        if frame.Owns then
            lock gate (fun () ->
                frame.Flight.Closing <- true

                if frame.Flight.Issued.Count <> 0 then
                    invalidOp "a task returned with unconsumed child demands")

            disposeFrame frame

            lock gate (fun () ->
                if not current.Live then
                    invalidOp "a demand escaped its root scope"

                rootCancellation.ThrowIfCancellationRequested()
                frame.Cancellation.ThrowIfCancellationRequested()

                if frame.Flight.Pending then
                    interrupt ()

                frame.Flight.Running <- false
                frame.Flight.Completion.SetResult value)

    let unwindFrames current (frames: ResizeArray<WorkerFlightFrame<'K, 'T>>) error =
        let mutable primary = ExceptionDispatchInfo.Capture error

        lock gate (fun () ->
            for frame in frames do
                if frame.Owns then
                    frame.Flight.Closing <- true)

        for index in frames.Count - 1 .. -1 .. 0 do
            let frame = frames[index]

            if frame.Owns then
                try
                    disposeFrame frame
                with cleanup ->
                    match primary.SourceException with
                    | :? WorkerCycleInterrupted as signal when obj.ReferenceEquals(signal.Owner, owner) ->
                        primary <- ExceptionDispatchInfo.Capture cleanup
                    | _ -> ()

        lock gate (fun () ->
            for index in frames.Count - 1 .. -1 .. 0 do
                let frame = frames[index]

                if frame.Owns then
                    let flight = frame.Flight
                    flight.Running <- false
                    discardIssued current flight

                    if not flight.Pending then
                        match flights.TryGetValue flight.Key with
                        | true, present when obj.ReferenceEquals(present, flight) ->
                            flights.Remove flight.Key |> ignore
                        | _ -> ()

                    flight.Completion.TrySetException primary.SourceException |> ignore
                    flight.Completion.Task.Exception |> ignore

                detachFrame frame)

        primary.Throw()

    let runRoot current (cancellation: CancellationToken) key create =
        let frames = ResizeArray<WorkerFlightFrame<'K, 'T>>()
        frames.Add(createFlight current cancellation key create None [])
        let mutable result = None

        try
            while frames.Count > 0 do
                let frame = frames[frames.Count - 1]
                validate current frame cancellation

                lock gate (fun () ->
                    match frame.ResumeEdge with
                    | Some(parent, child) -> removeEdge parent child
                    | None -> ()

                    frame.ResumeEdge <- None)

                let step =
                    match frame.Cycle with
                    | Some keys -> WorkerFlightStep.Complete(invoke frame frame.Cancellation (fun () -> cycle keys))
                    | None when not frame.Owns ->
                        let value =
                            if cancellation = frame.Cancellation || not cancellation.CanBeCanceled then
                                budget.Await(frame.Cancellation, frame.Flight.Completion.Task)
                            elif not frame.Cancellation.CanBeCanceled then
                                budget.Await(cancellation, frame.Flight.Completion.Task)
                            else
                                use linked =
                                    CancellationTokenSource.CreateLinkedTokenSource(cancellation, frame.Cancellation)

                                budget.Await(linked.Token, frame.Flight.Completion.Task)

                        WorkerFlightStep.Complete value
                    | None ->
                        let task =
                            match frame.Task with
                            | Some task -> task
                            | None ->
                                let create = Option.get frame.Factory
                                frame.Factory <- None
                                let task = invoke frame frame.Cancellation create
                                frame.Task <- Some task
                                validate current frame cancellation
                                task

                        invoke frame frame.Cancellation (fun () -> task.Advance frame.Input)

                validate current frame cancellation

                match step with
                | WorkerFlightStep.Demand request -> frames.Add(attachDemand current frame request)
                | WorkerFlightStep.Complete value ->
                    finishFrame current frame cancellation value
                    frames.RemoveAt(frames.Count - 1)

                    if frames.Count = 0 then
                        result <- Some value
                    else
                        let parent = frames[frames.Count - 1]
                        parent.Input <- Some value
                        parent.ResumeEdge <- frame.Attached

            Option.get result
        with error ->
            unwindFrames current frames error
            Unchecked.defaultof<'T>

    let startScope canonical =
        lock gate (fun () ->
            if resolving || (canonical && captures <> 0) then
                invalidOp "canonical resolution requires drained captures and exclusive ownership"

            if canonical then
                resolving <- true
            else
                captures <- captures + 1

            let current =
                { Canonical = canonical
                  Live = true
                  Issued = HashSet() }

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

            if current.Issued.Count <> 0 then
                invalidOp "a root scope closed with unconsumed child demands")

    member _.Demand
        (cancellation: CancellationToken, key: 'K, create: unit -> WorkerFlightTask<'K, 'T>)
        : WorkerFlightStep<'K, 'T> =
        cancellation.ThrowIfCancellationRequested()

        lock gate (fun () ->
            match scope.Value, path.Value with
            | Some current, parent :: _ when current.Live && parent.Running && not parent.Closing ->
                if parent.Pending then
                    interrupt ()

                if not current.Canonical then
                    match flights.TryGetValue key with
                    | true, child when child.Pending ->
                        markPending [ parent ]
                        interrupt ()
                    | _ -> ()

                let request = WorkerFlightDemand(owner, current, parent, cancellation, key, create)
                parent.Issued.Add request |> ignore
                current.Issued.Add(box request) |> ignore
                WorkerFlightStep.Demand request
            | _ -> invalidOp "a dependency demand requires a live Capture or Resolve parent")

    /// Compute factories own fresh unpublished state. A cycle discards this attempt,
    /// including its prefix; the caller resolves it after every capture has drained.
    member _.Capture
        (cancellation: CancellationToken, key: 'K, create: unit -> WorkerFlightTask<'K, 'T>)
        : WorkerFlightResult<'T> =
        cancellation.ThrowIfCancellationRequested()
        use ambient = budget.EnterFlightRoot()
        let current = startScope false

        try
            try
                WorkerFlightResult.Complete(budget.Run(cancellation, fun () -> runRoot current cancellation key create))
            with :? WorkerCycleInterrupted as signal when obj.ReferenceEquals(signal.Owner, owner) ->
                cancellation.ThrowIfCancellationRequested()
                WorkerFlightResult.NeedsCanonicalResolution
        finally
            finishScope current

    /// The existing canonical query owner supplies a new private factory and owns
    /// receipts/publication. This scope only resolves unfinished coordination.
    member _.Resolve(cancellation: CancellationToken, key: 'K, create: unit -> WorkerFlightTask<'K, 'T>) : 'T =
        cancellation.ThrowIfCancellationRequested()
        use ambient = budget.EnterFlightRoot()
        let current = startScope true

        try
            budget.RunCanonical(cancellation, fun () -> runRoot current cancellation key create)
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
