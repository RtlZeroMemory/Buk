// What this file is:
// Replay tests of body products kept across requests (PERF-IDENTITY-001 FRONT2, T4.7 c/d).
// What it does:
// Binds programs twice on one retained executor, so the second binding replays the first
// binding's kept body products, and compares the result with a fresh binding of the same
// source: over every bindable corpus program unchanged, after an edit that only moves later
// positions, and after an edit that also renumbers later bodies' locals.
// Why and how:
// Replay must equal a fresh bind exactly (spec T4.7, ruling R11): the bound module's structural
// fingerprint covers every function, template, type and store-derived table the binder
// publishes, so a missing replayed write, a wrong identity or an unmoved range shows as a
// fingerprint difference. The Kernel-renamed binder fixture binds without imports.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Threading
open Buk.Base
open Buk.Semantics
open Xunit

// Cold recursive schemas keep earlier corpus plans from masking first-use publication.
type private ColdPlan<'marker> =
    { Id: TypeId
      Range: TextRange
      Next: ColdPlan<'marker> option
      Marker: 'marker option }

// Malformed CLR record metadata reaches construction failure after a recursive child
// plan has captured its parent's placeholder; neither root nor child may survive it.
module private MalformedPlan =
    open System.Reflection
    open System.Reflection.Emit
    open Microsoft.FSharp.Core

    let record (builder: TypeBuilder) (fields: (string * Type) array) validConstructor =
        let mapping = typeof<CompilationMappingAttribute>

        builder.SetCustomAttribute(
            CustomAttributeBuilder(
                mapping.GetConstructor [| typeof<SourceConstructFlags> |],
                [| box SourceConstructFlags.RecordType |]
            )
        )

        let backing =
            fields
            |> Array.mapi (fun index (name, fieldType) ->
                let field = builder.DefineField("_" + name, fieldType, FieldAttributes.Private)

                let property =
                    builder.DefineProperty(name, PropertyAttributes.None, fieldType, Type.EmptyTypes)

                property.SetCustomAttribute(
                    CustomAttributeBuilder(
                        mapping.GetConstructor [| typeof<SourceConstructFlags>; typeof<int> |],
                        [| box SourceConstructFlags.Field; box index |]
                    )
                )

                let getter =
                    builder.DefineMethod(
                        "get_" + name,
                        MethodAttributes.Public
                        ||| MethodAttributes.SpecialName
                        ||| MethodAttributes.HideBySig,
                        fieldType,
                        Type.EmptyTypes
                    )

                let il = getter.GetILGenerator()
                il.Emit OpCodes.Ldarg_0
                il.Emit(OpCodes.Ldfld, field)
                il.Emit OpCodes.Ret
                property.SetGetMethod getter
                field)

        let arguments =
            if validConstructor then
                fields |> Array.map snd
            else
                [| typeof<int> |]

        let constructor =
            builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, arguments)

        let il = constructor.GetILGenerator()
        il.Emit OpCodes.Ldarg_0
        il.Emit(OpCodes.Call, typeof<obj>.GetConstructor Type.EmptyTypes)

        if validConstructor then
            backing
            |> Array.iteri (fun index field ->
                il.Emit OpCodes.Ldarg_0
                il.Emit(OpCodes.Ldarg, index + 1)
                il.Emit(OpCodes.Stfld, field))

        il.Emit OpCodes.Ret

    let types () =
        let assembly =
            AssemblyBuilder.DefineDynamicAssembly(
                AssemblyName("MalformedPlan" + Guid.NewGuid().ToString "N"),
                AssemblyBuilderAccess.RunAndCollect
            )

        let module' = assembly.DefineDynamicModule "records"
        let parent = module'.DefineType("Parent", TypeAttributes.Public)
        let child = module'.DefineType("Child", TypeAttributes.Public)
        record parent [| "Child", child; "Id", typeof<TypeId> |] false
        record child [| "Parent", parent |] true
        parent.CreateType(), child.CreateType()

// The package-wide binder state outside the layered stores, as observable counts and scalars: a
// body bind may change it only where replay accounts for it (allocation cursors, the constant
// budget a replay charges, the containment memo that refuses replay). Layered stores log their
// writes and are skipped.
module private PackageStateAudit =
    open System.Reflection

    let private flags =
        BindingFlags.Instance ||| BindingFlags.Public ||| BindingFlags.NonPublic

    let rec private walk (path: string) depth (seen: HashSet<obj>) (output: ResizeArray<string * string>) (value: obj) =
        if isNull value then
            output.Add(path, "null")
        elif value :? ILayerStore || value :? LayerScope then
            ()
        else
            let valueType = value.GetType()

            if valueType.IsPrimitive || valueType.IsEnum || value :? string then
                output.Add(path, string value)
            elif value :? System.Collections.ICollection then
                output.Add(path, string (value :?> System.Collections.ICollection).Count)
            elif valueType.IsValueType then
                output.Add(path, string (value.GetHashCode()))
            elif
                depth < 4
                && seen.Add value
                && not (valueType.FullName.StartsWith "Microsoft.FSharp")
                && not (valueType.FullName.StartsWith "System.")
            then
                for field in valueType.GetFields flags do
                    if not (typeof<Delegate>.IsAssignableFrom field.FieldType) then
                        walk $"{path}.{field.Name.TrimEnd '@'}" (depth + 1) seen output (field.GetValue value)

    let snapshot (state: obj) =
        let output = ResizeArray()
        walk "State" 0 (HashSet(HashIdentity.Reference)) output state
        output.ToArray()

    let accounted =
        [ "State.Context."; "State.ConstantState.Budget."; "State.TypeContainment." ]

    let changes (before: (string * string) array) (after: (string * string) array) =
        if before.Length <> after.Length then
            [ "the walked shape" ]
        else
            Array.zip before after
            |> Array.choose (fun ((path, left), (_, right)) ->
                if left <> right && not (accounted |> List.exists path.StartsWith) then
                    Some path
                else
                    None)
            |> Array.toList

