// What this file is:
// WorkerFlightResolutionTests, the unfinished-flight publication and canonical receipt oracles.
// What it does:
// Checks overlapping cycles, root lifetime, fresh private captures and exact work replay.
// Why and how:
// Private factories return immutable values/receipts; only a drained canonical caller publishes them.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Semantics
open Xunit

type private FlightProduct =
    { Value: Result<int, int list>
      Work: WorkCharge list
      Reads: int list
      Diagnostics: string list }

[<Trait("Slice", "workers"); Trait("Category", "WorkerBudget")>]
type WorkerFlightResolutionTests() =
    let timeout = TimeSpan.FromSeconds 20.0
    let cancellation = CancellationToken.None

    let finish (runner: WorkerSingleFlight<_, _>) key factory =
        function
        | WorkerFlightResult.Complete value -> value
        | WorkerFlightResult.NeedsCanonicalResolution -> runner.Resolve(cancellation, key, factory)

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``all registries of a budget reject direct child and cleanup nested roots``(otherBudget: bool) =
        let budget = WorkerBudget.create 8 2
        let siblingBudget = if otherBudget then WorkerBudget.create 8 2 else budget
        let first = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        let second = siblingBudget.SingleFlight(Comparer<int>.Default, fun _ -> -1)

        let refuse () =
            Assert.Throws<InvalidOperationException>(fun () ->
                second.Capture(cancellation, 0, WorkerFlightTest.value (fun () -> 0)) |> ignore)
            |> ignore

            Assert.Throws<InvalidOperationException>(fun () ->
                second.Resolve(cancellation, 0, WorkerFlightTest.value (fun () -> 0)) |> ignore)
            |> ignore

        let createRoot () =
            let advance _ =
                refuse ()

                let child =
                    Task.Run(fun () ->
                        refuse ()
                        42)

                budget.Await(cancellation, child) |> ignore
                WorkerFlightStep.Complete 42

            { Advance = advance; Dispose = refuse }

        let value = first.Capture(cancellation, 0, createRoot)

        Assert.Equal(WorkerFlightResult.Complete 42, value)
        Assert.Equal(43, second.Resolve(cancellation, 0, WorkerFlightTest.value (fun () -> 43)))
        Assert.Equal(0, budget.Active)
        Assert.Equal(0, siblingBudget.Active)

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``stale child contexts cannot enter another registry or budget root``(otherBudget: bool) =
        let budget = WorkerBudget.create 8 2
        let siblingBudget = if otherBudget then WorkerBudget.create 8 2 else budget
        let first = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        let second = siblingBudget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use release = new ManualResetEventSlim(false)
        let mutable child = Unchecked.defaultof<Task<int>>
        let mutable factories = 0

        let leaf () =
            factories <- factories + 1
            WorkerFlightTest.value (fun () -> 43) ()

        let createRoot () =
            let advance _ =
                child <-
                    Task.Run(fun () ->
                        Assert.True(release.Wait timeout)

                        Assert.Throws<InvalidOperationException>(fun () ->
                            second.Capture(cancellation, 0, leaf) |> ignore)
                        |> ignore

                        Assert.Throws<InvalidOperationException>(fun () ->
                            second.Resolve(cancellation, 0, leaf) |> ignore)
                        |> ignore

                        0)

                WorkerFlightStep.Complete 42

            { Advance = advance; Dispose = ignore }

        try
            Assert.Equal(WorkerFlightResult.Complete 42, first.Capture(cancellation, 0, createRoot))
        finally
            release.Set()

        Assert.True(child.Wait timeout)
        Assert.Equal(0, factories)
        Assert.Equal(43, second.Resolve(cancellation, 0, leaf))
        Assert.Equal(1, factories)
        Assert.Equal(0, budget.Active)
        Assert.Equal(0, siblingBudget.Active)

    [<Fact>]
    member _.``independent external registry roots overlap under the same physical ceiling``() =
        let budget = WorkerBudget.create 8 2

        let runners =
            Array.init 2 (fun _ -> budget.SingleFlight(Comparer<int>.Default, fun _ -> -1))

        use entered = new Barrier(2)
        let mutable disposed = 0

        let values =
            budget.Map(
                2,
                cancellation,
                [| 0; 1 |],
                fun index ->
                    let createRoot () =
                        let advance _ =
                            Assert.True(entered.SignalAndWait timeout)
                            WorkerFlightStep.Complete index

                        { Advance = advance
                          Dispose = fun () -> Interlocked.Increment(&disposed) |> ignore }

                    runners[index].Capture(cancellation, 0, createRoot)
            )

        Assert.Equal<WorkerFlightResult<int> array>(
            [| WorkerFlightResult.Complete 0; WorkerFlightResult.Complete 1 |],
            values
        )

        Assert.Equal(2, disposed)
        Assert.Equal(2, budget.Peak)
        Assert.Equal(0, budget.Active)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``reordered and deep overlapping cycles equal each independent serial oracle``(jobs: int) =
        for roots in [ [| 0; 2 |]; [| 2; 0 |] ] do
            for dependencies in [ [| 2; 0 |]; [| 0; 2 |] ] do
                for depth in [ 0; 64; 256 ] do
                    let run useCaptures =
                        let budget = WorkerBudget.create 8 jobs
                        let mutable callbacks = 0

                        let runner =
                            budget.SingleFlight(
                                Comparer<int>.Default,
                                fun keys ->
                                    callbacks <- callbacks + 1
                                    Error keys
                            )

                        let rec body key =
                            let keys =
                                match key with
                                | 0
                                | 2 -> [| if depth = 0 then 1 else 3 |]
                                | 1 -> dependencies
                                | key when key >= 3 && key < 3 + depth ->
                                    [| if key + 1 = 3 + depth then 1 else key + 1 |]
                                | _ -> [||]

                            WorkerFlightTest.sequence
                                runner
                                cancellation
                                keys
                                body
                                (fun values ->
                                    if values.Length = 0 then
                                        Ok key
                                    elif values.Length = 1 then
                                        values[0]
                                    else
                                        match values[0] with
                                        | Error _ -> values[0]
                                        | Ok _ -> values[1])
                                ()

                        let actual =
                            if useCaptures then
                                let attempts =
                                    budget.Map(
                                        jobs,
                                        cancellation,
                                        roots,
                                        fun key -> runner.Capture(cancellation, key, fun () -> body key)
                                    )

                                Assert.Equal(0, callbacks)

                                Array.mapi
                                    (fun index attempt ->
                                        finish runner roots[index] (fun () -> body roots[index]) attempt)
                                    attempts
                            else
                                Array.map (fun key -> runner.Resolve(cancellation, key, fun () -> body key)) roots

                        Assert.Equal(0, budget.Active)
                        actual

                    Assert.Equal<Result<int, int list> array>(run false, run true)

    [<Theory; InlineData(2); InlineData(8)>]
    member _.``both controlled owners keep overlapping cycle values private``(jobs: int) =
        for firstOwner in [ 0; 2 ] do
            let budget = WorkerBudget.create 8 jobs
            let mutable callbacks = 0

            let runner =
                budget.SingleFlight(
                    Comparer<int>.Default,
                    fun keys ->
                        callbacks <- callbacks + 1
                        Error keys
                )

            use entered = new Barrier(2)
            use oneOwned = new ManualResetEventSlim(false)

            let rec body controlled key =
                match key with
                | 0
                | 2 ->
                    if controlled then
                        Assert.True(entered.SignalAndWait timeout)

                        if key <> firstOwner then
                            Assert.True(oneOwned.Wait timeout)
                            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 1), timeout))

                    WorkerFlightTest.sequence runner cancellation [| 1 |] (body controlled) Array.head ()
                | 1 ->
                    oneOwned.Set()

                    WorkerFlightTest.sequence
                        runner
                        cancellation
                        [| 2; 0 |]
                        (body controlled)
                        (fun values ->
                            match values[0] with
                            | Error _ -> values[0]
                            | Ok _ -> values[1])
                        ()
                | _ -> WorkerFlightTest.value (fun () -> Ok key) ()

            let roots = [| 0; 2 |]

            let attempts =
                budget.Map(
                    jobs,
                    cancellation,
                    roots,
                    fun key -> runner.Capture(cancellation, key, fun () -> body true key)
                )

            Assert.Equal(0, callbacks)

            let values =
                Array.mapi
                    (fun index attempt -> finish runner roots[index] (fun () -> body false roots[index]) attempt)
                    attempts

            for value in values do
                match value with
                | Error keys -> Assert.Equal<int>([ 1; 2; 1 ], keys)
                | Ok _ -> invalidOp "cyclic root succeeded"

            Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``swallowed interruption cannot publish a value and private scopes dispose``() =
        let budget = WorkerBudget.create 8 2
        let mutable callbacks = 0
        let mutable disposed = 0

        let runner =
            budget.SingleFlight(
                Comparer<int>.Default,
                fun _ ->
                    callbacks <- callbacks + 1
                    -7
            )

        let factory swallow () =
            { Advance =
                fun resumed ->
                    match resumed with
                    | Some value -> WorkerFlightStep.Complete value
                    | None ->
                        if swallow then
                            try
                                runner.Demand(cancellation, 7, WorkerFlightTest.value (fun () -> invalidOp "duplicate"))
                            with _ ->
                                WorkerFlightStep.Complete 42
                        else
                            runner.Demand(cancellation, 7, WorkerFlightTest.value (fun () -> invalidOp "duplicate"))
              Dispose = fun () -> disposed <- disposed + 1 }

        Assert.Equal(WorkerFlightResult.NeedsCanonicalResolution, runner.Capture(cancellation, 7, factory true))
        Assert.Equal(0, callbacks)
        Assert.Equal(1, disposed)
        // A new consumer catches the already-pending dependency's private signal.
        Assert.Equal(WorkerFlightResult.NeedsCanonicalResolution, runner.Capture(cancellation, 9, factory true))
        Assert.Equal(0, callbacks)
        Assert.Equal(2, disposed)
        Assert.Equal(-7, runner.Resolve(cancellation, 7, factory false))
        Assert.Equal(1, callbacks)
        Assert.Equal(3, disposed)
        Assert.Equal(0, budget.Active)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``thousands of dependency frames execute each private step once and dispose``(jobs: int) =
        let depth = 4096

        for cyclic in [ false; true ] do
            let budget = WorkerBudget.create 8 jobs
            let calls = Array.zeroCreate<int> (depth + 1)
            let advances = Array.zeroCreate<int> (depth + 1)
            let disposals = Array.zeroCreate<int> (depth + 1)
            let mutable callbacks = 0

            let runner =
                budget.SingleFlight(
                    Comparer<int>.Default,
                    fun keys ->
                        callbacks <- callbacks + 1
                        Error keys
                )

            let rec create key =
                Interlocked.Increment(&calls[key]) |> ignore

                { Advance =
                    fun resumed ->
                        Interlocked.Increment(&advances[key]) |> ignore

                        match resumed with
                        | Some value -> WorkerFlightStep.Complete value
                        | None when key = depth && not cyclic -> WorkerFlightStep.Complete(Ok 42)
                        | None ->
                            runner.Demand(
                                cancellation,
                                (if key = depth then 0 else key + 1),
                                fun () -> create (if key = depth then 0 else key + 1)
                            )
                  Dispose = fun () -> Interlocked.Increment(&disposals[key]) |> ignore }

            let roots = [| 0; 0; 0; 0 |]

            let attempts =
                budget.Map(
                    jobs,
                    cancellation,
                    roots,
                    fun key -> runner.Capture(cancellation, key, fun () -> create key)
                )

            Assert.Equal(0, callbacks)
            let products = Array.map (finish runner 0 (fun () -> create 0)) attempts
            let expected = if cyclic then Error([ 0..depth ] @ [ 0 ]) else Ok 42
            Assert.Equal<Result<int, int list> array>(Array.create roots.Length expected, products)
            Assert.Equal((if cyclic then 1 else 0), callbacks)

            for key in 0..depth do
                Assert.Equal((if cyclic then 2 else 1), calls[key])
                Assert.Equal(calls[key], disposals[key])

                Assert.Equal(
                    (if cyclic then 3
                     elif key = depth then 1
                     else 2),
                    advances[key]
                )

            Assert.Equal(0, budget.Active)

    [<Theory;
      InlineData("factory", false);
      InlineData("advance", false);
      InlineData("dispose", false);
      InlineData("factory", true);
      InlineData("advance", true);
      InlineData("dispose", true)>]
    member _.``factory advance and disposal failures drain owned frames before exact retry``
        (stage: string, cancel: bool)
        =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use canceled = new CancellationTokenSource()
        let disposed = Array.zeroCreate<int> 2
        let failure = InvalidOperationException("original-" + stage)

        let fail () =
            if cancel then
                canceled.Cancel()
                canceled.Token.ThrowIfCancellationRequested()

            raise failure

        let rec create shouldFail key =
            if shouldFail && key = 1 && stage = "factory" then
                use partial =
                    { new IDisposable with
                        member _.Dispose() = disposed[key] <- disposed[key] + 1 }

                fail ()

            { Advance =
                fun resumed ->
                    if shouldFail && key = 1 && stage = "advance" then
                        fail ()

                    match resumed with
                    | Some value -> WorkerFlightStep.Complete value
                    | None when key = 1 -> WorkerFlightStep.Complete 42
                    | None ->
                        runner.Demand(
                            (if shouldFail then canceled.Token else cancellation),
                            1,
                            fun () -> create shouldFail 1
                        )
              Dispose =
                fun () ->
                    disposed[key] <- disposed[key] + 1

                    if shouldFail && key = 1 && stage = "dispose" then
                        fail ()

                    if shouldFail && key = 0 then
                        invalidOp "secondary-cleanup" }

        if cancel then
            Assert.ThrowsAny<OperationCanceledException>(fun () ->
                runner.Capture(canceled.Token, 0, fun () -> create true 0) |> ignore)
            |> ignore
        else
            Assert.Same(
                failure,
                Assert.Throws<InvalidOperationException>(fun () ->
                    runner.Capture(canceled.Token, 0, fun () -> create true 0) |> ignore)
            )

        Assert.Equal<int array>([| 1; 1 |], disposed)
        Assert.Equal(0, budget.Active)
        Assert.Equal(42, runner.Resolve(cancellation, 0, fun () -> create false 0))
        Assert.Equal<int array>([| 2; 2 |], disposed)
        Assert.Equal(0, budget.Active)

    [<Theory;
      InlineData("unused");
      InlineData("reused");
      InlineData("wrong-parent");
      InlineData("interrupted-generation")>]
    member _.``invalid descriptors never start child work and a fresh root can retry``(scenario: string) =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        let mutable childCalls = 0
        let mutable disposed = 0
        let mutable saved = Unchecked.defaultof<WorkerFlightStep<int, int>>

        let leaf () =
            childCalls <- childCalls + 1
            WorkerFlightTest.value (fun () -> 9) ()

        let create () =
            { Advance =
                fun resumed ->
                    match resumed with
                    | Some _ -> saved
                    | None ->
                        saved <- runner.Demand(cancellation, 9, leaf)

                        match scenario with
                        | "unused" -> WorkerFlightStep.Complete 0
                        | "wrong-parent" ->
                            runner.Demand(
                                cancellation,
                                1,
                                fun () ->
                                    { Advance = (fun _ -> saved)
                                      Dispose = ignore }
                            )
                        | "interrupted-generation" ->
                            runner.Demand(cancellation, 0, WorkerFlightTest.value (fun () -> invalidOp "duplicate"))
                        | _ -> saved
              Dispose = fun () -> disposed <- disposed + 1 }

        if scenario = "interrupted-generation" then
            Assert.Equal(WorkerFlightResult.NeedsCanonicalResolution, runner.Capture(cancellation, 0, create))

            Assert.Throws<InvalidOperationException>(fun () ->
                runner.Resolve(
                    cancellation,
                    0,
                    fun () ->
                        { Advance = (fun _ -> saved)
                          Dispose = (fun () -> disposed <- disposed + 1) }
                )
                |> ignore)
            |> ignore

            Assert.Equal(2, disposed)
        else
            Assert.Throws<InvalidOperationException>(fun () -> runner.Capture(cancellation, 0, create) |> ignore)
            |> ignore

            Assert.Equal(1, disposed)

        Assert.Equal((if scenario = "reused" then 1 else 0), childCalls)
        Assert.Equal(42, runner.Resolve(cancellation, 0, WorkerFlightTest.value (fun () -> 42)))
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``foreign consumption refuses without invalidating the issuing owner``() =
        let budget = WorkerBudget.create 8 2
        let first = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        let second = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use entered = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)
        let mutable saved = Unchecked.defaultof<WorkerFlightStep<int, int>>
        let mutable children = 0

        let owner =
            Task.Run(fun () ->
                first.Capture(
                    cancellation,
                    0,
                    fun () ->
                        { Advance =
                            fun resumed ->
                                match resumed with
                                | Some value -> WorkerFlightStep.Complete value
                                | None ->
                                    saved <-
                                        first.Demand(
                                            cancellation,
                                            9,
                                            WorkerFlightTest.value (fun () ->
                                                children <- children + 1
                                                42)
                                        )

                                    entered.Set()
                                    Assert.True(release.Wait timeout)
                                    saved
                          Dispose = ignore }
                ))

        try
            Assert.True(entered.Wait timeout)

            let consumeForeign () =
                second.Capture(
                    cancellation,
                    0,
                    fun () ->
                        { Advance = (fun _ -> saved)
                          Dispose = ignore }
                )
                |> ignore

            Assert.Throws<InvalidOperationException>(Action consumeForeign) |> ignore

            Assert.Equal(0, children)
        finally
            release.Set()

        Assert.True(owner.Wait timeout)
        Assert.Equal(WorkerFlightResult.Complete 42, owner.Result)
        Assert.Equal(1, children)
        Assert.Equal(0, budget.Active)

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``cycle callback failure and cancellation retire every owned frame before retry``(cancel: bool) =
        let budget = WorkerBudget.create 8 2
        use canceled = new CancellationTokenSource()
        let failure = InvalidOperationException("domain cycle failure")
        let disposed = Array.zeroCreate<int> 2
        let mutable shouldFail = true
        let mutable callbacks = 0

        let runner =
            budget.SingleFlight(
                Comparer<int>.Default,
                fun keys ->
                    Assert.Equal<int>([ 0; 1; 0 ], keys)
                    callbacks <- callbacks + 1

                    if shouldFail then
                        if cancel then canceled.Cancel() else raise failure

                    -7
            )

        let rec create token key =
            { Advance =
                fun resumed ->
                    match resumed with
                    | Some value -> WorkerFlightStep.Complete value
                    | None -> runner.Demand(token, 1 - key, fun () -> create token (1 - key))
              Dispose = fun () -> disposed[key] <- disposed[key] + 1 }

        Assert.Equal(
            WorkerFlightResult.NeedsCanonicalResolution,
            runner.Capture(cancellation, 0, fun () -> create cancellation 0)
        )

        Assert.Equal(0, callbacks)

        if cancel then
            Assert.ThrowsAny<OperationCanceledException>(fun () ->
                runner.Resolve(canceled.Token, 0, fun () -> create canceled.Token 0) |> ignore)
            |> ignore
        else
            Assert.Same(
                failure,
                Assert.Throws<InvalidOperationException>(fun () ->
                    runner.Resolve(canceled.Token, 0, fun () -> create canceled.Token 0) |> ignore)
            )

        Assert.Equal<int array>([| 2; 2 |], disposed)
        Assert.Equal(0, budget.Active)
        shouldFail <- false
        Assert.Equal(-7, runner.Resolve(cancellation, 0, fun () -> create cancellation 0))
        Assert.Equal(2, callbacks)
        Assert.Equal<int array>([| 3; 3 |], disposed)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``root cancellation reaches a distinct-token waiter without retiring its owner``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use canceled = new CancellationTokenSource()
        use entered = new ManualResetEventSlim(false)
        use waiting = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)
        let mutable factories = 0

        let owner =
            Task.Run(fun () ->
                runner.Capture(
                    cancellation,
                    9,
                    WorkerFlightTest.value (fun () ->
                        factories <- factories + 1
                        entered.Set()
                        Assert.True(release.Wait timeout)
                        42)
                ))

        let waiter =
            Task.Run(fun () ->
                Assert.True(entered.Wait timeout)
                waiting.Set()

                Assert.ThrowsAny<OperationCanceledException>(fun () ->
                    runner.Capture(
                        canceled.Token,
                        0,
                        WorkerFlightTest.sequence
                            runner
                            cancellation
                            [| 9 |]
                            (fun _ -> WorkerFlightTest.value (fun () -> invalidOp "duplicate") ())
                            Array.head
                    )
                    |> ignore))

        try
            Assert.True(waiting.Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 1), timeout))
            canceled.Cancel()
            Assert.True(waiter.Wait timeout)
            Assert.False(owner.IsCompleted)
        finally
            release.Set()

        Assert.True(owner.Wait timeout)
        Assert.Equal(WorkerFlightResult.Complete 42, owner.Result)

        Assert.Equal(
            42,
            runner.Resolve(
                cancellation,
                0,
                WorkerFlightTest.sequence
                    runner
                    cancellation
                    [| 9 |]
                    (fun _ -> WorkerFlightTest.value (fun () -> invalidOp "duplicate") ())
                    Array.head
            )
        )

        Assert.Equal(1, factories)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``child tasks construct canonical ordered steps without driving factories``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        let mutable factories = 0
        let mutable childThread = 0
        let driveThreads = ResizeArray<int>()

        let createChild key () =
            factories <- factories + 1
            driveThreads.Add Environment.CurrentManagedThreadId
            WorkerFlightTest.value (fun () -> key) ()

        let result =
            runner.Resolve(
                cancellation,
                0,
                fun () ->
                    let values = ResizeArray<int>()
                    let mutable requests = [||]

                    { Advance =
                        fun resumed ->
                            Option.iter values.Add resumed

                            if requests.Length = 0 then
                                let child =
                                    Task.Run(fun () ->
                                        childThread <- Environment.CurrentManagedThreadId

                                        budget.Map(
                                            2,
                                            cancellation,
                                            [| 1; 2 |],
                                            fun key -> runner.Demand(cancellation, key, createChild key)
                                        ))

                                requests <- budget.Await(cancellation, child)
                                Assert.Equal(0, factories)

                            if values.Count < requests.Length then
                                requests[values.Count]
                            else
                                WorkerFlightStep.Complete(Seq.sum values)
                      Dispose = ignore }
            )

        Assert.Equal(3, result)
        Assert.Equal(2, factories)
        Assert.DoesNotContain(childThread, driveThreads)
        Assert.Equal(1, budget.Peak)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``owner cancellation during child disposal suppresses publication and drains once``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use canceled = new CancellationTokenSource()
        use entered = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)
        let disposed = Array.zeroCreate<int> 2

        let rec create shouldWait key =
            { Advance =
                fun resumed ->
                    match resumed with
                    | Some value -> WorkerFlightStep.Complete value
                    | None when key = 1 -> WorkerFlightStep.Complete 42
                    | None ->
                        runner.Demand(
                            (if shouldWait then canceled.Token else cancellation),
                            1,
                            fun () -> create shouldWait 1
                        )
              Dispose =
                fun () ->
                    disposed[key] <- disposed[key] + 1

                    if shouldWait && key = 1 then
                        entered.Set()
                        Assert.True(release.Wait timeout) }

        let owner =
            Task.Run(fun () ->
                Assert.ThrowsAny<OperationCanceledException>(fun () ->
                    runner.Capture(canceled.Token, 0, fun () -> create true 0) |> ignore))

        try
            Assert.True(entered.Wait timeout)
            canceled.Cancel()
            Assert.False(owner.IsCompleted)
        finally
            release.Set()

        Assert.True(owner.Wait timeout)
        Assert.Equal<int array>([| 1; 1 |], disposed)
        Assert.Equal(42, runner.Resolve(cancellation, 0, fun () -> create false 0))
        Assert.Equal<int array>([| 2; 2 |], disposed)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``pending cycle consumers cannot publish while private disposal is blocked``() =
        let budget = WorkerBudget.create 8 2
        let mutable callbacks = 0

        let runner =
            budget.SingleFlight(
                Comparer<int>.Default,
                fun _ ->
                    callbacks <- callbacks + 1
                    -7
            )

        use entered = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)
        let mutable disposed = 0

        let rec create wait () =
            { Advance =
                fun resumed ->
                    match resumed with
                    | Some value -> WorkerFlightStep.Complete value
                    | None -> runner.Demand(cancellation, 0, create false)
              Dispose =
                fun () ->
                    Interlocked.Increment(&disposed) |> ignore

                    if wait then
                        entered.Set()
                        Assert.True(release.Wait timeout) }

        let owner = Task.Run(fun () -> runner.Capture(cancellation, 0, create true))

        try
            Assert.True(entered.Wait timeout)

            Assert.Equal(
                WorkerFlightResult.NeedsCanonicalResolution,
                runner.Capture(cancellation, 0, WorkerFlightTest.value (fun () -> invalidOp "duplicate"))
            )

            Assert.Throws<InvalidOperationException>(fun () -> runner.Resolve(cancellation, 0, create false) |> ignore)
            |> ignore

            Assert.False(owner.IsCompleted)
            Assert.Equal(0, callbacks)
        finally
            release.Set()

        Assert.True(owner.Wait timeout)
        Assert.Equal(WorkerFlightResult.NeedsCanonicalResolution, owner.Result)
        Assert.Equal(1, disposed)
        Assert.Equal(-7, runner.Resolve(cancellation, 0, create false))
        Assert.Equal(1, callbacks)
        Assert.Equal(2, disposed)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``real disposal failure outranks the private unfinished signal``() =
        let budget = WorkerBudget.create 8 1
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        let failure = InvalidOperationException("private cleanup failed")
        let mutable disposed = 0

        Assert.Same(
            failure,
            Assert.Throws<InvalidOperationException>(fun () ->
                runner.Capture(
                    cancellation,
                    0,
                    fun () ->
                        { Advance = (fun _ -> runner.Demand(cancellation, 0, WorkerFlightTest.value (fun () -> 0)))
                          Dispose =
                            (fun () ->
                                disposed <- disposed + 1
                                raise failure) }
                )
                |> ignore)
        )

        Assert.Equal(1, disposed)
        Assert.Equal(42, runner.Resolve(cancellation, 0, WorkerFlightTest.value (fun () -> 42)))
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``root scope overlap and escaped child demands refuse``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)

        Assert.Throws<InvalidOperationException>(fun () ->
            runner.Demand(cancellation, 0, WorkerFlightTest.value (fun () -> 0)) |> ignore)
        |> ignore

        let value =
            runner.Capture(
                cancellation,
                0,
                WorkerFlightTest.value (fun () ->
                    Assert.Throws<InvalidOperationException>(fun () ->
                        runner.Capture(cancellation, 1, WorkerFlightTest.value (fun () -> 1)) |> ignore)
                    |> ignore

                    Assert.Throws<InvalidOperationException>(fun () ->
                        runner.Resolve(cancellation, 1, WorkerFlightTest.value (fun () -> 1)) |> ignore)
                    |> ignore

                    42)
            )

        Assert.Equal(WorkerFlightResult.Complete 42, value)
        use entered = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)

        let capture =
            Task.Run(fun () ->
                runner.Capture(
                    cancellation,
                    2,
                    WorkerFlightTest.value (fun () ->
                        entered.Set()
                        Assert.True(release.Wait timeout)
                        2)
                ))

        try
            Assert.True(entered.Wait timeout)

            Assert.Throws<InvalidOperationException>(fun () ->
                runner.Resolve(cancellation, 3, WorkerFlightTest.value (fun () -> 3)) |> ignore)
            |> ignore
        finally
            release.Set()

        Assert.True(capture.Wait timeout)
        entered.Reset()
        release.Reset()

        let resolve =
            Task.Run(fun () ->
                runner.Resolve(
                    cancellation,
                    4,
                    WorkerFlightTest.value (fun () ->
                        entered.Set()
                        Assert.True(release.Wait timeout)
                        4)
                ))

        try
            Assert.True(entered.Wait timeout)

            Assert.Throws<InvalidOperationException>(fun () ->
                runner.Capture(cancellation, 5, WorkerFlightTest.value (fun () -> 5)) |> ignore)
            |> ignore

            Assert.Throws<InvalidOperationException>(fun () ->
                runner.Resolve(cancellation, 5, WorkerFlightTest.value (fun () -> 5)) |> ignore)
            |> ignore
        finally
            release.Set()

        Assert.True(resolve.Wait timeout)
        use childRelease = new ManualResetEventSlim(false)
        let mutable child = Unchecked.defaultof<Task>

        runner.Capture(
            cancellation,
            6,
            WorkerFlightTest.value (fun () ->
                child <-
                    Task.Run(fun () ->
                        Assert.True(childRelease.Wait timeout)

                        Assert.Throws<InvalidOperationException>(fun () ->
                            runner.Demand(cancellation, 6, WorkerFlightTest.value (fun () -> 6)) |> ignore)
                        |> ignore)

                6)
        )
        |> ignore

        childRelease.Set()
        Assert.True(child.Wait timeout)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``independent captures overlap and retain one completed shared dependency``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use entered = new Barrier(2)
        let mutable shared = 0

        let createShared _ =
            WorkerFlightTest.value
                (fun () ->
                    Interlocked.Increment(&shared) |> ignore
                    42)
                ()

        let values =
            budget.Map(
                2,
                cancellation,
                [| 0; 1 |],
                fun key ->
                    runner.Capture(
                        cancellation,
                        key,
                        fun () ->
                            Assert.True(entered.SignalAndWait timeout)

                            WorkerFlightTest.sequence runner cancellation [| 9 |] createShared Array.head ()
                    )
            )

        Assert.Equal<WorkerFlightResult<int> array>(
            [| WorkerFlightResult.Complete 42; WorkerFlightResult.Complete 42 |],
            values
        )

        Assert.Equal(1, shared)
        Assert.Equal(2, budget.Peak)
        Assert.Equal(0, budget.Active)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``resolved terminal products retain shared reads diagnostics work and first crossings``(jobs: int) =
        let run useCaptures =
            let budget = WorkerBudget.create 8 jobs
            let mutable shared = 0
            let mutable sharedDisposed = 0

            let runner =
                budget.SingleFlight(
                    Comparer<int>.Default,
                    fun keys ->
                        { Value = Error keys
                          Work = []
                          Reads = []
                          Diagnostics = [ "cycle" ] }
                )

            let rec body key =
                let recorder = QueryWorkRecorder()
                let reads = ResizeArray<int>()
                let diagnostics = ResizeArray<string>()
                reads.Add key
                diagnostics.Add("visit-" + string key)
                recorder.Record("mir-work", 100, (if key = 9 then 3L else 1L), 1L, Some(string key))

                let keys =
                    match key with
                    | 9 -> [||]
                    | 0
                    | 2 -> [| 9; 1 |]
                    | 1 -> [| 9; 2; 0 |]
                    | _ -> [| 9 |]

                let values = ResizeArray<Result<int, int list>>()

                { Advance =
                    fun resumed ->
                        match resumed with
                        | Some child ->
                            for charge in child.Work do
                                recorder.Record(
                                    charge.Limit,
                                    charge.Maximum,
                                    charge.Amount,
                                    charge.Calls,
                                    charge.Distinct
                                )

                            reads.AddRange child.Reads
                            diagnostics.AddRange child.Diagnostics
                            values.Add child.Value
                        | None -> ()

                        if values.Count < keys.Length then
                            let child = keys[values.Count]
                            runner.Demand(cancellation, child, fun () -> body child)
                        else
                            let value =
                                match key with
                                | 9 ->
                                    Interlocked.Increment(&shared) |> ignore
                                    Ok 9
                                | 0
                                | 2 -> values[1]
                                | 1 ->
                                    match values[1] with
                                    | Error _ -> values[1]
                                    | Ok _ -> values[2]
                                | _ -> Ok key

                            WorkerFlightStep.Complete
                                { Value = value
                                  Work = recorder.Take()
                                  Reads = List.ofSeq reads
                                  Diagnostics = List.ofSeq diagnostics }
                  Dispose =
                    fun () ->
                        reads.Clear()
                        diagnostics.Clear()
                        recorder.Take() |> ignore

                        if key = 9 then
                            Interlocked.Increment(&sharedDisposed) |> ignore }

            let roots = [| 0; 2 |]

            let products =
                if useCaptures then
                    let attempts =
                        budget.Map(
                            jobs,
                            cancellation,
                            roots,
                            fun key -> runner.Capture(cancellation, key, fun () -> body key)
                        )

                    Array.mapi
                        (fun index attempt -> finish runner roots[index] (fun () -> body roots[index]) attempt)
                        attempts
                else
                    Array.map (fun key -> runner.Resolve(cancellation, key, fun () -> body key)) roots

            Assert.Equal(1, shared)
            Assert.Equal(1, sharedDisposed)
            Assert.Equal(0, budget.Active)
            products

        let expected = run false
        let actual = run true
        Assert.Equal<FlightProduct array>(expected, actual)

        let receipt keys =
            keys
            |> List.map (fun key ->
                { Limit = "mir-work"
                  Maximum = 100
                  Amount = if key = 9 then 3L else 1L
                  Calls = 1L
                  Distinct = Some(string key) })

        Assert.Equal<FlightProduct array>(
            [| { Value = Error [ 1; 2; 1 ]
                 Work = receipt [ 0; 9; 1; 9; 2; 9 ]
                 Reads = [ 0; 9; 1; 9; 2; 9 ]
                 Diagnostics =
                   [ "visit-0"
                     "visit-9"
                     "visit-1"
                     "visit-9"
                     "visit-2"
                     "visit-9"
                     "cycle"
                     "cycle" ] }
               { Value = Error [ 1; 2; 1 ]
                 Work = receipt [ 2; 9 ]
                 Reads = [ 2; 9 ]
                 Diagnostics = [ "visit-2"; "visit-9"; "cycle" ] } |],
            expected
        )

        let replay maximum product =
            let queries = QueryExecutor()
            let published = ResizeArray<Result<int, int list>>()
            let diagnostics = ResizeArray<string>()
            let mutable publicationCount = 0

            let outcome, terminalWork =
                queries.CaptureWork(fun () ->
                    queries.Evaluate<int, int list>(
                        QueryKey.create "cycle-terminal-work",
                        cancellation,
                        (fun () ->
                            queries.ReplayWorkOrRaise(
                                cancellation,
                                product.Work |> List.map (fun charge -> { charge with Maximum = maximum })
                            )

                            published.Add product.Value
                            diagnostics.AddRange product.Diagnostics
                            publicationCount <- publicationCount + 1
                            product.Value),
                        (fun value -> ContentHash.ofString (string value))
                    ))

            outcome,
            queries.Statistics().RequestWork,
            terminalWork,
            List.ofSeq published,
            List.ofSeq diagnostics,
            publicationCount

        // Repeated key9 receipts stay ordered, but the canonical query charges key9 only once.
        let cases =
            [| [ (0, 1L, 1, true)
                 (1, 4L, 2, true)
                 (3, 4L, 2, true)
                 (4, 5L, 3, true)
                 (5, 6L, 5, true)
                 (6, 6L, 6, false)
                 (7, 6L, 6, false) ]
               [ (0, 1L, 1, true)
                 (1, 4L, 2, true)
                 (3, 4L, 2, true)
                 (4, 4L, 2, false)
                 (5, 4L, 2, false)
                 (6, 4L, 2, false)
                 (7, 4L, 2, false) ] |]

        for index in 0..1 do
            for maximum, observed, prefix, isCapacity in cases[index] do
                let serial = replay maximum expected[index]
                let captured = replay maximum actual[index]
                Assert.Equal(serial, captured)

                for outcome, work, terminalWork, published, diagnostics, publicationCount in [ serial; captured ] do
                    let expectedOutcome =
                        if isCapacity then
                            Error(
                                QueryError.Capacity
                                    { Key = "cycle-terminal-work"
                                      Limit = "mir-work"
                                      Maximum = maximum
                                      Observed = observed }
                            )
                        else
                            Error(QueryError.Failed [ 1; 2; 1 ])

                    Assert.Equal<Result<int, QueryError<int list>>>(expectedOutcome, outcome)
                    Assert.Equal<Map<string, int64>>(Map.ofList [ "mir-work", observed ], work)

                    Assert.Equal<WorkCharge list>(
                        expected[index].Work
                        |> List.take prefix
                        |> List.map (fun charge -> { charge with Maximum = maximum }),
                        terminalWork
                    )

                    if isCapacity then
                        Assert.Empty published
                        Assert.Empty diagnostics
                        Assert.Equal(0, publicationCount)
                    else
                        Assert.Equal<Result<int, int list> list>([ expected[index].Value ], published)
                        Assert.Equal<string list>(expected[index].Diagnostics, diagnostics)
                        Assert.Equal(1, publicationCount)

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``canceled owned dependency disposes every private prefix and retries``(canonical: bool) =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use canceled = new CancellationTokenSource()
        let attempts = Array.zeroCreate<int> 3
        let disposals = Array.zeroCreate<int> 3

        let rec body token shouldCancel key =
            attempts[key] <- attempts[key] + 1

            { Advance =
                fun resumed ->
                    if key = 2 then
                        if shouldCancel then
                            canceled.Cancel()

                        WorkerFlightStep.Complete 42
                    else
                        match resumed with
                        | Some value -> WorkerFlightStep.Complete value
                        | None -> runner.Demand(token, key + 1, fun () -> body token shouldCancel (key + 1))
              Dispose = fun () -> disposals[key] <- disposals[key] + 1 }

        Assert.ThrowsAny<OperationCanceledException>(fun () ->
            if canonical then
                runner.Resolve(canceled.Token, 0, fun () -> body canceled.Token true 0)
                |> ignore
            else
                runner.Capture(canceled.Token, 0, fun () -> body canceled.Token true 0)
                |> ignore)
        |> ignore

        Assert.Equal<int array>([| 1; 1; 1 |], attempts)
        Assert.Equal<int array>(attempts, disposals)
        Assert.Equal(0, budget.Active)
        Assert.Equal(42, runner.Resolve(cancellation, 0, fun () -> body cancellation false 0))
        Assert.Equal<int array>([| 2; 2; 2 |], attempts)
        Assert.Equal<int array>(attempts, disposals)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``undrained child refuses publication then releases scope and retries``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use entered = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)
        let mutable child = Unchecked.defaultof<Task<WorkerFlightStep<int, int>>>
        let mutable childFactories = 0

        try
            Assert.Throws<InvalidOperationException>(fun () ->
                runner.Capture(
                    cancellation,
                    0,
                    WorkerFlightTest.value (fun () ->
                        child <-
                            Task.Run(fun () ->
                                let step =
                                    runner.Demand(
                                        cancellation,
                                        1,
                                        fun () ->
                                            childFactories <- childFactories + 1
                                            WorkerFlightTest.value (fun () -> 42) ()
                                    )

                                entered.Set()
                                Assert.True(release.Wait timeout)
                                step)

                        Assert.True(entered.Wait timeout)
                        0)
                )
                |> ignore)
            |> ignore

            Assert.Equal(0, childFactories)
        finally
            release.Set()

        Assert.True(child.Wait timeout)
        Assert.Equal(0, childFactories)

        Assert.Throws<InvalidOperationException>(fun () ->
            runner.Resolve(
                cancellation,
                0,
                fun () ->
                    { Advance = fun _ -> child.Result
                      Dispose = ignore }
            )
            |> ignore)
        |> ignore

        Assert.Equal(
            42,
            runner.Resolve(
                cancellation,
                0,
                WorkerFlightTest.sequence
                    runner
                    cancellation
                    [| 1 |]
                    (fun _ -> WorkerFlightTest.value (fun () -> 42) ())
                    Array.head
            )
        )

        Assert.Equal(0, budget.Active)
