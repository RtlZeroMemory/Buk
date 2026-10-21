// What this file is:
// Per-bundle import-facts parity tests of PERF-PRODUCTS-001 T2.1. `ImportFactsTests` is one xUnit class.
// What it does:
// Builds a pinned sample of 30 corpus cases and bsum, Rift and Weave twice in one process through
// one private library memo and compares, for both builds, the root's selected imported declarations
// and loaded generic capsules, every published `.bki` payload, object and executable, and a failing
// case's rendered diagnostics with the golden `tests/fixtures/perf-parity/t2-1.json`. Drives the
// import-facts role directly: warm hits and replayed observations, concurrent consumers with different
// demands, key sensitivity (also through one table across triples and across admissions), failures
// and cancellations that retain nothing, the single-flight table's bounds, the capacity/diagnostic
// bypass, and a build served from the role.
// Why and how:
// Sharing per-bundle import facts across the compiles of a process must not change a byte (plan
// section 5, ruling R7). The golden was captured at the parent commit with this same test:
// BUK_PARITY_CAPTURE=<directory> writes one JSON per case there instead of comparing. The memo is
// private to this class, so the second build of a row is always served warm while the first sees
// whatever the earlier rows left.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

module internal ImportFactsParity =
    let private sha256 (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    /// The one memo of the parity rows: Std compiles once, later rows and builds reuse it.
    let memo =
        lazy (LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity)

    let session manifest =
        PackageCompilation.createSessionWithPolicyMeasured
            (BuildRequest.ofProcess ())
            QueryLimits.defaults
            manifest
            true

    /// The root's selected imported declaration keys and loaded capsule hashes, in preparation order.
    let selection memo case manifest =
        let value =
            session manifest
            |> Result.bind (fun (session: CompilerSession, _) ->
                PackageCompilation.consumerImports
                    memo
                    (BuildRequest.ofProcess ())
                    QueryLimits.defaults
                    (QueryExecutor(QueryLimits.defaults, measure = false))
                    session.Snapshot
                    (FfiBindgen.captureAuthorities (BuildRequest.ofProcess ()) QueryLimits.defaults session.Snapshot))
            |> function
                | Ok(_, prepared) ->
                    let declarations =
                        prepared.Compilation.Contracts |> List.map (_.DeclarationKey >> StableKey.value)

                    let capsules =
                        prepared.Compilation.Generics |> List.map (_.Hash >> ContentHash.value)

                    let authorities =
                        prepared.Compilation.GenericAuthorities
                        |> List.map (Projection.capsuleFacts >> _.Hash >> ContentHash.value)

                    String.concat "\n" (declarations @ [ "--" ] @ capsules @ [ "--" ] @ authorities)
                | Error failure -> failwithf "%s: import preparation failed: %A" case failure

        let hash = sha256 value
        // BUK_PARITY_RENDER (BP-R258/BP-R259f): the selection text this row hashes.
        ParityRender.write "t2-1" $"{case}/selection" hash value
        [| $"{case}/selection", hash |]

    /// Builds into `output` through memo: published files on success, rendered diagnostics otherwise.
    let build memo case root manifest output =
        match
            NativeBuild.buildWithSessionMeasured
                memo
                { Inspect = false }
                (session manifest)
                true
                output
                WorkMeasure.Unmeasured
        with
        | Ok _ -> NativeOutputParity.fileHashes case output
        | Error(Helpers.DiagnosedIn(sources, diagnostics), _) ->
            [| $"{case}/diagnostics", sha256 (Corpus.describe root sources diagnostics) |]
        | Error(failure, _) -> [| $"{case}/failure", sha256 $"%A{failure}" |]

    /// Compares one case's hashes with the T2.1 golden, or writes them under BUK_PARITY_CAPTURE.
    let check case (actual: (string * string) array) =
        let actual =
            actual
            |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                NativeOutputParity.golden (repository ()) "t2-1"
                |> Seq.filter (fun entry -> entry.Key.StartsWith(case + "/", StringComparison.Ordinal))
                |> Seq.map (fun entry -> entry.Key, entry.Value)
                |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            Assert.NotEmpty expected
            Assert.Equal<(string * string) array>(expected, actual)
        | directory ->
            Directory.CreateDirectory directory |> ignore
            let values = Dictionary<string, string>(StringComparer.Ordinal)

            for key, value in actual do
                values[key] <- value

            File.WriteAllText(
                Path.Combine(directory, case.Replace('/', '_') + ".json"),
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )

    /// Builds the case twice through memo; both builds and the selection must equal the golden.
    let twice memo case root manifest =
        let first = build memo case root manifest (Path.Combine(root, "out-first"))
        let second = build memo case root manifest (Path.Combine(root, "out-second"))
        Assert.Equal<(string * string) array>(first, second)
        Array.append (selection memo case manifest) first

module internal ImportFactsFixture =
    let queries () =
        QueryExecutor(QueryLimits.defaults, measure = true)

    let calls (queries: QueryExecutor) name =
        queries.PhaseRecords()
        |> List.tryFind (fun phase -> phase.Name = name)
        |> Option.map _.CallCount
        |> Option.defaultValue 0L

    let misses queries = calls queries "import-facts-miss"
    let indexMisses queries = calls queries "import-index-miss"
    let indexHits queries = calls queries "import-index-hit"
    let hits queries = calls queries "import-facts-hit"

    let host () = Target.admittedHost () |> Helpers.get

    let otherTarget () =
        let host = host ()
        Target.admittedTargets |> List.find (fun target -> target.Triple <> host.Triple)

    /// The fixture bundle at path admitted under the test trust: one immutable admission.
    let admit path =
        Projection.readImage path
        |> Result.bind (
            Projection.admissionInputs ProjectionFixture.verifier ProjectionFixture.package ProjectionFixture.cohort
            >> Projection.admit
        )
        |> Helpers.get

    /// A fresh consumer of the admission with its own handle and catalog.
    let consumer admitted =
        SourceFreeDependencies.rehydrateSourceFreeDependency
            (SemanticContext.create ())
            ProjectionFixture.cohort
            (Projection.consume admitted)

    let overlay facts cancellation queries target dependency =
        SourceFreeCompilationHost.dependencyOverlay
            (WorkerBudget.create 1 1)
            facts
            cancellation
            queries
            target
            ([], dependency)

    let sections (dependency: SourceFreeDependency) =
        Service.dependencyLoadedSections dependency

    let table () : SingleFlightLru.Table<SourceFreeCompilationHost.BundleImportFacts> = SingleFlightLru.create 4

    // The controlled miss owns the real gate before requesting a permit; every caller uses its actual wait path.
    let suspendedGate capacity value table key (request: WorkerBudget -> CancellationToken -> unit) =
        let timeout = TimeSpan.FromSeconds 10.0
        let workers = WorkerBudget.create 8 capacity
        use ownerEntered = new ManualResetEventSlim(false)
        use releaseOwner = new ManualResetEventSlim(false)
        use callers = new CountdownEvent(capacity)
        use stop = new CancellationTokenSource()
        let mutable misses = 0
        let mutable actions = 0

        let owner =
            Helpers.dedicated (fun () ->
                SingleFlightLru.obtain table CancellationToken.None (fun wait -> wait ()) key Ok (fun () ->
                    Interlocked.Increment(&misses) |> ignore
                    ownerEntered.Set()
                    Assert.True(releaseOwner.Wait timeout)

                    Ok(
                        workers.Run(
                            CancellationToken.None,
                            fun () ->
                                Interlocked.Increment(&actions) |> ignore
                                value
                        )
                    )))

        let waiters =
            Array.init capacity (fun _ ->
                Helpers.dedicated (fun () ->
                    Assert.True(ownerEntered.Wait timeout)

                    workers.Run(
                        stop.Token,
                        fun () ->
                            callers.Signal() |> ignore
                            request workers stop.Token
                    )))

        let tasks () =
            Seq.append (waiters |> Seq.map (fun task -> task :> Task)) [ owner :> Task ]

        let cleanup completed =
            releaseOwner.Set()

            if not completed then
                stop.Cancel()

        Helpers.runGated timeout tasks cleanup (fun () ->
            Assert.True(callers.Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> workers.Active = 0), timeout))
            releaseOwner.Set()
            Assert.True(Task.WhenAll(waiters).Wait timeout)
            Assert.True(owner.Wait timeout)
            Assert.Equal(Ok value, owner.GetAwaiter().GetResult())
            Task.WhenAll(waiters).GetAwaiter().GetResult() |> ignore)

        Assert.Equal(1, misses)
        Assert.Equal(1, actions)
        Assert.Equal(1, SingleFlightLru.count table)
        Assert.Equal(0, workers.Active)
        Assert.InRange(workers.Peak, 1, capacity)

        Assert.Equal(
            Ok value,
            SingleFlightLru.obtain table CancellationToken.None (fun wait -> wait ()) key Ok (fun () ->
                failwith "retry recomputed")
        )

    // The fixture with different tooling text: different image bytes that still admit.
    let emitVariant path =
        let input = ProjectionFixture.input ()

        Projection.emit
            ProjectionFixture.trust
            path
            { input with
                Tooling =
                    Some(Projection.toolingCompanion [ ProjectionFixture.cell, "export struct Cell { Value: i32; } " ]) }
        |> Helpers.get
        |> ignore