// Every source range a value holds, found by reflection (records, unions, tuples, collections).
module private RangeWalk =
    open Microsoft.FSharp.Reflection

    let ranges (root: obj) =
        let found = ResizeArray<TextRange>()
        let seen = HashSet<obj>(HashIdentity.Reference)

        let rec walk (value: obj) =
            if not (isNull value) then
                match value with
                | :? TextRange as range -> found.Add range
                | :? string -> ()
                | _ ->
                    let valueType = value.GetType()

                    if
                        not (valueType.IsPrimitive || valueType.IsEnum)
                        && (valueType.IsValueType || seen.Add value)
                    then
                        if FSharpType.IsRecord(valueType, true) then
                            for item in FSharpValue.GetRecordFields(value, true) do
                                walk item
                        elif FSharpType.IsUnion(valueType, true) then
                            let _, items = FSharpValue.GetUnionFields(value, valueType, true)

                            for item in items do
                                walk item
                        elif FSharpType.IsTuple valueType then
                            for item in FSharpValue.GetTupleFields value do
                                walk item
                        else
                            match value with
                            | :? System.Collections.IEnumerable as items ->
                                for item in items do
                                    walk item
                            | _ ->
                                let kind = valueType.Name

                                if kind.StartsWith "KeyValuePair" then
                                    walk (valueType.GetProperty("Key").GetValue value)
                                    walk (valueType.GetProperty("Value").GetValue value)

        walk root
        found

