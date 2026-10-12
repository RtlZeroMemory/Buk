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

                        let rec body key : Result<int, int list> =
                            let demand key =
                                runner.Demand(cancellation, key, fun () -> body key)

                            match key with
                            | 0
                            | 2 -> demand (if depth = 0 then 1 else 3)
                            | 1 ->
                                let first = demand dependencies[0]
                                let second = demand dependencies[1]

                                match first with
                                | Error _ -> first
                                | Ok _ -> second
                            | key when key >= 3 && key < 3 + depth ->
                                demand (if key + 1 = 3 + depth then 1 else key + 1)
                            | _ -> Ok key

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

            let rec body controlled key : Result<int, int list> =
                let demand key =
                    runner.Demand(cancellation, key, fun () -> body controlled key)

                match key with
                | 0
                | 2 ->
                    if controlled then
                        Assert.True(entered.SignalAndWait timeout)

                        if key <> firstOwner then
                            Assert.True(oneOwned.Wait timeout)
                            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 1), timeout))

                    demand 1
                | 1 ->
                    oneOwned.Set()
                    let first = demand 2
                    let second = demand 0

                    match first with
                    | Error _ -> first
                    | Ok _ -> second
                | _ -> Ok key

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
            use owned =
                { new IDisposable with
                    member _.Dispose() = disposed <- disposed + 1 }

            if swallow then
                try
                    runner.Demand(cancellation, 7, fun () -> invalidOp "duplicate")
                with _ ->
                    42
            else
                runner.Demand(cancellation, 7, fun () -> invalidOp "duplicate")

        Assert.Equal(WorkerFlightResult.NeedsCanonicalResolution, runner.Capture(cancellation, 7, factory true))
        Assert.Equal(0, callbacks)
        Assert.Equal(1, disposed)
        Assert.Equal(-7, runner.Resolve(cancellation, 7, factory false))
        Assert.Equal(1, callbacks)
        Assert.Equal(2, disposed)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``root scope overlap and escaped child demands refuse``() =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)

        Assert.Throws<InvalidOperationException>(fun () -> runner.Demand(cancellation, 0, fun () -> 0) |> ignore)
        |> ignore

        let value =
            runner.Capture(
                cancellation,
                0,
                fun () ->
                    Assert.Throws<InvalidOperationException>(fun () ->
                        runner.Capture(cancellation, 1, fun () -> 1) |> ignore)
                    |> ignore

                    Assert.Throws<InvalidOperationException>(fun () ->
                        runner.Resolve(cancellation, 1, fun () -> 1) |> ignore)
                    |> ignore

                    42
            )

        Assert.Equal(WorkerFlightResult.Complete 42, value)
        use entered = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)

        let capture =
            Task.Run(fun () ->
                runner.Capture(
                    cancellation,
                    2,
                    fun () ->
                        entered.Set()
                        Assert.True(release.Wait timeout)
                        2
                ))

        try
            Assert.True(entered.Wait timeout)

            Assert.Throws<InvalidOperationException>(fun () -> runner.Resolve(cancellation, 3, fun () -> 3) |> ignore)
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
                    fun () ->
                        entered.Set()
                        Assert.True(release.Wait timeout)
                        4
                ))

        try
            Assert.True(entered.Wait timeout)

            Assert.Throws<InvalidOperationException>(fun () -> runner.Capture(cancellation, 5, fun () -> 5) |> ignore)
            |> ignore

            Assert.Throws<InvalidOperationException>(fun () -> runner.Resolve(cancellation, 5, fun () -> 5) |> ignore)
            |> ignore
        finally
            release.Set()

        Assert.True(resolve.Wait timeout)
        use childRelease = new ManualResetEventSlim(false)
        let mutable child = Unchecked.defaultof<Task>

        runner.Capture(
            cancellation,
            6,
            fun () ->
                child <-
                    Task.Run(fun () ->
                        Assert.True(childRelease.Wait timeout)

                        Assert.Throws<InvalidOperationException>(fun () ->
                            runner.Demand(cancellation, 6, fun () -> 6) |> ignore)
                        |> ignore)

                6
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

                            runner.Demand(
                                cancellation,
                                9,
                                fun () ->
                                    Interlocked.Increment(&shared) |> ignore
                                    42
                            )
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

                let consume key =
                    let child = runner.Demand(cancellation, key, fun () -> body key)

                    for charge in child.Work do
                        recorder.Record(charge.Limit, charge.Maximum, charge.Amount, charge.Calls, charge.Distinct)

                    reads.AddRange child.Reads
                    diagnostics.AddRange child.Diagnostics
                    child.Value

                let value =
                    if key = 9 then
                        Interlocked.Increment(&shared) |> ignore
                        Ok 9
                    else
                        consume 9 |> ignore

                        match key with
                        | 0
                        | 2 -> consume 1
                        | 1 ->
                            let first = consume 2
                            let second = consume 0

                            match first with
                            | Error _ -> first
                            | Ok _ -> second
                        | _ -> Ok key

                { Value = value
                  Work = recorder.Take()
                  Reads = List.ofSeq reads
                  Diagnostics = List.ofSeq diagnostics }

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
            Assert.Equal(0, budget.Active)
            products

        let expected = run false
        let actual = run true
        Assert.Equal<FlightProduct array>(expected, actual)

        let replay maximum product =
            let queries = QueryExecutor()

            let outcome =
                queries.Evaluate<int, int list>(
                    QueryKey.create "cycle-terminal-work",
                    cancellation,
                    (fun () ->
                        queries.ReplayWorkOrRaise(
                            cancellation,
                            product.Work |> List.map (fun charge -> { charge with Maximum = maximum })
                        )

                        product.Value),
                    (fun value -> ContentHash.ofString (string value))
                )

            outcome, queries.Statistics().RequestWork

        let total = expected[0].Work |> List.sumBy _.Amount |> int

        for maximum in [ total - 1; total; total + 1 ] do
            for index in 0..1 do
                Assert.Equal(replay maximum expected[index], replay maximum actual[index])

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``canceled owned dependency disposes every private prefix and retries``(canonical: bool) =
        let budget = WorkerBudget.create 8 2
        let runner = budget.SingleFlight(Comparer<int>.Default, fun _ -> -1)
        use canceled = new CancellationTokenSource()
        let attempts = Array.zeroCreate<int> 3
        let disposals = Array.zeroCreate<int> 3

        let rec body token shouldCancel key =
            attempts[key] <- attempts[key] + 1

            use owned =
                { new IDisposable with
                    member _.Dispose() = disposals[key] <- disposals[key] + 1 }

            if key = 2 then
                if shouldCancel then
                    canceled.Cancel()

                42
            else
                runner.Demand(token, key + 1, fun () -> body token shouldCancel (key + 1))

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
        let mutable child = Unchecked.defaultof<Task<exn>>

        try
            Assert.Throws<InvalidOperationException>(fun () ->
                runner.Capture(
                    cancellation,
                    0,
                    fun () ->
                        child <-
                            Task.Run(fun () ->
                                try
                                    runner.Demand(
                                        cancellation,
                                        1,
                                        fun () ->
                                            entered.Set()
                                            Assert.True(release.Wait timeout)
                                            42
                                    )
                                    |> ignore

                                    invalidOp "escaped child published"
                                with error ->
                                    error)

                        Assert.True(entered.Wait timeout)
                        0
                )
                |> ignore)
            |> ignore

            Assert.Throws<InvalidOperationException>(fun () -> runner.Resolve(cancellation, 0, fun () -> 0) |> ignore)
            |> ignore
        finally
            release.Set()

        Assert.True(child.Wait timeout)
        Assert.IsType<InvalidOperationException>(child.Result) |> ignore
        Assert.Equal("a demand escaped its root scope", child.Result.Message)
        Assert.Equal(42, runner.Resolve(cancellation, 0, fun () -> runner.Demand(cancellation, 1, fun () -> 42)))
        Assert.Equal(0, budget.Active)
