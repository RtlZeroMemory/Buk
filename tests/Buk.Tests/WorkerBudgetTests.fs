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
open Xunit

[<Trait("Slice", "workers"); Trait("Category", "WorkerBudget")>]
type WorkerBudgetTests() =
    let timeout = TimeSpan.FromSeconds 20.0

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
                    runner.Demand(
                        CancellationToken.None,
                        0,
                        fun () ->
                            Interlocked.Increment(&calls) |> ignore
                            runner.Demand(CancellationToken.None, 1, fun () -> 42)
                    )
            )

        Assert.Equal<int array>(Array.create 32 42, results)
        Assert.Equal(1, calls)
        Assert.InRange(budget.Peak, 1, jobs)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``saturated cross-worker cycles return the canonical actual cycle``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, Error)
        use entered = new Barrier(2)

        let results: Result<int, int list> array =
            budget.Map(
                2,
                CancellationToken.None,
                [| 1; 0 |],
                fun key ->
                    runner.Demand(
                        CancellationToken.None,
                        key,
                        fun () ->
                            Assert.True(entered.SignalAndWait timeout)
                            runner.Demand(CancellationToken.None, 1 - key, fun () -> invalidOp "duplicate compute")
                    )
            )

        Assert.Equal<Result<int, int list> array>([| Error [ 0; 1; 0 ]; Error [ 0; 1; 0 ] |], results)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``same-worker and child-task cycles retain their real dependency direction``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, Error)

        let inlineCycle: Result<int, int list> =
            runner.Demand(
                CancellationToken.None,
                3,
                fun () ->
                    runner.Demand(
                        CancellationToken.None,
                        1,
                        fun () ->
                            runner.Demand(
                                CancellationToken.None,
                                2,
                                fun () -> runner.Demand(CancellationToken.None, 3, fun () -> invalidOp "duplicate")
                            )
                    )
            )

        Assert.Equal(Error [ 1; 2; 3; 1 ], inlineCycle)
        let childRunner = budget.SingleFlight(Comparer<int>.Default, Error)

        let childCycle: Result<int, int list> =
            childRunner.Demand(
                CancellationToken.None,
                0,
                fun () ->
                    let values =
                        budget.Map(
                            2,
                            CancellationToken.None,
                            [| 1; 2 |],
                            fun _ -> childRunner.Demand(CancellationToken.None, 0, fun () -> invalidOp "duplicate")
                        )

                    Assert.Equal<Result<int, int list> array>([| Error [ 0; 0 ]; Error [ 0; 0 ] |], values)
                    values[0]
            )

        Assert.Equal(Error [ 0; 0 ], childCycle)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``single-flight failures and cancellation permit a fresh retry``() =
        let budget = WorkerBudget.create 8 1
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)

        Assert.Throws<InvalidOperationException>(fun () ->
            runner.Demand(CancellationToken.None, 0, fun () -> invalidOp "first attempt")
            |> ignore)
        |> ignore

        Assert.Equal(42, runner.Demand(CancellationToken.None, 0, fun () -> 42))
        use cancellation = new CancellationTokenSource()

        Assert.ThrowsAny<OperationCanceledException>(fun () ->
            runner.Demand(
                cancellation.Token,
                1,
                fun () ->
                    cancellation.Cancel()
                    0
            )
            |> ignore)
        |> ignore

        Assert.Equal(43, runner.Demand(CancellationToken.None, 1, fun () -> 43))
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
                            runner.Demand(
                                CancellationToken.None,
                                0,
                                fun () ->
                                    Interlocked.Increment(&calls) |> ignore
                                    Assert.True(release.Wait timeout)
                                    invalidOp "shared failure"
                            )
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
        Assert.Equal(42, runner.Demand(CancellationToken.None, 0, fun () -> 42))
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
                            runner.Demand(
                                CancellationToken.None,
                                0,
                                fun () ->
                                    Interlocked.Increment(&calls) |> ignore
                                    ownerEntered.Set()
                                    Assert.True(release.Wait timeout)
                                    42
                            )
                        else
                            Assert.True(ownerEntered.Wait timeout)
                            waiterEntered.Set()

                            try
                                runner.Demand(cancellation.Token, 0, fun () -> invalidOp "duplicate")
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
        Assert.Equal(42, runner.Demand(CancellationToken.None, 0, fun () -> invalidOp "cached"))
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``many single-flight entries do not require a recursive registry traversal``() =
        let budget = WorkerBudget.create 8 1
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)

        for index in 0..11999 do
            Assert.Equal(index, runner.Demand(CancellationToken.None, index, fun () -> index))

        for index in 11999..-1..0 do
            Assert.Equal(index, runner.Demand(CancellationToken.None, index, fun () -> invalidOp "cached"))

        Assert.Equal(0, budget.Active)