[<Trait("Slice", "semantics"); Trait("Category", "BodyReplay")>]
type BodyReplayTests() =
    let kernel (text: string) =
        text.Replace("module Main;", "module Std.Kernel;")

    // One request of a retained executor: the binding and the bodies it bound.
    let request (queries: QueryExecutor) (text: string) =
        queries.ResetStatistics()
        queries.BeginRequest()

        let reuse: BodyReuseInputs =
            { Queries = queries
              Cancellation = CancellationToken.None
              Package = "Buk.Std.Kernel"
              Environment = "body-replay-tests" }

        let result =
            Binding.bindPackageModuleObserving
                (fun _ _ -> ())
                (Some reuse)
                "Buk.Std.Kernel"
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())
                (Helpers.parse (kernel text))

        queries.RetainCurrent()

        let counter name =
            queries.Counters()
            |> List.tryFind (fst >> (=) name)
            |> Option.map snd
            |> Option.defaultValue 0L

        result, counter "bodies-bound", counter "bodies-replayed"

    let fresh (text: string) =
        let queries = QueryExecutor(measure = true, retained = true)
        Assert.Equal(0, queries.Statistics().CacheEntries)
        let result, bound, replayed = request queries text
        Assert.Equal(0L, replayed)
        Assert.Equal(0L, queries.Statistics().CacheHits)

        let demanded =
            queries.Counters()
            |> List.tryFind (fst >> (=) "bodies-demanded")
            |> Option.map snd
            |> Option.defaultValue 0L

        Assert.Equal(demanded, bound)
        queries.Release()
        result

    let outcome (result: Result<BoundModule, Diagnostic list>) =
        match result with
        | Ok bound ->
            "ok "
            + (Microsoft.FSharp.Reflection.FSharpType.GetRecordFields(typeof<BoundModule>)
               |> Array.map (fun field ->
                   field.Name
                   + "="
                   + (ContentHash.value (StructuralFingerprint.ofValue (field.GetValue bound))).Substring(0, 8))
               |> String.concat " ")
        | Error problems ->
            "error "
            + (problems
               |> List.map (fun problem -> $"{problem.Id} {problem.Range} {problem.Message}")
               |> String.concat "; ")

    // One retained executor at `width` binding source, source, edited, edited: each request's
    // outcome, bodies bound and replayed, and charged `inference-work` (INT-3).
    let retainedSteps (width: int) (source: string) (edited: string) =
        let queries = QueryExecutor(QueryLimits.defaults, true, true)

        let execution =
            Buk.Compiler.CompilationHost.bodyExecutionOn
                queries
                CancellationToken.None
                WorkerBudget.shared
                width
                (fun () -> queries.CheckWork(CancellationToken.None, "inference-work", queries.Limits.MaxInferenceWork))

        let mutable request = 0

        let run text =
            queries.ResetStatistics()
            queries.BeginRequest()
            request <- request + 1

            let reuse: BodyReuseInputs =
                { Queries = queries
                  Cancellation = CancellationToken.None
                  Package = "Buk.Std.Kernel"
                  Environment = "retained-shared-jobs" }

            // The driver binds inside its phase evaluation, which owns the charged
            // `inference-work`; a request-unique key keeps every request's bind live.
            let result =
                queries.Evaluate(
                    QueryKey.create<Result<BoundModule, Diagnostic list>> $"bind-phase#{request}",
                    CancellationToken.None,
                    (fun () ->
                        Ok(
                            Binding.bindPackageModuleWithWork
                                (Some reuse)
                                execution
                                "Buk.Std.Kernel"
                                None
                                None
                                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                                (Helpers.semanticContext ())
                                (Helpers.parse (kernel text))
                        )),
                    (fun _ -> ContentHash.ofString $"bind-phase#{request}")
                )
                |> function
                    | Ok bound -> bound
                    | Error(failure: QueryError<string>) -> failwithf "bind phase failed: %A" failure

            let charged = queries.RequestWorkTotal "inference-work"
            queries.RetainCurrent()

            let counter name =
                queries.Counters()
                |> List.tryFind (fst >> (=) name)
                |> Option.map snd
                |> Option.defaultValue 0L

            outcome result, counter "bodies-bound", counter "bodies-replayed", charged

        let steps = [ run source; run source; run edited; run edited ]
        queries.Release()
        steps

    let corpus () =
        let root =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "tests", "corpus")

        [ for kind in [ "check"; "run"; "fail" ] do
              for file in
                  Directory.EnumerateFiles(Path.Combine(root, kind), "*.buk", SearchOption.AllDirectories)
                  |> Seq.sort do
                  let text = File.ReadAllText file

                  if not (text.Contains "import ") then
                      Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'), text ]

    // The source offset just inside the first ordinary body's opening brace, if any.
    let firstBody (text: string) =
        let tree = Helpers.parse (kernel text)
        let lexemes = BodyReuse.lexemes tree

        tree.Functions
        |> List.filter (fun function' -> function'.InferredFailure.IsNone)
        |> List.choose (BodyReuse.span lexemes)
        |> List.sortBy fst
        |> List.tryHead
        // Positions are those of the renamed text; the module line precedes every body.
        |> Option.map (fun (start, _) -> start + 1 - ((kernel text).Length - text.Length))

    // Replays `before`'s kept products into a binding of `after` and compares it with a fresh
    // binding of `after`; returns a violation and whether any body replayed.
    let compare (before: string) (after: string) =
        let queries = QueryExecutor(QueryLimits.defaults, true, true)
        let first, _, _ = request queries before
        let replayed, _, replays = request queries after
        let expected = outcome (fresh after)
        let actual = outcome replayed

        // Every program is compared, a failing one by its diagnostics; reuse is counted over the
        // programs that bind.
        let difference =
            if expected = actual then
                None
            else
                let left = expected.Split ' '
                let right = actual.Split ' '

                if left.Length = right.Length && left[0] = "ok" then
                    Array.zip left right
                    |> Array.filter (fun (a, b) -> a <> b)
                    |> Array.map (fun (a, _) -> a.Split('=')[0])
                    |> String.concat ","
                    |> Some
                else
                    Some $"replay {actual} <> fresh {expected}"

        match first with
        | Error _ -> difference, None
        | Ok _ -> difference, Some(replays > 0L)

    let sweep (edit: string -> string option) =
        let violations = ResizeArray<string>()
        let mutable compared = 0
        let mutable reused = 0

        for name, text in corpus () do
            match edit text with
            | None -> ()
            | Some after ->
                try
                    match compare text after with
                    | Some violation, _ -> violations.Add $"{name}: {violation}"
                    | None, None -> ()
                    | None, Some replayed ->
                        compared <- compared + 1

                        if replayed then
                            reused <- reused + 1
                with error ->
                    violations.Add $"{name}: {error.Message}"

        compared, reused, List.ofSeq violations

    [<Fact>]
    member _.``simultaneous first use translates every recursive identity and range``() =
        let mapping =
            { BoundRewrite.identity with
                Type = TypeId.value >> (+) 100 >> TypeId.create
                Range =
                    fun range ->
                        { range with
                            Start = range.Start + 1000 } }

        let check (marker: 'marker option) =
            let leaf =
                { Id = TypeId.create 1
                  Range = { Start = 10; Length = 2 }
                  Next = None
                  Marker = marker }

            let source =
                { leaf with
                    Id = TypeId.create 2
                    Next = Some leaf }

            let expected =
                { source with
                    Id = TypeId.create 102
                    Range = { Start = 1010; Length = 2 }
                    Next =
                        Some
                            { leaf with
                                Id = TypeId.create 101
                                Range = { Start = 1010; Length = 2 } } }

            use barrier = new Barrier(16)

            let tasks =
                Array.init 16 (fun _ ->
                    Tasks.Task.Factory.StartNew(
                        (fun () ->
                            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds 20.))

                            let translation =
                                ValueTranslation.create mapping (LayerScope()) (Dictionary<Type, obj -> obj option>())

                            ValueRewrite.value translation (box source) |> unbox<ColdPlan<'marker>>),
                        CancellationToken.None,
                        Tasks.TaskCreationOptions.LongRunning,
                        Tasks.TaskScheduler.Default
                    ))

            Tasks.Task.WaitAll(tasks |> Array.map (fun task -> task :> Tasks.Task))

            for task in tasks do
                Assert.Equal<ColdPlan<'marker>>(expected, task.GetAwaiter().GetResult())

            let identity =
                ValueTranslation.create BoundRewrite.identity (LayerScope()) (Dictionary<Type, obj -> obj option>())

            Assert.Same(source, ValueRewrite.value identity (box source))

        check (None: int option)
        check (None: string option)
        check (None: decimal option)

    [<Fact>]
    member _.``construction failure cannot poison root or recursive descendant retries``() =
        let parent, child = MalformedPlan.types ()

        let failures =
            [ parent; parent; child; child ]
            |> List.map (fun valueType -> Record.Exception(fun () -> ValueRewrite.uncovered [ valueType ] |> ignore))

        for failure in failures do
            Assert.IsType<KeyNotFoundException>(failure) |> ignore

        Assert.Empty(ValueRewrite.uncovered [ typeof<LayerList<TypeId * TextRange>> ])

    [<Fact>]
    member _.``coverage belongs to the requested inventory after unsupported values``() =
        let translation =
            ValueTranslation.create BoundRewrite.identity (LayerScope()) (Dictionary<Type, obj -> obj option>())

        let failure =
            Assert.Throws<InvalidOperationException>(fun () ->
                ValueRewrite.value translation (box (Action(fun () -> ()))) |> ignore)

        Assert.StartsWith("BND006", failure.Message)
        Assert.Equal<string list>([ typeof<Action>.FullName ], ValueRewrite.uncovered [ typeof<LayerList<Action>> ])
        Assert.Empty(ValueRewrite.uncovered [ typeof<LayerList<TypeId * TextRange>> ])

    [<Fact>]
    member _.``positions encode relative to their body or in layer coordinates and decode after a move``() =
        let spans = BodyReuse.spans [ 10, 20; 30, 45 ]
        let moved = BodyReuse.spans [ 10, 25; 35, 50 ]

        for position in [ 0; 9; 20; 25; 29; 45; 60 ] do
            let encoded = BodyReuse.encode spans None position |> Option.get

            let expected =
                if position >= 45 then position + 5
                elif position >= 20 then position + 5
                else position

            Assert.Equal(expected, BodyReuse.decode moved None encoded)

        Assert.Equal(None, BodyReuse.encode spans None 15)
        Assert.Equal(Some 5, BodyReuse.encode spans (Some(30, 45)) 35)
        Assert.Equal(40, BodyReuse.decode moved (Some(35, 50)) 5)

    [<Fact>]
    member _.``claim rehydration preserves its ordinal and rejects every other identity domain``() =
        let readers =
            [ TypeDomain, IdentityClaim.typeId >> IdentityClaim.ofType
              FieldDomain, IdentityClaim.fieldId >> IdentityClaim.ofField
              CaseDomain, IdentityClaim.caseId >> IdentityClaim.ofCase
              FunctionDomain, IdentityClaim.functionId >> IdentityClaim.ofFunction
              BodyDomain, IdentityClaim.bodyId >> IdentityClaim.ofBody
              LocalDomain, IdentityClaim.localId >> IdentityClaim.ofLocal
              CleanupDomain, IdentityClaim.cleanupId >> IdentityClaim.ofCleanup
              InterfaceDomain, IdentityClaim.interfaceId >> IdentityClaim.ofInterface
              ConformanceDomain, IdentityClaim.conformanceId >> IdentityClaim.ofConformance ]

        for domain, read in readers do
            let own = { Domain = domain; Value = 42 }
            Assert.Equal(own, read own)

            for other, _ in readers do
                if other <> domain then
                    let failure =
                        Assert.Throws<InvalidOperationException>(fun () -> read { own with Domain = other } |> ignore)

                    Assert.StartsWith("BND003", failure.Message)

    [<Fact>]
    member _.``an unchanged program replays every body exactly``() =
        let compared, reused, violations = sweep Some

        Assert.True(
            violations.IsEmpty,
            $"{violations.Length} violations: "
            + String.concat " || " (List.truncate 25 violations)
        )

        Assert.True(compared > 400, $"only {compared} corpus programs compared")
        Assert.True(reused * 10 > compared * 9, $"only {reused} of {compared} programs replayed a body; ")

    [<Theory; InlineData(-1); InlineData(0); InlineData(1)>]
    [<Trait("Category", "ConstantWorkCapture")>]
    member _.``retained body constant work rejects before replay and matches a fresh middle crossing``(delta: int) =
        let text =
            "module Main; func Prefix(): i32 { return 1; } func Middle(): i32 { let values: [u8; 2] = [1, 2]; return 42; } func Suffix(): i32 { return 3; } export func Main(): i32 { return Middle(); }"

        let request (queries: QueryExecutor) available =
            queries.BeginRequest()
            let mutable middleWork = None
            let mutable balance = None
            let mutable beforeMiddle = None

            let observe (state: DeclarationCompletion.State) (product: BinderNodes.BodyProduct) =
                let budget = ConstantBinding.budget state.ConstantState

                if product.Header.Name = "Prefix" then
                    Assert.True(Meta.trySpendConstantWork budget (budget.Remaining - available))
                    beforeMiddle <- Some budget.Remaining
                elif product.Header.Name = "Middle" then
                    middleWork <- Some(beforeMiddle.Value - budget.Remaining)

                balance <- Some budget.Remaining

            let reuse =
                { Queries = queries
                  Cancellation = CancellationToken.None
                  Package = "Buk.Std.Kernel"
                  Environment = "constant-work-middle-crossing" }

            let result =
                Binding.bindPackageModuleObserving
                    observe
                    (Some reuse)
                    "Buk.Std.Kernel"
                    (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                    (Helpers.semanticContext ())
                    (Helpers.parse (kernel text))

            queries.RetainCurrent()
            result, middleWork, balance

        let retained = QueryExecutor(measure = true, retained = true)
        let warm, work, _ = request retained 65536
        warm |> Helpers.get |> ignore
        let work = work.Value
        Assert.True(work > 1)
        let available = work + delta
        let reused, _, reusedBalance = request retained available

        let replayed =
            retained.Counters() |> List.find (fst >> (=) "bodies-replayed") |> snd

        Assert.True(replayed >= 1L)

        let fresh = QueryExecutor(measure = true, retained = true)
        Assert.Equal(0, fresh.Statistics().CacheEntries)
        let expected, _, freshBalance = request fresh available
        Assert.Equal(0L, fresh.Statistics().CacheHits)
        Assert.True((reusedBalance = freshBalance))

        match expected, reused with
        | Ok expected, Ok reused ->
            Assert.True(delta >= 0)
            Assert.Equal(StructuralFingerprint.ofValue expected, StructuralFingerprint.ofValue reused)
        | Error expected, Error reused ->
            Assert.Equal(-1, delta)
            Assert.True((expected = reused))
            Assert.Contains(expected, fun problem -> problem.Id = "SEM324")
            let bound = retained.Counters() |> List.find (fst >> (=) "bodies-bound") |> snd
            Assert.True(bound >= 1L)
        | _ -> failwith "retained constant current check differs from independent fresh binding"

        let recovered, _, _ = request retained 65536

        Assert.Equal(
            StructuralFingerprint.ofValue (Helpers.get warm),
            StructuralFingerprint.ofValue (Helpers.get recovered)
        )

        fresh.Release()
        retained.Release()

    [<Fact>]
    member _.``a body that consults crossing facts rebinds instead of replaying``() =
        // Cross holds a MustDrop owner across a suspension, so binding it consults the
        // package-wide crossing memo and its cumulative edge/work gates, which no kept
        // product captures: its product refuses replay (the containment pattern). The
        // control consumes the owner before the suspension and never consults them.
        let across =
            "module Main; @must_drop @no_suspend struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { } } func Consume(take value: Resource): i32 { use held = take value; return held.Value; } func Add(value: i32): i32 suspends [noalloc, no_panic, no_trap] { return value; } func Cross(take held: Resource): i32 { let step = await Add(2); return step + Consume(take held); } export func Main(): i32 { return Cross(Resource { Value: 40 }); }"

        let before =
            "module Main; @must_drop @no_suspend struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { } } func Consume(take value: Resource): i32 { use held = take value; return held.Value; } func Add(value: i32): i32 suspends [noalloc, no_panic, no_trap] { return value; } func Cross(take held: Resource): i32 { let base = Consume(take held); let step = await Add(2); return step + base; } export func Main(): i32 { return Cross(Resource { Value: 40 }); }"

        let secondRequest (text: string) =
            let queries = QueryExecutor(QueryLimits.defaults, true, true)
            let first, _, _ = request queries text
            let first = first |> Helpers.get
            let second, bound, replayed = request queries text
            let second = second |> Helpers.get
            queries.Release()
            Assert.Equal(StructuralFingerprint.ofValue first, StructuralFingerprint.ofValue second)
            bound, replayed

        let bound, replayed = secondRequest across
        Assert.Equal(1L, bound)
        Assert.True(replayed > 0L)

        let bound, replayed = secondRequest before
        Assert.Equal(0L, bound)
        Assert.True(replayed > 0L)

    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``retained binding is job-count invariant across requests and a one-body edit``(jobs: int) =
        // The retained route at width (T5.2): private precomputes feed the Body query
        // compute on the canonical caller; Evaluate/current/counters keep their serial
        // shape, so warm requests replay and a one-body edit binds one body at any width.
        let source =
            "module Main; export union Never {} export union Result[T,E] { Ok(T), Err(E) } enum ReadError { Missing } "
            + "const Count: usize = 2; func Keep[T](take value: T): T { return value; } "
            + "func ReadA(code: i32): i32 fails ReadError { if code < 0 { fail ReadError.Missing; } return code; } "
            + "func Pair(code: i32): (i64, bool) { return (1, code < 0); } "
            + "func First(): i32 { let values = [Keep(20); Count]; return values[0]; } "
            + "func H(code: i32): i32 fails ReadError { let pair: (i64, bool) = Pair(code); return try ReadA(code) + First(); } "
            + "export func Main(): i32 { return H(-1) catch { error: ReadError => 42, }; }"

        let edited = source.Replace("return values[0];", "return values[0] + 0;")

        let queries = QueryExecutor(QueryLimits.defaults, true, true)

        // Counting work closures: the bind runs outside a phase evaluation here, so the
        // canonical accounting is the counters; the driver's executor replay path is
        // covered by the corpus jobs matrix.
        let mutable charged = 0L

        let execution: BodyExecutionInputs =
            { Workers = WorkerBudget.shared
              Jobs = jobs
              Cancellation = CancellationToken.None
              CheckWork = fun () -> charged <- charged + 1L
              WorkerWork =
                BodyExecutionInputs.workerWork "inference-work" queries.Limits.MaxInferenceWork CancellationToken.None
              ReplayWork =
                fun charges ->
                    for charge in charges do
                        charged <- charged + charge.Amount }

        let run text =
            queries.ResetStatistics()
            queries.BeginRequest()

            let reuse: BodyReuseInputs =
                { Queries = queries
                  Cancellation = CancellationToken.None
                  Package = "Buk.Std.Kernel"
                  Environment = "retained-jobs" }

            let result =
                Binding.bindPackageModuleWithWork
                    (Some reuse)
                    execution
                    "Buk.Std.Kernel"
                    None
                    None
                    (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                    (Helpers.semanticContext ())
                    (Helpers.parse (kernel text))

            queries.RetainCurrent()

            let counter name =
                queries.Counters()
                |> List.tryFind (fst >> (=) name)
                |> Option.map snd
                |> Option.defaultValue 0L

            outcome result, counter "bodies-bound", counter "bodies-replayed", counter "bodies-demanded"

        let first = run source
        let firstCharged = charged
        charged <- 0L
        let warm = run source
        let warmCharged = charged
        let afterEdit = run edited
        queries.Release()

        let firstOutcome, firstBound, firstReplayed, demanded = first
        let warmOutcome, warmBound, warmReplayed, _ = warm
        let editOutcome, editBound, editReplayed, _ = afterEdit
        Assert.Equal(demanded, firstBound)
        Assert.Equal(0L, firstReplayed)
        Assert.Equal(firstOutcome, warmOutcome)
        Assert.Equal(0L, warmBound)
        Assert.Equal(demanded, warmReplayed)
        Assert.Equal(1L, editBound)
        Assert.Equal(demanded - 1L, editReplayed)
        // A warm request charges no body work again at any width: the precompute is
        // discarded and only the declaration layer's own checks recur.
        Assert.True(warmCharged < firstCharged, $"warm {warmCharged} !< first {firstCharged} at jobs {jobs}")

        // The edited binding at this width is the fresh serial binding of the edit.
        let freshEdited = fresh edited
        Assert.Equal(outcome freshEdited, editOutcome)

    [<Theory; InlineData(2); InlineData(8)>]
    member _.``bodies sharing created entries reuse and charge as at jobs 1 after a one-body edit``(jobs: int) =
        // INT-3: several bodies create the same shared entries (generic applications and a
        // tuple shape). On a worker each body creates them in its private fork; the merge
        // maps every later creation onto the earlier body's entry. The kept product must
        // then read that entry, as the serial bind's does, or the next request finds its
        // sharing broken and rebinds every such body at width.
        let source =
            "module Main; "
            + "func Same[T](value: T): T requires T: Copy { return value; } "
            + "func Pair(code: i32): (i64, bool) { return (1, code < 0); } "
            + "func Alpha(): i32 { let flag = Same(true); let pair: (i64, bool) = Pair(1); return Same(10); } "
            + "func Beta(): i32 { let flag = Same(false); let pair: (i64, bool) = Pair(2); return Same(11); } "
            + "func Gamma(): i32 { let flag = Same(true); return Same(12); } "
            + "func Delta(): i32 { let pair: (i64, bool) = Pair(3); return Same(9); } "
            + "export func Main(): i32 { return Alpha() + Beta() + Gamma() + Delta(); }"

        let edited = source.Replace("return Same(11);", "return Same(5 + 6);")

        let serial = retainedSteps 1 source edited
        let wide = retainedSteps jobs source edited
        let firstOutcome, demanded, _, _ = serial.Head
        Assert.StartsWith("ok ", firstOutcome)
        Assert.True(demanded >= 6L, $"the initial build bound {demanded} bodies")

        let counters steps =
            steps
            |> List.map (fun (_, bound, replayed, charged) -> bound, replayed, charged)

        // The serial shape: warm replays all, the edit binds its one body, a warm edit none.
        let _, editBound, editReplayed, _ = serial[2]
        Assert.Equal((1L, demanded - 1L), (editBound, editReplayed))
        Assert.Equal<(int64 * int64 * int64) list>(counters serial, counters wide)

        for (serialOutcome, _, _, _), (wideOutcome, _, _, _) in List.zip serial wide do
            Assert.Equal(serialOutcome, wideOutcome)

    [<Theory; InlineData(2); InlineData(8)>]
    member _.``a body reading its own earlier creation replays at width as at jobs 1``(jobs: int) =
        // INT-3b: one body creates a failure set (ErrB | ErrA) and then the application of
        // Read[ErrB] whose creation reads it. The merge copies the body's created entries and
        // registers them only after the walk, so that read must name the failure set's copy,
        // never the worker-fork entry; otherwise the kept product spells a foreign identity,
        // its sharing passes on the wrong key and the next request crashed with BND003.
        // An earlier body allocates first, so fork and canonical identities differ.
        let source =
            "module Main; "
            + "export union Never {} enum ErrA { One } enum ErrB { Two } "
            + "func Read[E](): i32 fails E | ErrA { fail ErrA.One; } "
            + "func Alpha(): i32 { let pair: (i32, bool) = (1, true); return pair.0; } "
            + "func Beta(): i32 { return Read[ErrB]() catch { error: ErrB => 1, error: ErrA => 2, }; } "
            + "func Gamma(): i32 { return 3; } "
            + "export func Main(): i32 { return Alpha() + Beta() + Gamma(); }"

        let edited = source.Replace("return 3;", "return 1 + 2;")
        let serial = retainedSteps 1 source edited
        let wide = retainedSteps jobs source edited
        let firstOutcome, demanded, _, _ = serial.Head
        Assert.StartsWith("ok ", firstOutcome)

        let counters steps =
            steps
            |> List.map (fun (_, bound, replayed, charged) -> bound, replayed, charged)

        let _, editBound, editReplayed, _ = serial[2]
        Assert.Equal((1L, demanded - 1L), (editBound, editReplayed))
        Assert.Equal<(int64 * int64 * int64) list>(counters serial, counters wide)

        for (serialOutcome, _, _, _), (wideOutcome, _, _, _) in List.zip serial wide do
            Assert.Equal(serialOutcome, wideOutcome)

    [<Fact>]
    member _.``a commit maps everything under a held entry onto the target or refuses``() =
        // DET-F2: a shared entry the target holds is the target's own, with everything its
        // creation created. Committing a product that names an unheld entry under it would
        // allocate identities nothing backs, so the commit raises BND003 instead.
        let mutable captured = None

        Binding.bindPackageModuleObserving
            (fun _ product ->
                if captured.IsNone then
                    captured <- Some product)
            None
            "Buk.Std.Kernel"
            (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
            (Helpers.semanticContext ())
            (Helpers.parse (kernel "module Main; export func Main(): i32 { return 42; }"))
        |> ignore

        let real = captured.Value
        let frontier = real.Before

        let typeClaim offset =
            { Domain = TypeDomain
              Value = SemanticContext.next TypeDomain frontier + offset }

        let product childKey =
            let parent = OverlayEntry ShapeKey
            let child = OverlayEntry childKey
            child.Events.Add(Claimed(typeClaim 1))
            parent.Events.Add(Claimed(typeClaim 0))
            parent.Events.Add(Created child)

            let spelled =
                dict
                    [ parent, "shape:held"
                      if childKey <> OwnedKey "owned" then
                          child, "shape:child" ]

            { real with
                Touches = [| Referenced parent |] },
            (fun (entry: OverlayEntry) ->
                match spelled.TryGetValue entry with
                | true, key -> Some key
                | _ -> None)

        let target () =
            let target = BinderNodes.commitTarget (SemanticContext.shifted 50 frontier)
            target.Assigned["shape:held"] <- [ typeClaim 40 ]
            target.Assigned["shape:child"] <- [ typeClaim 41 ]
            target

        // Positive control: a held child maps onto the target's identities.
        let heldProduct, heldSpell = product ShapeKey
        let map = BinderNodes.replayCommit (target ()) heldSpell heldProduct
        Assert.Equal(typeClaim 41, map[typeClaim 1])

        // An owned (unheld) entry under the held one refuses.
        let ownedProduct, ownedSpell = product (OwnedKey "owned")

        let failure =
            Assert.Throws<InvalidOperationException>(fun () ->
                BinderNodes.replayCommit (target ()) ownedSpell ownedProduct |> ignore)

        Assert.Contains("BND003", failure.Message)
        Assert.Contains("not held by the target", failure.Message)

    [<Fact>]
    member _.``a comment in the first body moves every later body and replay stays exact``() =
        let edit (text: string) =
            firstBody text
            |> Option.map (fun offset -> text.Insert(offset, " /* moved */ "))

        let compared, reused, violations = sweep edit

        Assert.True(
            violations.IsEmpty,
            $"{violations.Length} violations: "
            + String.concat " || " (List.truncate 25 violations)
        )

        Assert.True(compared > 400, $"only {compared} corpus programs compared")
        Assert.True(reused * 2 > compared, $"only {reused} of {compared} programs replayed a body; ")

    [<Fact>]
    member _.``the bound-tree rewriter moves every source range a bound function holds``() =
        let shift = 10000000

        let mapping =
            { BoundRewrite.identity with
                Range =
                    fun range ->
                        { range with
                            Start = range.Start + shift } }

        let missed = ResizeArray<string>()
        let mutable functions = 0

        for name, text in corpus () do
            match fresh text with
            | Ok bound ->
                for function' in bound.Functions do
                    functions <- functions + 1
                    let moved = BoundRewrite.function' mapping function'

                    for range in RangeWalk.ranges (box moved) do
                        if range.Start < shift then
                            missed.Add $"{name} {function'.FunctionId}: {range}"
            | Error _ -> ()

        Assert.True(functions > 2000, $"only {functions} functions rewritten")
        Assert.True(missed.Count = 0, String.concat " || " (Seq.truncate 20 missed))

    [<Fact>]
    member _.``a body bind changes no package state that replay does not account for``() =
        let violations = ResizeArray<string>()
        let mutable observed = 0

        for name, text in corpus () do
            let mutable previous = None
            let found = ResizeArray<string>()

            let observe state _ =
                let current = PackageStateAudit.snapshot (box state)
                observed <- observed + 1

                match previous with
                | Some before ->
                    for path in PackageStateAudit.changes before current do
                        found.Add $"{name}: {path}"
                | None -> ()

                previous <- Some current

            Binding.bindPackageModuleObserving
                observe
                None
                "Buk.Std.Kernel"
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())
                (Helpers.parse (kernel text))
            // A failing body's diagnostics land between two observed bodies: only programs that
            // bind are audited.
            |> Result.iter (fun _ -> violations.AddRange found)

        Assert.True(observed > 2000, $"only {observed} bodies observed")
        Assert.True((violations.Count = 0), String.concat " || " (Seq.truncate 25 violations))

    [<Fact>]
    member _.``a new local in the first body renumbers later bodies and replay stays exact``() =
        let edit (text: string) =
            firstBody text
            |> Option.map (fun offset -> text.Insert(offset, " let replay_edit_local: i32 = 0; "))

        let _, _, violations = sweep edit

        Assert.True(
            violations.IsEmpty,
            $"{violations.Length} violations: "
            + String.concat " || " (List.truncate 25 violations)
        )

    [<Fact>]
    member _.``cached value plans cover every registered store and reject unsupported values``() =
        let storeTypes = HashSet<Type>()
        let registrations = HashSet<string>()
        let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic

        let observe (state: DeclarationCompletion.State) _ =
            let field = typeof<LayerScope>.GetField("stores", flags)
            let stores = field.GetValue(state.Layers) :?> Collections.IEnumerable

            for store in stores do
                storeTypes.Add(store.GetType()) |> ignore
                let registered = store :?> ILayerStore
                registrations.Add($"{registered.Locator}: {store.GetType().FullName}") |> ignore

        for _, text in corpus () do
            Binding.bindPackageModuleObserving
                observe
                None
                "Buk.Std.Kernel"
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())
                (Helpers.parse (kernel text))
            |> ignore

        Assert.NotEmpty storeTypes
        Assert.NotEmpty registrations

        File.WriteAllLines(
            Path.Combine(Helpers.testArtifactRoot "body-replay-store-coverage", "types.txt"),
            storeTypes |> Seq.map _.FullName |> Seq.sort
        )

        File.WriteAllLines(
            Path.Combine(Helpers.testArtifactRoot "body-replay-store-inventory", "stores.txt"),
            registrations |> Seq.sort
        )

        let translation =
            ValueTranslation.create BoundRewrite.identity (LayerScope()) (Dictionary<Type, obj -> obj option>())

        let failure =
            Assert.Throws<InvalidOperationException>(fun () ->
                ValueRewrite.value translation (box (Action(fun () -> ()))) |> ignore)

        Assert.StartsWith("BND006", failure.Message)

        Assert.Empty(ValueRewrite.uncovered storeTypes)

    [<Fact>]
    member _.``Body declaration prefixes stay canonical after unrelated same-named member insertion and reorder``() =
        let queries = QueryExecutor(retained = true)
        let a = "struct A { func Value(self): i32 { return 20; } }\n"
        let b = "struct B { func Value(self): i32 { return 22; } }\n"
        let extra = "struct Extra { func Value(self): i32 { return 0; } }\n"
        let main = "export func Main(): i32 { return A {}.Value() + B {}.Value(); }\n"

        let bind text =
            let bound, _, _ = request queries text
            let bound = Helpers.get bound

            let keys =
                queries.Records()
                |> List.filter (fun row -> row.Key.StartsWith("Body:", StringComparison.Ordinal))
                |> List.map (fun row -> (row.Key.Split('@')[0]).Substring("Body:".Length), row.Key)
                |> Map.ofList

            let canonical =
                FunctionKeys.localKeys bound
                |> Map.values
                |> Seq.map FunctionKeys.text
                |> Set.ofSeq

            Assert.Equal<Set<string>>(canonical, keys.Keys |> Set.ofSeq)
            bound, keys

        let before, beforeKeys = bind ("module Main;\n" + a + b + main)
        let inserted, insertedKeys = bind ("module Main;\n" + extra + a + b + main)
        let reordered, reorderedKeys = bind ("module Main;\n" + a + b + extra + main)

        for owner in [ "A"; "B" ] do
            let key (bound: BoundModule) =
                let function' =
                    bound.Functions
                    |> List.find (fun function' ->
                        function'.OwnerTypeId
                        |> Option.exists (fun identity ->
                            bound.Types |> List.exists (fun t -> t.TypeId = identity && t.Name = owner)))

                FunctionKeys.localKeys bound
                |> Map.find function'.FunctionId
                |> FunctionKeys.text

            let prefix = key before
            Assert.Equal(prefix, key inserted)
            Assert.Equal(prefix, key reordered)

            Assert.True(
                beforeKeys.ContainsKey prefix
                && insertedKeys.ContainsKey prefix
                && reorderedKeys.ContainsKey prefix
            )
            // Stage 1 still fingerprints all declarations: insertion/reorder changes inputs,
            // while the owning declaration prefix remains the same.
            Assert.NotEqual<string>(beforeKeys[prefix], insertedKeys[prefix])
            Assert.NotEqual<string>(insertedKeys[prefix], reorderedKeys[prefix])

        queries.Release()

    [<Fact>]
    member _.``Body prefixes share FunctionKeys for type conformance default and generated neighbors``() =
        let queries = QueryExecutor(measure = true, retained = true)

        let source =
            "module Main;\n"
            + "interface Readable { func Read(self): i32; }\n"
            + "interface DefaultReadable { func DefaultRead(self): i32 { return 0; } }\n"
            + "struct Left { Value: i32; } struct Right { Value: i32; }\n"
            + "struct Generic[T] { func Value(self): i32 { return 0; } }\n"
            + "conform Left to Readable { func Read(self): i32 { return self.Value; } }\n"
            + "conform Right to Readable { func Read(self): i32 { return self.Value; } }\n"
            + "func Read(): i32 { return 0; }\n"
            + "func Capturing(): i32 { let k: i32 = 42; defer { let y = k; } let c: func(): i32 = || k; return c(); }\n"
            + "export func Main(): i32 { return Capturing(); }\n"

        let bound, boundCount, _ = request queries source
        let bound = Helpers.get bound

        Assert.Equal(
            ContentHash.value (StructuralFingerprint.ofValue (fresh source |> Helpers.get)),
            ContentHash.value (StructuralFingerprint.ofValue bound)
        )

        let canonical = FunctionKeys.localKeys bound

        let prefixes =
            queries.Records()
            |> List.filter (fun row -> row.Key.StartsWith("Body:", StringComparison.Ordinal))
            |> List.map (fun row -> (row.Key.Split('@')[0]).Substring("Body:".Length))
            |> Set.ofList

        let ordinary =
            bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
            |> List.filter (fun function' -> not (bound.Modules.GeneratedFunctions.ContainsKey function'.FunctionId))
            |> List.map (fun function' -> FunctionKeys.text canonical[function'.FunctionId])
            |> Set.ofList

        Assert.Equal<Set<string>>(ordinary, prefixes)
        Assert.Equal(int64 ordinary.Count, boundCount)
        Assert.Equal(2, prefixes |> Seq.filter (fun key -> key.Contains("/conformance/")) |> Seq.length)

        Assert.Contains(
            "Buk.Std.Kernel/Std.Kernel/interface/DefaultReadable/default/DefaultReadable_DefaultRead_default",
            prefixes
        )

        // A generic member's owner includes its complete type application identity.
        let genericMember =
            bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
            |> List.find (fun function' -> function'.Name = "Value")

        Assert.True(genericMember.OwnerTypeId.IsSome)
        Assert.Contains(FunctionKeys.text canonical[genericMember.FunctionId], prefixes)
        File.WriteAllLines(Path.Combine(Helpers.testArtifactRoot "body-canonical-neighbors", "prefixes.txt"), prefixes)

        let generated =
            bound.Modules.GeneratedFunctions
            |> Map.keys
            |> Seq.map (fun identity -> FunctionKeys.text canonical[identity])
            |> Set.ofSeq

        Assert.Equal(2, generated.Count)

        Assert.True(
            generated
            |> Set.forall (fun key ->
                key.StartsWith("Buk.Std.Kernel/Std.Kernel/function/Capturing/", StringComparison.Ordinal))
        )

        Assert.Empty(Set.intersect prefixes generated)
        let repeated, boundAgain, replayed = request queries source

        Assert.Equal(
            ContentHash.value (StructuralFingerprint.ofValue bound),
            ContentHash.value (StructuralFingerprint.ofValue (Helpers.get repeated))
        )

        Assert.Equal(0L, boundAgain)
        Assert.Equal(boundCount, replayed)
        queries.Release()
