// What this file is:
// WorkerBudget and WorkerSingleFlight executable contract tests.
// What it does:
// Controls saturation, nested batches, wait cycles and failure/cancellation retries.
// Why and how:
// Private budgets and explicit barriers establish real overlap without timing-based assertions.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Compiler
open Xunit

// Private fixture factories construct steps; the production owner alone drives them.
module internal WorkerFlightTest =
    let value action () =
        { Advance = fun _ -> WorkerFlightStep.Complete(action ())
          Dispose = ignore }

    let sequence (runner: WorkerSingleFlight<'K, 'T>) cancellation (keys: 'K array) create finish () =
        let values = ResizeArray<'T>()

        { Advance =
            fun resumed ->
                Option.iter values.Add resumed

                if values.Count < keys.Length then
                    let key = keys[values.Count]
                    runner.Demand(cancellation, key, fun () -> create key)
                else
                    WorkerFlightStep.Complete(finish (values.ToArray()))
          Dispose = ignore }

[<Trait("Slice", "workers"); Trait("Category", "WorkerBudget")>]
type WorkerBudgetTests() =
    let timeout = TimeSpan.FromSeconds 20.0

    let complete =
        function
        | WorkerFlightResult.Complete value -> value
        | WorkerFlightResult.NeedsCanonicalResolution -> invalidOp "expected complete acyclic work"

    let canonical (runner: WorkerSingleFlight<_, _>) cancellation key compute =
        match runner.Capture(cancellation, key, compute) with
        | WorkerFlightResult.Complete value -> value
        | WorkerFlightResult.NeedsCanonicalResolution -> runner.Resolve(cancellation, key, compute)

    [<Theory;
      InlineData("success");
      InlineData("failure");
      InlineData("cancel");
      InlineData("pre-cancel");
      InlineData("acquired-cancel")>]
    member _.``synchronous waits restore nested permits and acquired gates survive cancellation``(scenario: string) =
        let budget = WorkerBudget.create 2 1
        use canceled = new CancellationTokenSource()
        let failure = InvalidOperationException("wait failed")
        let table: SingleFlightLru.Table<int> = SingleFlightLru.create 2
        let key = ContentHash.ofString "acquired-cancel"
        let mutable entered = false

        budget.Run(
            CancellationToken.None,
            fun () ->
                use nested = budget.Acquire CancellationToken.None

                if scenario = "pre-cancel" then
                    canceled.Cancel()

                let wait () =
                    entered <- true
                    Assert.Equal(0, budget.Active)

                    match scenario with
                    | "failure" -> raise failure
                    | "cancel" ->
                        canceled.Cancel()
                        canceled.Token.ThrowIfCancellationRequested()
                        0
                    | _ -> 42

                try
                    match scenario with
                    | "failure" ->
                        Assert.Same(
                            failure,
                            Assert.Throws<InvalidOperationException>(fun () ->
                                budget.Await(canceled.Token, wait) |> ignore)
                        )
                    | "cancel"
                    | "pre-cancel" ->
                        Assert.ThrowsAny<OperationCanceledException>(fun () ->
                            budget.Await(canceled.Token, wait) |> ignore)
                        |> ignore
                    | "acquired-cancel" ->
                        let obtain token cancelAfterWait =
                            SingleFlightLru.obtain
                                table
                                token
                                (fun acquire ->
                                    budget.Await(
                                        token,
                                        fun () ->
                                            Assert.Equal(0, budget.Active)
                                            acquire ()

                                            if cancelAfterWait then
                                                canceled.Cancel()
                                    ))
                                key
                                Ok
                                (fun () ->
                                    token.ThrowIfCancellationRequested()
                                    Ok 42)

                        Assert.ThrowsAny<OperationCanceledException>(fun () -> obtain canceled.Token true |> ignore)
                        |> ignore

                        Assert.Equal(0, SingleFlightLru.count table)
                        Assert.Equal(Ok 42, obtain CancellationToken.None false)
                        Assert.Equal(1, SingleFlightLru.count table)
                    | _ -> Assert.Equal(42, budget.Await(canceled.Token, wait))
                finally
                    Assert.Equal(1, budget.Active)
        )

        Assert.Equal(scenario <> "pre-cancel" && scenario <> "acquired-cancel", entered)
        Assert.Equal(0, budget.Active)
        Assert.Equal(1, budget.Peak)

    [<Theory; InlineData(1); InlineData(2)>]
    member _.``canceling a physical gate waiter restores its nested permit without retiring the owner``(capacity: int) =
        let budget = WorkerBudget.create 8 capacity
        let table: SingleFlightLru.Table<int> = SingleFlightLru.create 2
        let key = ContentHash.ofString "canceled-gate-waiter"
        use entered = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)
        use waiting = new ManualResetEventSlim(false)
        use canceled = new CancellationTokenSource()

        let owner =
            Task.Run(fun () ->
                SingleFlightLru.obtain table CancellationToken.None (fun wait -> wait ()) key Ok (fun () ->
                    entered.Set()
                    Assert.True(release.Wait timeout)
                    Ok 42))

        let waiter =
            Task.Run(fun () ->
                Assert.True(entered.Wait timeout)

                budget.Run(
                    CancellationToken.None,
                    fun () ->
                        use nested = budget.Acquire CancellationToken.None

                        try
                            SingleFlightLru.obtain
                                table
                                canceled.Token
                                (fun wait ->
                                    budget.Await(
                                        canceled.Token,
                                        fun () ->
                                            waiting.Set()
                                            wait ()
                                    ))
                                key
                                Ok
                                (fun () -> failwith "canceled waiter computed")
                            |> ignore

                            false
                        with :? OperationCanceledException ->
                            Assert.Equal(1, budget.Active)
                            true
                ))

        try
            Assert.True(waiting.Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 0), timeout))
            canceled.Cancel()
            Assert.True(waiter.Wait timeout)
            Assert.True(waiter.GetAwaiter().GetResult())
            Assert.False(owner.IsCompleted)
            release.Set()
            Assert.True(owner.Wait timeout)
        finally
            canceled.Cancel()
            release.Set()
            waiter.GetAwaiter().GetResult() |> ignore
            owner.GetAwaiter().GetResult() |> ignore

        Assert.Equal(Ok 42, owner.GetAwaiter().GetResult())

        Assert.Equal(
            Ok 42,
            budget.Run(
                CancellationToken.None,
                fun () ->
                    SingleFlightLru.obtain
                        table
                        CancellationToken.None
                        (fun wait -> budget.Await(CancellationToken.None, wait))
                        key
                        Ok
                        (fun () -> failwith "retry recomputed")
            )
        )

        Assert.Equal(1, SingleFlightLru.count table)
        Assert.Equal(0, budget.Active)
        Assert.InRange(budget.Peak, 1, capacity)

    [<Theory>]
    [<InlineData(16, 16, null, null, 16)>]
    [<InlineData(16, 1, null, null, 1)>]
    [<InlineData(16, 1, null, "8", 8)>]
    [<InlineData(16, 1, "2", "invalid", 2)>]
    [<InlineData(4, 4, "8", "1", 4)>]
    [<InlineData(16, 1, null, "0", 0)>]
    [<InlineData(16, 1, null, "-1", 0)>]
    [<InlineData(16, 1, null, "2147483648", 0)>]
    [<InlineData(16, 1, null, " 2", 0)>]
    [<InlineData(16, 1, null, "+2", 0)>]
    [<InlineData(16, 1, null, "", 0)>]
    [<InlineData(16, 1, "invalid", "2", 0)>]
    member _.``jobs resolve defaults precedence and positive CPU-clamped boundaries``
        (cpus: int, defaults: int, optionValue: string, environmentValue: string, expected: int)
        =
        let actual =
            WorkerBudget.resolveJobs cpus defaults (Option.ofObj optionValue) (Option.ofObj environmentValue)

        if expected = 0 then
            Assert.True(Result.isError actual)
        else
            Assert.Equal(Ok expected, actual)

    [<Theory; InlineData(0, 1); InlineData(1, 0); InlineData(8, -1)>]
    member _.``nonpositive budget configuration is rejected``(cpus: int, configured: int) =
        Assert.Throws<ArgumentException>(fun () -> WorkerBudget.create cpus configured |> ignore)
        |> ignore

    [<Fact>]
    member _.``nested scopes own one permit and disposal and failures release exactly once``() =
        let budget = WorkerBudget.create 8 1
        use outer = budget.Acquire CancellationToken.None
        use inner = budget.Acquire CancellationToken.None
        Assert.Equal(1, budget.Active)
        inner.Dispose()
        inner.Dispose()
        Assert.Equal(1, budget.Active)
        outer.Dispose()
        Assert.Equal(0, budget.Active)

        Assert.Throws<InvalidOperationException>(fun () ->
            budget.Run(CancellationToken.None, fun () -> invalidOp "injected") |> ignore)
        |> ignore

        Assert.Equal(0, budget.Active)
        Assert.Equal(42, budget.Run(CancellationToken.None, fun () -> 42))
        Assert.Equal(1, budget.Peak)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``ordered batches saturate their width and nested batches cannot multiply it``(jobs: int) =
        let budget = WorkerBudget.create 8 jobs
        use entered = new CountdownEvent(jobs)
        use release = new ManualResetEventSlim(false)

        let run =
            Task.Run(fun () ->
                budget.Map(
                    jobs,
                    CancellationToken.None,
                    [| 0 .. jobs - 1 |],
                    fun index ->
                        entered.Signal() |> ignore
                        Assert.True(release.Wait timeout)
                        budget.Map(jobs, CancellationToken.None, [| index; index + 1 |], fun value -> value + 10)
                ))

        try
            Assert.True(entered.Wait timeout)
            Assert.Equal(jobs, budget.Active)
        finally
            release.Set()

        Assert.True(run.Wait timeout)
        Assert.Equal<int array array>([| for index in 0 .. jobs - 1 -> [| index + 10; index + 11 |] |], run.Result)
        Assert.Equal(jobs, budget.Peak)
        Assert.Equal(0, budget.Active)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``overlapping root scopes and their batches share one physical ceiling``(jobs: int) =
        let budget = WorkerBudget.create 8 2
        use entered = new CountdownEvent(2)
        use release = new ManualResetEventSlim(false)

        let requests =
            Array.init 2 (fun request ->
                Task.Run(fun () ->
                    budget.Run(
                        CancellationToken.None,
                        fun () ->
                            entered.Signal() |> ignore
                            Assert.True(release.Wait timeout)

                            budget.Map(
                                jobs,
                                CancellationToken.None,
                                [| 0..7 |],
                                fun index ->
                                    Assert.InRange(budget.Active, 1, budget.Capacity)
                                    request * 10 + index
                            )
                    )))

        try
            Assert.True(entered.Wait timeout)
            Assert.Equal(2, budget.Active)
        finally
            release.Set()

        for request in 0..1 do
            Assert.True(requests[request].Wait timeout)
            Assert.Equal<int array>([| for index in 0..7 -> request * 10 + index |], requests[request].Result)

        Assert.Equal(2, budget.Peak)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``empty batch does no work and failures select canonical input order``() =
        let budget = WorkerBudget.create 8 2

        let empty =
            budget.Map(2, CancellationToken.None, [||], fun (_: int) -> invalidOp "empty")

        Assert.Empty empty

        let error =
            Assert.Throws<InvalidOperationException>(fun () ->
                budget.Map(
                    2,
                    CancellationToken.None,
                    [| 0..7 |],
                    fun index ->
                        if index = 0 || index = 2 then
                            invalidOp (string index)

                        index
                )
                |> ignore)

        Assert.Equal("0", error.Message)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``queued acquisition cancellation never enters work or leaks a permit``() =
        let budget = WorkerBudget.create 8 1
        use held = budget.Acquire CancellationToken.None
        use cancellation = new CancellationTokenSource()
        use entered = new ManualResetEventSlim(false)
        let mutable calls = 0

        let waiting =
            Task.Run(fun () ->
                entered.Set()
                budget.Run(cancellation.Token, fun () -> Interlocked.Increment(&calls)))

        Assert.True(entered.Wait timeout)
        cancellation.Cancel()

        Assert.ThrowsAny<OperationCanceledException>(fun () -> waiting.GetAwaiter().GetResult() |> ignore)
        |> ignore

        Assert.Equal(0, calls)
        Assert.Equal(1, budget.Active)
        held.Dispose()
        Assert.Equal(0, budget.Active)
        Assert.Equal(42, budget.Run(CancellationToken.None, fun () -> 42))

    [<Fact>]
    member _.``canceled batches drain started work and restore their surrounding scope``() =
        let budget = WorkerBudget.create 8 2
        use cancellation = new CancellationTokenSource()
        use entered = new CountdownEvent(2)

        let run =
            Task.Run(fun () ->
                budget.Run(
                    CancellationToken.None,
                    fun () ->
                        try
                            budget.Map(
                                2,
                                cancellation.Token,
                                [| 0..15 |],
                                fun index ->
                                    entered.Signal() |> ignore
                                    Assert.True(cancellation.Token.WaitHandle.WaitOne timeout)
                                    cancellation.Token.ThrowIfCancellationRequested()
                                    index
                            )
                            |> ignore
                        with :? OperationCanceledException ->
                            Assert.Equal(1, budget.Active)
                ))

        Assert.True(entered.Wait timeout)
        cancellation.Cancel()
        Assert.True(run.Wait timeout)
        Assert.Equal(0, budget.Active)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``single-flight executes demands inline and shares one computed result``(jobs: int) =
        let budget = WorkerBudget.create 8 jobs
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        let mutable calls = 0

        let results =
            budget.Map(
                jobs,
                CancellationToken.None,
                [| 0..31 |],
                fun _ ->
                    runner.Capture(
                        CancellationToken.None,
                        0,
                        fun () ->
                            Interlocked.Increment(&calls) |> ignore

                            WorkerFlightTest.sequence
                                runner
                                CancellationToken.None
                                [| 1 |]
                                (fun _ -> WorkerFlightTest.value (fun () -> 42) ())
                                Array.head
                                ()
                    )
            )

        Assert.Equal<int array>(Array.create 32 42, Array.map complete results)
        Assert.Equal(1, calls)
        Assert.InRange(budget.Peak, 1, jobs)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``saturated cross-worker cycles return the canonical actual cycle``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, Error)
        use entered = new Barrier(2)

        let rec body key =
            WorkerFlightTest.sequence runner CancellationToken.None [| 1 - key |] body Array.head ()

        let roots = [| 1; 0 |]

        let attempts =
            budget.Map(
                2,
                CancellationToken.None,
                roots,
                fun key ->
                    runner.Capture(
                        CancellationToken.None,
                        key,
                        fun () ->
                            Assert.True(entered.SignalAndWait timeout)
                            body key
                    )
            )

        Assert.All(attempts, fun attempt -> Assert.Equal(WorkerFlightResult.NeedsCanonicalResolution, attempt))

        let results =
            Array.map (fun key -> runner.Resolve(CancellationToken.None, key, fun () -> body key)) roots

        Assert.Equal<Result<int, int list> array>([| Error [ 0; 1; 0 ]; Error [ 0; 1; 0 ] |], results)
        Assert.Equal(0, budget.Active)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``overlapping cycles preserve canonical multi-demand root outcomes``(jobs: int) =
        let budget = WorkerBudget.create 8 jobs
        let runner = budget.SingleFlight(Comparer<int>.Default, Error)
        use entered = new Barrier(2)
        use oneOwned = new ManualResetEventSlim(false)

        let rec body controlled key =
            match key with
            | 0
            | 2 ->
                if controlled && jobs > 1 then
                    Assert.True(entered.SignalAndWait timeout)

                if controlled && jobs > 1 && key = 0 then
                    Assert.True(oneOwned.Wait timeout)
                    Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 1), timeout))

                WorkerFlightTest.sequence runner CancellationToken.None [| 1 |] (body controlled) Array.head ()
            | 1 ->
                oneOwned.Set()

                WorkerFlightTest.sequence
                    runner
                    CancellationToken.None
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
                CancellationToken.None,
                roots,
                fun key -> runner.Capture(CancellationToken.None, key, fun () -> body true key)
            )

        let actual =
            Array.mapi
                (fun index attempt ->
                    match attempt with
                    | WorkerFlightResult.Complete value -> value
                    | WorkerFlightResult.NeedsCanonicalResolution ->
                        runner.Resolve(CancellationToken.None, roots[index], fun () -> body false roots[index]))
                attempts

        Assert.Equal(0, budget.Active)

        for result in actual do
            match result with
            | Error keys -> Assert.Equal<int>([ 1; 2; 1 ], keys)
            | Ok value -> failwithf "overlapping cycle unexpectedly returned %d" value

    [<Fact>]
    member _.``same-worker and child-task cycles retain their real dependency direction``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, Error)

        let inlineCycle: Result<int, int list> =
            let rec body key =
                let next =
                    match key with
                    | 3 -> 1
                    | 1 -> 2
                    | _ -> 3

                WorkerFlightTest.sequence runner CancellationToken.None [| next |] body Array.head ()

            canonical runner CancellationToken.None 3 (fun () -> body 3)

        Assert.Equal(Error [ 1; 2; 3; 1 ], inlineCycle)
        let childRunner = budget.SingleFlight(Comparer<int>.Default, Error)

        let childCycle: Result<int, int list> =
            canonical childRunner CancellationToken.None 0 (fun () ->
                let mutable requests = [||]
                let values = ResizeArray<Result<int, int list>>()

                { Advance =
                    fun resumed ->
                        Option.iter values.Add resumed

                        if requests.Length = 0 then
                            requests <-
                                budget.Map(
                                    2,
                                    CancellationToken.None,
                                    [| 1; 2 |],
                                    fun _ ->
                                        childRunner.Demand(
                                            CancellationToken.None,
                                            0,
                                            WorkerFlightTest.value (fun () -> invalidOp "duplicate")
                                        )
                                )

                        if values.Count < requests.Length then
                            requests[values.Count]
                        else
                            Assert.Equal<Result<int, int list> array>(
                                [| Error [ 0; 0 ]; Error [ 0; 0 ] |],
                                values.ToArray()
                            )

                            WorkerFlightStep.Complete values[0]
                  Dispose = ignore })

        Assert.Equal(Error [ 0; 0 ], childCycle)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``single-flight failures and cancellation permit a fresh retry``() =
        let budget = WorkerBudget.create 8 1
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)

        Assert.Throws<InvalidOperationException>(fun () ->
            runner.Capture(CancellationToken.None, 0, WorkerFlightTest.value (fun () -> invalidOp "first attempt"))
            |> ignore)
        |> ignore

        Assert.Equal(42, canonical runner CancellationToken.None 0 (WorkerFlightTest.value (fun () -> 42)))
        use cancellation = new CancellationTokenSource()

        Assert.ThrowsAny<OperationCanceledException>(fun () ->
            runner.Capture(
                cancellation.Token,
                1,
                WorkerFlightTest.value (fun () ->
                    cancellation.Cancel()
                    0)
            )
            |> ignore)
        |> ignore

        Assert.Equal(43, canonical runner CancellationToken.None 1 (WorkerFlightTest.value (fun () -> 43)))
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``saturated waiters share a thrown failure and the next demand retries``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use entered = new CountdownEvent(2)
        use release = new ManualResetEventSlim(false)
        let failures = Array.zeroCreate<exn> 2
        let mutable calls = 0

        let run =
            Task.Run(fun () ->
                budget.Map(
                    2,
                    CancellationToken.None,
                    [| 0; 1 |],
                    fun index ->
                        entered.Signal() |> ignore

                        try
                            runner.Capture(
                                CancellationToken.None,
                                0,
                                WorkerFlightTest.value (fun () ->
                                    Interlocked.Increment(&calls) |> ignore
                                    Assert.True(release.Wait timeout)
                                    invalidOp "shared failure")
                            )
                            |> complete
                        with error ->
                            failures[index] <- error
                            -1
                ))

        try
            Assert.True(entered.Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 1), timeout))
        finally
            release.Set()

        Assert.True(run.Wait timeout)
        Assert.Equal<int array>([| -1; -1 |], run.Result)
        Assert.Equal(1, calls)
        Assert.Same(failures[0], failures[1])
        Assert.Equal("shared failure", failures[0].Message)
        Assert.Equal(42, canonical runner CancellationToken.None 0 (WorkerFlightTest.value (fun () -> 42)))
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``canceling a single-flight waiter preserves the running owner and its result``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use ownerEntered = new ManualResetEventSlim(false)
        use waiterEntered = new ManualResetEventSlim(false)
        use waiterFinished = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)
        use cancellation = new CancellationTokenSource()
        let mutable calls = 0

        let run =
            Task.Run(fun () ->
                budget.Map(
                    2,
                    CancellationToken.None,
                    [| 0; 1 |],
                    fun index ->
                        if index = 0 then
                            runner.Capture(
                                CancellationToken.None,
                                0,
                                WorkerFlightTest.value (fun () ->
                                    Interlocked.Increment(&calls) |> ignore
                                    ownerEntered.Set()
                                    Assert.True(release.Wait timeout)
                                    42)
                            )
                            |> complete
                        else
                            Assert.True(ownerEntered.Wait timeout)
                            waiterEntered.Set()

                            try
                                runner.Capture(
                                    cancellation.Token,
                                    0,
                                    WorkerFlightTest.value (fun () -> invalidOp "duplicate")
                                )
                                |> complete
                            with :? OperationCanceledException ->
                                waiterFinished.Set()
                                -1
                ))

        try
            Assert.True(waiterEntered.Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 1), timeout))
            cancellation.Cancel()
            Assert.True(waiterFinished.Wait timeout)
        finally
            release.Set()

        Assert.True(run.Wait timeout)
        Assert.Equal<int array>([| 42; -1 |], run.Result)
        Assert.Equal(1, calls)

        Assert.Equal(
            42,
            canonical runner CancellationToken.None 0 (WorkerFlightTest.value (fun () -> invalidOp "cached"))
        )

        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``many single-flight entries do not require a recursive registry traversal``() =
        let budget = WorkerBudget.create 8 1
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)

        for index in 0..11999 do
            Assert.Equal(
                index,
                canonical runner CancellationToken.None index (WorkerFlightTest.value (fun () -> index))
            )

        for index in 11999..-1..0 do
            Assert.Equal(
                index,
                canonical runner CancellationToken.None index (WorkerFlightTest.value (fun () -> invalidOp "cached"))
            )

        Assert.Equal(0, budget.Active)
