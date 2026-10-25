// What this file is:
// Tests of PERF-IDENTITY-001 T4.5 (member MIRID): MIR per-function work traces. `MirWorkTests`
// is an xUnit class of the MIR domain.
// What it does:
// Pins that a retained lowering charges exactly what recomputing charges (the reused body replays
// its captured segment, ruling R11), that a capacity crossing is the same fresh and reused (the
// replayed crossing observes Max+1, ruling R57), and that the segments of every phase compose the
// request's mir-work for bsum and a corpus sample (a library such as Std.Kernel compiles through
// the physical driver route, whose traces no request reads yet).
// Why and how:
// Each transition records one segment per function it computes (MirWork, ruling R52) in the
// query engine's own trace format. Lowering runs under a real query executor so captures and
// replays charge the request exactly as a compilation does; the composition test reads the traces
// of a whole compilation session and replays them in a fresh request.
namespace Buk.Tests

open System
open System.IO
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

// MirWorkCheck owns the measuring helpers of the work-trace tests.
module internal MirWorkCheck =
    let private isUnitRun (charge: WorkCharge) =
        charge.Distinct.IsNone && charge.Amount = charge.Calls

    /// Coalesces adjacent unit runs of one limit, the form the executor records.
    let coalesce (charges: WorkCharge list) =
        charges
        |> List.fold
            (fun merged charge ->
                match merged with
                | last :: rest when
                    isUnitRun last
                    && isUnitRun charge
                    && last.Limit = charge.Limit
                    && last.Maximum = charge.Maximum
                    ->
                    { last with
                        Amount = last.Amount + charge.Amount
                        Calls = last.Calls + charge.Calls }
                    :: rest
                | _ -> charge :: merged)
            []
        |> List.rev

    let total limit (charges: WorkCharge list) =
        charges
        |> List.filter (fun charge -> charge.Limit = limit)
        |> List.sumBy _.Amount

    let segmentCharges (trace: MirWorkTrace) =
        trace.Segments |> List.collect _.Charges

    /// A request executor whose requests cap mir-work at `maximum`.
    let executor maximum =
        QueryExecutor(
            { QueryLimits.defaults with
                MaxMirWork = maximum }
        )

    /// An executor retained across requests (a host's workspace executor, whose MIR families keep
    /// their products) whose requests cap mir-work at `maximum`.
    let retainedExecutor maximum =
        QueryExecutor(
            { QueryLimits.defaults with
                MaxMirWork = maximum },
            retained = true
        )

    /// One lowering of `hir` in a new request whose mir-work is capped at `maximum`, after
    /// `prefix` units of earlier mir-work, on `retained` (whose MirLowered products it reuses)
    /// or on a fresh executor: the body (or the capacity crossing) and the request's mir-work.
    let loweringWith (wrap: MirWork -> MirWork) maximum prefix (retained: QueryExecutor option) builtins hir =
        let queries = retained |> Option.defaultWith (fun () -> executor maximum)
        queries.BeginRequest()

        let mutable body = None

        let result =
            queries.Evaluate(
                // One stage key, as the driver's: a crossing's key is equal fresh and reused. Each
                // request lowers again (`current` accepts no retained value of the stage itself).
                QueryKey.create<int> "lowering",
                CancellationToken.None,
                (fun () ->
                    for _ in 1L .. prefix do
                        queries.CheckWork(CancellationToken.None, "mir-work", maximum)

                    let work =
                        MirWork.ofExecutor
                            queries
                            CancellationToken.None
                            "test"
                            true
                            (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", maximum))
                            ignore
                        |> wrap

                    body <- Some(Pipeline.lowerWithWork work builtins hir)
                    (Ok 0: Result<int, string>)),
                ContentHash.ofString << string,
                QueryAccounting.Demand,
                QueryTransience.Scope,
                (fun _ -> false),
                // The lowering stage owns its work, as the driver's phases do (DK1, R123): a
                // crossing names it on every route, whether a family product was demanded or not.
                ownsWork = true
            )

        let work =
            queries.Statistics().RequestWork
            |> Map.tryFind "mir-work"
            |> Option.defaultValue 0L

        match result with
        | Ok _ -> Ok(body.Value, work)
        | Error(Capacity capacity) -> Error capacity
        | Error other -> failwithf "unexpected lowering outcome %A" other

    let lowering maximum prefix retained builtins hir =
        loweringWith id maximum prefix retained builtins hir

    /// `work` counting the family products it demands (computed or reused).
    let countingDemands (demands: int ref) (work: MirWork) =
        { work with
            Families =
                { new IMirFamilies with
                    member _.Retained = work.Families.Retained

                    member _.Product<'T>
                        (key: unit -> string, compute: unit -> 'T, fingerprint: 'T -> ContentHash, ?current: 'T -> bool)
                        =
                        demands.Value <- demands.Value + 1
                        work.Families.Product(key, compute, fingerprint, ?current = current)

                    member _.MarkTransient() = work.Families.MarkTransient()
                    member _.Count name = work.Families.Count name } }

    /// The request limit of the lowering tests.
    let maximum = 1000000

    /// A source's verified HIR and an executor that retains its MirLowered products from one
    /// lowering under a request capped at `maximum` (a replay keeps the cap it was recorded under,
    /// so a seed and its reuse share the request limits, as one host's requests do, R74).
    let seeded source =
        let binder = QueryExecutor(retained = true)
        binder.BeginRequest()
        let context = Helpers.semanticContext ()

        let reuse: BodyReuseInputs =
            { Queries = binder
              Cancellation = CancellationToken.None
              Package = "mir-work-tests"
              Environment = "fresh-observed-hir" }

        let bound =
            try
                Assert.Empty(binder.Records())
                Assert.Equal(0L, binder.Statistics().CacheHits)

                Helpers.parse source
                |> Binding.bindPackageModuleObserving (fun _ _ -> ()) (Some reuse) "" None context
                |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
                |> Helpers.get
            finally
                binder.Release()

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        Assert.NotEmpty((Hir.value hir).SourceCoordinates.Own)
        let retained = retainedExecutor maximum

        lowering maximum 0L (Some retained) builtins hir
        |> Result.defaultWith (failwithf "seed lowering crossed %A")
        |> ignore

        builtins, hir, Some retained

    /// The work traces of a whole compilation session's MIR phases, in phase order.
    let sessionTraces (session: CompilerSession) =
        let ready = session.Mir() |> Helpers.get

        [ session.MirGeneric() |> Helpers.get |> Pipeline.workTrace
          session.InstantiatedMir() |> Helpers.get |> Pipeline.workTrace
          session.SpecializedMir() |> Helpers.get |> Pipeline.workTrace
          session.PrimitiveMir() |> Helpers.get |> Pipeline.workTrace
          Pipeline.verifiedWorkTrace ready ]

    /// The phases' traces replayed, in order, in a fresh request: its request work.
    let replayed (traces: MirWorkTrace list) =
        let queries = QueryExecutor()

        queries.Evaluate(
            QueryKey.create<int> "replay",
            CancellationToken.None,
            (fun () ->
                for trace in traces do
                    queries.ReplayWorkOrRaise(CancellationToken.None, trace.Phase)

                Ok 0),
            ContentHash.ofString << string
        )
        |> Helpers.get
        |> ignore

        queries.Statistics().RequestWork

    /// The composition properties of one session's traces.
    let checkSession name (session: CompilerSession) =
        let traces = sessionTraces session
        let generic = traces.Head

        // Lowering is segmented completely: one segment per template and body, in HIR order, then
        // await planning and contract inference.
        Assert.Equal<WorkCharge list>(coalesce generic.Phase, coalesce (segmentCharges generic))

        let owners = generic.Segments |> List.map _.Owner

        Assert.Equal<MirWorkOwner list>(
            [ ProgramWork "await-plans"; ProgramWork "contracts" ],
            owners
            |> List.filter (function
                | ProgramWork _ -> true
                | FunctionWork _ -> false)
        )

        let functions =
            owners
            |> List.choose (function
                | FunctionWork functionId -> Some functionId
                | ProgramWork _ -> None)

        Assert.Equal(functions.Length, functions |> List.distinct |> List.length)

        // A later phase's segments never charge more than the phase.
        for trace in traces do
            for limit in [ "mir-work"; "verify-work" ] do
                Assert.True(
                    total limit (segmentCharges trace) <= total limit trace.Phase,
                    $"{name}: segments exceed their phase's {limit}"
                )

        // The phases are the request's whole MIR work, and replaying them reproduces it.
        let request = session.Queries.Statistics().RequestWork
        let replayed = replayed traces

        for limit in [ "mir-work"; "verify-work" ] do
            let phases = traces |> List.sumBy (fun trace -> total limit trace.Phase)
            let charged = request |> Map.tryFind limit |> Option.defaultValue 0L
            Assert.True((phases = charged), $"{name}: {limit} phases {phases}, request {charged}")
            Assert.Equal(charged, replayed |> Map.tryFind limit |> Option.defaultValue 0L)

        Assert.True(total "mir-work" generic.Phase > 0L, $"{name}: lowering charged no mir-work")

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirWork")>]
type MirWorkTests() =
    // Pattern-bearing bodies: lowering charges mir-work for pattern variants and coverage.
    static let patterns =
        "module Main; func Keep[T](take value: T, flag: i32): T { let kept = value; let level = match flag { 1 => 1, other => other + 1, }; _ = level; return kept; } func Level(flag: i32): i32 { return match flag { 0 => 7, 1 => 9, other => other, }; } export func Main(): i32 { return Keep(Level(1) + 33, 1); }"

    [<Fact>]
    member _.``a retained lowering of pattern-bearing bodies charges what recomputing charges``() =
        let builtins, hir, seed = MirWorkCheck.seeded patterns

        let fresh, freshWork =
            MirWorkCheck.lowering MirWorkCheck.maximum 0L None builtins hir |> Helpers.get

        let reused, reusedWork =
            MirWorkCheck.lowering MirWorkCheck.maximum 0L seed builtins hir |> Helpers.get

        // Every body is reused, and the reuse replays the work its lowering charged (at
        // 68061041 the reused candidate charged only contract inference).
        Assert.True(freshWork > 0L)
        Assert.Equal(freshWork, reusedWork)
        Assert.Equal(Pipeline.workTrace fresh, Pipeline.workTrace reused)
        Assert.Equal(Pipeline.fingerprint fresh, Pipeline.fingerprint reused)

    // BORROW-CLOSEOUT-002 C9 IO-1 (CO-R82 (2), mirWork-exact): operand origins are
    // recorded by this lowering (non-empty below), yet the phase's work trace is
    // exactly what a retained reuse replays and the declaration digest is the same
    // with the origins stripped: no work charge and no digest input reads them.
    // MirVerifierTests pins that no fact producer names them at all.
    [<Fact>]
    member _.``operand origins leave the lowering work trace and declaration digest exact``() =
        let source =
            "module Main; func Keep(v: i32): i32 { return v; } func Level(flag: i32): i32 { return match flag { 0 => 7, other => other, }; } func Add(a: i32, b: i32): i32 { return a + b; } export func Main(): i32 { return Add(Keep(Level(40)), Keep(2)); }"

        let builtins, hir, seed = MirWorkCheck.seeded source

        let fresh, freshWork =
            MirWorkCheck.lowering MirWorkCheck.maximum 0L None builtins hir |> Helpers.get

        let reused, reusedWork =
            MirWorkCheck.lowering MirWorkCheck.maximum 0L seed builtins hir |> Helpers.get

        let mutable lowered: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                lowered <- Some body
                body)
            fresh
        |> Helpers.get

        let lowered = lowered.Value
        Assert.NotEmpty(lowered.OperandOrigins)
        Assert.True(freshWork > 0L)
        Assert.Equal(freshWork, reusedWork)
        Assert.Equal(Pipeline.workTrace fresh, Pipeline.workTrace reused)

        Assert.Equal(
            MirAdmission.declarationDigest { lowered with OperandOrigins = [] },
            MirAdmission.declarationDigest lowered
        )

    [<Fact>]
    member _.``a capacity crossing in lowering is the same fresh and reused``() =
        let builtins, hir, seed = MirWorkCheck.seeded patterns
        let maximum = MirWorkCheck.maximum

        let fresh, total = MirWorkCheck.lowering maximum 0L None builtins hir |> Helpers.get

        let functionSegments =
            (Pipeline.workTrace fresh).Segments
            |> List.filter (fun segment ->
                match segment.Owner with
                | FunctionWork _ -> true
                | ProgramWork _ -> false)

        let lowered =
            functionSegments |> List.collect _.Charges |> MirWorkCheck.total "mir-work"

        Assert.True(lowered > 1L, "the bodies' lowering charges mir-work")

        // Earlier work of the request moves the crossing to the lowering's unit `crossing`: its
        // first unit, the middle and the last unit of the bodies' lowering (replayed when reused),
        // the first unit after them and the phase's last unit.
        let room = int64 maximum - total

        for crossing in [ 1L; lowered / 2L; lowered; min (lowered + 1L) total; total ] do
            let prefix = room + total - crossing + 1L
            let freshCrossing = MirWorkCheck.lowering maximum prefix None builtins hir
            let demands = ref 0

            let reusedCrossing =
                MirWorkCheck.loweringWith (MirWorkCheck.countingDemands demands) maximum prefix seed builtins hir

            match freshCrossing, reusedCrossing with
            | Error fresh, Error reused ->
                Assert.Equal(fresh, reused)
                Assert.Equal("mir-work", fresh.Limit)
                Assert.Equal(int64 maximum + 1L, reused.Observed)

                // A crossing inside the bodies' lowering is raised by the product whose replay
                // crosses: no later body is demanded after it.
                if crossing <= lowered then
                    let crossingBody =
                        functionSegments
                        |> List.scan (fun charged segment -> charged + MirWorkCheck.total "mir-work" segment.Charges) 0L
                        |> List.tail
                        |> List.findIndex (fun charged -> charged >= crossing)

                    Assert.Equal(crossingBody + 1, demands.Value)
            | other -> failwithf "unit %d: expected both to cross, got %A" crossing other

        Assert.True((MirWorkCheck.lowering maximum room seed builtins hir).IsOk)

    [<Fact>]
    member _.``each phase's segments compose the request's MIR work for bsum``() =
        let repository = Helpers.repositoryRoot System.AppContext.BaseDirectory

        Helpers.withArtifactRoot "mir-work-bsum" (fun root ->
            // A private copy of the sources, so the program's authority grant stays out of the tree.
            let copy (source: string) (target: string) =
                for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
                    let relative = Path.GetRelativePath(source, file)

                    let generated =
                        relative.Split([| '\\'; '/' |])
                        |> Array.exists (fun part -> part = ".buk" || part = "bin" || part = "obj")

                    if not generated && Path.GetFileName file <> "buk.lock" then
                        let destination = Path.Combine(target, relative)
                        Directory.CreateDirectory(Path.GetDirectoryName destination) |> ignore
                        File.Copy(file, destination, true)

            copy (Path.Combine(repository, "lib")) (Path.Combine(root, "lib"))
            copy (Path.Combine(repository, "dogfood", "bsum")) (Path.Combine(root, "dogfood", "bsum"))
            let manifest = Path.Combine(root, "dogfood", "bsum", "buk.toml")

            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

            let session, _ = PackageCompilation.createSession manifest |> Helpers.get
            MirWorkCheck.checkSession "bsum" session)

    [<Fact>]
    member _.``each phase's segments compose the request's MIR work for a corpus sample``() =
        for path in PrimitiveParity.golden "t1-4" |> Map.keys |> Seq.truncate 6 do
            PrimitiveParity.caseSession "mir-work" path (MirWorkCheck.checkSession path)

    [<Fact>]
    member _.``a nested segment captures its own charges and only the outermost segment is recorded``() =
        let queries = QueryExecutor()

        let check () =
            queries.CheckWork(CancellationToken.None, "mir-work", 1000)

        let mutable nested = []
        let mutable trace = MirWork.empty

        queries.Evaluate(
            QueryKey.create<int> "nested",
            CancellationToken.None,
            (fun () ->
                let work =
                    MirWork.ofExecutor queries CancellationToken.None "test" true check ignore

                let (), phase =
                    MirWork.phase work (fun recorder ->
                        MirWork.segment recorder (ProgramWork "outer") (fun () ->
                            check ()

                            let (), charges =
                                MirWork.segmentWithCharges
                                    recorder
                                    (FunctionWork(
                                        FunctionKeys.declared (
                                            StableKey.create "test/main/function/Main"
                                            |> Result.defaultWith invalidOp
                                        )
                                    ))
                                    (fun () ->
                                        check ()
                                        check ())

                            nested <- charges
                            check ()))

                trace <- phase
                (Ok 0: Result<int, string>)),
            ContentHash.ofString << string
        )
        |> Helpers.get
        |> ignore

        // The nested product keeps its charges for an exact replay; its work belongs to the open
        // segment, the only one recorded.
        Assert.Equal(2L, MirWorkCheck.total "mir-work" nested)
        Assert.Equal<MirWorkOwner list>([ ProgramWork "outer" ], trace.Segments |> List.map _.Owner)
        Assert.Equal(4L, MirWorkCheck.total "mir-work" trace.Segments.Head.Charges)
        Assert.Equal(4L, MirWorkCheck.total "mir-work" trace.Phase)

    // One batch under a request capped at `maximum`, dispatched at `jobs`: its outcome, phase
    // trace and terminal request work. Input n charges n units, so the serial prefix totals are
    // 1, 3, 6, 10, 15, 21 and a cap of 7 crosses inside the fourth input.
    static member private batch maximum jobs =
        let queries = MirWorkCheck.executor maximum
        queries.BeginRequest()
        let mutable trace = MirWork.empty

        let result =
            queries.Evaluate(
                QueryKey.create<int list> "batch",
                CancellationToken.None,
                (fun () ->
                    let work =
                        { MirWork.ofExecutor
                              queries
                              CancellationToken.None
                              "test"
                              true
                              (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", maximum))
                              ignore with
                            Jobs = jobs }

                    let values, phase =
                        MirWork.phase work (fun recorder ->
                            MirWork.segment recorder (ProgramWork "batch") (fun () ->
                                MirWork.mapCanonical work [ 1..6 ] (fun worker n ->
                                    for _ in 1..n do
                                        worker.Check()

                                    n * 10)))

                    trace <- phase
                    (Ok values: Result<int list, string>)),
                ContentHash.ofString << string
            )

        let requestWork =
            queries.Statistics().RequestWork
            |> Map.tryFind "mir-work"
            |> Option.defaultValue 0L

        result, trace, requestWork

    [<Fact>]
    member _.``a parallel batch replays its charges canonically at every job width``() =
        let expected, expectedTrace, expectedWork = MirWorkTests.batch 1000 1
        Assert.Equal("Ok [10; 20; 30; 40; 50; 60]", sprintf "%A" expected)
        Assert.Equal(21L, expectedWork)

        for jobs in [ 2; 8 ] do
            let actual, trace, work = MirWorkTests.batch 1000 jobs
            Assert.Equal(sprintf "%A" expected, sprintf "%A" actual)
            Assert.Equal(expectedWork, work)

            Assert.Equal<WorkCharge list>(MirWorkCheck.coalesce expectedTrace.Phase, MirWorkCheck.coalesce trace.Phase)

            Assert.Equal<MirWorkOwner list>([ ProgramWork "batch" ], trace.Segments |> List.map _.Owner)

            Assert.Equal(21L, MirWorkCheck.total "mir-work" trace.Segments.Head.Charges)

    [<Fact>]
    member _.``INT-1 cancellation-only work charges nothing at any job width``() =
        // A physical compile outside an aggregate session checks cancellation only, so its
        // serial execution charges no mir-work. Dispatch must not invent charges the caller
        // then replays: results stay, request work and traces stay empty at every width.
        for jobs in [ 1; 2; 8 ] do
            let queries = MirWorkCheck.executor 1000
            queries.BeginRequest()

            let result =
                queries.Evaluate(
                    QueryKey.create<int list * int list> "int1-cancellation-only",
                    CancellationToken.None,
                    (fun () ->
                        let work =
                            { MirWork.ofExecutor queries CancellationToken.None "test" false ignore ignore with
                                Jobs = jobs }

                        let batched, _ =
                            MirWork.phase work (fun _ ->
                                MirWork.mapCanonical work [ 1..6 ] (fun worker n ->
                                    for _ in 1..n do
                                        worker.Check()

                                    n * 10))

                        let speculated =
                            MirWorkSpeculation.map work [ 1..6 ] (fun worker n ->
                                for _ in 1..n do
                                    worker.Check()

                                n * 10)

                        for speculation in speculated do
                            Assert.Empty speculation.Charges
                            work.Traces.Replay speculation.Charges

                        let speculated =
                            speculated
                            |> List.map (fun speculation ->
                                match speculation.Outcome with
                                | Choice1Of2 value -> value
                                | Choice2Of2 failure ->
                                    failure.Throw()
                                    0)

                        (Ok(batched, speculated): Result<int list * int list, string>)),
                    ContentHash.ofString << string
                )

            Assert.Equal("Ok ([10; 20; 30; 40; 50; 60], [10; 20; 30; 40; 50; 60])", sprintf "%A" result)
            Assert.Empty(queries.Statistics().RequestWork)

    [<Fact>]
    member _.``a capacity crossing inside a parallel batch is the serial crossing at every job width``() =
        let expected, _, expectedWork = MirWorkTests.batch 7 1

        match expected with
        | Error(Capacity _) -> ()
        | other -> Assert.Fail(sprintf "expected a capacity crossing, got %A" other)

        // The cap is 7 and the crossing unit is the eighth charged unit, inside input four.
        Assert.Equal(8L, expectedWork)

        for jobs in [ 2; 8 ] do
            let actual, _, work = MirWorkTests.batch 7 jobs
            Assert.Equal(sprintf "%A" expected, sprintf "%A" actual)
            Assert.Equal(expectedWork, work)

    // One speculation over the same inputs as `batch` (input n charges n units), dispatched at
    // `jobs` under a request capped at `maximum`: its outcomes in canonical order, each
    // outcome's charge total, the phase trace, and the terminal request work. With `replay`,
    // the caller replays every outcome's charges in input order before collecting the values,
    // as a validated contract batch does inside its product; without it, nothing is charged.
    static member private speculate maximum jobs replay =
        let queries = MirWorkCheck.executor maximum
        queries.BeginRequest()
        let mutable trace = MirWork.empty

        let result =
            queries.Evaluate(
                QueryKey.create<int list * int64 list> "speculation",
                CancellationToken.None,
                (fun () ->
                    let work =
                        { MirWork.ofExecutor
                              queries
                              CancellationToken.None
                              "test"
                              true
                              (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", maximum))
                              ignore with
                            Jobs = jobs }

                    let values, phase =
                        MirWork.phase work (fun recorder ->
                            MirWork.segment recorder (ProgramWork "speculation") (fun () ->
                                let speculations =
                                    MirWorkSpeculation.map work [ 1..6 ] (fun worker n ->
                                        for _ in 1..n do
                                            worker.Check()

                                        n * 10)

                                let totals =
                                    speculations
                                    |> List.map (fun speculation ->
                                        MirWorkCheck.total "mir-work" speculation.Charges)

                                if replay then
                                    for speculation in speculations do
                                        work.Traces.Replay speculation.Charges

                                let values =
                                    speculations
                                    |> List.map (fun speculation ->
                                        match speculation.Outcome with
                                        | Choice1Of2 value -> value
                                        | Choice2Of2 failure ->
                                            failure.Throw()
                                            0)

                                values, totals))

                    trace <- phase
                    (Ok values: Result<int list * int64 list, string>)),
                ContentHash.ofString << string
            )

        let requestWork =
            queries.Statistics().RequestWork
            |> Map.tryFind "mir-work"
            |> Option.defaultValue 0L

        result, trace, requestWork

    [<Fact>]
    member _.``speculation returns canonical outcomes and charges and replays nothing at every job width``() =
        for jobs in [ 1; 2; 8 ] do
            let actual, trace, work = MirWorkTests.speculate 1000 jobs false
            Assert.Equal("Ok ([10; 20; 30; 40; 50; 60], [1L; 2L; 3L; 4L; 5L; 6L])", sprintf "%A" actual)
            Assert.Equal(0L, work)
            Assert.Equal(0L, MirWorkCheck.total "mir-work" trace.Phase)
            Assert.Equal(0L, MirWorkCheck.total "mir-work" trace.Segments.Head.Charges)

    [<Fact>]
    member _.``replaying accepted speculation charges crosses capacity at the serial unit at every job width``() =
        let expected, _, expectedWork = MirWorkTests.batch 7 1

        let expectedCapacity =
            match expected with
            | Error(Capacity capacity) -> capacity
            | other -> failwithf "expected the serial batch to cross capacity, got %A" other

        for jobs in [ 1; 2; 8 ] do
            let actual, _, work = MirWorkTests.speculate 7 jobs true

            match actual with
            | Error(Capacity capacity) ->
                // The helpers' query keys differ by name; the crossing itself (limit,
                // maximum, observed unit) and the terminal work are the shared contract.
                Assert.Equal<QueryCapacity>(
                    { expectedCapacity with
                        Key = capacity.Key },
                    capacity
                )
            | other -> Assert.Fail(sprintf "expected a capacity crossing, got %A" other)

            Assert.Equal(expectedWork, work)

    [<Fact>]
    member _.``speculation captures a failure with its charges and charges nothing for it at every job width``() =
        for jobs in [ 1; 2; 8 ] do
            let queries = MirWorkCheck.executor 1000
            queries.BeginRequest()

            let speculations =
                queries.Evaluate(
                    QueryKey.create<MirWorkSpeculation<int> list> "speculation-failure",
                    CancellationToken.None,
                    (fun () ->
                        let work =
                            { MirWork.ofExecutor
                                  queries
                                  CancellationToken.None
                                  "test"
                                  true
                                  (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", 1000))
                                  ignore with
                                Jobs = jobs }

                        (Ok(
                            MirWorkSpeculation.map work [ 1; 2; 3 ] (fun worker n ->
                                worker.Check()
                                worker.Check()

                                if n = 2 then invalidOp "speculative failure" else n * 10)
                        )
                        : Result<MirWorkSpeculation<int> list, string>)),
                    (fun _ -> ContentHash.ofString "speculation-failure")
                )

            match speculations with
            | Ok [ first; second; third ] ->
                match first.Outcome with
                | Choice1Of2 value -> Assert.Equal(10, value)
                | Choice2Of2 _ -> Assert.Fail("expected the first outcome to succeed")

                Assert.Equal(2L, MirWorkCheck.total "mir-work" first.Charges)

                match second.Outcome with
                | Choice2Of2 failure ->
                    Assert.Contains("speculative failure", failure.SourceException.Message)
                    Assert.Equal(2L, MirWorkCheck.total "mir-work" second.Charges)
                | Choice1Of2 value -> Assert.Fail(sprintf "expected a captured failure, got %A" value)

                match third.Outcome with
                | Choice1Of2 value -> Assert.Equal(30, value)
                | Choice2Of2 _ -> Assert.Fail("expected the third outcome to succeed")

                Assert.Equal(2L, MirWorkCheck.total "mir-work" third.Charges)
            | other -> Assert.Fail(sprintf "expected three speculation outcomes, got %A" other)

            let requestWork =
                queries.Statistics().RequestWork
                |> Map.tryFind "mir-work"
                |> Option.defaultValue 0L

            Assert.Equal(0L, requestWork)
