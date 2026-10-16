// What this file is:
// WorkerBudget executable contract tests.
// What it does:
// Controls saturation, nested batches, physical waits and failure/cancellation retries.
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

[<Trait("Slice", "workers"); Trait("Category", "WorkerBudget")>]
type WorkerBudgetTests() =
    let timeout = TimeSpan.FromSeconds 20.0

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
            Helpers.dedicated (fun () ->
                SingleFlightLru.obtain table CancellationToken.None (fun wait -> wait ()) key Ok (fun () ->
                    entered.Set()
                    Assert.True(release.Wait timeout)
                    Ok 42))

        let waiter =
            Helpers.dedicated (fun () ->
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

        let cleanup _ =
            canceled.Cancel()
            release.Set()

        Helpers.runGated timeout (fun () -> [ waiter :> Task; owner :> Task ]) cleanup (fun () ->
            Assert.True(waiting.Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 0), timeout))
            canceled.Cancel()
            Assert.True(waiter.Wait timeout)
            Assert.True(waiter.GetAwaiter().GetResult())
            Assert.False(owner.IsCompleted)
            release.Set()
            Assert.True(owner.Wait timeout)
            owner.GetAwaiter().GetResult() |> ignore)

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
            Helpers.dedicated (fun () ->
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
                Helpers.dedicated (fun () ->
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
            Helpers.dedicated (fun () ->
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
            Helpers.dedicated (fun () ->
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

    [<Theory;
      InlineData("await-run");
      InlineData("await-acquire");
      InlineData("await-inline-map");
      InlineData("map-worker-await-run")>]
    member _.``budgeted scopes inside a surrendered wait restore the waiter's permit state``(scenario: string) =
        let budget = WorkerBudget.create 8 2

        let budgetedWork () =
            budget.Run(
                CancellationToken.None,
                fun () ->
                    Assert.True(budget.Active >= 1)
                    7
            )

        let surrenderedWait () =
            budget.Await(
                CancellationToken.None,
                fun () ->
                    match scenario with
                    | "await-acquire" ->
                        use scope = budget.Acquire CancellationToken.None
                        use nested = budget.Acquire CancellationToken.None
                        7
                    | "await-inline-map" ->
                        budget.Map(1, CancellationToken.None, [| 0..3 |], fun _ -> budgetedWork ())
                        |> Array.sum
                    | _ -> budgetedWork ()
            )

        let total =
            budget.Run(
                CancellationToken.None,
                fun () ->
                    match scenario with
                    | "map-worker-await-run" ->
                        budget.Map(2, CancellationToken.None, [| 0..7 |], fun _ -> surrenderedWait ())
                        |> Array.sum
                    | _ ->
                        let value = surrenderedWait ()
                        Assert.Equal(1, budget.Active)
                        value
            )

        Assert.True(total > 0)
        Assert.Equal(0, budget.Active)

        // Full capacity stays reachable: both workers must hold a permit at the same time.
        use both = new Barrier(2)

        let entered =
            Array.init 2 (fun _ ->
                Helpers.dedicated (fun () ->
                    budget.Run(CancellationToken.None, fun () -> both.SignalAndWait(TimeSpan.FromSeconds 5.0))))

        Assert.True(Task.WaitAll(entered |> Array.map (fun task -> task :> Task), timeout))
        Assert.Equal<bool array>([| true; true |], entered |> Array.map (fun task -> task.Result))
        Assert.Equal(0, budget.Active)