[<Trait("Slice", "projection")>]
[<Trait("Category", "ImportFacts")>]
type ImportFactsTests() =

    [<Theory; InlineData(1); InlineData(2); Trait("Category", "Concurrency")>]
    member _.``actual import facts waits surrender their injected request budget``(capacity: int) =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let target = ImportFactsFixture.host ()
            let seed = ImportFactsFixture.table ()

            let identity =
                Projection.admittedIdentity (Projection.admission (Projection.consume admitted))
                |> Option.get

            let key =
                SourceFreeCompilationHost.importFactsKey
                    CompilerBuildIdentity.value.Value
                    identity
                    target.Triple
                    ProjectionFixture.cohort

            SourceFreeCompilationHost.dependencyOverlay
                (WorkerBudget.create 1 1)
                (Some seed)
                CancellationToken.None
                (ImportFactsFixture.queries ())
                target
                ([], ImportFactsFixture.consumer admitted)
            |> Helpers.get
            |> ignore

            let value =
                SingleFlightLru.obtain seed CancellationToken.None (fun wait -> wait ()) key Ok (fun () ->
                    failwith "seed missing")
                |> Helpers.get

            let table = ImportFactsFixture.table ()

            ImportFactsFixture.suspendedGate capacity value table key (fun workers token ->
                let queries = ImportFactsFixture.queries ()

                let actual =
                    SourceFreeCompilationHost.dependencyOverlay
                        workers
                        (Some table)
                        token
                        queries
                        target
                        ([], ImportFactsFixture.consumer admitted)
                    |> Helpers.get

                Assert.Equal(value.Overlay, actual)
                Assert.Equal(1L, ImportFactsFixture.hits queries)
                Assert.Equal(0L, ImportFactsFixture.misses queries)))

    [<Theory; InlineData(1); InlineData(2); Trait("Category", "Concurrency")>]
    member _.``actual selection index waits carry and surrender their injected request budget``(capacity: int) =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let target = ImportFactsFixture.host ()

            let seed: SingleFlightLru.Table<SourceFreeDependencies.BundleSelectionIndex> =
                SingleFlightLru.create 4

            let identity =
                Projection.admittedIdentity (Projection.admission (Projection.consume admitted))
                |> Option.get

            let key =
                SourceFreeDependencies.selectionIndexKey CompilerBuildIdentity.value.Value identity

            let prepare workers table token queries =
                SourceFreeCompilationHost.prepareConsumerImports
                    workers
                    { SourceFreeCompilationHost.noImportReuse with
                        Indexes = Some table }
                    token
                    queries
                    target
                    (None, None, None)
                    ([ [ ProjectionFixture.map; ProjectionFixture.cell ], ImportFactsFixture.consumer admitted ],
                     ImportedNameSelection.empty)

            let expected =
                prepare (WorkerBudget.create 1 1) seed CancellationToken.None (ImportFactsFixture.queries ())
                |> Helpers.get

            let value =
                SingleFlightLru.obtain seed CancellationToken.None (fun wait -> wait ()) key Ok (fun () ->
                    failwith "seed missing")
                |> Helpers.get

            let table: SingleFlightLru.Table<SourceFreeDependencies.BundleSelectionIndex> =
                SingleFlightLru.create 4

            ImportFactsFixture.suspendedGate capacity value table key (fun workers token ->
                let queries = ImportFactsFixture.queries ()
                let actual = prepare workers table token queries |> Helpers.get
                Assert.Equal(expected.Selection, actual.Selection)
                Assert.Equal<_ list>(expected.Compilation.Contracts, actual.Compilation.Contracts)
                Assert.Equal(1L, ImportFactsFixture.indexHits queries)
                Assert.Equal(0L, ImportFactsFixture.indexMisses queries)))

    [<Theory; InlineData(1); InlineData(2); Trait("Category", "Concurrency")>]
    member _.``actual import layer waits surrender their injected request budget``(capacity: int) =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let target = ImportFactsFixture.host ()

            let seed: SingleFlightLru.Table<SourceFreeCompilationHost.ConsumerImportLayer> =
                SingleFlightLru.create 4

            let dependency = ImportFactsFixture.consumer admitted

            let prepare workers table token queries =
                SourceFreeCompilationHost.prepareConsumerImports
                    workers
                    { SourceFreeCompilationHost.noImportReuse with
                        Layers = Some table }
                    token
                    queries
                    target
                    (None, None, None)
                    ([ [ ProjectionFixture.map; ProjectionFixture.cell ], dependency ], ImportedNameSelection.empty)

            let expected =
                prepare (WorkerBudget.create 1 1) seed CancellationToken.None (ImportFactsFixture.queries ())
                |> Helpers.get

            let key =
                SourceFreeCompilationHost.importLayerKey
                    CompilerBuildIdentity.value.Value
                    (None, None, None)
                    expected.Selection

            let value =
                SingleFlightLru.obtain seed CancellationToken.None (fun wait -> wait ()) key Ok (fun () ->
                    failwith "seed missing")
                |> Helpers.get

            let table: SingleFlightLru.Table<SourceFreeCompilationHost.ConsumerImportLayer> =
                SingleFlightLru.create 4

            ImportFactsFixture.suspendedGate capacity value table key (fun workers token ->
                let queries = ImportFactsFixture.queries ()
                let actual = prepare workers table token queries |> Helpers.get
                Assert.Equal(expected.Selection, actual.Selection)
                Assert.Same(value.Prepared, actual.Prepared)
                Assert.Equal(1L, ImportFactsFixture.calls queries "import-layer-hit")
                Assert.Equal(0L, ImportFactsFixture.calls queries "import-layer-miss")))

    [<Fact; Trait("Category", "Projection")>]
    member _.``whole import layers share prepared declarations after current loads and isolate each binding``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let table = SingleFlightLru.create 4

            let reuse =
                { SourceFreeCompilationHost.noImportReuse with
                    Layers = Some table }

            let prepare reuse =
                let dependency = ImportFactsFixture.consumer admitted
                let queries = ImportFactsFixture.queries ()

                let prepared =
                    SourceFreeCompilationHost.prepareConsumerImports
                        (WorkerBudget.create 1 1)
                        reuse
                        CancellationToken.None
                        queries
                        (ImportFactsFixture.host ())
                        (None, None, None)
                        ([ [ ProjectionFixture.map; ProjectionFixture.cell ], dependency ], ImportedNameSelection.empty)
                    |> Helpers.get

                prepared, dependency, queries

            let fresh, freshDependency, _ = prepare SourceFreeCompilationHost.noImportReuse
            let cold, coldDependency, coldQueries = prepare reuse
            let warm, warmDependency, warmQueries = prepare reuse
            Assert.Same(cold.Prepared, warm.Prepared)
            Assert.NotSame(fresh.Prepared, warm.Prepared)
            Assert.Equal(1L, ImportFactsFixture.calls coldQueries "import-layer-miss")
            Assert.Equal(1L, ImportFactsFixture.calls warmQueries "import-layer-hit")
            Assert.Equal(1, SingleFlightLru.count table)

            Assert.Equal<string list>(
                ImportFactsFixture.sections freshDependency,
                ImportFactsFixture.sections coldDependency
            )

            Assert.Equal<string list>(
                ImportFactsFixture.sections freshDependency,
                ImportFactsFixture.sections warmDependency
            )

            Assert.Equal(fresh.Selection, warm.Selection)

            Assert.Equal<Map<string, int64>>(
                coldQueries.Statistics().RequestWork,
                warmQueries.Statistics().RequestWork
            )

            Assert.NotSame(cold.Compilation.GenericAuthorities.Head, warm.Compilation.GenericAuthorities.Head)

            let tree =
                Parser.parse (Helpers.source "module Main; export func Main(): i32 { return 42; }")

            let bound prepared shared =
                let imports = ImportedGenericHir.imports prepared

                let imports =
                    if shared then
                        imports
                    else
                        { imports with TypeLayer = None }

                let queries = QueryExecutor(retained = true)
                queries.BeginRequest()

                let reuse: BodyReuseInputs =
                    { Queries = queries
                      Cancellation = CancellationToken.None
                      Package = "consumer"
                      Environment = "coordinate-imports" }

                let result =
                    Binding.bindModuleWithImportsWithWork
                        (Some reuse)
                        (BodyExecutionInputs.serial ignore)
                        imports
                        "consumer"
                        None
                        None
                        None
                        (ImportedGenericHir.context prepared)
                        tree
                    |> Helpers.get

                queries.Release()
                result

            let bind prepared shared =
                bound prepared shared |> StructuralFingerprint.ofValue

            let expected = bind fresh.Prepared false
            Assert.Equal(expected, bind cold.Prepared true)
            Assert.Equal(expected, bind warm.Prepared true)
            Assert.Equal(expected, bind cold.Prepared true)

            let program: ExecutableProgram =
                { Module = bound warm.Prepared true
                  Main = None }

            let completed =
                ImportedGenericHir.complete warm.Prepared program (Hir.lower program)
                |> Helpers.get

            Assert.NotEmpty completed.Hir.SourceCoordinates.Own
            Assert.NotEmpty completed.Hir.ImportedFunctionTemplateBodyIds

            for identity in completed.Hir.ImportedFunctionTemplateBodyIds do
                Assert.False(completed.Hir.SourceCoordinates.Own.ContainsKey identity))

    [<Fact; Trait("Category", "Projection")>]
    member _.``whole import layer keys isolate closure selection root authority and admission``() =
        ProjectionFixture.withBundle (fun root path ->
            let variant = Path.Combine(root, "layer-variant.bki")
            ImportFactsFixture.emitVariant variant
            let admitted = ImportFactsFixture.admit path
            let other = ImportFactsFixture.admit variant
            let table = SingleFlightLru.create 4

            let reuse =
                { SourceFreeCompilationHost.noImportReuse with
                    Layers = Some table }

            let run admitted required canonical names =
                let dependency = ImportFactsFixture.consumer admitted

                let queries = ImportFactsFixture.queries ()

                let result =
                    SourceFreeCompilationHost.prepareConsumerImports
                        (WorkerBudget.create 1 1)
                        reuse
                        CancellationToken.None
                        queries
                        (ImportFactsFixture.host ())
                        (None, None, canonical)
                        ([ required, dependency ], names)
                    |> Helpers.get

                result, queries

            let names = ImportedNameSelection.empty
            let required = [ ProjectionFixture.map; ProjectionFixture.cell ]
            let original, _ = run admitted required None names
            let warm, queries = run admitted required None names
            Assert.Same(original.Prepared, warm.Prepared)
            Assert.Equal(1L, ImportFactsFixture.calls queries "import-layer-hit")

            let canonical =
                Ffi.grantCanonicalStd true "consumer" (Set.singleton "Never") "receipt"
                |> Option.get

            for admission, keys, authority, selected in
                [ other, required, None, names
                  admitted, [ ProjectionFixture.map ], None, names
                  admitted, required, Some canonical, names
                  admitted,
                  required,
                  None,
                  { names with
                      MemberDemand =
                          { names.MemberDemand with
                              Names = Set.singleton "Next" } } ] do
                let changed, queries = run admission keys authority selected
                Assert.NotSame(original.Prepared, changed.Prepared)
                Assert.Equal(1L, ImportFactsFixture.calls queries "import-layer-miss")
                Assert.Equal(0L, ImportFactsFixture.calls queries "import-layer-hit")
                Assert.True(SingleFlightLru.count table <= 4)

            let afterEviction, queries = run admitted required None names
            Assert.NotSame(original.Prepared, afterEviction.Prepared)
            Assert.Equal(1L, ImportFactsFixture.calls queries "import-layer-miss"))

    [<Fact; Trait("Category", "Projection")>]
    member _.``whole import layer key binds compiler selection and exact root scopes``() =
        let key compiler authorities selection =
            SourceFreeCompilationHost.importLayerKey compiler authorities selection

        let empty = None, None, None
        let original = key "compiler-a" empty "selection-a"
        Assert.Equal(original, key "compiler-a" empty "selection-a")
        Assert.NotEqual(original, key "compiler-b" empty "selection-a")
        Assert.NotEqual(original, key "compiler-a" empty "selection-b")

        let canonical =
            Ffi.grantCanonicalStd true "consumer" (Set.singleton "Never") "receipt"
            |> Option.get

        Assert.NotEqual(original, key "compiler-a" (None, None, Some canonical) "selection-a")

        let sameScope =
            Ffi.grantCanonicalStd true "consumer" (Set.singleton "Never") "fresh receipt"
            |> Option.get

        Assert.Equal(
            key "compiler-a" (None, None, Some canonical) "selection-a",
            key "compiler-a" (None, None, Some sameScope) "selection-a"
        )

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Concurrency")>]
    member _.``concurrent whole import layers keep consumer handles independent and publish once``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let table = SingleFlightLru.create 4

            let reuse =
                { SourceFreeCompilationHost.noImportReuse with
                    Layers = Some table }

            let results =
                Array.init 8 (fun _ ->
                    Helpers.dedicated (fun () ->
                        let dependency = ImportFactsFixture.consumer admitted
                        let queries = ImportFactsFixture.queries ()

                        let result =
                            SourceFreeCompilationHost.prepareConsumerImports
                                (WorkerBudget.create 1 1)
                                reuse
                                CancellationToken.None
                                queries
                                (ImportFactsFixture.host ())
                                (None, None, None)
                                ([ [ ProjectionFixture.map; ProjectionFixture.cell ], dependency ],
                                 ImportedNameSelection.empty)
                            |> Helpers.get

                        result, dependency, queries))
                |> Tasks.Task.WhenAll
                |> fun pending -> pending.GetAwaiter().GetResult()

            let first, dependency, _ = results[0]

            for result, consumer, _ in results do
                Assert.Same(first.Prepared, result.Prepared)
                Assert.Equal<string list>(ImportFactsFixture.sections dependency, ImportFactsFixture.sections consumer)

            Assert.Equal(
                1L,
                results
                |> Array.sumBy (fun (_, _, queries) -> ImportFactsFixture.calls queries "import-layer-miss")
            )

            Assert.Equal(
                7L,
                results
                |> Array.sumBy (fun (_, _, queries) -> ImportFactsFixture.calls queries "import-layer-hit")
            )

            Assert.Equal(1, SingleFlightLru.count table))

    [<Fact; Trait("Category", "Projection")>]
    member _.``current target cohort closure failure and cancellation cannot publish or serve an import layer``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let table = SingleFlightLru.create 4

            let reuse =
                { SourceFreeCompilationHost.noImportReuse with
                    Layers = Some table }

            let run cancellation target cohort required =
                let dependency =
                    SourceFreeDependencies.rehydrateSourceFreeDependency
                        (SemanticContext.create ())
                        cohort
                        (Projection.consume admitted)

                let queries = ImportFactsFixture.queries ()

                let result =
                    SourceFreeCompilationHost.prepareConsumerImports
                        (WorkerBudget.create 1 1)
                        reuse
                        cancellation
                        queries
                        target
                        (None, None, None)
                        ([ required, dependency ], ImportedNameSelection.empty)

                result, queries

            let target = ImportFactsFixture.host ()
            let required = [ ProjectionFixture.map; ProjectionFixture.cell ]
            let before, _ = run CancellationToken.None target ProjectionFixture.cohort required
            let before = before |> Helpers.get

            for rejectedTarget, cohort, keys in
                [ ImportFactsFixture.otherTarget (), ProjectionFixture.cohort, required
                  target, "unadmitted-cohort", required
                  target, ProjectionFixture.cohort, [ StableKey.create "Test/Main/function/Missing" |> Helpers.get ] ] do
                let result, queries = run CancellationToken.None rejectedTarget cohort keys
                Assert.True(Result.isError result)
                Assert.Equal(0L, ImportFactsFixture.calls queries "import-layer-hit")
                Assert.Equal(0L, ImportFactsFixture.calls queries "import-layer-miss")
                Assert.Equal(1, SingleFlightLru.count table)

            use cancellation = new CancellationTokenSource()
            cancellation.Cancel()

            Assert.Throws<OperationCanceledException>(fun () ->
                run cancellation.Token target ProjectionFixture.cohort required |> ignore)
            |> ignore

            Assert.Equal(1, SingleFlightLru.count table)

            let recovered, queries =
                run CancellationToken.None target ProjectionFixture.cohort required

            Assert.Same(before.Prepared, (recovered |> Helpers.get).Prepared)
            Assert.Equal(1L, ImportFactsFixture.calls queries "import-layer-hit"))

    [<Fact; Trait("Category", "Projection")>]
    member _.``shifted import catalogs refuse incompatible backing and preserve the fresh frontier``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let table = SingleFlightLru.create 4

            let reuse =
                { SourceFreeCompilationHost.noImportReuse with
                    Layers = Some table }

            let run reuse shift =
                let dependency =
                    SourceFreeDependencies.rehydrateSourceFreeDependency
                        (SemanticContext.create () |> SemanticContext.shifted shift)
                        ProjectionFixture.cohort
                        (Projection.consume admitted)

                let queries = ImportFactsFixture.queries ()

                let result =
                    SourceFreeCompilationHost.prepareConsumerImports
                        (WorkerBudget.create 1 1)
                        reuse
                        CancellationToken.None
                        queries
                        (ImportFactsFixture.host ())
                        (None, None, None)
                        ([ [ ProjectionFixture.map; ProjectionFixture.cell ], dependency ], ImportedNameSelection.empty)
                    |> Helpers.get

                result, queries

            let original, _ = run reuse 0
            let expected, _ = run SourceFreeCompilationHost.noImportReuse 1000
            let shifted, queries = run reuse 1000
            Assert.Equal(original.Selection, shifted.Selection)
            Assert.Equal<Map<StableKey, TypeId>>(expected.Types, shifted.Types)
            Assert.Equal(ImportedGenericHir.context expected.Prepared, ImportedGenericHir.context shifted.Prepared)
            Assert.NotSame(original.Prepared, shifted.Prepared)
            Assert.Equal(0L, ImportFactsFixture.calls queries "import-layer-hit")
            Assert.Equal(1L, ImportFactsFixture.calls queries "import-layer-refusal")
            Assert.Equal(1, SingleFlightLru.count table)
            let reverted, queries = run reuse 0
            Assert.Same(original.Prepared, reverted.Prepared)
            Assert.Equal(1L, ImportFactsFixture.calls queries "import-layer-hit"))

    static member Dogfood: obj array seq =
        [ "dogfood/bsum"; "dogfood/Rift"; "dogfood/Weave" ]
        |> Seq.map (fun case -> [| box case |])

    // A fixed sample: Std.Kernel-only run and fail cases, every common Std dependency set, and
    // package cases whose local libraries consume Std (several consumers of one bundle per build).
    static member CorpusSample: obj array seq =
        [ "run/borrow-aliases/arm-change-mutview-field-return.buk"
          "run/borrow-fix-g4b2b3/g4b2b3-vo-span-tuple-binding.buk"
          "run/borrow-typed-edges/iface-bounded-result-coerced.buk"
          "run/interpolation/public-radix-0-panics.buk"
          "run/memory-safety/carried-loan-stated-retention-no-store.buk"
          "run/memory-safety/g11c/excl-interface-result-control.buk"
          "run/memory-safety/g3b4-fr27-order-copy-reversed.buk"
          "run/memory-safety/g9b-valid-take-nested-whole-field-store.buk"
          "run/memory-safety/take-inline-view-beside-view.buk"
          "run/recursive-storage/owned-callable-field-node.buk"
          "run/store-reclaim/loop-restore-then-break.buk"
          "fail/borrow-aliases/alias-write-live-closure.buk"
          "fail/borrow-precision/f18-range-name-without-import.buk"
          "fail/memory-safety-003/api-set-receiver-window-change.buk"
          "fail/memory-safety/carried-loan-conformance-index-store-unstated.buk"
          "fail/memory-safety/g11b/stored-slice-match-change.buk"
          "fail/memory-safety/g3c-bounded-discard-call.buk"
          "run/borrow-aliases/c03-var-holder-is-token-let-alias-look.buk"
          "run/borrow-cleanup/ib01-is-borrowed-owner.buk"
          "run/borrow-fix-g1c/generic-consume-outcome.buk"
          "run/borrow-fix-g1c2/thread-scope-send-failure.buk"
          "run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk"
          "run/closure-environment/a35-await-taken-callable-use.buk"
          "run/box-take/two-boxes-each-once.buk"
          "run/failure/fallible-main-display-owned.buk"
          "run/interpolation/bare-defaults-and-maximum-precision.buk"
          "run/io-lines/growing-across-reads.buk"
          "run/modules-dependency-imports"
          "run/borrow-cleanup/published-generic"
          "run/modules-dependency-same-name" ]
        |> Seq.map (fun case -> [| box case |])

    [<Theory; MemberData(nameof ImportFactsTests.CorpusSample); Trait("Category", "Native")>]
    member _.``T2.1 corpus sample selections and outputs equal the parent golden, cold and warm``(path: string) =
        let casePath = Path.Combine(Corpus.directory (), path)
        let header = Corpus.headerFile casePath

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes header) |> Helpers.get

        let case = Corpus.parse (Text.content source) |> Helpers.get
        let key = "corpus/" + path

        Helpers.withArtifactRoot "import-facts-parity" (fun root ->
            let manifest = Corpus.writePackage root casePath case

            ImportFactsParity.twice ImportFactsParity.memo.Value key root manifest
            |> ImportFactsParity.check key)

    [<Theory; MemberData(nameof ImportFactsTests.Dogfood); Trait("Category", "Native")>]
    member _.``T2.1 dogfood selections and outputs equal the parent golden, cold and warm``(package: string) =
        let manifest = TrackedPackages.copy (ImportFactsParity.repository ()) package

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let root = Path.GetDirectoryName manifest

        ImportFactsParity.twice ImportFactsParity.memo.Value package root manifest
        |> ImportFactsParity.check package

    [<Fact; Trait("Category", "Projection")>]
    member _.``a warm import-facts hit returns the computed overlay and replays its observations``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let target = ImportFactsFixture.host ()
            Assert.True((Projection.admittedIdentity admitted).IsSome)

            // The per-compile route: no role.
            let plain = ImportFactsFixture.consumer admitted

            let expected =
                ImportFactsFixture.overlay None CancellationToken.None (ImportFactsFixture.queries ()) target plain
                |> Helpers.get

            let table = ImportFactsFixture.table ()

            let run () =
                let queries = ImportFactsFixture.queries ()
                let dependency = ImportFactsFixture.consumer admitted

                let overlay =
                    ImportFactsFixture.overlay (Some table) CancellationToken.None queries target dependency
                    |> Helpers.get

                overlay, dependency, queries

            let cold, coldDependency, coldQueries = run ()
            let warm, warmDependency, warmQueries = run ()
            Assert.Equal(1L, ImportFactsFixture.misses coldQueries)
            Assert.Equal(0L, ImportFactsFixture.hits coldQueries)
            Assert.Equal(0L, ImportFactsFixture.misses warmQueries)
            Assert.Equal(1L, ImportFactsFixture.hits warmQueries)
            Assert.Equal(expected, cold)
            Assert.Equal(expected, warm)
            Assert.Equal(1, SingleFlightLru.count table)

            // Each consumer observes exactly the sections the per-compile route observes.
            Assert.Equal<string list>(ImportFactsFixture.sections plain, ImportFactsFixture.sections coldDependency)
            Assert.Equal<string list>(ImportFactsFixture.sections plain, ImportFactsFixture.sections warmDependency)

            Assert.Contains(
                ImportFactsFixture.sections plain,
                fun name -> name.StartsWith("targets/", StringComparison.Ordinal)
            )

            // A bundle verified outside admit has no admission identity and never enters the role.
            let verified =
                Projection.openBundle path
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> Helpers.get

            Assert.True((Projection.admittedIdentity (Projection.admission verified)).IsNone)
            let queries = ImportFactsFixture.queries ()

            let unadmitted =
                SourceFreeDependencies.rehydrateSourceFreeDependency
                    (SemanticContext.create ())
                    ProjectionFixture.cohort
                    verified

            Assert.Equal(
                expected,
                ImportFactsFixture.overlay (Some table) CancellationToken.None queries target unadmitted
                |> Helpers.get
            )

            Assert.Equal(0L, ImportFactsFixture.misses queries + ImportFactsFixture.hits queries))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Concurrency")>]
    member _.``concurrent consumers with different demands share one computation and keep their own selections``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let target = ImportFactsFixture.host ()

            let selection required (names: string list) =
                let names =
                    { ImportedNameSelection.empty with
                        MemberDemand =
                            { ImportedNameSelection.empty.MemberDemand with
                                Names = Set.ofList names } }

                required, names

            let demands =
                [ selection [ ProjectionFixture.map ] []
                  selection [ ProjectionFixture.cell ] [ "Next" ]
                  selection [ ProjectionFixture.map; ProjectionFixture.cell ] [ "Next"; "Other" ] ]

            let prepare reuse (required, names) =
                let dependency = ImportFactsFixture.consumer admitted
                let queries = ImportFactsFixture.queries ()

                let prepared =
                    SourceFreeCompilationHost.prepareConsumerImports
                        (WorkerBudget.create 1 1)
                        reuse
                        CancellationToken.None
                        queries
                        target
                        (None, None, None)
                        ([ required, dependency ], names)
                    |> Helpers.get

                let wires =
                    { prepared.Compilation with
                        GenericAuthorities = [] }

                (prepared.TargetOverlay, wires, ImportFactsFixture.sections dependency), queries

            let expected =
                demands |> List.map (prepare SourceFreeCompilationHost.noImportReuse >> fst)

            let reuse =
                { SourceFreeCompilationHost.noImportReuse with
                    Facts = Some(ImportFactsFixture.table ())
                    Indexes = Some(SingleFlightLru.create 4) }

            let concurrent =
                [| for _ in 1..4 do
                       for index, demand in List.indexed demands -> index, demand |]
                |> Array.map (fun (index, demand) -> Helpers.dedicated (fun () -> index, prepare reuse demand))
                |> Tasks.Task.WhenAll
                |> fun pending -> pending.GetAwaiter().GetResult()

            for index, (actual, _) in concurrent do
                Assert.Equal(expected[index], actual)

            // Different demands select differently, from one shared computation.
            Assert.NotEqual(expected[0], expected[1])

            Assert.Equal(
                1L,
                concurrent
                |> Array.sumBy (fun (_, (_, queries)) -> ImportFactsFixture.misses queries)
            )

            Assert.Equal(
                int64 concurrent.Length - 1L,
                concurrent
                |> Array.sumBy (fun (_, (_, queries)) -> ImportFactsFixture.hits queries)
            )

            // The selection indexes are one shared computation too, read by every closure round.
            Assert.Equal(
                1L,
                concurrent
                |> Array.sumBy (fun (_, (_, queries)) -> ImportFactsFixture.indexMisses queries)
            )

            Assert.True(
                concurrent
                |> Array.forall (fun (_, (_, queries)) ->
                    ImportFactsFixture.indexMisses queries + ImportFactsFixture.indexHits queries
                    >= 1L)
            ))

    [<Fact; Trait("Category", "Projection")>]
    member _.``import-facts keys bind the admitted bytes, compiler, triple and cohort``() =
        ProjectionFixture.withBundle (fun root path ->
            let admitted = ImportFactsFixture.admit path
            let identity = Projection.admittedIdentity admitted |> Option.get
            let triple = (ImportFactsFixture.host ()).Triple
            let other = (ImportFactsFixture.otherTarget ()).Triple
            let key = SourceFreeCompilationHost.importFactsKey
            let compiler = "compiler-a"
            let reference = key compiler identity triple ProjectionFixture.cohort
            Assert.Equal(reference, key compiler identity triple ProjectionFixture.cohort)
            Assert.NotEqual(reference, key "compiler-b" identity triple ProjectionFixture.cohort)
            Assert.NotEqual(reference, key compiler identity other ProjectionFixture.cohort)
            Assert.NotEqual(reference, key compiler identity triple (ProjectionFixture.cohort + "x"))

            // A changed bundle byte is another admission identity, so it misses and computes.
            let variantPath = Path.Combine(root, "variant.bki")
            ImportFactsFixture.emitVariant variantPath
            let variant = ImportFactsFixture.admit variantPath
            let variantIdentity = Projection.admittedIdentity variant |> Option.get
            Assert.NotEqual(identity, variantIdentity)
            Assert.NotEqual(reference, key compiler variantIdentity triple ProjectionFixture.cohort)

            let indexKey = SourceFreeDependencies.selectionIndexKey
            Assert.Equal(indexKey compiler identity, indexKey compiler identity)
            Assert.NotEqual(indexKey compiler identity, indexKey "compiler-b" identity)
            Assert.NotEqual(indexKey compiler identity, indexKey compiler variantIdentity)

            let table = ImportFactsFixture.table ()
            let target = ImportFactsFixture.host ()

            let run admitted =
                let queries = ImportFactsFixture.queries ()

                ImportFactsFixture.overlay
                    (Some table)
                    CancellationToken.None
                    queries
                    target
                    (ImportFactsFixture.consumer admitted)
                |> Helpers.get
                |> ignore

                ImportFactsFixture.misses queries

            Assert.Equal(1L, run admitted)
            Assert.Equal(1L, run variant)
            Assert.Equal(0L, run admitted)
            Assert.Equal(2, SingleFlightLru.count table))

    [<Fact; Trait("Category", "Projection")>]
    member _.``one import-facts table keys each overlay by the requested triple``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let table = ImportFactsFixture.table ()

            let run target =
                let queries = ImportFactsFixture.queries ()

                let outcome =
                    ImportFactsFixture.overlay
                        (Some table)
                        CancellationToken.None
                        queries
                        target
                        (ImportFactsFixture.consumer admitted)

                outcome, ImportFactsFixture.misses queries, ImportFactsFixture.hits queries

            // The host overlay is retained first; the other triple must not reach it.
            let hostOverlay, hostMisses, _ = run (ImportFactsFixture.host ())
            hostOverlay |> Helpers.get |> ignore
            Assert.Equal(1L, hostMisses)
            Assert.Equal(1, SingleFlightLru.count table)
            let otherOverlay, otherMisses, otherHits = run (ImportFactsFixture.otherTarget ())

            match otherOverlay with
            | Error(WrongTarget message) -> Assert.Contains("BKI501", message)
            | outcome -> failwithf "unexpected overlay %A" outcome

            Assert.Equal(1L, otherMisses)
            Assert.Equal(0L, otherHits)
            Assert.Equal(1, SingleFlightLru.count table))

    [<Fact; Trait("Category", "Projection")>]
    member _.``one selection-index table keys each admission by its identity``() =
        ProjectionFixture.withBundle (fun root path ->
            let variantPath = Path.Combine(root, "variant.bki")
            ImportFactsFixture.emitVariant variantPath

            let admissions =
                [ ImportFactsFixture.admit path; ImportFactsFixture.admit variantPath ]

            let target = ImportFactsFixture.host ()

            let names =
                { ImportedNameSelection.empty with
                    MemberDemand =
                        { ImportedNameSelection.empty.MemberDemand with
                            Names = Set.ofList [ "Next" ] } }

            let prepare reuse admitted =
                let dependency = ImportFactsFixture.consumer admitted
                let queries = ImportFactsFixture.queries ()

                let prepared =
                    SourceFreeCompilationHost.prepareConsumerImports
                        (WorkerBudget.create 1 1)
                        reuse
                        CancellationToken.None
                        queries
                        target
                        (None, None, None)
                        ([ [ ProjectionFixture.map; ProjectionFixture.cell ], dependency ], names)
                    |> Helpers.get

                let wires =
                    { prepared.Compilation with
                        GenericAuthorities = [] }

                (prepared.TargetOverlay, wires, ImportFactsFixture.sections dependency), queries

            let expected =
                admissions |> List.map (prepare SourceFreeCompilationHost.noImportReuse >> fst)

            let table: SingleFlightLru.Table<SourceFreeDependencies.BundleSelectionIndex> =
                SingleFlightLru.create 4

            let reuse =
                { SourceFreeCompilationHost.noImportReuse with
                    Indexes = Some table }

            let actual = admissions |> List.map (prepare reuse)

            for index, (selected, queries) in List.indexed actual do
                Assert.Equal(expected[index], selected)
                Assert.Equal(1L, ImportFactsFixture.indexMisses queries)

            Assert.Equal(2, SingleFlightLru.count table)

            // A second consumer of the first admission is served from its own entry.
            let again, queries = prepare reuse admissions[0]
            Assert.Equal(expected[0], again)
            Assert.Equal(0L, ImportFactsFixture.indexMisses queries)
            Assert.True(ImportFactsFixture.indexHits queries >= 1L))

    [<Fact; Trait("Category", "Projection")>]
    member _.``failed and cancelled import-facts computations are never retained``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admitted = ImportFactsFixture.admit path
            let table = ImportFactsFixture.table ()

            // The bundle carries only the host target: another admitted triple fails BKI501.
            let other = ImportFactsFixture.otherTarget ()

            for _ in 1..2 do
                let queries = ImportFactsFixture.queries ()
                let dependency = ImportFactsFixture.consumer admitted

                match ImportFactsFixture.overlay (Some table) CancellationToken.None queries other dependency with
                | Error(WrongTarget message) -> Assert.Contains("BKI501", message)
                | outcome -> failwithf "unexpected overlay %A" outcome

                Assert.Equal(1L, ImportFactsFixture.misses queries)
                Assert.Equal(0, SingleFlightLru.count table)
                // A failure still records what it read, like the per-compile route.
                Assert.Contains(
                    ImportFactsFixture.sections dependency,
                    fun name -> name.StartsWith("targets/", StringComparison.Ordinal)
                )

            // A cancelled request computes and retains nothing; the next request computes.
            use cancelled = new CancellationTokenSource()
            cancelled.Cancel()
            let target = ImportFactsFixture.host ()

            Assert.ThrowsAny<OperationCanceledException>(fun () ->
                ImportFactsFixture.overlay
                    (Some table)
                    cancelled.Token
                    (ImportFactsFixture.queries ())
                    target
                    (ImportFactsFixture.consumer admitted)
                |> ignore)
            |> ignore

            Assert.Equal(0, SingleFlightLru.count table)
            let queries = ImportFactsFixture.queries ()

            ImportFactsFixture.overlay
                (Some table)
                CancellationToken.None
                queries
                target
                (ImportFactsFixture.consumer admitted)
            |> Helpers.get
            |> ignore

            Assert.Equal(1L, ImportFactsFixture.misses queries)
            Assert.Equal(1, SingleFlightLru.count table))

    [<Fact; Trait("Category", "Query"); Trait("Category", "Concurrency")>]
    member _.``the single-flight table computes once, retains only successes and stays bounded``() =
        let table: SingleFlightLru.Table<int> = SingleFlightLru.create 2
        let key name = ContentHash.ofString name
        let computed = ref 0
        use started = new ManualResetEventSlim(false)
        use release = new ManualResetEventSlim(false)

        let obtain name compute =
            SingleFlightLru.obtain table CancellationToken.None (fun wait -> wait ()) (key name) Ok compute

        let slow () =
            Interlocked.Increment computed |> ignore
            started.Set()
            release.Wait()
            Ok 7

        let first = Helpers.dedicated (fun () -> obtain "a" slow)
        started.Wait()

        let waiters =
            [| for _ in 1..3 ->
                   Helpers.dedicated (fun () ->
                       obtain "a" (fun () ->
                           Interlocked.Increment computed |> ignore
                           Ok 8)) |]

        release.Set()
        Assert.Equal(Ok 7, first.Result)

        for waiter in waiters do
            Assert.Equal(Ok 7, waiter.Result)

        Assert.Equal(1, computed.Value)

        // An error, an exception and a cancelled wait publish nothing; a retry computes.
        Assert.Equal(Error "no", obtain "b" (fun () -> Error "no"))

        Assert.Throws<InvalidOperationException>(fun () -> obtain "b" (fun () -> invalidOp "thrown") |> ignore)
        |> ignore

        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()

        Assert.ThrowsAny<OperationCanceledException>(fun () ->
            SingleFlightLru.obtain table cancelled.Token (fun wait -> wait ()) (key "b") Ok (fun () -> Ok 1)
            |> ignore)
        |> ignore

        Assert.Equal(1, SingleFlightLru.count table)
        Assert.Equal(Ok 2, obtain "b" (fun () -> Ok 2))
        Assert.Equal(Ok 2, obtain "b" (fun () -> Ok 3))

        // Capacity 2: a third value evicts the least recently used one.
        Assert.Equal(Ok 4, obtain "c" (fun () -> Ok 4))
        Assert.Equal(2, SingleFlightLru.count table)
        Assert.Equal(Ok 5, obtain "a" (fun () -> Ok 5))

    [<Fact; Trait("Category", "Projection")>]
    member _.``capacity zero bypasses the import-facts role``() =
        let disabled = LibraryCompilationMemo.importReuse (LibraryCompilationMemo.create 0)

        Assert.True(disabled.Facts.IsNone)
        Assert.True(disabled.Indexes.IsNone)

        let reuse = LibraryCompilationMemo.importReuse (LibraryCompilationMemo.create 2)

        Assert.True(reuse.Facts.IsSome)
        Assert.True(reuse.Indexes.IsSome)
        Assert.True(reuse.Wires.IsSome)

    [<Fact; Trait("Category", "Native")>]
    member _.``a build serves dependency overlays from the role once they were computed``() =
        let path = "run/memory-safety/take-inline-view-beside-view.buk"
        let casePath = Path.Combine(Corpus.directory (), path)

        let case =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes(Corpus.headerFile casePath))
            |> Helpers.get
            |> Text.content
            |> Corpus.parse
            |> Helpers.get

        Helpers.withArtifactRoot "import-facts-build" (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let memo = LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity

            let build output =
                NativeBuild.buildWithSessionMeasured
                    memo
                    { Inspect = false }
                    (ImportFactsParity.session manifest)
                    true
                    (Path.Combine(root, output))
                    WorkMeasure.Measured
                |> Helpers.get
                |> snd

            let cold = build "cold"
            let warm = build "warm"
            Assert.True(ImportFactsFixture.misses cold >= 1L)
            Assert.Equal(0L, ImportFactsFixture.misses warm)
            Assert.True(ImportFactsFixture.hits warm >= 1L)
            Assert.True(ImportFactsFixture.indexMisses cold >= 1L)
            Assert.Equal(0L, ImportFactsFixture.indexMisses warm))
