// What this file is:
// QueryWorkRecorder equivalence tests at the executor's existing capture/replay boundary.
// What it does:
// Pins run boundaries, distinct observations and destructive draining of worker-local captures.
// Why and how:
// Explicit charge expectations and the existing executor oracle guard the collector extraction.
namespace Buk.Tests

open System.Threading
open Buk.Base
open Buk.Semantics
open Xunit

[<Trait("Slice", "query"); Trait("Category", "QueryWorkRecorder")>]
type QueryWorkRecorderTests() =
    [<Fact>]
    member _.``unit runs coalesce only across the same limit and maximum and Take drains``() =
        let recorder = QueryWorkRecorder()
        Assert.Empty(recorder.Take())
        recorder.Record("mir-work", 10, 1L, 1L, None)
        recorder.Record("mir-work", 10, 2L, 2L, None)
        recorder.Record("mir-work", 11, 1L, 1L, None)
        recorder.Record("mir-work", 11, 7L, 1L, Some "a")
        recorder.Record("mir-work", 11, 7L, 1L, Some "a")
        recorder.Record("inference-work", 20, 8L, 1L, None)
        recorder.Record("inference-work", 20, 1L, 1L, None)

        let charge limit maximum amount calls distinct : WorkCharge =
            { Limit = limit
              Maximum = maximum
              Amount = amount
              Calls = calls
              Distinct = distinct }

        Assert.Equal<WorkCharge list>(
            [ charge "mir-work" 10 3L 3L None
              charge "mir-work" 11 1L 1L None
              charge "mir-work" 11 7L 1L (Some "a")
              charge "mir-work" 11 7L 1L (Some "a")
              charge "inference-work" 20 8L 1L None
              charge "inference-work" 20 1L 1L None ],
            recorder.Take()
        )

        Assert.Empty(recorder.Take())
        recorder.Record("mir-work", 10, 0L, 0L, None)
        Assert.Empty(recorder.Take())
        recorder.Record("mir-work", 10, 1L, 1L, None)
        Assert.Equal<WorkCharge list>([ charge "mir-work" 10 1L 1L None ], recorder.Take())

    [<Fact>]
    member _.``worker recording equals executor capture and canonical replay including distinct observations``() =
        let recorder = QueryWorkRecorder()
        let queries = QueryExecutor()

        let mutable expected = []

        queries.Evaluate<int, string>(
            QueryKey.create "record-work",
            CancellationToken.None,
            (fun () ->
                let _, charges =
                    queries.CaptureWork(fun () ->
                        for _ in 1..3 do
                            queries.CheckWork(CancellationToken.None, "mir-work", 20)
                            recorder.Record("mir-work", 20, 1L, 1L, None)

                        for _ in 1..2 do
                            queries.ChargeDistinctWork("mir-work", 20, "a", 4L) |> ignore
                            recorder.Record("mir-work", 20, 4L, 1L, Some "a")

                        queries.ChargeWork("inference-work", 20, 2L) |> ignore
                        recorder.Record("inference-work", 20, 2L, 1L, None))

                expected <- charges
                Ok 0),
            (fun _ -> ContentHash.ofString "recorded")
        )
        |> Helpers.get
        |> ignore

        let actual = recorder.Take()
        Assert.Equal<WorkCharge list>(expected, actual)
        let fresh = QueryExecutor()

        fresh.Evaluate<int, string>(
            QueryKey.create "replay-work",
            CancellationToken.None,
            (fun () ->
                Assert.Equal(Ok(), fresh.ReplayWork(CancellationToken.None, actual))
                Ok 0),
            (fun _ -> ContentHash.ofString "replayed")
        )
        |> Helpers.get
        |> ignore

        Assert.Equal<Map<string, int64>>(queries.Statistics().RequestWork, fresh.Statistics().RequestWork)
