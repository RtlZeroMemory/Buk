namespace Buk.Tests

open System
open System.IO
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "query")>]
type QueryTests() =
    [<Theory; Trait("Category", "Query")>]
    [<InlineData("ownedarray", true, false)>]
    [<InlineData("ownedarray", true, true)>]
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
            Assert.Contains("InstantiateMir", capacity.Key)
        | other -> failwithf "expected materialization capacity, got %A" other

        Service.explainBorrow manifest |> Helpers.get |> ignore

        match
            Service.explainBorrowRequest
                manifest
                CancellationToken.None
                { QueryLimits.defaults with
                    MaxMirWork = 0 }
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("mir-work", capacity.Limit)
            Assert.StartsWith("BorrowDiagnostics:", capacity.Key)
        | other -> failwithf "expected direct borrow diagnostic capacity, got %A" other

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
                            (fun () -> measured.CheckWork(CancellationToken.None, "mir-work", maximum))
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
                  |> Buk.Mir.Pipeline.specializeWithWork check
                  |> Result.map Buk.Mir.Pipeline.fingerprint)
              (fun check ->
                  Buk.Mir.Pipeline.primitiveWithWork check specialized
                  |> Result.map Buk.Mir.Pipeline.fingerprint)
              (fun check ->
                  Buk.Mir.Pipeline.codegenReadyWithWork check primitive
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
            Buk.Mir.Pipeline.inferWithWork check builtins definitions arrays Set.empty (fun _ -> None) false function'

        let mutable inferenceWork = 0
        let inferred = infer (fun () -> inferenceWork <- inferenceWork + 1)
        Assert.True(inferenceWork > 2)
        Assert.True(inferred |> Option.exists (not << List.isEmpty))

        Assert.Equal(
            inferred,
            Buk.Mir.Pipeline.infer builtins definitions arrays Set.empty (fun _ -> None) false function'
        )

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
            [ (fun check -> Buk.Mir.Pipeline.borrowConflictsWithWork check generic |> ignore)
              (fun check -> Buk.Mir.Pipeline.suspensionConflictsWithWork check generic |> ignore) ] do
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
                (fun () -> Buk.Mir.Pipeline.instantiateWithWork checkWork generic),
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
            System.Threading.Tasks.Task.Run(fun () ->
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
            System.Threading.Tasks.Task.Run(fun () ->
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
            Assert.Equal("ParsePackage", capacity.Key)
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

        for maximum in [ 0; 3 ] do
            match
                Service.entryTypecheckRequest
                    manifest
                    CancellationToken.None
                    { QueryLimits.defaults with
                        MaxEvaluations = maximum }
            with
            | Error(CompilationCapacity capacity) ->
                Assert.Equal("evaluations", capacity.Limit)
                Assert.Equal(int64 maximum + 1L, capacity.Observed)
            | other -> failwithf "expected compiler capacity, got %A" other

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

                        for key in [ "HirBody:Main"; "MirGeneric:Main"; "InstantiateMir:Main"; "CodegenUnit:Main" ] do
                            Assert.True(
                                (records |> List.find (fun record -> record.Key = key)).BackingGeneration.IsSome
                            )

                    if operation = "codegen-after-explain" then
                        codegenGenerations <-
                            records
                            |> List.map (fun record -> record.Key, record.BackingGeneration)
                            |> Map.ofList

                    if operation = "retained-repeat-check" then
                        Assert.Contains(
                            records,
                            fun (value: QueryRecord) -> value.Key = "Diagnostics:entry" && value.Disposition = Hit
                        )

                    if operation = "retained-repeat-explain" then
                        Assert.Contains(
                            records,
                            fun (value: QueryRecord) ->
                                value.Key = "SemanticExplanation:api" && value.Disposition = Hit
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

        let byKey = records |> List.map (fun record -> record.Key, record) |> Map.ofList

        for key in
            [ "Manifest:package"
              "ParsePackage"
              "ModuleHeader:entry"
              "TypecheckBody:Main"
              "Diagnostics:entry"
              "HirBody:Main"
              "VerifyHir:Main"
              "MirGeneric:Main"
              "InstantiateMir:Main"
              "SpecializeMir:Main"
              "PrimitiveMir:Main"
              "CodegenReadyMir:Main"
              "CodegenUnit:Main" ] do
            Assert.True(byKey.ContainsKey key, $"missing production query record {key}")

        Assert.Contains("Manifest:package", byKey["ParsePackage"].Dependencies)

        // Each member file is parsed by its own query, keyed by path, base offset and content.
        let memberParse =
            records
            |> List.filter (fun record -> record.Key.StartsWith("ParseFile:src/main.buk:0:", StringComparison.Ordinal))

        Assert.Single memberParse |> ignore
        Assert.Contains(memberParse.Head.Key, byKey["ParsePackage"].Dependencies)
        Assert.Contains("TypecheckBody:Main", byKey["Diagnostics:entry"].Dependencies)
        Assert.Contains("CodegenReadyMir:Main", byKey["Diagnostics:entry"].Dependencies)
        Assert.Contains("VerifyHir:Main", byKey["MirGeneric:Main"].Dependencies)
        Assert.Contains("PrimitiveMir:Main", byKey["CodegenReadyMir:Main"].Dependencies)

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

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Query"); Trait("Category", "Callable")>]
    member _.``wide and nested callback discovery share the request inference limit``(nested: bool) =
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

            "module Main; struct Cell { Value: i32; } func Chain[T,U,R](input: T, func first(T): U, func second(U): R): R { return second(first(input)); } export func Main(): i32 { "
            + body
            + " }"

        let work source =
            let mutable count = 0

            source
            |> Helpers.parse
            |> Binding.bindPackageModuleWithWork
                (fun () -> count <- count + 1)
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
                Assert.Equal("BindModule:entry", capacity.Key)
                Assert.Equal(int64 singleWork + 1L, capacity.Observed)
                capacity
            | other -> failwithf "expected aggregate inference capacity, got %A" other

        Assert.Equal(rejected (), rejected ())

        Service.codegenUnitRequest manifest CancellationToken.None QueryLimits.defaults
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "Query"); Trait("Category", "Callable"); Trait("Category", "HIR")>]
    member _.``cancelled callback discovery leaves no success and a fresh request binds the same source``() =
        let source =
            "module Main; struct Cell { Value: i32; } func Transform[T,R](input: T, func transform(T): R): R { return transform(input); } export func Main(): i32 { let result = Transform(transform: |item| { let selected = item.Value; return selected; }, input: Cell { Value: 42 }); return result; }"

        let tree = Helpers.parse source

        let bind check =
            Binding.bindPackageModuleWithWork check "Main" None None None (Helpers.semanticContext ()) tree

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
