namespace Buk.Tests

open System
open System.IO
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

// Lowering through the MirLowered(function) family on a given executor (PERF-IDENTITY-001 T4.8):
// one request, inside a query that declares the transient scope, as the driver's phases are.
module internal QueryLowering =
    /// Fresh HIR reuse fixtures observe source owners through the production binder.
    /// The empty retained binder is released before MIR and never warms another request.
    let bound source =
        let binder = QueryExecutor(retained = true)
        binder.BeginRequest()
        let context = Helpers.semanticContext ()

        let reuse: BodyReuseInputs =
            { Queries = binder
              Cancellation = CancellationToken.None
              Package = "query-lowering-tests"
              Environment = "fresh-observed-hir" }

        try
            Assert.Empty(binder.Records())
            Assert.Equal(0L, binder.Statistics().CacheHits)

            Helpers.parse source
            |> Binding.bindPackageModuleObserving (fun _ _ -> ()) (Some reuse) "" None context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
        finally
            binder.Release()

    /// The SemanticGeneric body and how many bodies this request lowered (the others were reused).
    let lowerOn (queries: QueryExecutor) builtins hir =
        let mutable lowered = 0L
        queries.BeginRequest()

        let work =
            MirWork.ofExecutor queries CancellationToken.None "test" true ignore ignore

        let counted =
            { work with
                Families =
                    { new IMirFamilies with
                        member _.Retained = work.Families.Retained

                        member _.Product<'T>
                            (
                                key: unit -> string,
                                compute: unit -> 'T,
                                fingerprint: 'T -> ContentHash,
                                ?current: 'T -> bool
                            ) =
                            work.Families.Product(key, compute, fingerprint, ?current = current)

                        member _.MarkTransient() = work.Families.MarkTransient()

                        member _.Count name =
                            if name = "functions-lowered" then
                                lowered <- lowered + 1L } }

        let body =
            queries.EvaluateOrRaise(
                QueryKey.create ("LowerMir:test@" + string (Guid.NewGuid())),
                CancellationToken.None,
                (fun () -> Pipeline.lowerWithWork counted builtins hir),
                (fun _ -> ContentHash.ofString (string (Guid.NewGuid()))),
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        body, lowered

[<Trait("Slice", "query")>]
type QueryTests() =
    [<Theory;
      Trait("Category", "Query");
      InlineData(false, 6);
      InlineData(false, 7);
      InlineData(false, 8);
      InlineData(true, 6);
      InlineData(true, 7);
      InlineData(true, 8)>]
    member _.``physical publication refusal keeps ordered work and refuses dependent ancestors``
        (late: bool, maximum: int)
        =
        let queries = QueryExecutor(measure = true, retained = true)
        let mutable current = true
        let runs = Collections.Generic.Dictionary<string, int>()
        let hash = string >> ContentHash.ofString

        let charge count =
            for _ in 1..count do
                queries.CheckWork(CancellationToken.None, "native-pub-work", maximum)

        let compute name count action () =
            runs[name] <-
                (match runs.TryGetValue name with
                 | true, value -> value
                 | _ -> 0)
                + 1

            charge count
            action ()

        let semantic () =
            queries.Evaluate<int, string>(
                QueryKey.create "semantic-sibling",
                CancellationToken.None,
                compute "semantic" 2 (fun () -> Ok 1),
                hash,
                QueryAccounting.Internal
            )

        let child () =
            queries.Evaluate<int, string>(
                QueryKey.create "physical-child",
                CancellationToken.None,
                compute "child" 3 (fun () ->
                    if late then
                        current <- false

                    Ok 42),
                hash,
                QueryAccounting.Internal,
                current = (fun _ -> current),
                publish = (fun () -> late && current)
            )

        let parent () =
            queries.Evaluate<int, string>(
                QueryKey.create "physical-parent",
                CancellationToken.None,
                compute "parent" 1 (fun () ->
                    semantic ()
                    |> Result.bind (fun _ -> child ())
                    |> Result.mapError (fun _ -> "child failed")),
                hash,
                QueryAccounting.Internal
            )

        let grandparent () =
            queries.Evaluate<int, string>(
                QueryKey.create "physical-grandparent",
                CancellationToken.None,
                compute "grandparent" 1 (fun () -> parent () |> Result.mapError (fun _ -> "parent failed")),
                hash,
                QueryAccounting.Internal
            )

        let mutable firstReceipt = None

        for round in 1..3 do
            queries.BeginRequest()
            current <- true
            let result, receipt = queries.CaptureWork grandparent
            Assert.Equal(7L, receipt |> List.sumBy _.Amount)
            Assert.Equal(7L, receipt |> List.sumBy _.Calls)

            if maximum = 6 then
                match result with
                | Error(Capacity limit) ->
                    Assert.Equal("native-pub-work", limit.Limit)
                    Assert.Equal(6, limit.Maximum)
                    Assert.Equal(7L, limit.Observed)
                | _ -> failwith "expected the original first work crossing"
            else
                Assert.Equal(Ok 42, result)
                Assert.Equal(7L, queries.RequestWorkTotal "native-pub-work")

                for key in [ "physical-child"; "physical-parent"; "physical-grandparent" ] do
                    Assert.Equal(Recomputed, (queries.Record(QueryKey.create<int> key)).Value.Disposition)

            match firstReceipt with
            | None -> firstReceipt <- Some receipt
            | Some first -> Assert.Equal<WorkCharge list>(first, receipt)

            Assert.Equal(round, runs["child"])
            Assert.Equal(round, runs["parent"])
            Assert.Equal(round, runs["grandparent"])
            Assert.Equal(1, runs["semantic"])

    [<Theory; InlineData("cancel"); InlineData("throw"); InlineData("capacity"); Trait("Category", "Query")>]
    member _.``physical publication cancellation and failure keep terminal work and release retry``(mode: string) =
        let queries = QueryExecutor(measure = true, retained = true)
        use cancellation = new CancellationTokenSource()
        let mutable computations = 0
        let mutable disposals = 0
        let failure = IOException "publication observation failure"

        let run token publish =
            queries.Evaluate<int, string>(
                QueryKey.create "publication-terminal",
                token,
                (fun () ->
                    computations <- computations + 1

                    use owned =
                        { new IDisposable with
                            member _.Dispose() = disposals <- disposals + 1 }

                    queries.CheckWork(token, "publication-terminal-work", 10)
                    Ok 42),
                (string >> ContentHash.ofString),
                QueryAccounting.Internal,
                publish = publish
            )

        let refused () =
            if mode = "cancel" then
                cancellation.Cancel()
                true
            elif mode = "capacity" then
                queries.ChargeWork("publication-terminal-work", 1, 1L) |> ignore
                true
            else
                raise failure

        if mode = "cancel" then
            let result, receipt = queries.CaptureWork(fun () -> run cancellation.Token refused)
            Assert.Equal(Error Cancelled, result)
            Assert.Equal(1L, receipt |> List.sumBy _.Amount)
            Assert.Equal(1L, receipt |> List.sumBy _.Calls)
        elif mode = "capacity" then
            let result, receipt =
                queries.CaptureWork(fun () -> run CancellationToken.None refused)

            match result with
            | Error(Capacity limit) ->
                Assert.Equal("publication-terminal-work", limit.Limit)
                Assert.Equal(1, limit.Maximum)
                Assert.Equal(2L, limit.Observed)
            | _ -> failwith "publication cannot hide a swallowed capacity crossing"

            Assert.Equal(2L, receipt |> List.sumBy _.Amount)
            Assert.Equal(2L, receipt |> List.sumBy _.Calls)
        else
            let observed =
                Record.Exception(fun () -> queries.CaptureWork(fun () -> run cancellation.Token refused) |> ignore)

            Assert.Same(failure, observed)

        Assert.Equal(1, computations)
        Assert.Equal(1, disposals)
        Assert.Equal((if mode = "capacity" then 2L else 1L), queries.RequestWorkTotal "publication-terminal-work")
        queries.BeginRequest()
        Assert.Equal(Ok 42, run CancellationToken.None (fun () -> true))
        Assert.Equal(2, computations)
        Assert.Equal(2, disposals)
        queries.BeginRequest()
        Assert.Equal(Ok 42, run CancellationToken.None (fun () -> true))
        Assert.Equal(2, computations)
        Assert.Equal(2, disposals)
        Assert.Equal(1L, queries.RequestWorkTotal "publication-terminal-work")

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Query")>]
    member _.``stage work owners survive family replay and transient folding``(transient: bool) =
        let hash = string >> ContentHash.ofString

        let create () =
            let queries = QueryExecutor(measure = true, retained = true)

            let child () =
                queries.Evaluate<int, string>(
                    QueryKey.create<int> "child-stage",
                    CancellationToken.None,
                    (fun () ->
                        for _ in 1..3 do
                            queries.CheckWork(CancellationToken.None, "mir-work", 3)

                        if transient then
                            queries.MarkTransient()

                        Ok 42),
                    hash,
                    QueryAccounting.Internal,
                    ownsWork = transient
                )

            let run () =
                queries.Evaluate(
                    QueryKey.create<int> "phase",
                    CancellationToken.None,
                    child,
                    hash,
                    QueryAccounting.Internal,
                    QueryTransience.Scope,
                    ownsWork = true
                )

            let prefix () =
                queries.Evaluate<int, string>(
                    QueryKey.create<int> "prefix",
                    CancellationToken.None,
                    (fun () ->
                        for _ in 1..2 do
                            queries.CheckWork(CancellationToken.None, "mir-work", 3)

                        Ok 0),
                    hash,
                    QueryAccounting.Internal,
                    ownsWork = true
                )
                |> Helpers.get
                |> ignore

            queries, run, prefix

        let retained, warm, prefix = create ()
        Assert.Equal(Ok 42, warm ())
        retained.BeginRequest()
        prefix ()
        let executed = retained.Statistics().ExecutedQueries
        let replayed = warm ()
        Assert.Equal(executed, retained.Statistics().ExecutedQueries)
        let fresh, cold, freshPrefix = create ()
        freshPrefix ()
        let computed = cold ()
        Assert.Equal(computed, replayed)

        match replayed with
        | Error(QueryError.Capacity capacity) ->
            Assert.Equal(
                { Key = (if transient then "child-stage" else "phase")
                  Limit = "mir-work"
                  Maximum = 3
                  Observed = 4L
                  Location = None },
                capacity
            )
        | other -> failwithf "expected first scoped work crossing, got %A" other

        Assert.Equal<Map<string, int64>>(fresh.Statistics().RequestWork, retained.Statistics().RequestWork)
        retained.Release()
        fresh.Release()

    [<Fact; Trait("Category", "Query")>]
    member _.``terminal accounting survives release while every backing and work recipe is dropped``() =
        let queries = QueryExecutor(measure = true, retained = true)
        let key = QueryKey.create<int> "terminal"

        let run () =
            queries.Evaluate<int, string>(
                key,
                CancellationToken.None,
                (fun () ->
                    queries.Count "terminal-count"
                    queries.CheckWork(CancellationToken.None, "mir-work", 1)
                    Ok 42),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                ownsWork = true
            )

        Assert.Equal(Ok 42, run ())
        queries.RetainCurrent()
        queries.BeginRequest()
        queries.ResetStatistics()

        queries.Evaluate<int, string>(
            QueryKey.create<int> "prefix",
            CancellationToken.None,
            (fun () ->
                queries.Count "prefix-count"
                queries.CheckWork(CancellationToken.None, "mir-work", 1)
                Ok 0),
            string >> ContentHash.ofString,
            QueryAccounting.Internal,
            ownsWork = true
        )
        |> Helpers.get
        |> ignore

        match run () with
        | Error(QueryError.Capacity capacity) ->
            Assert.Equal(
                { Key = "terminal"
                  Limit = "mir-work"
                  Maximum = 1
                  Observed = 2L
                  Location = None },
                capacity
            )
        | other -> failwithf "expected terminal work crossing, got %A" other

        let before = queries.Statistics()
        let counters = queries.Counters()
        let phases = queries.PhaseRecords()
        queries.Release(preserveStatistics = true)
        let after = queries.Statistics()
        Assert.Equal(0, after.CacheEntries)
        Assert.Equal(0, after.StaleEntries)
        Assert.Equal(0, after.DirtyEntries)
        Assert.Equal(0, after.DependencyEdges)
        Assert.Equal(0, after.ActiveObservations)
        Assert.Equal(0, after.RetainedBackingGenerations)
        Assert.Empty(queries.Records())
        Assert.Equal<Map<string, int64>>(before.RequestWork, after.RequestWork)
        Assert.Equal(before.LastCapacity, after.LastCapacity)
        Assert.Equal(before.RequestEvaluations, after.RequestEvaluations)
        Assert.Equal<(string * int64) list>(counters, queries.Counters())
        Assert.Equal<PhaseRecord list>(phases, queries.PhaseRecords())
        queries.BeginRequest()
        queries.ResetStatistics()
        Assert.Empty(queries.Statistics().RequestWork)
        Assert.Equal(None, queries.Statistics().LastCapacity)
        Assert.Empty(queries.Counters())
        Assert.Equal(Ok 42, run ())
        Assert.Contains(("terminal-count", 1L), queries.Counters())
        queries.Release()
        Assert.Empty(queries.Statistics().RequestWork)

    [<Fact; Trait("Category", "Query")>]
    member _.``a raised work owner restores the next query's default capacity owner``() =
        let queries = QueryExecutor()

        Assert.Throws<InvalidOperationException>(fun () ->
            queries.Evaluate<int, string>(
                QueryKey.create<int> "raised-owner",
                CancellationToken.None,
                (fun () -> invalidOp "raised-owner"),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                ownsWork = true
            )
            |> ignore)
        |> ignore

        match
            queries.Evaluate<int, string>(
                QueryKey.create<int> "next-owner",
                CancellationToken.None,
                (fun () ->
                    queries.CheckWork(CancellationToken.None, "mir-work", 0)
                    Ok 42),
                string >> ContentHash.ofString
            )
        with
        | Error(QueryError.Capacity capacity) -> Assert.Equal("next-owner", capacity.Key)
        | other -> failwithf "expected next query's crossing, got %A" other

        queries.Release()

    [<Fact; Trait("Category", "Query")>]
    member _.``retention refuses an Internal parent with a Demand child while independent siblings survive``() =
        let queries = QueryExecutor(retained = true)
        let hash = string >> ContentHash.ofString
        let child = QueryKey.create<int> "demand-child"

        let hit () =
            queries.Evaluate<int, string>(child, CancellationToken.None, (fun () -> Ok 42), hash)

        queries.Evaluate(
            QueryKey.create<int> "internal-parent",
            CancellationToken.None,
            hit,
            hash,
            QueryAccounting.Internal
        )
        |> Helpers.get
        |> ignore

        queries.Evaluate<int, string>(
            QueryKey.create<int> "independent",
            CancellationToken.None,
            (fun () -> Ok 7),
            hash,
            QueryAccounting.Internal
        )
        |> Helpers.get
        |> ignore

        queries.RetainCurrent()
        Assert.Equal(1, queries.Statistics().CacheEntries)
        Assert.Equal(0, queries.Statistics().DependencyEdges)
        Assert.Empty(queries.Records() |> List.filter (fun row -> row.Key <> "independent"))
        Assert.Equal(Some 7, queries.TryPeekCompleted(QueryKey.create<int> "independent"))
        queries.Release()

    [<Theory;
      InlineData("valid");
      InlineData("dirty");
      InlineData("missing");
      InlineData("cycle");
      InlineData("no-previous");
      Trait("Category", "Query")>]
    member _.``retention sweeps deep current-first prior backing without recursion and refuses incomplete closures``
        (mode: string)
        =
        let queries = QueryExecutor(retained = true)
        let count = 12000

        let key index =
            QueryKey.create<int> ("retention-node-" + string index)

        let fingerprint (_: int) = ContentHash.ofString "retention-node"

        let hit index =
            queries.Evaluate<int, string>(
                key index,
                CancellationToken.None,
                (fun () -> failwith "unexpected recompute"),
                fingerprint,
                QueryAccounting.Internal
            )

        for index in 0 .. count - 1 do
            queries.Evaluate<int, string>(
                key index,
                CancellationToken.None,
                (fun () ->
                    if index > 0 then
                        hit (index - 1) |> Helpers.get |> ignore

                    Ok index),
                fingerprint,
                QueryAccounting.Internal
            )
            |> Helpers.get
            |> ignore

        queries.RetainCurrent()
        Assert.Equal(count, queries.Statistics().CacheEntries)
        queries.BeginRequest()
        Assert.Equal(count - 1, hit (count - 1) |> Helpers.get)

        match mode with
        | "dirty" -> queries.Invalidate(key 0)
        | "missing"
        | "cycle" ->
            // Hostile graph fixtures exercise fail-closed sweeping after a valid cached hit.
            // No production mutation/mapping API is added for these impossible states.
            let flags = Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance

            let field name =
                typeof<QueryExecutor>.GetField(name, flags).GetValue queries

            let dependencies = field "dependencies" :?> Collections.IDictionary

            let identity index =
                dependencies.Keys
                |> Seq.cast<obj>
                |> Seq.find (fun value ->
                    value.GetType().GetProperty("Name", flags ||| Reflection.BindingFlags.Public).GetValue value
                    :?> string = QueryKey.value (key index))

            if mode = "missing" then
                (field "cache" :?> Collections.IDictionary).Remove(identity 0)
            else
                let children = dependencies[identity 0]

                children.GetType().GetMethod("Add").Invoke(children, [| identity (count - 1) |])
                |> ignore
        | "valid"
        | "no-previous" -> ()
        | _ -> failwith "unknown retention fixture"

        let before = queries.Statistics()
        queries.RetainCurrent(preservePrevious = (mode <> "no-previous"))
        let after = queries.Statistics()
        let expected = if mode = "valid" then count else 0
        Assert.Equal(expected, after.CacheEntries)
        Assert.Equal((if expected = 0 then 0 else count - 1), after.DependencyEdges)
        Assert.Equal(0, after.DirtyEntries)
        Assert.Equal(0, after.StaleEntries)
        Assert.Equal(0, after.ActiveObservations)
        Assert.Equal(before.RequestEvaluations, after.RequestEvaluations)
        Assert.Equal<Map<string, int64>>(before.RequestWork, after.RequestWork)
        Assert.Equal(before.LastCapacity, after.LastCapacity)
        queries.Release()
        Assert.Equal(0, queries.Statistics().CacheEntries)

    [<Theory; InlineData(true); InlineData(false); Trait("Category", "Query")>]
    member _.``retention memoizes diamond closures across current and prior backing``(preserve: bool) =
        let queries = QueryExecutor(retained = true)
        let fingerprint = string >> ContentHash.ofString

        let run name compute =
            queries.Evaluate(
                QueryKey.create<int> name,
                CancellationToken.None,
                compute,
                fingerprint,
                QueryAccounting.Internal
            )

        let hit name =
            run name (fun () -> failwith "unexpected recompute")

        run "leaf" (fun () -> Ok 42) |> Helpers.get |> ignore

        for name in [ "left"; "right" ] do
            run name (fun () -> hit "leaf" |> Result.mapError (fun _ -> "child"))
            |> Helpers.get
            |> ignore

        run "top" (fun () ->
            hit "left" |> Helpers.get |> ignore
            hit "right" |> Result.mapError (fun _ -> "child"))
        |> Helpers.get
        |> ignore

        queries.RetainCurrent()
        Assert.Equal(4, queries.Statistics().CacheEntries)
        queries.BeginRequest()
        // The current set starts at top; the first generation remains only in prior backing.
        Assert.Equal(42, hit "top" |> Helpers.get)
        run "current" (fun () -> Ok 7) |> Helpers.get |> ignore
        queries.RetainCurrent(preservePrevious = preserve)
        Assert.Equal((if preserve then 5 else 1), queries.Statistics().CacheEntries)
        Assert.Equal(Some 7, queries.TryPeekCompleted(QueryKey.create<int> "current"))
        // A cached request's current-only reach is not promoted into the prior generation.
        queries.BeginRequest()
        queries.RetainCurrent(preservePrevious = true)
        Assert.Equal((if preserve then 4 else 1), queries.Statistics().CacheEntries)
        queries.Release()

    [<Fact; Trait("Category", "Query")>]
    member _.``completed query observations neither demand nor revive dirty released or failed values``() =
        let queries = QueryExecutor()
        let key = QueryKey.create<int> "value"
        let parent = QueryKey.create<int> "parent"

        let run () =
            queries.Evaluate(key, CancellationToken.None, (fun () -> Ok 42), string >> ContentHash.ofString)

        Assert.True((queries.TryPeekCompleted key).IsNone)
        Assert.Equal(0L, queries.Statistics().Evaluations)

        queries.Evaluate(parent, CancellationToken.None, run, string >> ContentHash.ofString)
        |> Helpers.get
        |> ignore

        let before = queries.Statistics()
        Assert.Equal(Some 42, queries.TryPeekCompleted key)
        Assert.Equal(Some 42, queries.TryPeekCompleted parent)
        Assert.True((queries.TryPeekCompleted(QueryKey.create<string> "value")).IsNone)
        Assert.Equal(before, queries.Statistics())
        queries.Invalidate key
        Assert.True((queries.TryPeekCompleted key).IsNone)
        Assert.True((queries.TryPeekCompleted parent).IsNone)
        run () |> Helpers.get |> ignore
        queries.Release()
        Assert.True((queries.TryPeekCompleted key).IsNone)
        Assert.True((queries.TryPeekCompleted parent).IsNone)

        queries.Evaluate(key, CancellationToken.None, (fun () -> Error "failed"), string >> ContentHash.ofString)
        |> ignore

        Assert.True((queries.TryPeekCompleted key).IsNone)

    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``fresh candidate binding has identical output and work to a clean session``() =
        let source =
            "module Main; func Leaf(value: i32): i32 { return value + 1; } func Caller(value: i32): i32 { return Leaf(value); } func Stay(value: i32): i32 { return value + 20; } export func Main(): i32 { return Caller(1) + Stay(20); }"

        let root = Helpers.tempSourcePackage source

        let loaded, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let session =
            loaded.Candidate(loaded.Snapshot, QueryExecutor(measure = true, retained = true))

        let edited = source.Replace("value + 1;", "value + 2;")

        let admitted =
            Text.admit
                (Text.fileId (PackageSources.text session.Snapshot.Sources))
                (System.Text.Encoding.UTF8.GetBytes edited)
            |> Helpers.get

        let sources =
            PackageSources.replace
                (PackageSources.primary session.Snapshot.Sources).RelativePath
                admitted
                session.Snapshot.Sources
            |> Helpers.get

        let snapshot =
            { session.Snapshot with
                Sources = sources
                Identity = Text.hash admitted }

        let cold =
            session.Candidate(snapshot, QueryExecutor(measure = true, retained = true))

        Assert.Equal(0, cold.Queries.Statistics().CacheEntries)
        Assert.Equal(0L, cold.Queries.Statistics().CacheHits)
        Assert.Equal(0L, session.Queries.Statistics().ExecutedQueries)
        session.CodegenUnit() |> Helpers.get |> ignore
        let originalBytes = session.ObjectFile() |> Helpers.get |> _.Objects
        let originalDiagnostics = session.Diagnostics() |> Helpers.get
        let originalWork = session.Queries.Statistics().RequestWork
        let originalCounters = session.Queries.Counters()
        let coldReady = cold.Mir() |> Helpers.get
        let coldBytes = cold.ObjectFile() |> Helpers.get |> _.Objects

        let seededReady, seededBytes, seededWork, seededCounters =
            session.WithCandidate(
                snapshot,
                session.Queries.Limits,
                true,
                fun candidate ->
                    let ready = candidate.Mir() |> Helpers.get
                    let bytes = candidate.ObjectFile() |> Helpers.get |> _.Objects
                    ready, bytes, candidate.Queries.Statistics().RequestWork, candidate.Queries.Counters() |> Map.ofList
            )

        Assert.Equal(Pipeline.verifiedFingerprint coldReady, Pipeline.verifiedFingerprint seededReady)
        Assert.Equal<Map<string, int64>>(cold.Queries.Statistics().RequestWork, seededWork)
        Assert.Equal(1L, seededCounters["functions-lowered"])
        let coldCounters = cold.Queries.Counters() |> Map.ofList
        Assert.Equal(4L, coldCounters["functions-lowered"])
        Assert.Equal(coldCounters["bodies-demanded"], coldCounters["bodies-bound"])
        Assert.Equal(0L, coldCounters |> Map.tryFind "bodies-replayed" |> Option.defaultValue 0L)
        Assert.True(seededCounters["functions-verified"] < coldCounters["functions-verified"])
        Assert.Equal(4, (Pipeline.value seededReady).Functions.Length)
        Pipeline.tryAdmitCodegenReadyUnchecked id seededReady |> Helpers.get
        NativeSupport.assertObjects coldBytes seededBytes
        Assert.Equal<Map<string, int64>>(originalWork, session.Queries.Statistics().RequestWork)
        Assert.Equal<(string * int64) list>(originalCounters, session.Queries.Counters())
        NativeSupport.assertObjects originalBytes (session.ObjectFile() |> Helpers.get |> _.Objects)
        Assert.Equal<Diagnostic list>(originalDiagnostics, session.Diagnostics() |> Helpers.get)

        let mirWork = cold.Queries.Statistics().RequestWork["mir-work"] |> int

        for maximum in [ 0; mirWork - 1; mirWork ] do
            let limits =
                { QueryLimits.defaults with
                    MaxMirWork = maximum }

            let fresh =
                PackageCompilation.sessionFromSnapshot
                    LibraryCompilationMemo.shared
                    (BuildRequest.ofProcess ())
                    (QueryExecutor(limits))
                    snapshot
                |> Helpers.get

            let budgetParent = session.Candidate(session.Snapshot, QueryExecutor(limits))
            budgetParent.Mir() |> ignore

            let reused =
                budgetParent.WithCandidate(snapshot, limits, false, fun candidate -> candidate.Mir())

            let fallback =
                session.WithCandidate(snapshot, limits, false, fun candidate -> candidate.Mir())

            let expected = fresh.Mir()

            Assert.Equal(
                expected |> Result.map Pipeline.verifiedFingerprint,
                fallback |> Result.map Pipeline.verifiedFingerprint
            )

            match expected, reused with
            | Ok fresh, Ok reused ->
                Assert.Equal(mirWork, maximum)
                Assert.Equal(Pipeline.verifiedFingerprint fresh, Pipeline.verifiedFingerprint reused)
            | Error(CompilationCapacity fresh), Error(CompilationCapacity reused) ->
                Assert.Equal(maximum + 1 |> int64, fresh.Observed)
                Assert.Equal(fresh, reused)
            | other -> failwithf "candidate budget mismatch: %A" other

            fresh.Queries.Release()
            budgetParent.Queries.Release()

        let rejectedText =
            Text.admit
                (Text.fileId admitted)
                (System.Text.Encoding.UTF8.GetBytes(
                    source.Replace(
                        "return value + 1;",
                        "var bytes: [u8; 1] = [1]; var buffer = bytes.AsMutableSpan(); var child = buffer.Mut(); var again = buffer.Mut(); again.Count(); let count = child.Count(); if count == 1 { return 42; } return 0;"
                    )
                ))
            |> Helpers.get

        let rejectedSources =
            PackageSources.replace (PackageSources.primary snapshot.Sources).RelativePath rejectedText snapshot.Sources
            |> Helpers.get

        let rejectedSnapshot =
            { snapshot with
                Sources = rejectedSources
                Identity = Text.hash rejectedText }

        let rejectedFresh =
            PackageCompilation.sessionFromSnapshot
                LibraryCompilationMemo.shared
                (BuildRequest.ofProcess ())
                (QueryExecutor())
                rejectedSnapshot
            |> Helpers.get

        let freshDiagnostics = rejectedFresh.Diagnostics() |> Helpers.get

        let reusedDiagnostics =
            session.WithCandidate(
                rejectedSnapshot,
                session.Queries.Limits,
                false,
                fun candidate -> candidate.Diagnostics() |> Helpers.get
            )

        Assert.Contains(freshDiagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        Assert.Equal<Diagnostic list>(freshDiagnostics, reusedDiagnostics)

        let repeatedReady =
            session.WithCandidate(
                snapshot,
                session.Queries.Limits,
                true,
                fun candidate -> candidate.Mir() |> Helpers.get
            )

        Assert.Equal(Pipeline.verifiedFingerprint seededReady, Pipeline.verifiedFingerprint repeatedReady)

        NativeSupport.assertObjects originalBytes (session.ObjectFile() |> Helpers.get |> _.Objects)
        Assert.Equal<Diagnostic list>(originalDiagnostics, session.Diagnostics() |> Helpers.get)
        rejectedFresh.Queries.Release()
        cold.Queries.Release()
        session.Queries.Release()

    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``a candidate rejects an unchanged caller whose callee now retains another argument``() =
        // Choose's result borrows only `left`, so Caller may write `b` while `r` lives.
        // Editing only Choose to return `right` makes Caller's unchanged body a SEM202:
        // candidate verification must read Choose's current relations.
        let source =
            "module Main; func Choose(left: Span[u8], right: Span[u8]): Span[u8] { return left; } func Caller(): i32 { let a: [u8; 2] = [1; 2]; var b: [u8; 3] = [3; 3]; let r = Choose(a.AsSpan(), b.AsSpan()); b[0] = 7; if r.Count() == 2 { return 42; } return 0; } export func Main(): i32 { return Caller(); }"

        let root = Helpers.tempSourcePackage source

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let snapshotOf (text: string) =
            let admitted =
                Text.admit
                    (Text.fileId (PackageSources.text session.Snapshot.Sources))
                    (System.Text.Encoding.UTF8.GetBytes text)
                |> Helpers.get

            let sources =
                PackageSources.replace
                    (PackageSources.primary session.Snapshot.Sources).RelativePath
                    admitted
                    session.Snapshot.Sources
                |> Helpers.get

            { session.Snapshot with
                Sources = sources
                Identity = Text.hash admitted }

        session.CodegenUnit() |> Helpers.get |> ignore

        // An unchanged repair candidate is admitted before the callee contract edit.
        session.WithCandidate(
            snapshotOf source,
            session.Queries.Limits,
            true,
            fun candidate -> candidate.Mir() |> Helpers.get |> ignore
        )

        let edited = snapshotOf (source.Replace("{ return left; }", "{ return right; }"))

        let fresh =
            PackageCompilation.sessionFromSnapshot
                LibraryCompilationMemo.shared
                (BuildRequest.ofProcess ())
                (QueryExecutor())
                edited
            |> Helpers.get

        let freshDiagnostics = fresh.Diagnostics() |> Helpers.get

        let reusedDiagnostics =
            session.WithCandidate(
                edited,
                session.Queries.Limits,
                false,
                fun candidate -> candidate.Diagnostics() |> Helpers.get
            )

        Assert.Contains(freshDiagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        Assert.Equal<Diagnostic list>(freshDiagnostics, reusedDiagnostics)
        Assert.Empty(session.Diagnostics() |> Helpers.get)
        fresh.Queries.Release()
        session.Queries.Release()

    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``retained lowering reuses every unchanged body wherever the package's locals moved``() =
        let source =
            "module Main; func Pair(left: i32, right: i32): i32 [pure, noalloc, no_panic, no_trap] { return left; } func Identity[T](value: T, other: i32): T [pure, noalloc, no_panic, no_trap] requires T: Copy { Pair(other, other); return value; } func Buffered(value: i32): i32 [pure, noalloc, no_panic, no_trap] { return Pair(value, Identity[i32](value, value)); } func Later(value: i32): i32 [pure, noalloc, no_panic, no_trap] { return Pair(value, value); } export func Main(): i32 { return Buffered(42); }"

        let bound = QueryLowering.bound source
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let finish generic =
            generic
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get
            |> Pipeline.codegenReady
            |> Helpers.get

        let retained = QueryExecutor(retained = true)
        let originalGeneric, originalLowered = QueryLowering.lowerOn retained builtins hir
        let original = finish originalGeneric
        let repeatedGeneric, repeatedLowered = QueryLowering.lowerOn retained builtins hir

        let total =
            int64 ((Hir.value hir).Bodies.Length + (Hir.value hir).FunctionTemplates.Length)

        Assert.Equal(total, originalLowered)
        Assert.Equal(0L, repeatedLowered)
        Assert.Equal(Pipeline.fingerprint (Pipeline.lower builtins hir), Pipeline.fingerprint repeatedGeneric)
        let raw = MirLowering.lower builtins hir

        Assert.Contains(
            raw.FunctionApplications,
            fun application ->
                let sourceApplication =
                    (Hir.value hir).FunctionApplications
                    |> List.find (fun row -> row.FunctionId = application.FunctionId)

                application.LocalIds.Length > sourceApplication.LocalIds.Length
        )

        let repeated = finish repeatedGeneric
        Assert.Equal((Pipeline.value original).Context, (Pipeline.value repeated).Context)
        Assert.Equal((Pipeline.value original).SourceMapProof, (Pipeline.value repeated).SourceMapProof)
        Assert.Equal(Pipeline.verifiedFingerprint original, Pipeline.verifiedFingerprint repeated)
        Pipeline.tryAdmitCodegenReadyUnchecked id repeated |> Helpers.get

        // The package-wide local frontier moved far ahead, as the binder moves it (R84).
        let moved =
            { Hir.value hir with
                Context =
                    Seq.fold
                        (fun context _ -> SemanticContext.addLocal context |> snd)
                        (Hir.value hir).Context
                        (seq { 1..10000 }) }
            |> Hir.verify builtins
            |> Helpers.get

        let movedFresh = Pipeline.lower builtins moved
        let movedReused, movedLowered = QueryLowering.lowerOn retained builtins moved
        // Locals are numbered per function (PERF-IDENTITY-001 T4.5): a moved package frontier
        // changes no lowered body.
        Assert.Equal(0L, movedLowered)
        Assert.Equal(Pipeline.fingerprint movedFresh, Pipeline.fingerprint movedReused)

        Assert.Equal(
            Pipeline.verifiedFingerprint (finish movedFresh),
            Pipeline.verifiedFingerprint (finish movedReused)
        )

        let changed =
            source.Replace("return Pair(value, Identity[i32](value, value));", "return value;")
            |> QueryLowering.bound
            |> Hir.lower

        let changedBody = changed.Bodies |> List.find (fun body -> body.Name = "Buffered")

        let fewerTemps =
            { Hir.value hir with
                Bodies =
                    (Hir.value hir).Bodies
                    |> List.map (fun body ->
                        if body.Name = "Buffered" then
                            { body with
                                Statements = changedBody.Statements }
                        else
                            body) }
            |> Hir.verify builtins
            |> Helpers.get

        Assert.Equal(
            ((Hir.value hir).Bodies |> List.find (fun body -> body.Name = "Later")),
            ((Hir.value fewerTemps).Bodies |> List.find (fun body -> body.Name = "Later"))
        )

        let fewerFresh = Pipeline.lower builtins fewerTemps
        let fewerReused, fewerLowered = QueryLowering.lowerOn retained builtins fewerTemps
        // Only the edited body lowers again; the bodies after it keep their numbering (T4.5).
        Assert.Equal(1L, fewerLowered)
        Assert.Equal(Pipeline.fingerprint fewerFresh, Pipeline.fingerprint fewerReused)

        Assert.Equal(
            Pipeline.verifiedFingerprint (finish fewerFresh),
            Pipeline.verifiedFingerprint (finish fewerReused)
        )

        let movedOrigin =
            { Hir.value hir with
                Bodies =
                    (Hir.value hir).Bodies
                    |> List.map (fun body ->
                        if body.Name = "Buffered" then
                            { body with
                                Origin = TextRange.create (body.Origin.Start + 1) (body.Origin.Length - 1) }
                        else
                            body) }
            |> Hir.verify builtins
            |> Helpers.get

        let originFresh = Pipeline.lower builtins movedOrigin

        let originReused, originLowered =
            QueryLowering.lowerOn retained builtins movedOrigin

        Assert.Equal(1L, originLowered)
        Assert.Equal(Pipeline.fingerprint originFresh, Pipeline.fingerprint originReused)
        let originFreshReady = finish originFresh
        let originReusedReady = finish originReused

        Assert.Equal(
            (Pipeline.value originFreshReady).SourceMapProof,
            (Pipeline.value originReusedReady).SourceMapProof
        )

        Assert.Equal<MirFunctionOrigin list>(
            (Pipeline.value originFreshReady).FunctionOrigins,
            (Pipeline.value originReusedReady).FunctionOrigins
        )

    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``a retained lowering misses exactly the bodies a type or header meaning change reaches``() =
        let source =
            "module Main; struct Cell { Value: i32; } func First(value: i32): i32 { return value; } func Stay(value: i32): i32 { return value + 1; } export func Main(): i32 { return Stay(41); }"

        let hirOf source =
            let bound = QueryLowering.bound source
            let builtins = Helpers.builtins bound.Module.Context
            builtins, Hir.lower bound |> Hir.verify builtins |> Helpers.get

        for edited, reusedBodies in
            [ source.Replace("Value: i32", "Value: bool"), 0L
              source.Replace("First(value: i32): i32", "First(value: i64): i64"), 2L
              source.Replace("First(value: i32)", "First(take value: i32)"), 0L
              source.Replace("First(value: i32)", "First(change value: i32)"), 0L ] do
            let retained = QueryExecutor(retained = true)
            let builtins, hir = hirOf source
            QueryLowering.lowerOn retained builtins hir |> ignore
            let builtins, hir = hirOf edited
            let reused, lowered = QueryLowering.lowerOn retained builtins hir

            let total =
                int64 ((Hir.value hir).Bodies.Length + (Hir.value hir).FunctionTemplates.Length)

            Assert.True(
                (total - lowered = reusedBodies),
                $"expected {reusedBodies} reused bodies, got {total - lowered}: {edited}"
            )

            Assert.Equal(Pipeline.fingerprint (Pipeline.lower builtins hir), Pipeline.fingerprint reused)

    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``fingerprint cancellation cannot export newly admitted phase proofs``() =
        let root = Helpers.tempPackage 42

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let hir = session.Hir() |> Helpers.get
        let builtins = Helpers.builtins (Hir.value hir).Context
        let generic = Pipeline.lower builtins hir
        let queries = QueryExecutor()
        use cancellation = new CancellationTokenSource()

        let key =
            QueryKey.create<Result<MirBody<InstantiatedState>, Diagnostic list>> "InstantiateMir:Main"

        let result =
            queries.Evaluate(
                key,
                cancellation.Token,
                (fun () -> Pipeline.instantiate generic |> Result.map Ok),
                (function
                | Ok admitted ->
                    cancellation.Cancel()
                    Pipeline.fingerprint admitted
                | Error _ -> failwith "unexpected source rejection")
            )

        Assert.Equal(Error QueryError.Cancelled, result)
        Assert.True((queries.TryPeekCompleted key).IsNone)

        // A MIR demand the request cancels completes no phase query.
        use requestCancellation = new CancellationTokenSource()

        let cancelled, _ =
            PackageCompilation.createSessionFor
                (BuildRequest.withCancellation requestCancellation.Token (BuildRequest.ofProcess ()))
                (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        cancelled.Hir() |> Helpers.get |> ignore
        requestCancellation.Cancel()
        Assert.Equal(Error CompilationCancelled, cancelled.Mir() |> Result.map ignore)

    [<Fact; Trait("Category", "Query")>]
    member _.``retained MIR source rejection keeps diagnostics and request work``() =
        let source =
            "module Main; func Touch(change buffer: MutableSpan[u8]) { var again = buffer.Mut(); again.Count(); } export func Main(): i32 { var bytes: [u8; 1] = [1]; var buffer = bytes.AsMutableSpan(); var child = buffer.Mut(); Touch(change buffer); let count = child.Count(); if count == 1 { return 42; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let diagnostics = session.Diagnostics() |> Helpers.get
        Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        let executed = session.Queries.Statistics().ExecutedQueries
        let work = session.Queries.Statistics().RequestWork
        session.Queries.BeginRequest()
        Assert.Equal<Diagnostic list>(diagnostics, session.Diagnostics() |> Helpers.get)
        Assert.Equal(executed, session.Queries.Statistics().ExecutedQueries)
        Assert.Equal<Map<string, int64>>(work, session.Queries.Statistics().RequestWork)

        Assert.Equal(
            Hit,
            (session.Queries.Records()
             |> List.find (fun record -> record.Key.StartsWith "Diagnostics:entry@"))
                .Disposition
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``fingerprint demands and work retain their order in query receipts``() =
        let queries = QueryExecutor()
        let mutable computations = 0
        let mutable fingerprints = 0

        let charge limit count =
            for _ in 1..count do
                queries.CheckWork(CancellationToken.None, limit, 100)

        let run name (compute: unit -> Result<int, string>) fingerprint =
            queries.Evaluate(QueryKey.create<int> name, CancellationToken.None, compute, fingerprint)

        let leaf () =
            run
                "leaf"
                (fun () ->
                    computations <- computations + 1
                    charge "mir-work" 4
                    Ok 7)
                (string >> ContentHash.ofString)

        let child () =
            run
                "child"
                (fun () ->
                    computations <- computations + 1
                    charge "mir-work" 3
                    Ok 7)
                (fun value ->
                    fingerprints <- fingerprints + 1
                    charge "fingerprint-work" 2
                    leaf () |> Helpers.get |> ignore
                    ContentHash.ofString (string value))

        let parent () =
            run
                "parent"
                (fun () ->
                    charge "mir-work" 1

                    child ()
                    |> Result.mapError string
                    |> Result.map (fun value ->
                        charge "mir-work" 1
                        value))
                (string >> ContentHash.ofString)

        let first, receipt = queries.CaptureWork parent
        Assert.Equal(Ok 7, first)

        let unitRun limit calls =
            { Limit = limit
              Maximum = 100
              Amount = calls
              Calls = calls
              Distinct = None }

        Assert.Equal<WorkCharge list>(
            [ unitRun "mir-work" 4L; unitRun "fingerprint-work" 2L; unitRun "mir-work" 5L ],
            receipt
        )

        queries.BeginRequest()
        leaf () |> Helpers.get |> ignore
        let repeated, repeatedReceipt = queries.CaptureWork parent
        Assert.Equal(first, repeated)
        Assert.Equal<WorkCharge list>(receipt, repeatedReceipt)
        Assert.Equal(9L, queries.Statistics().RequestWork["mir-work"])
        Assert.Equal(2L, queries.Statistics().RequestWork["fingerprint-work"])
        Assert.Equal(2, computations)
        Assert.Equal(1, fingerprints)

    [<Theory; Trait("Category", "Query")>]
    [<InlineData(false); InlineData(true)>]
    member _.``one sibling cutoff cannot restore a parent with changed or unretained dependencies``(unretained: bool) =
        let queries = QueryExecutor()
        let mutable changed = false
        let mutable parentRuns = 0

        let run name (compute: unit -> Result<int, string>) =
            queries.Evaluate(QueryKey.create<int> name, CancellationToken.None, compute, string >> ContentHash.ofString)

        let child () =
            run "changing-child" (fun () ->
                if changed && unretained then
                    run "unavailable" (fun () -> Error "temporary failure") |> ignore
                    Ok 7
                else
                    Ok(if changed then 9 else 7))

        let sibling () =
            run "unchanged-sibling" (fun () -> Ok 0)

        let parent () =
            run "parent" (fun () ->
                parentRuns <- parentRuns + 1

                child ()
                |> Result.bind (fun value -> sibling () |> Result.map ((+) value))
                |> Result.mapError string)

        Assert.Equal(Ok 7, parent ())
        changed <- true
        queries.Invalidate(QueryKey.create<int> "changing-child")
        queries.BeginRequest()
        Assert.Equal(Ok(if unretained then 7 else 9), child ())
        queries.Invalidate(QueryKey.create<int> "unchanged-sibling")
        sibling () |> Helpers.get |> ignore
        Assert.Equal(Ok(if unretained then 7 else 9), parent ())
        Assert.Equal(2, parentRuns)

    [<Fact; Trait("Category", "Query")>]
    member _.``retained queries charge shared children once and capture complete receipts``() =
        let queries = QueryExecutor()
        let mutable childRuns = 0

        let run name (compute: unit -> Result<int, string>) =
            queries.Evaluate(QueryKey.create<int> name, CancellationToken.None, compute, string >> ContentHash.ofString)

        let charge count =
            for _ in 1..count do
                queries.CheckWork(CancellationToken.None, "mir-work", 100)

        let child () =
            run "shared-child" (fun () ->
                childRuns <- childRuns + 1
                charge 3
                Ok 7)

        let parent () =
            run "parent" (fun () ->
                charge 1

                child ()
                |> Result.mapError string
                |> Result.map (fun value ->
                    charge 2
                    value))

        let other () =
            run "other-parent" (fun () ->
                charge 4
                child () |> Result.mapError string)

        child () |> Helpers.get |> ignore
        queries.BeginRequest()
        child () |> Helpers.get |> ignore
        let first, receipt = queries.CaptureWork parent
        Assert.Equal(Ok 7, first)
        Assert.Equal(6L, queries.Statistics().RequestWork["mir-work"])
        Assert.Equal(6L, receipt |> List.sumBy _.Amount)
        other () |> Helpers.get |> ignore
        child () |> Helpers.get |> ignore
        Assert.Equal(10L, queries.Statistics().RequestWork["mir-work"])

        queries.BeginRequest()
        let retained, retainedReceipt = queries.CaptureWork parent
        Assert.Equal(first, retained)
        Assert.Equal<WorkCharge list>(receipt, retainedReceipt)
        other () |> Helpers.get |> ignore
        child () |> Helpers.get |> ignore
        Assert.Equal(10L, queries.Statistics().RequestWork["mir-work"])
        Assert.Equal(1, childRuns)

    [<Fact; Trait("Category", "Query")>]
    member _.``work recipes follow current child and newly recomputed parent cutoffs``() =
        let queries = QueryExecutor()

        let run name (compute: unit -> Result<int, string>) =
            queries.Evaluate(QueryKey.create<int> name, CancellationToken.None, compute, string >> ContentHash.ofString)

        let charge count =
            for _ in 1..count do
                queries.CheckWork(CancellationToken.None, "mir-work", 100)

        let mutable childCost = 3

        let child () =
            run "child" (fun () ->
                charge childCost
                Ok 7)

        let parent () =
            run "parent" (fun () ->
                charge 2
                child () |> Result.mapError string)

        parent () |> Helpers.get |> ignore
        childCost <- 8
        queries.Invalidate(QueryKey.create<int> "child")
        queries.BeginRequest()
        child () |> Helpers.get |> ignore
        parent () |> Helpers.get |> ignore
        Assert.Equal(Hit, (queries.Record(QueryKey.create<int> "parent")).Value.Disposition)
        Assert.Equal(10L, queries.Statistics().RequestWork["mir-work"])
        queries.BeginRequest()
        parent () |> Helpers.get |> ignore
        Assert.Equal(10L, queries.Statistics().RequestWork["mir-work"])

        let mutable selectRight = 0
        let switch () = run "switch" (fun () -> Ok selectRight)

        let selected () =
            run "selected" (fun () ->
                charge 2

                switch ()
                |> Result.bind (fun side ->
                    run (if side = 0 then "left" else "right") (fun () ->
                        charge (if side = 0 then 1 else 9)
                        Ok 7))
                |> Result.mapError string)

        queries.BeginRequest()
        selected () |> Helpers.get |> ignore
        Assert.Equal(3L, queries.Statistics().RequestWork["mir-work"])
        selectRight <- 1
        queries.Invalidate(QueryKey.create<int> "switch")
        queries.BeginRequest()
        selected () |> Helpers.get |> ignore
        Assert.Equal(Cutoff, (queries.Record(QueryKey.create<int> "selected")).Value.Disposition)
        queries.BeginRequest()
        selected () |> Helpers.get |> ignore
        Assert.Equal(11L, queries.Statistics().RequestWork["mir-work"])

    [<Theory; Trait("Category", "Query")>]
    [<InlineData(false); InlineData(true)>]
    member _.``handled outer failures leave all observing successes unretained``(throws: bool) =
        let queries = QueryExecutor()
        let mutable available = false

        let run name (compute: unit -> Result<int, string>) =
            queries.Evaluate(QueryKey.create<int> name, CancellationToken.None, compute, string >> ContentHash.ofString)

        let child () =
            run "unstable" (fun () ->
                if available then Ok 42
                elif throws then invalidOp "temporary failure"
                else Error "temporary failure")

        let parent () =
            run "handling-parent" (fun () ->
                try
                    child () |> Result.defaultValue 7 |> Ok
                with :? InvalidOperationException ->
                    Ok 7)

        let grandparent () =
            run "grandparent" (fun () -> parent () |> Result.mapError string)

        Assert.Equal(Ok 7, grandparent ())
        Assert.Equal(0, queries.Statistics().CacheEntries)
        available <- true
        Assert.Equal(Ok 42, child ())
        Assert.Equal(Ok 42, grandparent ())
        Assert.Equal(3, queries.Statistics().CacheEntries)

    [<Fact; Trait("Category", "Query")>]
    member _.``retained work keeps nested capacity owner cancellation and retry``() =
        let create () =
            let queries = QueryExecutor()

            let run token name (compute: unit -> Result<int, string>) =
                queries.Evaluate(QueryKey.create<int> name, token, compute, string >> ContentHash.ofString)

            let charge token count =
                for _ in 1..count do
                    queries.CheckWork(token, "mir-work", 6)

            let parent token =
                run token "parent" (fun () ->
                    charge token 1

                    run token "child" (fun () ->
                        charge token 3
                        Ok 7)
                    |> Result.mapError string
                    |> Result.map (fun value ->
                        charge token 2
                        value))

            let prefix () =
                run CancellationToken.None "prefix" (fun () ->
                    charge CancellationToken.None 4
                    Ok 0)

            queries, parent, prefix

        let retained, warm, prefix = create ()
        warm CancellationToken.None |> Helpers.get |> ignore
        retained.BeginRequest()
        prefix () |> Helpers.get |> ignore
        let crossing = warm CancellationToken.None
        let fresh, cold, coldPrefix = create ()
        coldPrefix () |> Helpers.get |> ignore
        Assert.Equal(cold CancellationToken.None, crossing)

        match crossing with
        | Error(QueryError.Capacity capacity) ->
            Assert.Equal("child", capacity.Key)
            Assert.Equal(7L, capacity.Observed)
        | other -> failwithf "expected nested replay capacity, got %A" other

        Assert.Equal(CapacityRun, (retained.Record(QueryKey.create<int> "parent")).Value.Disposition)
        Assert.Equal<Map<string, int64>>(fresh.Statistics().RequestWork, retained.Statistics().RequestWork)
        retained.BeginRequest()
        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()
        Assert.Equal(Error QueryError.Cancelled, warm cancelled.Token)
        Assert.Empty(retained.Statistics().RequestWork)
        Assert.Equal(Ok 7, warm CancellationToken.None)
        Assert.Equal(6L, retained.Statistics().RequestWork["mir-work"])

    [<Theory; Trait("Category", "Query")>]
    [<InlineData("ownedarray", false, false)>]
    [<InlineData("ownedarray", false, true)>]
    [<InlineData("scalar", false, false)>]
    [<InlineData("scalar", false, true)>]
    [<InlineData("recursive-scalar", false, false)>]
    [<InlineData("recursive-scalar", false, true)>]
    member _.``completed diagnostics agree with source free Box package build``
        (name: string, rejected: bool, composite: bool)
        =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let fixture =
            Path.Combine(repository, "tests", "borrow-matrix", "g10r2", "source-free-" + name)

        let source = File.ReadAllText(Path.Combine(fixture, "main.buk"))
        let root = Helpers.tempSourcePackage source

        if composite then
            File.WriteAllText(
                Path.Combine(root, "src", "0-extra.buk"),
                "module Extra; func Value(): i32 { return 41; }\n"
            )

        let manifest = Path.Combine(root, "buk.toml")
        let library = Path.Combine(root, "library")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        File.Copy(Path.Combine(fixture, "lib.buk"), Path.Combine(library, "src", "lib.buk"))

        let dependencies packageRoot =
            [ "Std.Kernel"; "Std.Memory" ]
            |> List.map (fun package ->
                let path =
                    Path.GetRelativePath(packageRoot, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{package.Replace('.', '_')} = {{ path = \"{path}\" }}\n")
            |> String.concat ""

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"Query.BoxLib\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\n"
            + dependencies library
        )

        File.AppendAllText(manifest, "\n[dependencies]\n" + dependencies root + "boxlib = { path = \"library\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let result = Service.build manifest (Path.Combine(root, "out"))

        let built =
            match result with
            | Error(UserDiagnostics diagnostics) ->
                Assert.True(rejected)
                let diagnostic = Assert.Single diagnostics
                Assert.Equal("SEM150", diagnostic.Id)
                let sources = Service.rootDiagnosticSource manifest
                let file = Diagnostics.lookup sources diagnostic.FileId.Value |> Option.get
                Assert.Equal((5, 117), Text.lineAndColumn diagnostic.Range.Value.Start file.Content)

                diagnostics
                |> List.map (fun value -> value.Id, value.Range.Value.Start, value.Range.Value.Length)
            | Ok artifact ->
                Assert.False(rejected)
                Assert.Equal(42, Helpers.run artifact.ExecutablePath)
                []
            | Error failure -> failwithf "source free Box build failed: %A" failure

        let report = Service.semanticReport "check" manifest |> Helpers.get

        if rejected then
            Assert.Equal(Some "src/main.buk", (Assert.Single report.Diagnostics).File)

        let facts =
            report.Diagnostics
            |> List.map (fun value -> value.Id, value.Range.Value.Start, value.Range.Value.Length)

        Assert.Equal<(string * int * int) list>(built, facts)

    [<Fact; Trait("Category", "Query")>]
    member _.``completed diagnostics retain source first errors and MIR work limits``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")

        let limits =
            { QueryLimits.defaults with
                MaxMirWork = 0 }

        match Service.entryTypecheckRequest manifest CancellationToken.None limits with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("mir-work", capacity.Limit)
            Assert.Equal(1L, capacity.Observed)
            Assert.Contains("InstantiateMir", capacity.Key)
        | other -> failwithf "expected diagnostic MIR capacity, got %A" other

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; export func Main(): i32 { return absent; }"
        )

        let diagnostics =
            Service.entryTypecheckRequest manifest CancellationToken.None limits
            |> Helpers.get

        Assert.Equal("SEM015", (Assert.Single diagnostics).Id)

    [<Fact; Trait("Category", "Query")>]
    member _.``type reachability admits roots before graph construction``() =
        let mutable rootsRead = 0
        let mutable childrenRead = false

        let roots =
            seq {
                for index in 0..10000 do
                    rootsRead <- rootsRead + 1
                    yield index
            }

        let queries = QueryExecutor()

        let result =
            queries.Evaluate(
                QueryKey.create "type-reachability",
                CancellationToken.None,
                (fun () ->
                    SemanticTypeGraph.typesReachingWithWork
                        (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", 3))
                        roots
                        (fun _ ->
                            childrenRead <- true
                            Seq.empty)
                        Seq.empty
                    |> Ok),
                sprintf "%A" >> ContentHash.ofString
            )

        match result with
        | Error(QueryError.Capacity capacity) -> Assert.Equal(4L, capacity.Observed)
        | other -> failwithf "expected type graph admission capacity, got %A" other

        Assert.Equal(4, rootsRead)
        Assert.False(childrenRead)
        Assert.Equal(0, queries.Statistics().CacheEntries)

        let children =
            function
            | 1 -> [ 2; 2 ]
            | 2 -> [ 1 ]
            | _ -> []

        let mutable work = 0

        let reached =
            SemanticTypeGraph.typesReachingWithWork (fun () -> work <- work + 1) [ 1; 2; 3; 3 ] children [ 2; 2; 9 ]

        Assert.Equal<Set<int>>(Set.ofList [ 1; 2 ], reached)
        Assert.Equal<Set<int>>(SemanticTypeGraph.typesReaching [ 1; 2; 3; 3 ] children [ 2; 2; 9 ], reached)
        Assert.True(work > 4)

    [<Fact; Trait("Category", "Query")>]
    member _.``MIR materialization capacity interrupts the existing codegen request``() =
        let source =
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Echo(value: StringView): StringView { let copied = value; return copied; } export func Main(): i32 { return Identity[i32](42); }"

        let root = Helpers.tempSourcePackage source

        let manifest = Path.Combine(root, "buk.toml")

        Service.codegenUnitRequest manifest CancellationToken.None QueryLimits.defaults
        |> Helpers.get
        |> ignore

        match
            Service.codegenUnitRequest
                manifest
                CancellationToken.None
                { QueryLimits.defaults with
                    MaxMirWork = 0 }
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("mir-work", capacity.Limit)
            Assert.Equal(1L, capacity.Observed)
            // Since BORROW-PRECISION-CLOSEOUT-001 the relation inference that lowering
            // runs for the exported Echo charges the same mir-work budget, so the
            // request stops at that lowering (MirGeneric), before materialization; the
            // materialization stop itself is the sibling test's (InstantiateMir).
            Assert.Contains("MirGeneric", capacity.Key)
        | other -> failwithf "expected materialization capacity, got %A" other

        Service.semanticExplanation "borrow" manifest |> Helpers.get |> ignore

        match
            Service.semanticExplanationRequest
                "borrow"
                manifest
                CancellationToken.None
                { QueryLimits.defaults with
                    MaxMirWork = 0 }
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("mir-work", capacity.Limit)
            // The borrow explanation's semantic request first computes the package interface,
            // which lowers Echo, whose relation inference charges mir-work
            // (BORROW-PRECISION-CLOSEOUT-001), so it stops there (the deleted text route
            // started at MirGeneric; EXPLAIN-BORROW-QUERY-001).
            Assert.StartsWith("PackageInterface:", capacity.Key)
        | other -> failwithf "expected lowering capacity, got %A" other

        // Without an export whose lowering infers relations, lowering charges no mir-work,
        // so the first charge, and the stop, is the explanation's own SemanticGeneric
        // verification (EXPLAIN-BORROW-QUERY-001: the build's producer, inside the explanation).
        let plain =
            Path.Combine(
                Helpers.tempSourcePackage
                    "module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Identity[i32](42); }",
                "buk.toml"
            )

        Service.semanticExplanation "borrow" plain |> Helpers.get |> ignore

        match
            Service.semanticExplanationRequest
                "borrow"
                plain
                CancellationToken.None
                { QueryLimits.defaults with
                    MaxMirWork = 0 }
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("mir-work", capacity.Limit)
            Assert.StartsWith("SemanticExplanation:borrow", capacity.Key)
        | other -> failwithf "expected borrow explanation capacity, got %A" other

        let queries = QueryExecutor()
        let key = QueryKey.create<int> "materialization-abort"
        let mutable continued = false

        let result =
            queries.Evaluate(
                key,
                CancellationToken.None,
                (fun () ->
                    queries.CheckWork(CancellationToken.None, "mir-work", 0)
                    continued <- true
                    Ok 42),
                string >> ContentHash.ofString
            )

        match result with
        | Error(QueryError.Capacity _) -> ()
        | other -> failwithf "expected typed work abort, got %A" other

        Assert.False(continued)
        Assert.Equal(0, queries.Statistics().CacheEntries)
        Assert.Equal(CapacityRun, (queries.Record key).Value.Disposition)

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Buk.Mir.Pipeline.lower builtins

        let instantiate maximum =
            let measured = QueryExecutor()
            let key = QueryKey.create "instantiate-measured"

            let result =
                measured.Evaluate(
                    key,
                    CancellationToken.None,
                    (fun () ->
                        Buk.Mir.Pipeline.instantiateWithWork
                            Production
                            (MirWork.unmetered
                                (fun () -> measured.CheckWork(CancellationToken.None, "mir-work", maximum))
                                ignore)
                            generic),
                    Buk.Mir.Pipeline.fingerprint
                )

            result, measured

        let successful, measured = instantiate QueryLimits.defaults.MaxMirWork
        let expected = successful |> Helpers.get |> Buk.Mir.Pipeline.fingerprint
        let work = measured.Statistics().RequestWork["mir-work"] |> int
        Assert.True(work > 1)

        let specialized =
            successful |> Helpers.get |> Buk.Mir.Pipeline.specialize |> Helpers.get

        let primitive = specialized |> Buk.Mir.Pipeline.primitive |> Helpers.get

        for stage in
            [ (fun check ->
                  successful
                  |> Helpers.get
                  |> Buk.Mir.Pipeline.specializeWithWork Production (MirWork.unmetered check check)
                  |> Result.map Buk.Mir.Pipeline.fingerprint)
              (fun check ->
                  Buk.Mir.Pipeline.primitiveWithWork Production (MirWork.unmetered check check) specialized
                  |> Result.map Buk.Mir.Pipeline.fingerprint)
              (fun check ->
                  Buk.Mir.Pipeline.codegenReadyWithWork Production (MirWork.unmetered check check) primitive
                  |> Result.map Buk.Mir.Pipeline.verifiedFingerprint) ] do
            let stageQueries = QueryExecutor()

            let result =
                stageQueries.Evaluate(
                    QueryKey.create "later-mir-stage",
                    CancellationToken.None,
                    (fun () -> stage (fun () -> stageQueries.CheckWork(CancellationToken.None, "mir-work", 0))),
                    sprintf "%A" >> ContentHash.ofString
                )

            match result with
            | Error(QueryError.Capacity capacity) -> Assert.Equal(1L, capacity.Observed)
            | other -> failwithf "expected later MIR stage capacity, got %A" other

            Assert.Equal(0, stageQueries.Statistics().CacheEntries)

            let mutable stageWork = 0
            let expectedStage = stage (fun () -> stageWork <- stageWork + 1) |> Helpers.get
            Assert.True(stageWork > 2)
            Assert.Equal(expectedStage, stage ignore |> Helpers.get)

            for maximum in [ stageWork; stageWork - 1 ] do
                let bounded = QueryExecutor()

                let result =
                    bounded.Evaluate(
                        QueryKey.create "later-mir-measured",
                        CancellationToken.None,
                        (fun () -> stage (fun () -> bounded.CheckWork(CancellationToken.None, "mir-work", maximum))),
                        id
                    )

                if maximum = stageWork then
                    Assert.Equal(expectedStage, result |> Helpers.get)
                else
                    match result with
                    | Error(QueryError.Capacity capacity) -> Assert.Equal(int64 stageWork, capacity.Observed)
                    | other -> failwithf "expected interior stage capacity, got %A" other

                    Assert.Equal(0, bounded.Statistics().CacheEntries)

            use cancelledStage = new CancellationTokenSource()
            let cancellableStage = QueryExecutor()
            let mutable visits = 0
            let midpoint = stageWork / 2

            let result =
                cancellableStage.Evaluate(
                    QueryKey.create "later-mir-cancel",
                    cancelledStage.Token,
                    (fun () ->
                        stage (fun () ->
                            visits <- visits + 1

                            if visits = midpoint then
                                cancelledStage.Cancel()

                            cancellableStage.CheckWork(cancelledStage.Token, "mir-work", stageWork))),
                    id
                )

            match result with
            | Error QueryError.Cancelled -> ()
            | other -> failwithf "expected interior stage cancellation, got %A" other

            Assert.Equal(midpoint, visits)
            Assert.Equal(0, cancellableStage.Statistics().CacheEntries)

        let ready =
            successful
            |> Helpers.get
            |> Buk.Mir.Pipeline.specialize
            |> Result.bind Buk.Mir.Pipeline.primitive
            |> Result.bind Buk.Mir.Pipeline.codegenReady
            |> Helpers.get
            |> Buk.Mir.Pipeline.value

        let definitions =
            ready.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let arrays =
            ready.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let function' =
            ready.Functions
            |> List.find (fun function' -> function'.ResultType = builtins.StringView)

        let infer check =
            Buk.Mir.Pipeline.inferWithWork check builtins definitions arrays (fun _ -> None) false function'

        let mutable inferenceWork = 0
        let inferred = infer (fun () -> inferenceWork <- inferenceWork + 1)
        Assert.True(inferenceWork > 2)
        Assert.True(inferred |> Option.exists (not << List.isEmpty))

        Assert.Equal(inferred, Buk.Mir.Pipeline.infer builtins definitions arrays (fun _ -> None) false function')

        for maximum in [ inferenceWork; inferenceWork - 1 ] do
            let inferenceQueries = QueryExecutor()

            let result =
                inferenceQueries.Evaluate(
                    QueryKey.create "infer-work",
                    CancellationToken.None,
                    (fun () ->
                        Ok(infer (fun () -> inferenceQueries.CheckWork(CancellationToken.None, "mir-work", maximum)))),
                    sprintf "%A" >> ContentHash.ofString
                )

            if maximum = inferenceWork then
                Assert.Equal(inferred, result |> Helpers.get)
            else
                match result with
                | Error(QueryError.Capacity capacity) -> Assert.Equal(int64 inferenceWork, capacity.Observed)
                | other -> failwithf "expected inference capacity, got %A" other

                Assert.Equal(0, inferenceQueries.Statistics().CacheEntries)

        use inferenceCancelled = new CancellationTokenSource()
        let inferenceCancellationQueries = QueryExecutor()
        let mutable inferenceChecks = 0
        let cancellationPoint = inferenceWork / 2

        let cancelledInference =
            inferenceCancellationQueries.Evaluate(
                QueryKey.create "infer-cancel",
                inferenceCancelled.Token,
                (fun () ->
                    Ok(
                        infer (fun () ->
                            inferenceChecks <- inferenceChecks + 1

                            if inferenceChecks = cancellationPoint then
                                inferenceCancelled.Cancel()

                            inferenceCancellationQueries.CheckWork(
                                inferenceCancelled.Token,
                                "mir-work",
                                inferenceWork
                            ))
                    )),
                sprintf "%A" >> ContentHash.ofString
            )

        match cancelledInference with
        | Error QueryError.Cancelled -> ()
        | other -> failwithf "expected inference cancellation, got %A" other

        Assert.Equal(cancellationPoint, inferenceChecks)
        Assert.Equal(0, inferenceCancellationQueries.Statistics().CacheEntries)

        let exact, _ = instantiate work
        Assert.Equal(expected, exact |> Helpers.get |> Buk.Mir.Pipeline.fingerprint)
        let refused, exhausted = instantiate (work - 1)

        match refused with
        | Error(QueryError.Capacity capacity) -> Assert.Equal(int64 work, capacity.Observed)
        | other -> failwithf "expected one-less materialization capacity, got %A" other

        Assert.Equal(0, exhausted.Statistics().CacheEntries)

        for explain in
            [ (fun check ->
                  Buk.Mir.Pipeline.semanticGenericRejectionsWithWork
                      Production
                      (Buk.Mir.MirWork.unmetered check check)
                      generic
                  |> ignore)
              (fun check ->
                  Buk.Mir.Pipeline.suspensionConflictsWithWork Production check check generic
                  |> ignore) ] do
            let explanationQueries = QueryExecutor()

            match
                explanationQueries.Evaluate(
                    QueryKey.create<int> "explain-work",
                    CancellationToken.None,
                    (fun () ->
                        explain (fun () -> explanationQueries.CheckWork(CancellationToken.None, "mir-work", 0))
                        Ok 42),
                    string >> ContentHash.ofString
                )
            with
            | Error(QueryError.Capacity _) -> ()
            | other -> failwithf "expected explanation materialization capacity, got %A" other

            Assert.Equal(0, explanationQueries.Statistics().CacheEntries)

        use cancelled = new CancellationTokenSource()
        let cancellable = QueryExecutor()
        let mutable checkpoints = 0

        let checkWork () =
            checkpoints <- checkpoints + 1

            if checkpoints = 2 then
                cancelled.Cancel()

            cancellable.CheckWork(cancelled.Token, "mir-work", 1000)

        match
            cancellable.Evaluate(
                QueryKey.create "instantiate-cancel",
                cancelled.Token,
                (fun () -> Buk.Mir.Pipeline.instantiateWithWork Production (MirWork.unmetered checkWork ignore) generic),
                Buk.Mir.Pipeline.fingerprint
            )
        with
        | Error QueryError.Cancelled -> ()
        | other -> failwithf "expected cancellation during materialization, got %A" other

        Assert.Equal(2, checkpoints)
        Assert.Equal(0, cancellable.Statistics().CacheEntries)

    [<Fact; Trait("Category", "Query")>]
    member _.``native include traversal is bounded across roots before sorting``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        let target = Buk.Project.Target.admittedHost () |> Helpers.get
        Directory.CreateDirectory(Path.Combine(root, "include", "nested")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "empty")) |> ignore
        File.WriteAllText(Path.Combine(root, "include", "nested", "input.h"), "")

        File.AppendAllText(
            manifest,
            $"\n[native.test]\nheaders = []\ninclude_roots = [\"include\", \"empty\"]\ndefines = []\nclang_options = []\ntreaties = []\n[native.test.targets.\"{target.Triple}\"]\norder = []\n"
        )

        let exact =
            { QueryLimits.defaults with
                MaxNativeEntries = 4
                MaxNativeDepth = 2
                MaxTotalNativeBytes = 0 }

        Service.entryTypecheckRequest manifest CancellationToken.None exact
        |> Helpers.get
        |> Assert.Empty

        for policy, limit, observed in
            [ { exact with MaxNativeEntries = 3 }, "native-entries", 4L
              { exact with MaxNativeDepth = 1 }, "native-depth", 2L ] do
            match Service.entryTypecheckRequest manifest CancellationToken.None policy with
            | Error(CompilationCapacity capacity) ->
                Assert.Equal(limit, capacity.Limit)
                Assert.Equal(observed, capacity.Observed)
            | other -> failwithf "expected native traversal capacity, got %A" other

        let snapshot =
            Buk.Project.Loader.load manifest target "release" "test" |> Helpers.get

        Buk.Project.Loader.verifyNativeResourcesWithPolicy CancellationToken.None exact snapshot
        |> Helpers.get

        match
            Buk.Project.Loader.verifyNativeResourcesWithPolicy
                CancellationToken.None
                { exact with MaxNativeEntries = 3 }
                snapshot
        with
        | Error [ { Kind = Buk.Project.ProjectErrorKind.Capacity capacity } ] ->
            Assert.Equal("native-entries", capacity.Limit)
        | other -> failwithf "expected verification capacity, got %A" other

        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()

        match Buk.Project.Loader.verifyNativeResourcesWithPolicy cancelled.Token exact snapshot with
        | Error [ { Kind = Buk.Project.ProjectErrorKind.Cancelled } ] -> ()
        | other -> failwithf "expected verification cancellation, got %A" other

        File.WriteAllText(Path.Combine(root, "include", "nested", "input.h"), "changed")

        match Buk.Project.Loader.verifyNativeResources snapshot with
        | Error [ { Id = "PRJ030" } ] -> ()
        | other -> failwithf "expected changed native identity, got %A" other

    [<Fact; Trait("Category", "Query")>]
    member _.``native input bytes obey file and aggregate request limits``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        let target = Buk.Project.Target.admittedHost () |> Helpers.get
        File.WriteAllBytes(Path.Combine(root, "input.lib"), [| 1uy; 2uy; 3uy; 4uy |])
        File.WriteAllBytes(Path.Combine(root, "input.h"), [| 5uy; 6uy; 7uy |])

        File.AppendAllText(
            manifest,
            $"\n[native.test]\nheaders = [\"input.h\"]\ninclude_roots = []\ndefines = []\nclang_options = []\ntreaties = []\n[native.test.targets.\"{target.Triple}\"]\norder = [{{ input = \"test\" }}]\n[native.test.targets.\"{target.Triple}\".inputs.test]\nkind = \"static-archive\"\npath = \"input.lib\"\n"
        )

        let exact =
            { QueryLimits.defaults with
                MaxNativeBytes = 4
                MaxTotalNativeBytes = 7 }

        Service.entryTypecheckRequest manifest CancellationToken.None exact
        |> Helpers.get
        |> Assert.Empty

        for policy, limit, observed in
            [ { exact with MaxNativeBytes = 3 }, "native-bytes", 4L
              { exact with MaxTotalNativeBytes = 6 }, "total-native-bytes", 7L ] do
            match Service.entryTypecheckRequest manifest CancellationToken.None policy with
            | Error(CompilationCapacity capacity) ->
                Assert.Equal(limit, capacity.Limit)
                Assert.Equal(observed, capacity.Observed)
            | other -> failwithf "expected native capacity, got %A" other

    [<Fact; Trait("Category", "Query")>]
    member _.``cached backing identity survives hits and invalidation but changes with replacement``() =
        let executor = QueryExecutor()
        let key: QueryKey<byte array> = QueryKey.create "body-backing"

        let run () =
            executor.Evaluate(
                key,
                CancellationToken.None,
                (fun () -> Ok [| 42uy |]: Result<byte array, string>),
                ContentHash.ofBytes
            )
            |> Helpers.get

        let first = run ()
        let generation = (executor.Record key).Value.BackingGeneration.Value
        Assert.Same(first, run ())
        Assert.Equal(generation, (executor.Record key).Value.BackingGeneration.Value)
        executor.Invalidate key
        Assert.Equal(1, executor.Statistics().RetainedBackingGenerations)
        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()

        executor.Evaluate(key, cancelled.Token, (fun () -> Ok [||]: Result<byte array, string>), ContentHash.ofBytes)
        |> ignore

        Assert.Equal(generation, (executor.Record key).Value.BackingGeneration.Value)
        let replacement = run ()
        Assert.NotSame(first, replacement)
        Assert.NotEqual(generation, (executor.Record key).Value.BackingGeneration.Value)
        Assert.Equal(Cutoff, (executor.Record key).Value.Disposition)
        Assert.Equal(1, executor.Statistics().RetainedBackingGenerations)
        let replacementGeneration = (executor.Record key).Value.BackingGeneration.Value
        executor.Invalidate key

        for failFingerprint in [ false; true ] do
            Assert.Throws<System.InvalidOperationException>(fun () ->
                executor.Evaluate(
                    key,
                    CancellationToken.None,
                    (fun () ->
                        if failFingerprint then
                            Ok [| 0uy |]
                        else
                            invalidOp "compute": Result<byte array, string>),
                    (fun _ -> invalidOp "fingerprint")
                )
                |> ignore)
            |> ignore

            Assert.Equal(replacementGeneration, (executor.Record key).Value.BackingGeneration.Value)
            Assert.Equal(1, executor.Statistics().RetainedBackingGenerations)

        executor.Release()
        Assert.Equal(0, executor.Statistics().RetainedBackingGenerations)
        Assert.Empty(executor.Records())

    [<Fact; Trait("Category", "Query")>]
    member _.``request release drains active work and disposal prevents admission after callback failure``() =
        use requests = new QueryRequests<int>()
        use ready = new ManualResetEventSlim(false)
        use finish = new ManualResetEventSlim(false)

        let work =
            Helpers.dedicated (fun () ->
                requests.Run(
                    CancellationToken.None,
                    fun token ->
                        use registration = token.Register(fun () -> failwith "callback failure")
                        ready.Set()
                        finish.Wait()
                        42
                )
                : Result<int, QueryError<unit>>)

        try
            Assert.True(ready.Wait(System.TimeSpan.FromSeconds 30.0))
            let error = Assert.Throws<System.AggregateException>(fun () -> requests.Release())
            Assert.Equal("callback failure", (Assert.Single error.InnerExceptions).Message)
            Assert.Equal(1, requests.Statistics().ActiveGenerations)
            Assert.True(requests.Latest.IsNone)
            (requests :> System.IDisposable).Dispose()

            Assert.Equal(
                Error QueryError.Cancelled,
                requests.Run(CancellationToken.None, fun _ -> failwith "disposed owner ran work")
            )
        finally
            finish.Set()

        Assert.Equal(Error QueryError.Cancelled, work.GetAwaiter().GetResult())
        Assert.Equal(0, requests.Statistics().RetainedGenerations)

    [<Theory; Trait("Category", "Query")>]
    [<InlineData(1); InlineData(2)>]
    member _.``latest compiler request suppresses old results and bounds retained generations``(maximum: int) =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")

        use requests =
            new QueryRequests<Result<Diagnostic list, CompilerFailure>>(
                { QueryLimits.defaults with
                    MaxRequestGenerations = maximum }
            )

        use ready = new ManualResetEventSlim(false)
        use finish = new ManualResetEventSlim(false)

        let phases = ResizeArray<string * QueryRequestStatistics>()

        let first =
            Helpers.dedicated (fun () ->
                requests.Run(
                    CancellationToken.None,
                    fun token ->
                        let result = Service.entryTypecheckRequest manifest token QueryLimits.defaults
                        ready.Set()
                        finish.Wait()
                        result
                )
                : Result<Result<Diagnostic list, CompilerFailure>, QueryError<CompilerFailure>>)

        try
            Assert.True(ready.Wait(System.TimeSpan.FromSeconds 30.0))
            Assert.Equal(1, requests.Statistics().ActiveGenerations)

            File.WriteAllText(
                Path.Combine(root, "src", "main.buk"),
                "module Main; export func Main(): i32 { return absent; }"
            )

            let second = Service.entryTypecheckLatest requests manifest CancellationToken.None

            if maximum = 1 then
                match second with
                | Error(CompilationCapacity capacity) -> Assert.Equal("request-generations", capacity.Limit)
                | other -> failwithf "expected generation capacity, got %A" other

                Assert.True(requests.Latest.IsNone)
            else
                Assert.NotEmpty(second |> Helpers.get)
                Assert.Equal(second, requests.Latest.Value)
                Assert.Equal(2, requests.Statistics().RetainedGenerations)

            Assert.Equal(1, requests.Statistics().SupersededGenerations)
            phases.Add("new-request-settled", requests.Statistics())
        finally
            finish.Set()

        Assert.Equal(Error QueryError.Cancelled, first.GetAwaiter().GetResult())
        Assert.Equal(0, requests.Statistics().ActiveGenerations)
        phases.Add("old-request-drained", requests.Statistics())
        requests.Release()
        Assert.Equal(0, requests.Statistics().RetainedGenerations)
        phases.Add("released", requests.Statistics())

        let directory =
            Path.Combine(
                Helpers.repositoryRoot System.AppContext.BaseDirectory,
                ".buk",
                "measurements",
                "core-query-001"
            )

        Directory.CreateDirectory directory |> ignore

        let samples =
            phases
            |> Seq.map (fun (phase, statistics) ->
                {| phase = phase
                   active = statistics.ActiveGenerations
                   superseded = statistics.SupersededGenerations
                   retainedRequestGenerations = statistics.RetainedGenerations |})
            |> Seq.toArray

        File.WriteAllText(
            Path.Combine(directory, $"request-generations-{maximum}.json"),
            System.Text.Json.JsonSerializer.Serialize(
                samples,
                System.Text.Json.JsonSerializerOptions(WriteIndented = true)
            )
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``authority service preserves loader capacity classification``() =
        let root = Helpers.tempPackage 42
        let path = Path.Combine(root, "src", "main.buk")

        do
            use stream = new FileStream(path, FileMode.Open, FileAccess.Write)
            stream.SetLength(int64 QueryLimits.defaults.MaxSourceBytes + 1L)

        match Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [] with
        | Error(CompilationCapacity capacity) -> Assert.Equal("source-bytes", capacity.Limit)
        | other -> failwithf "expected loader capacity before authority grant, got %A" other

    [<Fact; Trait("Category", "Query")>]
    member _.``stage capacity is sticky and compiler syntax limit precedes parsing``() =
        let executor = QueryExecutor()
        let key = QueryKey.create<int> "stage"
        let hash = string >> ContentHash.ofString

        let run () =
            executor.Evaluate(
                key,
                CancellationToken.None,
                (fun () ->
                    executor.CheckCapacity("stage-input", 3, 4L) |> ignore
                    Ok 42),
                hash
            )

        match run () with
        | Error(QueryError.Capacity capacity) -> Assert.Equal("stage-input", capacity.Limit)
        | other -> failwithf "expected stage capacity, got %A" other

        Assert.Equal(0, executor.Statistics().CacheEntries)
        executor.BeginRequest()

        Assert.Equal(
            42,
            executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 42), hash)
            |> Helpers.get
        )

        let source = "module Main; export func Main(): i32 { return 42; }"
        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        let check maximum =
            Service.entryTypecheckRequest
                manifest
                CancellationToken.None
                { QueryLimits.defaults with
                    MaxSyntaxCharacters = maximum }

        match check (source.Length - 1) with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("syntax-characters", capacity.Limit)
            Assert.StartsWith("ParsePackage:", capacity.Key)
            Assert.Equal(int64 source.Length, capacity.Observed)
        | other -> failwithf "expected syntax capacity, got %A" other

        Assert.Empty(check source.Length |> Helpers.get)

        match
            Service.entryTypecheckRequest
                manifest
                CancellationToken.None
                { QueryLimits.defaults with
                    MaxSourceBytes = source.Length - 1 }
        with
        | Error(CompilationCapacity capacity) -> Assert.Equal("source-bytes", capacity.Limit)
        | other -> failwithf "expected caller-visible loader capacity, got %A" other

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source.Replace("return", "retur@"))

        match check (source.Length - 1) with
        | Error(CompilationCapacity capacity) -> Assert.Equal("syntax-characters", capacity.Limit)
        | other -> failwithf "expected capacity before source diagnostics, got %A" other

        Assert.NotEmpty(check source.Length |> Helpers.get)

    [<Fact; Trait("Category", "Query")>]
    member _.``child cutoff preserves a separately invalidated parent``() =
        let executor = QueryExecutor()
        let child = QueryKey.create<int> "child"
        let parent = QueryKey.create<int> "parent"
        let grandparent = QueryKey.create<int> "grandparent"
        let hash = string >> ContentHash.ofString
        let mutable ownInput = 1

        let readChild () =
            executor.Evaluate(child, CancellationToken.None, (fun () -> Ok 40), hash)

        let readParent () =
            executor.Evaluate(
                parent,
                CancellationToken.None,
                (fun () ->
                    readChild ()
                    |> Result.map (fun value -> value + ownInput)
                    |> Result.mapError string),
                hash
            )

        let readGrandparent () =
            executor.Evaluate(
                grandparent,
                CancellationToken.None,
                (fun () -> readParent () |> Result.mapError string),
                hash
            )

        Assert.Equal(41, readGrandparent () |> Helpers.get)
        ownInput <- 2
        executor.Invalidate parent
        executor.Invalidate child
        readChild () |> Helpers.get |> ignore
        Assert.Equal(Cutoff, executor.Record(child).Value.Disposition)
        Assert.Equal(42, readGrandparent () |> Helpers.get)

    [<Fact; Trait("Category", "Query")>]
    member _.``retained dependency traversal is independent of evaluation depth``() =
        let executor =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxDepth = 2 }
            )

        let key index = QueryKey.create<int> (string index)
        let hash = string >> ContentHash.ofString

        let run index compute =
            executor.Evaluate(key index, CancellationToken.None, compute, hash)

        run 0 (fun () -> Ok 42) |> Helpers.get |> ignore

        for index in 1..3000 do
            run index (fun () ->
                run (index - 1) (fun () -> failwith "expected retained dependency")
                |> Result.mapError (fun problem -> sprintf "%A" problem))
            |> Helpers.get
            |> ignore

        executor.Invalidate(key 0)
        Assert.Equal(3001, executor.Statistics().DirtyEntries)
        run 0 (fun () -> Ok 42) |> Helpers.get |> ignore
        Assert.Equal(0, executor.Statistics().DirtyEntries)
        Assert.Equal(Cutoff, executor.Record(key 0).Value.Disposition)
        Assert.Equal(42, run 3000 (fun () -> failwith "expected cutoff reuse") |> Helpers.get)

        Assert.Throws<System.InvalidOperationException>(fun () ->
            run 3001 (fun () ->
                executor.Invalidate(key 0)
                Ok 0)
            |> ignore)
        |> ignore

        Assert.Equal(0, executor.Statistics().ActiveObservations)
        Assert.Equal(0, executor.Statistics().DirtyEntries)

    [<Fact; Trait("Category", "Query")>]
    member _.``unknown invalidations and raised callbacks cannot escape retention limits``() =
        let executor =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxRetainedQueries = 2 }
            )

        let hash = string >> ContentHash.ofString

        for index in 1..10 do
            executor.Invalidate(QueryKey.create<int> (string index))
            executor.BeginRequest()

        Assert.Equal(0, executor.Statistics().DirtyEntries)

        for index in 1..2 do
            let key = QueryKey.create<int> (string index)

            Assert.Throws<System.InvalidOperationException>(fun () ->
                executor.Evaluate(
                    key,
                    CancellationToken.None,
                    (fun () -> if index = 1 then invalidOp "compute" else Ok 1),
                    (fun value -> if index = 2 then invalidOp "fingerprint" else hash value)
                )
                |> ignore)
            |> ignore

            Assert.Equal(0, executor.Statistics().ActiveObservations)
            Assert.Equal(FailedRun, executor.Record(key).Value.Disposition)
            executor.BeginRequest()

        match executor.Evaluate(QueryKey.create<int> "third", CancellationToken.None, (fun () -> Ok 3), hash) with
        | Error(QueryError.Capacity capacity) -> Assert.Equal("retained-queries", capacity.Limit)
        | other -> failwithf "expected retained capacity, got %A" other

        executor.Release()

        Assert.Equal(
            3,
            executor.Evaluate(QueryKey.create<int> "third", CancellationToken.None, (fun () -> Ok 3), hash)
            |> Helpers.get
        )

        use cancellation = new CancellationTokenSource()

        Assert.Equal(
            Error QueryError.Cancelled,
            executor.Evaluate(
                QueryKey.create<int> "cancel",
                cancellation.Token,
                (fun () ->
                    cancellation.Cancel()
                    Error "callback failure"),
                hash
            )
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``stage work accumulates across queries and saturates without publishing excess``() =
        let executor = QueryExecutor()

        let run name amount =
            executor.Evaluate(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () ->
                    executor.ChargeWork("bytes", 10, amount) |> ignore
                    Ok 42),
                string >> ContentHash.ofString
            )

        run "one" 6L |> Helpers.get |> ignore
        run "one" 6L |> Helpers.get |> ignore
        run "two" 4L |> Helpers.get |> ignore
        Assert.Equal(10L, executor.Statistics().RequestWork["bytes"])

        match run "three" System.Int64.MaxValue with
        | Error(QueryError.Capacity capacity) -> Assert.Equal(System.Int64.MaxValue, capacity.Observed)
        | other -> failwithf "expected cumulative capacity, got %A" other

        Assert.Equal(2, executor.Statistics().CacheEntries)
        executor.BeginRequest()
        Assert.Empty(executor.Statistics().RequestWork)
        run "three" 10L |> Helpers.get |> ignore
        executor.Release()
        Assert.Empty(executor.Statistics().RequestWork)

    [<Fact; Trait("Category", "Query")>]
    member _.``query accounting distinguishes execution reuse capacity and released backing``() =
        let limits =
            { QueryLimits.defaults with
                MaxEvaluations = 2
                MaxRetainedQueries = 1 }

        let executor = QueryExecutor(limits)
        let key = QueryKey.create<int> "value"

        let run key =
            executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 42), string >> ContentHash.ofString)

        run key |> Helpers.get |> ignore
        run key |> Helpers.get |> ignore
        Assert.Equal(1L, executor.Statistics().ExecutedQueries)
        Assert.Equal(1L, executor.Statistics().CacheHits)

        match run key with
        | Error(QueryError.Capacity value) -> Assert.Equal("evaluations", value.Limit)
        | other -> failwithf "expected request capacity, got %A" other

        executor.BeginRequest()

        match run (QueryKey.create "other") with
        | Error(QueryError.Capacity value) -> Assert.Equal("retained-queries", value.Limit)
        | other -> failwithf "expected retained capacity, got %A" other

        Assert.Equal(1, executor.Statistics().CacheEntries)
        executor.Release()
        Assert.Equal(0, executor.Statistics().CacheEntries)
        Assert.Equal(0, executor.Statistics().StaleEntries)
        Assert.Equal(0, executor.Statistics().DependencyEdges)
        Assert.Empty(executor.Records())
        run (QueryKey.create "other") |> Helpers.get |> ignore

    [<Fact; Trait("Category", "Query")>]
    member _.``capacity cannot be ignored by a parent and fingerprint cancellation cannot publish``() =
        let executor =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxDepth = 1 }
            )

        let parent = QueryKey.create<int> "parent"
        let hash = string >> ContentHash.ofString

        let compute () =
            executor.Evaluate(QueryKey.create<int> "child", CancellationToken.None, (fun () -> Ok 1), hash)
            |> ignore

            Ok 42

        match executor.Evaluate(parent, CancellationToken.None, compute, hash) with
        | Error(QueryError.Capacity value) -> Assert.Equal("depth", value.Limit)
        | other -> failwithf "expected parent capacity, got %A" other

        Assert.Equal(0, executor.Statistics().CacheEntries)
        Assert.Equal(CapacityRun, executor.Record(parent).Value.Disposition)

        Assert.True(
            executor.Evaluate(parent, CancellationToken.None, (fun () -> Ok 9), hash)
            |> Result.isError
        )

        executor.BeginRequest()

        Assert.Equal(
            9,
            executor.Evaluate(parent, CancellationToken.None, (fun () -> Ok 9), hash)
            |> Helpers.get
        )

        let cancelled = QueryExecutor()
        use cancellation = new CancellationTokenSource()

        let fingerprint value =
            cancellation.Cancel()
            hash value

        Assert.Equal(
            Error QueryError.Cancelled,
            cancelled.Evaluate(parent, cancellation.Token, (fun () -> Ok 42), fingerprint)
        )

        Assert.Equal(0, cancelled.Statistics().CacheEntries)

        cancelled.Evaluate(parent, CancellationToken.None, (fun () -> Ok 9), hash)
        |> Helpers.get
        |> ignore

        Assert.Equal(2L, cancelled.Statistics().ExecutedQueries)

    [<Fact; Trait("Category", "Query")>]
    member _.``compiler check request distinguishes cancellation capacity and source invalidity``() =
        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()

        Assert.Equal(
            Error CompilationCancelled,
            Service.entryTypecheckRequest "unused.toml" cancellation.Token QueryLimits.defaults
        )

        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")

        let check maximum =
            Service.entryTypecheckRequest
                manifest
                CancellationToken.None
                { QueryLimits.defaults with
                    MaxEvaluations = maximum }

        match check 0 with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("evaluations", capacity.Limit)
            Assert.Equal(1L, capacity.Observed)
        | other -> failwithf "expected compiler capacity, got %A" other

        // Decision QC1: the driver's own phase and file queries count toward no query limit, so
        // the request's few demand queries fit a small evaluation budget.
        Assert.Equal(Ok [], check 3)

        Assert.Empty(
            Service.entryTypecheckRequest manifest CancellationToken.None QueryLimits.defaults
            |> Helpers.get
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; export func Main(): i32 { return absent; }"
        )

        Assert.NotEmpty(
            Service.entryTypecheckRequest manifest CancellationToken.None QueryLimits.defaults
            |> Helpers.get
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``compiler query baseline records cold retained and edited snapshots``() =
        let source =
            "module Main; func Private(): i32 { return 1; } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        let sources =
            [ "initial", source
              "no-change-fresh-request", source
              "private-body-edit", source.Replace("return 1;", "return 2;")
              "public-contract-edit", source.Replace("return 42;", "panic;")
              "relation-edit",
              "module Main; export func Lend(values: Span[i32]): Span[i32] { return values.Prefix(1); } export func Main(): i32 { return 42; }" ]

        let observations =
            sources
            |> List.collect (fun (scenario, text) ->
                File.WriteAllText(Path.Combine(root, "src", "main.buk"), text)
                let mutable codegenGenerations = Map.empty

                Service.queryBaseline manifest
                |> Helpers.get
                |> List.map (fun (operation, milliseconds, records, statistics) ->
                    if operation = "released" then
                        Assert.Empty(records)
                        Assert.Equal(0, statistics.RetainedBackingGenerations)
                    else
                        Assert.NotEmpty(records)
                        Assert.True(statistics.RetainedBackingGenerations > 0)

                    if operation = "retained-repeat-codegen" then
                        Assert.True(
                            (codegenGenerations = (records
                                                   |> List.map (fun record -> record.Key, record.BackingGeneration)
                                                   |> Map.ofList))
                        )

                        for name in [ "HirLower:"; "MirGeneric:"; "InstantiateMir:"; "CodegenUnit:" ] do
                            Assert.True(
                                (records
                                 |> List.find (fun record -> record.Key.StartsWith(name, StringComparison.Ordinal)))
                                    .BackingGeneration.IsSome
                            )

                    if operation = "codegen-after-explain" then
                        codegenGenerations <-
                            records
                            |> List.map (fun record -> record.Key, record.BackingGeneration)
                            |> Map.ofList

                    if operation = "retained-repeat-check" then
                        Assert.Contains(
                            records,
                            fun (value: QueryRecord) ->
                                value.Key.StartsWith "Diagnostics:entry@" && value.Disposition = Hit
                        )

                    if operation = "retained-repeat-explain" then
                        Assert.Contains(
                            records,
                            fun (value: QueryRecord) ->
                                value.Key.StartsWith "SemanticExplanation:api@" && value.Disposition = Hit
                        )

                    {| scenario = scenario
                       operation = operation
                       milliseconds = milliseconds
                       observedQueryRecordCount = records.Length
                       observedDependencyEdgeCount = records |> List.sumBy (_.Dependencies >> List.length)
                       cumulativeExecutedQueries = statistics.ExecutedQueries
                       cumulativeCacheHits = statistics.CacheHits
                       requestEvaluations = statistics.RequestEvaluations
                       retainedSuccessfulEntries = statistics.CacheEntries
                       retainedStaleEntries = statistics.StaleEntries
                       retainedBackingGenerations = statistics.RetainedBackingGenerations
                       records =
                        records
                        |> List.map (fun record ->
                            {| key = record.Key
                               dependencies = record.Dependencies
                               disposition = string record.Disposition
                               backingGeneration = record.BackingGeneration |> Option.map string |> Option.toObj
                               why = record.Why |}) |}))

        let directory =
            Path.Combine(
                Helpers.repositoryRoot System.AppContext.BaseDirectory,
                ".buk",
                "measurements",
                "core-query-001"
            )

        Directory.CreateDirectory directory |> ignore

        File.WriteAllText(
            Path.Combine(directory, "baseline.json"),
            System.Text.Json.JsonSerializer.Serialize(
                observations,
                System.Text.Json.JsonSerializerOptions(WriteIndented = true)
            )
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``same display name keeps distinct typed query identities``() =
        let executor = QueryExecutor()
        let number: QueryKey<int> = QueryKey.create "shared"
        let text: QueryKey<string> = QueryKey.create "shared"

        Assert.Equal(
            42,
            executor.Evaluate(number, CancellationToken.None, (fun () -> Ok 42), ContentHash.ofString << string)
            |> Helpers.get
        )

        Assert.Equal(
            "forty-two",
            executor.Evaluate(text, CancellationToken.None, (fun () -> Ok "forty-two"), ContentHash.ofString)
            |> Helpers.get
        )

        Assert.Equal(
            2,
            executor.Records()
            |> List.filter (fun record -> record.Key = "shared")
            |> List.length
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``query records edges hits and cutoff``() =
        let executor = QueryExecutor()
        let parent = QueryKey.create "parent"
        let child = QueryKey.create "child"
        let hash value = ContentHash.ofString (string value)

        let computeParent () =
            executor.Evaluate(child, CancellationToken.None, (fun () -> Ok 7), hash)
            |> Result.mapError string

        Assert.Equal(
            7,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        Assert.Contains("child", executor.Dependencies parent)

        Assert.Equal(
            Hit,
            (executor.Evaluate(parent, CancellationToken.None, computeParent, hash) |> ignore
             executor.Record parent)
                .Value.Disposition
        )

        executor.Invalidate parent

        Assert.Equal(
            7,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        Assert.Equal(Cutoff, (executor.Record parent).Value.Disposition)

    [<Fact; Trait("Category", "Query")>]
    member _.``cycle cancellation and failure never publish success``() =
        let executor = QueryExecutor()
        let key = QueryKey.create "cycle"
        let mutable observedCycle = false

        let compute () =
            match executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 1), ContentHash.ofString << string) with
            | Error(QueryError.Cycle _) ->
                observedCycle <- true
                Error "cycle"
            | _ -> Error "missing cycle"

        Assert.True(
            executor.Evaluate(key, CancellationToken.None, compute, ContentHash.ofString << string)
            |> Result.isError
        )

        Assert.True observedCycle
        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()
        let cancel: QueryKey<int> = QueryKey.create "cancel"

        Assert.Equal(
            Error QueryError.Cancelled,
            executor.Evaluate(cancel, cancelled.Token, (fun () -> Ok 1), ContentHash.ofString << string)
        )

        Assert.Equal(CancelledRun, (executor.Record cancel).Value.Disposition)

        let mutable calls = 0
        let retryKey: QueryKey<int> = QueryKey.create "retry"

        let retry () =
            calls <- calls + 1
            if calls = 1 then Error "failed" else Ok 9

        Assert.True(
            executor.Evaluate(retryKey, CancellationToken.None, retry, ContentHash.ofString << string)
            |> Result.isError
        )

        Assert.Equal(FailedRun, (executor.Record retryKey).Value.Disposition)

        Assert.Equal(
            9,
            executor.Evaluate(retryKey, CancellationToken.None, retry, ContentHash.ofString << string)
            |> Helpers.get
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``production query route records native spine dependencies``() =
        let root = Helpers.tempPackage 42

        let records = Service.queryTrace (Path.Combine(root, "buk.toml")) |> Helpers.get

        // Driver phases are keyed `<Phase>:<package>@<identity>` (decision DK1); session services
        // keep their own keys.
        let phase (name: string) =
            records
            |> List.tryFind (fun record -> record.Key.StartsWith(name + ":", StringComparison.Ordinal))
            |> Option.defaultWith (fun () -> failwith $"missing production query record {name}")

        for name in
            [ "Imports"
              "Bind"
              "Program"
              "HirLower"
              "VerifyHir"
              "MirGeneric"
              "InstantiateMir"
              "SpecializeMir"
              "PrimitiveMir"
              "CodegenReadyMir"
              "CodegenUnit" ] do
            // A driver key names no path (decision DK1).
            Assert.DoesNotContain("/", (phase name).Key)

        let diagnostics =
            records |> List.find (fun record -> record.Key.StartsWith "Diagnostics:entry@")

        // Each member file is parsed by its own query, keyed by its relative path, content and the
        // parser identity, never by its package-space base or file id (PERF-IDENTITY-001 T4.2,
        // R75); the session parses inside its package query, which checks the package-wide syntax
        // capacity.
        let memberParse =
            records
            |> List.filter (fun record -> record.Key.StartsWith("ParseFile:12:src/main.buk:", StringComparison.Ordinal))

        Assert.Single memberParse |> ignore
        Assert.Contains(memberParse.Head.Key, (phase "ParsePackage").Dependencies)
        Assert.Contains((phase "Program").Key, diagnostics.Dependencies)
        Assert.Contains((phase "CodegenReadyMir").Key, diagnostics.Dependencies)
        Assert.Contains((phase "VerifyHir").Key, (phase "MirGeneric").Dependencies)
        Assert.Contains((phase "PrimitiveMir").Key, (phase "CodegenReadyMir").Dependencies)

        for record in records do
            Assert.DoesNotContain("\\", record.Key)
            Assert.False(Text.RegularExpressions.Regex.IsMatch(record.Key, "[A-Za-z]:[\\\\/]"), record.Key)

    [<Fact; Trait("Category", "Query")>]
    member _.``dependency changes invalidate consumers and unchanged results cut off``() =
        let executor = QueryExecutor()
        let parent = QueryKey.create "parent"
        let child = QueryKey.create "child"
        let hash value = ContentHash.ofString (string value)
        let mutable childValue = 7

        let computeChild () = Ok childValue

        let computeParent () =
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Result.map ((+) 1)
            |> Result.mapError string

        Assert.Equal(
            8,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        executor.Invalidate child

        Assert.Equal(
            7,
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Helpers.get
        )

        Assert.Equal(
            Hit,
            (executor.Evaluate(parent, CancellationToken.None, computeParent, hash) |> ignore
             executor.Record parent)
                .Value.Disposition
        )

        childValue <- 9
        executor.Invalidate child

        Assert.Equal(
            9,
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Helpers.get
        )

        Assert.Equal(
            10,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        let alternate = QueryKey.create "alternate"
        let mutable useAlternate = false

        let computeSwitchingParent () =
            let dependency = if useAlternate then alternate else child

            executor.Evaluate(dependency, CancellationToken.None, (fun () -> Ok 1), hash)
            |> Result.mapError string

        executor.Invalidate parent

        executor.Evaluate(parent, CancellationToken.None, computeSwitchingParent, hash)
        |> ignore

        useAlternate <- true
        executor.Invalidate parent

        executor.Evaluate(parent, CancellationToken.None, computeSwitchingParent, hash)
        |> ignore

        Assert.Equal<string list>([ "alternate" ], executor.Dependencies parent)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Query"); Trait("Category", "Inference")>]
    member _.``nested inline arrays keep request capacity cancellation and fresh evidence``(repeat: bool) =
        let source depth =
            let value =
                [ 1..depth ]
                |> List.fold (fun value _ -> if repeat then $"[{value}; Count]" else $"[{value}]") "big"

            $"module Main; const Count: usize = 1; func Use[T](value: T): i32 {{ return 42; }} export func Main(): i32 {{ let big: i64 = 1; return Use({value}); }}"

        let bind text check =
            Binding.bindPackageModuleWithWork
                None
                (BodyExecutionInputs.serial check)
                "Main"
                None
                None
                None
                (Helpers.semanticContext ())
                (Helpers.parse text)

        let measure text =
            let mutable work = 0
            let bound = bind text (fun () -> work <- work + 1) |> Helpers.get
            bound, work

        let expanded = source 20
        let root = Helpers.tempSourcePackage expanded
        let manifest = Path.Combine(root, "buk.toml")

        Service.codegenUnitRequest manifest CancellationToken.None QueryLimits.defaults
        |> Helpers.get
        |> ignore

        let _, singleWork = measure (source 1)
        let reference, fullWork = measure expanded
        Assert.True(fullWork > singleWork)

        let limited =
            { QueryLimits.defaults with
                MaxInferenceWork = singleWork }

        let rejected () =
            match Service.codegenUnitRequest manifest CancellationToken.None limited with
            | Error(CompilationCapacity capacity) ->
                Assert.Equal("inference-work", capacity.Limit)
                Assert.StartsWith("Bind:", capacity.Key)
                Assert.Equal(int64 singleWork + 1L, capacity.Observed)
                capacity
            | other -> failwithf "expected nested array capacity crossing, got %A" other

        Assert.Equal(rejected (), rejected ())

        let queries = QueryExecutor()
        let key = QueryKey.create<BoundModule> "array-inference-cancellation"
        let fingerprint = sprintf "%A" >> ContentHash.ofString
        use cancellation = new CancellationTokenSource()
        let midpoint = fullWork / 2
        let mutable checks = 0

        let cancelled =
            queries.Evaluate(
                key,
                cancellation.Token,
                (fun () ->
                    bind expanded (fun () ->
                        checks <- checks + 1

                        if checks = midpoint then
                            cancellation.Cancel()

                        queries.CheckWork(cancellation.Token, "inference-work", fullWork))),
                fingerprint
            )

        Assert.Equal(Error QueryError.Cancelled, cancelled)
        Assert.Equal(midpoint, checks)
        Assert.Equal(0, queries.Statistics().CacheEntries)
        Assert.Equal(0, queries.Statistics().ActiveObservations)
        queries.BeginRequest()

        let fresh =
            queries.Evaluate(
                key,
                CancellationToken.None,
                (fun () ->
                    bind expanded (fun () -> queries.CheckWork(CancellationToken.None, "inference-work", fullWork))),
                fingerprint
            )
            |> Helpers.get

        Assert.Equal(fingerprint reference, fingerprint fresh)
        Assert.Equal(int64 fullWork, queries.Statistics().RequestWork["inference-work"])
        Assert.Equal(Recomputed, (queries.Record key).Value.Disposition)

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      InlineData(true, true);
      Trait("Category", "Query");
      Trait("Category", "Callable")>]
    member _.``wide and nested callback discovery share the request inference limit``(nested: bool, tuple: bool) =
        let source count =
            let call input =
                $"Chain(second: |score| score.Value, first: |item| Cell {{ Value: item }}, input: {input})"

            let body =
                if nested then
                    let expression = [ 1..count ] |> List.fold (fun input _ -> call input) "42"
                    $"return {expression};"
                else
                    let expression = call "42"

                    [ for index in 1..count -> $"let value{index} = {expression};" ]
                    |> String.concat " "
                    |> fun declarations -> declarations + " return 42;"

            if tuple then
                let join value =
                    $"match true {{ true => {value}, false => (1, 99), }}"

                let tupleBody =
                    if nested then
                        let value = [ 1..count ] |> List.fold (fun value _ -> join value) "(0, Count())"
                        $"let (status, count) = {value};"
                    else
                        let value = join "(0, Count())"

                        [ for index in 1..count -> $"let (status{index}, count{index}) = {value};" ]
                        |> String.concat " "

                "module Main; func Count(): usize { return 5; } export func Main(): i32 { "
                + tupleBody
                + " return 42; }"
            else
                "module Main; struct Cell { Value: i32; } func Chain[T,U,R](input: T, func first(T): U, func second(U): R): R { return second(first(input)); } export func Main(): i32 { "
                + body
                + " }"

        let work source =
            let mutable count = 0

            source
            |> Helpers.parse
            |> Binding.bindPackageModuleWithWork
                None
                (BodyExecutionInputs.serial (fun () -> count <- count + 1))
                "Main"
                None
                None
                None
                (Helpers.semanticContext ())
            |> Helpers.get
            |> ignore

            count

        let single = source 1
        let expanded = source 12
        let singleWork = work single
        Assert.True(singleWork > 0)
        Assert.True(work expanded > singleWork)
        let root = Helpers.tempSourcePackage expanded
        let manifest = Path.Combine(root, "buk.toml")

        let limited =
            { QueryLimits.defaults with
                MaxInferenceWork = singleWork }

        let rejected () =
            match Service.codegenUnitRequest manifest CancellationToken.None limited with
            | Error(CompilationCapacity capacity) ->
                Assert.Equal("inference-work", capacity.Limit)
                Assert.StartsWith("Bind:", capacity.Key)
                Assert.Equal(int64 singleWork + 1L, capacity.Observed)
                capacity
            | other -> failwithf "expected aggregate inference capacity, got %A" other

        Assert.Equal(rejected (), rejected ())

        Service.codegenUnitRequest manifest CancellationToken.None QueryLimits.defaults
        |> Helpers.get
        |> ignore

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Query");
      Trait("Category", "Callable");
      Trait("Category", "HIR")>]
    member _.``cancelled callback discovery leaves no success and a fresh request binds the same source``(tuple: bool) =
        let source =
            if tuple then
                "module Main; func Count(): usize { return 5; } export func Main(): i32 { let (status, count) = match true { true => (0, Count()), false => match true { true => (1, 99), false => (2, 0), }, }; return 42; }"
            else
                "module Main; struct Cell { Value: i32; } func Transform[T,R](input: T, func transform(T): R): R { return transform(input); } export func Main(): i32 { let result = Transform(transform: |item| { let selected = item.Value; return selected; }, input: Cell { Value: 42 }); return result; }"

        let tree = Helpers.parse source

        let bind check =
            Binding.bindPackageModuleWithWork
                None
                (BodyExecutionInputs.serial check)
                "Main"
                None
                None
                None
                (Helpers.semanticContext ())
                tree

        let mutable fullWork = 0
        let reference = bind (fun () -> fullWork <- fullWork + 1) |> Helpers.get
        Assert.True(fullWork > 2)
        let midpoint = fullWork / 2
        let queries = QueryExecutor()
        let key = QueryKey.create<BoundModule> "inference-cancellation"
        let fingerprint = sprintf "%A" >> ContentHash.ofString
        use cancellation = new CancellationTokenSource()
        let mutable checks = 0

        let cancelled =
            queries.Evaluate(
                key,
                cancellation.Token,
                (fun () ->
                    bind (fun () ->
                        checks <- checks + 1

                        if checks = midpoint then
                            cancellation.Cancel()

                        queries.CheckWork(cancellation.Token, "inference-work", fullWork))),
                fingerprint
            )

        match cancelled with
        | Error QueryError.Cancelled -> ()
        | other -> failwithf "expected interruption inside callback discovery, got %A" other

        Assert.Equal(midpoint, checks)
        Assert.Equal(0, queries.Statistics().CacheEntries)
        Assert.Equal(0, queries.Statistics().ActiveObservations)
        Assert.Equal(CancelledRun, (queries.Record key).Value.Disposition)
        queries.BeginRequest()
        Assert.Empty(queries.Statistics().RequestWork)

        let fresh =
            queries.Evaluate(
                key,
                CancellationToken.None,
                (fun () -> bind (fun () -> queries.CheckWork(CancellationToken.None, "inference-work", fullWork))),
                fingerprint
            )
            |> Helpers.get

        Assert.Equal(fingerprint reference, fingerprint fresh)
        Assert.Equal(int64 fullWork, queries.Statistics().RequestWork["inference-work"])
        Assert.Equal(1, queries.Statistics().CacheEntries)
        Assert.Equal(2L, queries.Statistics().ExecutedQueries)
        Assert.Equal(Recomputed, (queries.Record key).Value.Disposition)
        let builtins = Helpers.builtins fresh.Context

        fresh
        |> EntryPoint.validateExecutable builtins
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "Query")>]
    member _.``disabled query measurement leaves timing empty``() =
        let executor = QueryExecutor()
        let key: QueryKey<int> = QueryKey.create "timed"
        Assert.False executor.MeasureEnabled

        Assert.Equal(
            7,
            executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 7), ContentHash.ofString << string)
            |> Helpers.get
        )

        let record = (executor.Record key).Value
        Assert.Equal(0.0, record.InclusiveMilliseconds)
        Assert.Equal(0.0, record.ExclusiveMilliseconds)
        Assert.Equal(0.0, record.FingerprintMilliseconds)
        Assert.Equal(0L, record.AllocatedBytes)
        Assert.Equal(1L, record.EvaluationCount)
        Assert.Empty(executor.PhaseRecords())

    [<Fact; Trait("Category", "Query")>]
    member _.``nested measured phases keep exclusive nested time and accumulate repeats``() =
        let executor = QueryExecutor(measure = true)

        executor.Measure(
            "parent",
            fun () ->
                executor.Measure("child", fun () -> 1) |> ignore
                executor.Measure("child", fun () -> 2) |> ignore
                3
        )
        |> ignore

        let parent =
            executor.PhaseRecords() |> List.find (fun phase -> phase.Name = "parent")

        let child = executor.PhaseRecords() |> List.find (fun phase -> phase.Name = "child")
        Assert.Equal(1L, parent.CallCount)
        Assert.Equal(2L, child.CallCount)
        Assert.True(parent.ExclusiveMilliseconds <= parent.InclusiveMilliseconds)
        Assert.True(child.InclusiveMilliseconds <= parent.InclusiveMilliseconds)
        Assert.Equal("completed", parent.Disposition)
        Assert.Equal("completed", child.Disposition)

    [<Fact; Trait("Category", "Query")>]
    member _.``measured query repeats accumulate without changing fingerprints``() =
        let executor = QueryExecutor(measure = true)
        let key: QueryKey<int> = QueryKey.create "repeat"
        let fingerprint = ContentHash.ofString << string

        Assert.Equal(
            3,
            executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 3), fingerprint)
            |> Helpers.get
        )

        Assert.Equal(
            3,
            executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 3), fingerprint)
            |> Helpers.get
        )

        let record = (executor.Record key).Value
        Assert.Equal(2L, record.EvaluationCount)
        Assert.Equal(Hit, record.Disposition)
        Assert.Equal(Some(fingerprint 3), record.Fingerprint)

        let unmeasured = QueryExecutor()

        Assert.Equal(
            3,
            unmeasured.Evaluate(key, CancellationToken.None, (fun () -> Ok 3), fingerprint)
            |> Helpers.get
        )

        Assert.Equal((unmeasured.Record key).Value.Fingerprint, record.Fingerprint)

    [<Fact; Trait("Category", "Query")>]
    member _.``measured failure and cancellation still record evaluation counts``() =
        let executor = QueryExecutor(measure = true)
        let failed: QueryKey<int> = QueryKey.create "failed"

        match
            executor.Evaluate(failed, CancellationToken.None, (fun () -> Error "boom"), ContentHash.ofString << string)
        with
        | Error(QueryError.Failed "boom") -> ()
        | other -> failwithf "expected failed query, got %A" other

        Assert.Equal(FailedRun, (executor.Record failed).Value.Disposition)
        Assert.Equal(1L, (executor.Record failed).Value.EvaluationCount)

        use source = new CancellationTokenSource()
        source.Cancel()
        let cancelled: QueryKey<int> = QueryKey.create "cancelled"

        match executor.Evaluate(cancelled, source.Token, (fun () -> Ok 1), ContentHash.ofString << string) with
        | Error QueryError.Cancelled -> ()
        | other -> failwithf "expected cancelled query, got %A" other

        Assert.Equal(CancelledRun, (executor.Record cancelled).Value.Disposition)
        Assert.Equal(1L, (executor.Record cancelled).Value.EvaluationCount)

    [<Fact; Trait("Category", "Query")>]
    member _.``replayed request work reproduces recomputed totals and first capacity crossings``() =
        // The original computation: a unit run, one sized charge, then another unit run.
        let original (queries: QueryExecutor) =
            for _ in 1..5 do
                queries.CheckWork(CancellationToken.None, "mir-work", 6)

            queries.ChargeWork("imported-bytes", 1000, 100L) |> ignore

            for _ in 1..3 do
                queries.CheckWork(CancellationToken.None, "inference-work", 1000)

        let run (queries: QueryExecutor) name compute =
            queries.Evaluate(QueryKey.create<int> name, CancellationToken.None, compute, ContentHash.ofString << string)

        let producer = QueryExecutor()
        let mutable trace = []

        run producer "produce" (fun () ->
            let (), charges = producer.CaptureWork(fun () -> original producer)
            trace <- charges
            Ok 0)
        |> Helpers.get
        |> ignore

        Assert.Equal<WorkCharge list>(
            [ { Limit = "mir-work"
                Maximum = 6
                Amount = 5L
                Calls = 5L
                Distinct = None }
              { Limit = "imported-bytes"
                Maximum = 1000
                Amount = 100L
                Calls = 1L
                Distinct = None }
              { Limit = "inference-work"
                Maximum = 1000
                Amount = 3L
                Calls = 3L
                Distinct = None } ],
            trace
        )

        // Each request starts from its own totals, then either recomputes or replays.
        let consume prefix replay =
            let queries = QueryExecutor()

            let result =
                run queries "consume" (fun () ->
                    prefix queries

                    if replay then
                        queries.ReplayWork(CancellationToken.None, trace)
                        |> Result.map (fun () -> 0)
                        |> Result.mapError string
                    else
                        original queries
                        Ok 0)

            result, queries.Statistics().RequestWork

        let none (_: QueryExecutor) = ()

        let recomputed, recomputedWork = consume none false
        let replayed, replayedWork = consume none true
        Assert.Equal(Ok 0, recomputed)
        Assert.Equal(Ok 0, replayed)
        Assert.Equal<Map<string, int64>>(recomputedWork, replayedWork)

        let capacity prefix replay =
            match consume prefix replay with
            | Error(QueryError.Capacity capacity), _ -> capacity
            | other -> failwithf "expected capacity, got %A" other

        // A unit run crosses at the first unit beyond the maximum, not at its coalesced end.
        let mirPrefix (queries: QueryExecutor) =
            for _ in 1..3 do
                queries.CheckWork(CancellationToken.None, "mir-work", 6)

        let unitCrossing = capacity mirPrefix false
        Assert.Equal(unitCrossing, capacity mirPrefix true)
        Assert.Equal("mir-work", unitCrossing.Limit)
        Assert.Equal(7L, unitCrossing.Observed)

        // A sized charge keeps its own amount; the earlier unit run stays within budget.
        let importPrefix (queries: QueryExecutor) =
            queries.ChargeWork("imported-bytes", 1000, 950L) |> ignore

        let sizedCrossing = capacity importPrefix false
        Assert.Equal(sizedCrossing, capacity importPrefix true)
        Assert.Equal("imported-bytes", sizedCrossing.Limit)
        Assert.Equal(1050L, sizedCrossing.Observed)

        // An outer capture records a nested replay with the original run shapes.
        let outer = QueryExecutor()
        let mutable nested = []

        run outer "outer" (fun () ->
            let replayed, charges =
                outer.CaptureWork(fun () -> outer.ReplayWork(CancellationToken.None, trace))

            nested <- charges
            replayed |> Result.map (fun () -> 0) |> Result.mapError string)
        |> Helpers.get
        |> ignore

        Assert.Equal<WorkCharge list>(trace, nested)

    [<Fact; Trait("Category", "Query")>]
    member _.``distinct request work counts each identity once whether charged or replayed``() =
        let run (queries: QueryExecutor) name compute =
            queries.Evaluate(QueryKey.create<int> name, CancellationToken.None, compute, ContentHash.ofString << string)

        // Two consumers of bundle a and one of bundle b, as one library's imports would charge them.
        let original (queries: QueryExecutor) =
            [ "a", 100L; "a", 100L; "b", 50L ]
            |> List.map (fun (identity, amount) -> queries.ChargeDistinctWork("imported-bytes", 1000, identity, amount))
            |> List.iter (fun result -> Assert.Equal(Ok(), result))

        let producer = QueryExecutor()
        let mutable trace = []

        run producer "produce" (fun () ->
            let (), charges = producer.CaptureWork(fun () -> original producer)
            trace <- charges
            Ok 0)
        |> Helpers.get
        |> ignore

        // Every distinct charge is recorded, repeated or not, so the trace does not depend on
        // what the producing request had already charged.
        Assert.Equal<WorkCharge list>(
            [ for identity, amount in [ "a", 100L; "a", 100L; "b", 50L ] ->
                  { Limit = "imported-bytes"
                    Maximum = 1000
                    Amount = amount
                    Calls = 1L
                    Distinct = Some identity } ],
            trace
        )

        Assert.Equal(Some 150L, producer.Statistics().RequestWork |> Map.tryFind "imported-bytes")

        let consume prefix replay =
            let queries = QueryExecutor()

            let result =
                run queries "consume" (fun () ->
                    prefix queries

                    if replay then
                        queries.ReplayWork(CancellationToken.None, trace)
                        |> Result.map (fun () -> 0)
                        |> Result.mapError string
                    else
                        original queries
                        Ok 0)

            result, queries.Statistics().RequestWork |> Map.tryFind "imported-bytes"

        let none (_: QueryExecutor) = ()

        let alreadyA (queries: QueryExecutor) =
            queries.ChargeDistinctWork("imported-bytes", 1000, "a", 100L) |> ignore

        // Recomputing and replaying agree from any starting request, and an identity the
        // request already charged adds nothing.
        for prefix, expected in [ none, 150L; alreadyA, 150L ] do
            Assert.Equal((Ok 0, Some expected), consume prefix false)
            Assert.Equal((Ok 0, Some expected), consume prefix true)

        // A distinct identity is per limit, and an ordinary charge is never deduplicated.
        let mixed = QueryExecutor()

        run mixed "mixed" (fun () ->
            mixed.ChargeDistinctWork("imported-bytes", 1000, "a", 100L) |> ignore
            mixed.ChargeDistinctWork("other-bytes", 1000, "a", 7L) |> ignore
            mixed.ChargeWork("imported-bytes", 1000, 100L) |> ignore
            Ok 0)
        |> Helpers.get
        |> ignore

        Assert.Equal(Some 200L, mixed.Statistics().RequestWork |> Map.tryFind "imported-bytes")
        Assert.Equal(Some 7L, mixed.Statistics().RequestWork |> Map.tryFind "other-bytes")

        // A new request charges every identity again.
        mixed.BeginRequest()

        run mixed "mixed-again" (fun () ->
            mixed.ChargeDistinctWork("imported-bytes", 1000, "a", 100L) |> ignore
            Ok 0)
        |> Helpers.get
        |> ignore

        Assert.Equal(Some 100L, mixed.Statistics().RequestWork |> Map.tryFind "imported-bytes")

        // A repeated identity still reports a crossing already latched in the request.
        let crossing = QueryExecutor()

        run crossing "crossing" (fun () ->
            match crossing.ChargeDistinctWork("imported-bytes", 150, "big", 200L) with
            | Error(QueryError.Capacity first) ->
                match crossing.ChargeDistinctWork("imported-bytes", 150, "big", 200L) with
                | Error(QueryError.Capacity repeated) ->
                    Assert.Equal(first, repeated)
                    Assert.Equal(200L, repeated.Observed)
                    Ok 0
                | other -> failwithf "expected the latched capacity, got %A" other
            | other -> failwithf "expected capacity, got %A" other)
        |> function
            | Error(QueryError.Capacity capacity) -> Assert.Equal("imported-bytes", capacity.Limit)
            | other -> failwithf "expected the evaluation to keep the latched capacity, got %A" other

        // A distinct charge inside a nested capture reaches the outer trace and never joins a unit
        // run (adjacent unit runs of one limit still coalesce), and a replay in the same request
        // dedupes against the inner charge.
        let nested = QueryExecutor()
        let mutable inner = []
        let mutable outer = []

        run nested "nested" (fun () ->
            let (), outerCharges =
                nested.CaptureWork(fun () ->
                    let (), innerCharges =
                        nested.CaptureWork(fun () ->
                            nested.CheckWork(CancellationToken.None, "mir-work", 100)
                            nested.CheckWork(CancellationToken.None, "mir-work", 100)
                            nested.ChargeDistinctWork("imported-bytes", 1000, "a", 100L) |> ignore
                            nested.CheckWork(CancellationToken.None, "mir-work", 100))

                    inner <- innerCharges
                    nested.ReplayWork(CancellationToken.None, innerCharges) |> ignore)

            outer <- outerCharges
            Ok 0)
        |> Helpers.get
        |> ignore

        let distinctA =
            { Limit = "imported-bytes"
              Maximum = 1000
              Amount = 100L
              Calls = 1L
              Distinct = Some "a" }

        let mirRun calls =
            { Limit = "mir-work"
              Maximum = 100
              Amount = calls
              Calls = calls
              Distinct = None }

        Assert.Equal<WorkCharge list>([ mirRun 2L; distinctA; mirRun 1L ], inner)
        Assert.Equal<WorkCharge list>([ mirRun 2L; distinctA; mirRun 3L; distinctA; mirRun 1L ], outer)
        Assert.Equal(Some 100L, nested.Statistics().RequestWork |> Map.tryFind "imported-bytes")
        Assert.Equal(Some 6L, nested.Statistics().RequestWork |> Map.tryFind "mir-work")

        // A replayed distinct charge crosses capacity where the original charge would, and a
        // repeated identity in the same replay reports the latched crossing.
        let replayCapacity prefix replay =
            let queries = QueryExecutor()

            let result =
                run queries "replay-capacity" (fun () ->
                    prefix queries

                    if replay then
                        queries.ReplayWork(CancellationToken.None, [ distinctA; distinctA ])
                        |> Result.map (fun () -> 0)
                        |> Result.mapError string
                    else
                        [ distinctA; distinctA ]
                        |> List.iter (fun _ -> queries.ChargeDistinctWork("imported-bytes", 1000, "a", 100L) |> ignore)

                        Ok 0)

            match result with
            | Error(QueryError.Capacity capacity) -> capacity
            | other -> failwithf "expected capacity, got %A" other

        let nearlyFull (queries: QueryExecutor) =
            queries.ChargeWork("imported-bytes", 1000, 950L) |> ignore

        let recomputedCrossing = replayCapacity nearlyFull false
        Assert.Equal(recomputedCrossing, replayCapacity nearlyFull true)
        Assert.Equal(1050L, recomputedCrossing.Observed)

        let negative = QueryExecutor()

        run negative "negative" (fun () ->
            Assert.Throws<ArgumentException>(fun () ->
                negative.ChargeDistinctWork("imported-bytes", 1000, "a", -1L) |> ignore)
            |> ignore

            Ok 0)
        |> Helpers.get
        |> ignore

    // PERF-IDENTITY-001 T4.8, ruling R95: a transient result is never cached, charges once, and its
    // work folds into the declared scope, whose own retained hit replays it.
    [<Fact; Trait("Category", "Query")>]
    member _.``a transient child folds its work into its scope and recomputes on the next demand``() =
        let queries = QueryExecutor()
        let mutable childRuns = 0
        let mutable scopeRuns = 0

        let charge count =
            for _ in 1..count do
                queries.CheckWork(CancellationToken.None, "mir-work", 100)

        let child () =
            queries.EvaluateOrRaise(
                QueryKey.create<int> "transient-child",
                CancellationToken.None,
                (fun () ->
                    childRuns <- childRuns + 1
                    charge 3
                    queries.MarkTransient()
                    7),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                QueryTransience.Refuse
            )

        let scope name =
            queries.EvaluateOrRaise(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () ->
                    scopeRuns <- scopeRuns + 1
                    charge 1
                    child () + 1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        queries.BeginRequest()
        Assert.Equal(8, scope "scope")
        Assert.Equal(4L, queries.Statistics().RequestWork["mir-work"])
        Assert.Equal(1, childRuns)
        Assert.True((queries.TryPeekCompleted(QueryKey.create<int> "transient-child")).IsNone)

        // The scope's retained hit replays the transient child's work as its own, once.
        queries.BeginRequest()
        Assert.Equal(8, scope "scope")
        Assert.Equal(4L, queries.Statistics().RequestWork["mir-work"])
        Assert.Equal(1, childRuns)
        Assert.Equal(1, scopeRuns)

        // A later demand of the child recomputes it.
        queries.BeginRequest()
        Assert.Equal(8, scope "another-scope")
        Assert.Equal(2, childRuns)
        Assert.Equal(4L, queries.Statistics().RequestWork["mir-work"])

    [<Fact; Trait("Category", "Query")>]
    member _.``a transient result under a parent without a transient scope fails closed``() =
        let queries = QueryExecutor()

        let transient () =
            queries.EvaluateOrRaise(
                QueryKey.create<int> "transient",
                CancellationToken.None,
                (fun () ->
                    queries.MarkTransient()
                    1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                QueryTransience.Refuse
            )

        let parent transience name =
            queries.EvaluateOrRaise(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () -> transient () + 1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                transience
            )

        Assert.Throws<InvalidOperationException>(fun () -> parent QueryTransience.Refuse "refusing" |> ignore)
        |> ignore

        // A propagating parent becomes transient itself and passes the work to its own scope.
        let scope () =
            queries.EvaluateOrRaise(
                QueryKey.create<int> "scope",
                CancellationToken.None,
                (fun () -> parent QueryTransience.Propagate "propagating" + 1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        Assert.Equal(3, scope ())
        Assert.True((queries.TryPeekCompleted(QueryKey.create<int> "propagating")).IsNone)
        Assert.Equal(Some 3, queries.TryPeekCompleted(QueryKey.create<int> "scope"))

    // R97: a nested request (a repair candidate) shares the parent's cache but keeps its own
    // statistics, counters and work accounting, restores the parent's unchanged, and what only it
    // reached is swept when the parent's request ends.
    [<Fact; Trait("Category", "Query")>]
    member _.``a nested request shares the cache but not the accounting or the retention``() =
        let queries = QueryExecutor(QueryLimits.defaults, true, true)
        let mutable computed = 0

        let internalQuery name (charge: int64) =
            queries.Evaluate(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () ->
                    computed <- computed + 1
                    queries.ChargeWork("imported-bytes", 1000000, charge) |> ignore
                    Ok 1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal
            )
            : Result<int, QueryError<string>>

        queries.BeginRequest()
        Assert.Equal(Ok 1, internalQuery "shared" 10L)
        queries.Count "parent-counter"
        let parentWork = queries.RequestWorkTotal "imported-bytes"

        let nestedWork, nestedCounters =
            queries.Nested(fun () ->
                // A parent product is a hit inside the nested request; its own product is new.
                Assert.Equal(Ok 1, internalQuery "shared" 10L)
                Assert.Equal(Ok 1, internalQuery "candidate-only" 5L)
                queries.Count "candidate-counter"
                queries.RequestWorkTotal "imported-bytes", queries.Counters())

        Assert.Equal(2, computed)
        // The nested request replayed the hit's work and charged its own, on its own account.
        Assert.Equal(15L, nestedWork)
        Assert.Equal<(string * int64) list>([ "candidate-counter", 1L ], nestedCounters)
        // The parent's accounting is unchanged.
        Assert.Equal(parentWork, queries.RequestWorkTotal "imported-bytes")
        Assert.Equal<(string * int64) list>([ "parent-counter", 1L ], queries.Counters())
        queries.RetainCurrent()

        // Next request: the parent's product is retained, the candidate's swept.
        queries.BeginRequest()
        Assert.Equal(Ok 1, internalQuery "shared" 10L)
        Assert.Equal(2, computed)
        Assert.Equal(Ok 1, internalQuery "candidate-only" 5L)
        Assert.Equal(3, computed)

    [<Fact; Trait("Category", "Query")>]
    member _.``a nested request cannot start during an evaluation``() =
        let queries = QueryExecutor()

        let result =
            queries.Evaluate(
                QueryKey.create<int> "outer",
                CancellationToken.None,
                (fun () ->
                    Assert.Throws<InvalidOperationException>(fun () -> queries.Nested(fun () -> 0) |> ignore)
                    |> ignore

                    Ok 1),
                string >> ContentHash.ofString
            )
            : Result<int, QueryError<string>>

        Assert.Equal(Ok 1, result)

    [<Theory; Trait("Category", "Query")>]
    [<InlineData(0, false); InlineData(1, false); InlineData(2, false); InlineData(4, false)>]
    [<InlineData(0, true); InlineData(1, true); InlineData(2, true); InlineData(4, true)>]
    member _.``nested demand retention equals fresh at every boundary``(maximum: int, shared: bool) =
        let limits =
            { QueryLimits.defaults with
                MaxRetainedQueries = maximum }

        let parent = QueryExecutor(limits, measure = true, retained = true)

        let run (queries: QueryExecutor) name : Result<int, QueryError<string>> =
            queries.Evaluate(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () ->
                    queries.ChargeWork("probe-work", 100, 1L) |> ignore
                    Ok 1),
                string >> ContentHash.ofString
            )

        for index in 0 .. maximum - 1 do
            Assert.Equal(Ok 1, run parent $"parent-{index}")

        parent.Count "parent-counter"
        let before = parent.Statistics()
        let counters = parent.Counters()

        let candidate queries =
            let results = ResizeArray<Result<int, QueryError<string>>>()
            let prefix = if shared then "parent" else "candidate"

            for index in 0..maximum do
                results.Add(run queries $"{prefix}-{index}")

                if index = 0 && maximum > 0 then
                    results.Add(run queries $"{prefix}-{index}")

            queries.Count "candidate-counter"
            List.ofSeq results, queries.Statistics().RequestWork, queries.Statistics().RequestEvaluations

        let fresh = QueryExecutor(limits, measure = true)
        let expected = candidate fresh
        let actual = parent.Nested(fun () -> candidate parent)
        Assert.Equal(expected, actual)
        Assert.Equal<Map<string, int64>>(before.RequestWork, parent.Statistics().RequestWork)
        Assert.Equal(before.RequestEvaluations, parent.Statistics().RequestEvaluations)
        Assert.Equal(before.LastCapacity, parent.Statistics().LastCapacity)
        Assert.Equal<(string * int64) list>(counters, parent.Counters())

        match run parent "parent-crossing" with
        | Error(Capacity capacity) ->
            Assert.Equal("parent-crossing", capacity.Key)
            Assert.Equal("retained-queries", capacity.Limit)
            Assert.Equal(maximum, capacity.Maximum)
            Assert.Equal(int64 maximum + 1L, capacity.Observed)
        | other -> failwithf "expected unchanged parent retention crossing, got %A" other

    [<Theory; Trait("Category", "Query")>]
    [<InlineData(false, false); InlineData(false, true); InlineData(true, false); InlineData(true, true)>]
    member _.``nested cached dependency retention counts unique demand children``(internalRoot: bool, diamond: bool) =
        let maximum = (if internalRoot then 0 else 1) + (if diamond then 3 else 1)

        let limits =
            { QueryLimits.defaults with
                MaxRetainedQueries = maximum }

        let evaluate (queries: QueryExecutor) name accounting compute : Result<int, QueryError<string>> =
            queries.Evaluate(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () ->
                    queries.ChargeWork("probe-work", 100, 1L) |> ignore
                    Ok(compute ())),
                string >> ContentHash.ofString,
                accounting
            )

        let root queries =
            let leaf () =
                evaluate queries "child" QueryAccounting.Demand (fun () -> 1) |> Helpers.get

            evaluate
                queries
                "root"
                (if internalRoot then
                     QueryAccounting.Internal
                 else
                     QueryAccounting.Demand)
                (fun () ->
                    if diamond then
                        evaluate queries "left" QueryAccounting.Demand leaf |> Helpers.get |> ignore
                        evaluate queries "right" QueryAccounting.Demand leaf |> Helpers.get |> ignore
                    else
                        leaf () |> ignore

                    1)

        let candidate (queries: QueryExecutor) =
            Assert.Equal(Ok 1, root queries)
            Assert.Equal(Ok 1, root queries)
            let crossing = evaluate queries "third" QueryAccounting.Demand (fun () -> 3)
            crossing, queries.Statistics().RequestWork

        let fresh = QueryExecutor(limits)
        let expected = candidate fresh
        let parent = QueryExecutor(limits)
        Assert.Equal(Ok 1, root parent)
        parent.BeginRequest()
        let actual = parent.Nested(fun () -> candidate parent)
        Assert.Equal(expected, actual)

        match fst actual with
        | Error(Capacity capacity) ->
            Assert.Equal("third", capacity.Key)
            Assert.Equal("retained-queries", capacity.Limit)
            Assert.Equal(maximum, capacity.Maximum)
            Assert.Equal(int64 maximum + 1L, capacity.Observed)
        | other -> failwithf "expected cached dependency retention crossing, got %A" other

        Assert.Equal(0L, parent.Statistics().RequestEvaluations)
        Assert.Empty(parent.Statistics().RequestWork)
        Assert.True(parent.Statistics().LastCapacity.IsNone)

    [<Fact; Trait("Category", "Query")>]
    member _.``nested scopes restore budgets after exceptions and sweep candidate products``() =
        let limits =
            { QueryLimits.defaults with
                MaxRetainedQueries = 2 }

        let parent = QueryExecutor(limits, measure = true, retained = true)

        let run name accounting : Result<int, QueryError<string>> =
            parent.Evaluate(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () ->
                    parent.ChargeWork("probe-work", 100, 1L) |> ignore
                    Ok 1),
                string >> ContentHash.ofString,
                accounting
            )

        Assert.Equal(Ok 1, run "parent" QueryAccounting.Demand)
        Assert.Equal(Ok 1, run "parent-internal" QueryAccounting.Internal)
        let before = parent.Statistics()

        parent.Nested(fun () ->
            Assert.Equal(Ok 1, run "candidate" QueryAccounting.Demand)
            Assert.Equal(Ok 1, run "candidate-internal" QueryAccounting.Internal)
            let outer = parent.Statistics()

            Assert.Throws<InvalidOperationException>(fun () ->
                parent.Nested(fun () ->
                    Assert.Equal(Ok 1, run "inner" QueryAccounting.Demand)
                    invalidOp "candidate failed")
                |> ignore)
            |> ignore

            Assert.Equal<Map<string, int64>>(outer.RequestWork, parent.Statistics().RequestWork)
            Assert.Equal(outer.RequestEvaluations, parent.Statistics().RequestEvaluations)
            Assert.Equal(outer.LastCapacity, parent.Statistics().LastCapacity)
            Assert.Equal(Ok 1, run "candidate-second" QueryAccounting.Demand)

            match run "candidate-third" QueryAccounting.Demand with
            | Error(Capacity capacity) -> Assert.Equal(3L, capacity.Observed)
            | other -> failwithf "expected nested retention crossing, got %A" other)

        Assert.Equal<Map<string, int64>>(before.RequestWork, parent.Statistics().RequestWork)
        Assert.Equal(before.RequestEvaluations, parent.Statistics().RequestEvaluations)
        Assert.Equal(before.LastCapacity, parent.Statistics().LastCapacity)
        Assert.Equal(Ok 1, run "parent-second" QueryAccounting.Demand)

        match run "parent-third" QueryAccounting.Demand with
        | Error(Capacity capacity) -> Assert.Equal(3L, capacity.Observed)
        | other -> failwithf "expected parent retention crossing, got %A" other

        parent.RetainCurrent()
        parent.BeginRequest()
        Assert.Equal(Some 1, parent.TryPeekCompleted(QueryKey.create<int> "parent-internal"))
        Assert.True((parent.TryPeekCompleted(QueryKey.create<int> "candidate-internal")).IsNone)
        Assert.True((parent.TryPeekCompleted(QueryKey.create<int> "inner")).IsNone)

    [<Fact; Trait("Category", "Query")>]
    member _.``nested internal products consume no demand budget at zero limits``() =
        let limits =
            { QueryLimits.defaults with
                MaxRetainedQueries = 0
                MaxEvaluations = 0
                MaxDepth = 0 }

        let parent = QueryExecutor(limits)

        let run (queries: QueryExecutor) =
            queries.Evaluate<int, string>(
                QueryKey.create<int> "internal",
                CancellationToken.None,
                (fun () ->
                    queries.ChargeWork("probe-work", 10, 1L) |> ignore
                    Ok 1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal
            )

        Assert.Equal(Ok 1, run parent)
        let fresh = QueryExecutor(limits)
        let expected = run fresh, fresh.Statistics().RequestWork
        let actual = parent.Nested(fun () -> run parent, parent.Statistics().RequestWork)
        Assert.Equal(expected, actual)
        Assert.Equal(0L, parent.Statistics().RequestEvaluations)
        Assert.True(parent.Statistics().LastCapacity.IsNone)

    [<Fact; Trait("Category", "Query")>]
    member _.``nested cached transient work retains its demand identity``() =
        let limits =
            { QueryLimits.defaults with
                MaxRetainedQueries = 1 }

        let root (queries: QueryExecutor) =
            queries.EvaluateOrRaise(
                QueryKey.create<int> "scope",
                CancellationToken.None,
                (fun () ->
                    queries.EvaluateOrRaise(
                        QueryKey.create<int> "transient-demand",
                        CancellationToken.None,
                        (fun () ->
                            queries.MarkTransient()
                            queries.ChargeWork("probe-work", 10, 1L) |> ignore
                            1),
                        string >> ContentHash.ofString,
                        QueryAccounting.Demand,
                        QueryTransience.Refuse
                    )),
                string >> ContentHash.ofString,
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        let candidate (queries: QueryExecutor) =
            Assert.Equal(1, root queries)

            queries.Evaluate<int, string>(
                QueryKey.create<int> "third",
                CancellationToken.None,
                (fun () -> Ok 3),
                string >> ContentHash.ofString
            ),
            queries.Statistics().RequestWork

        let fresh = QueryExecutor(limits)
        let expected = candidate fresh
        let parent = QueryExecutor(limits)
        Assert.Equal(1, root parent)
        Assert.Equal(expected, parent.Nested(fun () -> candidate parent))

    [<Fact; Trait("Category", "Query")>]
    member _.``nested cached child retention crosses at its original boundary``() =
        let limits =
            { QueryLimits.defaults with
                MaxRetainedQueries = 2 }

        let demand (queries: QueryExecutor) name compute : Result<int, QueryError<string>> =
            queries.Evaluate(
                QueryKey.create<int> name,
                CancellationToken.None,
                (fun () ->
                    queries.ChargeWork("probe-work", 100, 1L) |> ignore
                    Ok(compute ())),
                string >> ContentHash.ofString
            )

        let root (queries: QueryExecutor) =
            demand queries "root" (fun () ->
                queries.EvaluateOrRaise(
                    QueryKey.create<int> "child",
                    CancellationToken.None,
                    (fun () ->
                        queries.ChargeWork("probe-work", 100, 1L) |> ignore
                        1),
                    string >> ContentHash.ofString,
                    QueryAccounting.Demand,
                    QueryTransience.Refuse
                ))

        let candidate (queries: QueryExecutor) =
            Assert.Equal(Ok 1, demand queries "leading" (fun () -> 1))
            let crossing = root queries
            Assert.Equal(crossing, root queries)
            crossing, queries.Statistics().RequestWork

        let fresh = QueryExecutor(limits)
        let expected = candidate fresh
        let parent = QueryExecutor(limits)
        Assert.Equal(Ok 1, root parent)
        Assert.Equal(expected, parent.Nested(fun () -> candidate parent))

        match fst expected with
        | Error(Capacity capacity) ->
            Assert.Equal("child", capacity.Key)
            Assert.Equal("retained-queries", capacity.Limit)
            Assert.Equal(2, capacity.Maximum)
            Assert.Equal(3L, capacity.Observed)
        | other -> failwithf "expected first crossing at the replayed child, got %A" other

    [<Fact; Trait("Category", "Query")>]
    member _.``nested canceled cache hits cannot enlarge the demand budget``() =
        let limits =
            { QueryLimits.defaults with
                MaxRetainedQueries = 1 }

        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()

        let run (queries: QueryExecutor) name token : Result<int, QueryError<string>> =
            queries.Evaluate(
                QueryKey.create<int> name,
                token,
                (fun () ->
                    queries.ChargeWork("probe-work", 100, 1L) |> ignore
                    Ok 1),
                string >> ContentHash.ofString
            )

        let candidate (queries: QueryExecutor) =
            Assert.Equal(Ok 1, run queries "candidate" CancellationToken.None)
            Assert.Equal(Error Cancelled, run queries "parent" cancellation.Token)
            run queries "third" CancellationToken.None, queries.Statistics().RequestWork

        let fresh = QueryExecutor(limits)
        let expected = candidate fresh
        let parent = QueryExecutor(limits)
        Assert.Equal(Ok 1, run parent "parent" CancellationToken.None)
        Assert.Equal(expected, parent.Nested(fun () -> candidate parent))

        match fst expected with
        | Error(Capacity capacity) ->
            Assert.Equal("third", capacity.Key)
            Assert.Equal("retained-queries", capacity.Limit)
            Assert.Equal(1, capacity.Maximum)
            Assert.Equal(2L, capacity.Observed)
        | other -> failwithf "expected unchanged canceled-hit retention, got %A" other
