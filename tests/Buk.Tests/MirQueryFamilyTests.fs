// What this file is:
// Tests of PERF-IDENTITY-001 T4.8 (member MIRQ): the MIR query families. `MirQueryFamilyTests` is
// an xUnit class of the MIR domain.
// What it does:
// Pins that SemanticGeneric verification is served as `Verified(function)` products on a retained
// query executor: an edit re-verifies only the functions whose inputs changed, a contract change
// propagates, a reused product charges exactly what recomputing charges (rulings R11, R84, R95),
// Shadow compares every reused product with its recomputation, Paranoid reuses nothing, a one-shot
// request executor keys and records no family product yet matches the retained route, and a long
// call chain verifies without nesting family demands (R79).
// The component-edit seam also separates a new product's graph/construction snapshot from
// physical component computes, while retained admission fingerprints and charged work agree.
// Why and how:
// Each compilation runs lowering and instantiation inside one query that declares the transient
// scope, as the driver's `InstantiateMir` phase does, on an executor kept across requests as a
// host's workspace executor is; a fresh executor is the clean recomputation it is compared with.
namespace Buk.Tests

open System
open System.IO
open System.Threading
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

// MirFamilyRun owns one compilation of a source through the MIR families on a given executor.
module internal MirFamilyRun =
    let private maximum = 100000000

    // Every MIR oracle gets independently fresh observed HIR, including source descriptors.
    // The binder executor starts empty and is released before MIR; its products never warm.
    let private freshBound source =
        let binder = QueryExecutor(retained = true)
        binder.BeginRequest()
        let context = Helpers.semanticContext ()

        let reuse: BodyReuseInputs =
            { Queries = binder
              Cancellation = CancellationToken.None
              Package = "mir-family-tests"
              Environment = "fresh-observed-hir" }

        try
            Assert.Equal(0L, binder.Statistics().CacheHits)

            Helpers.parse source
            |> Binding.bindPackageModuleObserving (fun _ _ -> ()) (Some reuse) "" None context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
        finally
            binder.Release()

    /// The outcome of one request: the admitted body or its rejection, the request's work, and the
    /// Verified(function) computes (all, and the transient ones).
    type Outcome =
        {
            Body: Result<MirBody<InstantiatedState>, MirRejection>
            Work: Map<string, int64>
            Verified: int64
            Transient: int64
            /// MirLowered(function) and Contracts(scc) computes.
            Lowered: int64
            Contracts: int64
        }

    let compileWithHir rewrite (queries: QueryExecutor) policy (source: string) =
        let bound = freshBound source
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> rewrite |> Hir.verify builtins |> Helpers.get
        let mutable verified = 0L
        let mutable transient = 0L
        let mutable lowered = 0L
        let mutable contracts = 0L
        queries.BeginRequest()

        let work =
            MirWork.ofExecutor
                queries
                CancellationToken.None
                "test"
                true
                (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", maximum))
                (fun () -> queries.CheckWork(CancellationToken.None, "verify-work", maximum))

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
                            match name with
                            | "functions-verified" -> verified <- verified + 1L
                            | "functions-verified-transient" -> transient <- transient + 1L
                            | "functions-lowered" -> lowered <- lowered + 1L
                            | "contracts-inferred" -> contracts <- contracts + 1L
                            | _ -> () } }

        let body =
            queries.EvaluateOrRaise(
                QueryKey.create ("InstantiateMir:test@" + string (Guid.NewGuid())),
                CancellationToken.None,
                (fun () ->
                    Pipeline.lowerWithWork counted builtins hir
                    |> Pipeline.instantiateWithWork policy counted),
                (fun _ -> ContentHash.ofString (string (Guid.NewGuid()))),
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        { Body = body
          Work = queries.Statistics().RequestWork
          Verified = verified
          Transient = transient
          Lowered = lowered
          Contracts = contracts }

    let compile queries policy source = compileWithHir id queries policy source

    /// One request that compiles `source` to CodegenReady through `chain` (MirPhaseChain) under
    /// `policy` at job width `jobs`: the admitted body or its rejection, the request's work, and
    /// every family count.
    let private stagesWithJobs jobs (queries: QueryExecutor) (source: string) stages =
        let bound = freshBound source
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let counts = Collections.Generic.Dictionary<string, int64>()
        queries.BeginRequest()

        let work =
            MirWork.ofExecutor
                queries
                CancellationToken.None
                "test"
                true
                (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", maximum))
                (fun () -> queries.CheckWork(CancellationToken.None, "verify-work", maximum))

        let count name =
            match counts.TryGetValue name with
            | true, value -> value
            | false, _ -> 0L

        let counted =
            { work with
                Jobs = jobs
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
                        member _.Count name = counts[name] <- count name + 1L } }

        let body =
            queries.EvaluateOrRaise(
                QueryKey.create ("ReadyMir:test@" + string (Guid.NewGuid())),
                CancellationToken.None,
                (fun () -> stages counted builtins hir),
                (fun _ -> ContentHash.ofString (string (Guid.NewGuid()))),
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        body, queries.Statistics().RequestWork, count

    let readyWithJobs jobs (queries: QueryExecutor) policy chain (source: string) =
        stagesWithJobs jobs queries source (fun counted builtins hir ->
            Pipeline.lowerWithWork counted builtins hir
            |> Pipeline.instantiateWithWork policy counted
            |> Result.bind (Pipeline.specializeWithWork policy counted)
            |> Result.bind (Pipeline.primitiveWithWork policy counted)
            |> Result.bind (Pipeline.codegenReadyWithChain chain policy counted))

    /// Lowering plus instantiation at job width `jobs`: the instantiated body (its reuse counts
    /// carry the summary-inference facts that CodegenReady drops), work and family counts.
    let instantiatedWithJobs jobs (queries: QueryExecutor) policy (source: string) =
        stagesWithJobs jobs queries source (fun counted builtins hir ->
            Pipeline.lowerWithWork counted builtins hir
            |> Pipeline.instantiateWithWork policy counted)

    /// Lowering plus `explain borrow`'s one producer, the build's SemanticGeneric rejections
    /// (EXPLAIN-BORROW-QUERY-001), at job width `jobs`: the rejections, work and family counts.
    let explainWithJobs jobs (queries: QueryExecutor) policy (source: string) =
        stagesWithJobs jobs queries source (fun counted builtins hir ->
            Pipeline.lowerWithWork counted builtins hir
            |> Pipeline.semanticGenericRejectionsWithWork policy counted)

    let ready (queries: QueryExecutor) policy chain (source: string) =
        readyWithJobs 1 queries policy chain source

    /// Lowering plus instantiation only (the SemanticGeneric verification and
    /// instantiation waves live there), at job width `jobs` under an explicit mir/verify
    /// work maximum: the query outcome (a capacity crossing included) and the request's
    /// mir-work, for capacity proof inside those waves (T5.3).
    let instantiateCapped jobs (maximumValue: int) (queries: QueryExecutor) (source: string) =
        let bound = freshBound source
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        queries.BeginRequest()

        let work =
            { MirWork.ofExecutor
                  queries
                  CancellationToken.None
                  "test"
                  true
                  (fun () -> queries.CheckWork(CancellationToken.None, "mir-work", maximumValue))
                  (fun () -> queries.CheckWork(CancellationToken.None, "verify-work", maximumValue)) with
                Jobs = jobs }

        let result =
            queries.Evaluate(
                QueryKey.create ("InstantiatedMir:test@" + string (Guid.NewGuid())),
                CancellationToken.None,
                (fun () ->
                    Pipeline.lowerWithWork work builtins hir
                    |> Pipeline.instantiateWithWork Production work
                    |> Result.map (fun _ -> ())),
                (fun _ -> ContentHash.ofString (string (Guid.NewGuid()))),
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        let requestWork =
            queries.Statistics().RequestWork
            |> Map.tryFind "mir-work"
            |> Option.defaultValue 0L

        result, requestWork

    /// One request running `stages` (as `stagesWithJobs`) whose cancellation token is cancelled by the
    /// first family count of `cancelAt` (a caller-side statistic, so the cancel lands
    /// deterministically at that canonical point of the run): the query outcome (a
    /// cancellation included), the request's work, and every family count.
    let stagesCancellingAt cancelAt jobs (queries: QueryExecutor) (source: string) stages =
        let bound = freshBound source
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let counts = Collections.Generic.Dictionary<string, int64>()
        let cancellation = new CancellationTokenSource()
        queries.BeginRequest()

        let work =
            MirWork.ofExecutor
                queries
                cancellation.Token
                "test"
                true
                (fun () -> queries.CheckWork(cancellation.Token, "mir-work", maximum))
                (fun () -> queries.CheckWork(cancellation.Token, "verify-work", maximum))

        let count name =
            match counts.TryGetValue name with
            | true, value -> value
            | false, _ -> 0L

        let counted =
            { work with
                Jobs = jobs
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
                            counts[name] <- count name + 1L

                            if name = cancelAt then
                                cancellation.Cancel() } }

        let result =
            queries.Evaluate(
                QueryKey.create ("ReadyMirCancelling:test@" + string (Guid.NewGuid())),
                cancellation.Token,
                (fun () -> stages counted builtins hir),
                (fun _ -> ContentHash.ofString (string (Guid.NewGuid()))),
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        result, queries.Statistics().RequestWork, count

    let readyWithJobsCancellingAt cancelAt jobs (queries: QueryExecutor) policy chain (source: string) =
        stagesCancellingAt cancelAt jobs queries source (fun counted builtins hir ->
            Pipeline.lowerWithWork counted builtins hir
            |> Pipeline.instantiateWithWork policy counted
            |> Result.bind (Pipeline.specializeWithWork policy counted)
            |> Result.bind (Pipeline.primitiveWithWork policy counted)
            |> Result.bind (Pipeline.codegenReadyWithChain chain policy counted))

    /// The edited program compiled on an executor that first compiled the original (reused), and
    /// on a fresh executor (clean).
    let editedTwice policy original edited =
        let retained = QueryExecutor(retained = true)
        let first = compile retained policy original
        let reused = compile retained policy edited
        let clean = compile (QueryExecutor(retained = true)) policy edited
        first, reused, clean

// Synthetic owner-level fixture for `MirFlowVerification.applySpeculation` (RM-1/RM-2):
// a substitution catalog and verification facts whose only live parts are the ones
// validation touches (the shared constant budget and counters, and crossing facts
// over synthetic type definitions); every other field is an empty or default value
// the validation never reads.
module internal SpeculationFixture =
    let catalog (context: SemanticContext) builtins definitions : MirSubstitutionCatalog =
        { Builtins = builtins
          Constants = Map.empty
          Context = context
          SemanticCatalog = Unchecked.defaultof<_>
          Normalization = Unchecked.defaultof<_>
          Interfaces = Map.empty
          ConstantIdentities = Collections.Generic.Dictionary<_, _>()
          ConstantBudget = Meta.constantBudget ()
          ConstantNormalizationRequests = 0L
          SubstitutionRequests = 0L
          ConstantFailures = ResizeArray<Diagnostic>()
          Applications = Map.empty
          ApplicationsByKey = Map.empty
          InternMissingApplications = false
          InternedById = Collections.Generic.Dictionary<_, _>()
          InternedByKey = Collections.Generic.Dictionary<_, _>()
          InternedCallablesById = Collections.Generic.Dictionary<_, _>()
          InternedCallablesByKey = Collections.Generic.Dictionary<_, _>()
          InternedTuplesById = Collections.Generic.Dictionary<_, _>()
          InternedTuplesByKey = Collections.Generic.Dictionary<_, _>()
          InternedStructuralTypes = ResizeArray<MirTypeDefinition>()
          Constructors = Map.empty
          FixedArrays = Map.empty
          FixedArraysByKey = Map.empty
          Callables = Map.empty
          CallablesByKey = Map.empty
          Tuples = Map.empty
          TuplesByKey = Map.empty
          Conformances = Unchecked.defaultof<_>
          Definitions = definitions
          AssociatedSlots = Map.empty
          SymbolicAssociated = Set.empty
          ActiveAssociated = Collections.Generic.HashSet<_>() }

    let verificationFacts
        (catalog: MirSubstitutionCatalog)
        (crossing: MirCrossingFacts)
        : MirFunctionVerificationFacts =
        { Types = Unchecked.defaultof<_>
          StructureFor = fun _ -> Unchecked.defaultof<_>
          Calls = Unchecked.defaultof<_>
          Dispatch =
            { Types = Unchecked.defaultof<_>
              Calls = Unchecked.defaultof<_>
              Substitution = catalog
              OpaqueTypes = Map.empty
              InterfaceMethods = Map.empty
              UnavailableRelations = Set.empty }
          BoundaryTypes = Unchecked.defaultof<_>
          Crossing = crossing
          Cases = Map.empty
          CompilerPrimitives = Map.empty
          ConcurrencyPrimitives = Map.empty
          ConcurrencySignatures = Map.empty
          OpaqueInterfaces = Map.empty
          GenericParameterTypes = Set.empty
          ConstantParametersByBody = Map.empty
          UnresolvedSnapshotTypes = Set.empty
          StorageReachableTypes = Set.empty
          ExecutionByFunction = Map.empty
          ProtectedOwnersByFunction = Map.empty
          Retirement = Unchecked.defaultof<_>
          ExactCleanupOwners = Set.empty
          AllocatorConstrainedTypes = Set.empty
          TypeTemplates = Map.empty
          ImportedFunctionIds = Set.empty
          ImportedFunctionTemplateIds = Set.empty
          ImportedOpaqueBodyIds = Set.empty
          OpaqueAccessRows = Map.empty
          FieldProjectionFunctionIds = Map.empty
          OpaqueOwnerRows = Map.empty
          OpaqueOwnedTypes = Set.empty
          SealedTypes = Set.empty
          SealedOwnedTypes = Set.empty
          ProvenanceTypeApplications = Map.empty
          ExactConversionFunctions = Set.empty
          BoundaryLoans = lazy Unchecked.defaultof<_>
          BorrowReads = MirReadLog() }

    let speculation receipt roots wrote : MirVerificationSpeculation =
        { Result = Ok()
          Charges = []
          Receipt = receipt
          ConstantFailures = []
          SubstitutionRequests = 5L
          ConstantNormalizationRequests = 7L
          CrossingQueries = int64 (List.length roots)
          CrossingRoots = roots
          ContractReads = []
          BodyReads = []
          WroteCatalogs = wrote }

    let definition typeId kind fields : MirTypeDefinition =
        { TypeId = typeId
          Name = "chain"
          Kind = kind
          Representation = None
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          MoveOnlyRoot = false
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          EmptyCaseUpdateEligible = false
          Fields = fields
          Cases = []
          FiniteScalar = None }

[<Trait("Slice", "mir")>]
type MirLoweredIdentityProductTests() =
    // INT-2 (S5-R115): the retained lowering environment is body-independent, so a lowering
    // walks and fingerprints it once, never once per body (the host 50k route spent 111 s
    // re-capturing it for each of 5,012 bodies). A private one-body edit relowers that body
    // only and charges what a clean compile charges; an environment change still relowers all.
    [<Fact; Trait("Category", "MirFamily")>]
    member _.``retained MirLowered captures the lowering environment once per lowering not per body``() =
        let functions =
            [ for index in 1..8 -> $"func F{index}(value: i32): i32 {{ let kept = value + {index}; return kept; }}" ]
            |> String.concat " "

        let original =
            "module Main; struct Unused { V: i32; } "
            + functions
            + " export func Main(): i32 { return F1(41); }"

        let edited = original.Replace("value + 3;", "value + 3; let extra = 0; _ = extra;")

        let environment =
            edited.Replace("struct Unused { V: i32; }", "struct Unused { V: i32; W: i64; }")

        let retained = QueryExecutor(retained = true)

        let cold, _, coldCount =
            MirFamilyRun.ready retained Production MirPhaseChain.ready original

        let reused, reusedWork, reusedCount =
            MirFamilyRun.ready retained Production MirPhaseChain.ready edited

        let clean = QueryExecutor(retained = true)

        let fresh, freshWork, freshCount =
            MirFamilyRun.ready clean Production MirPhaseChain.ready edited

        Assert.True(Result.isOk cold && Result.isOk reused && Result.isOk fresh)
        Assert.True(coldCount "functions-lowered" >= 9L)
        Assert.Equal(0L, coldCount "mir-lowered-refused")
        Assert.Equal(1L, coldCount "mir-lowered-environment-captures")
        Assert.Equal(1L, reusedCount "functions-lowered")
        Assert.Equal(1L, reusedCount "mir-lowered-environment-captures")
        Assert.Equal(1L, freshCount "mir-lowered-environment-captures")
        Assert.Equal<Map<string, int64>>(freshWork, reusedWork)

        // The shared-capture products recommitted on the retained edit equal a fresh lowering
        // of the same edited program (S5-R125).
        let lowering = QueryExecutor(retained = true)
        MirFamilyRun.compile lowering Production original |> ignore
        let recommitted = MirFamilyRun.compile lowering Production edited
        let loweringClean = QueryExecutor(retained = true)
        let lowered = MirFamilyRun.compile loweringClean Production edited
        Assert.Equal(1L, recommitted.Lowered)
        Assert.True(lowered.Lowered >= 9L)

        Assert.Equal(
            Pipeline.fingerprint (Helpers.get lowered.Body),
            Pipeline.fingerprint (Helpers.get recommitted.Body)
        )

        lowering.Release()
        loweringClean.Release()

        let changed, _, changedCount =
            MirFamilyRun.ready retained Production MirPhaseChain.ready environment

        Assert.True(Result.isOk changed)
        Assert.Equal(freshCount "functions-lowered", changedCount "functions-lowered")
        Assert.Equal(1L, changedCount "mir-lowered-environment-captures")
        retained.Release()
        clean.Release()

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``actual MirLowered prepared application members recommit with current source owners``() =
        let source =
            "module Main; struct Envelope[T] { Value: T; } func Earlier(): i32 { return 0; } func Read(box: Envelope[i32]): i32 { return box.Value; } export func Main(): i32 { let box = Envelope[i32] { Value: 42 }; return Read(box); }"

        let edited =
            source.Replace("return 0;", "let first = 0; let second = 1; _ = first; _ = second; return 0;")

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compile retained Production source
        let reused = MirFamilyRun.compile retained Production edited
        let freshExecutor = QueryExecutor(retained = true)
        Assert.Empty(freshExecutor.Records())
        let fresh = MirFamilyRun.compile freshExecutor Production edited
        Assert.True(Result.isOk first.Body && Result.isOk reused.Body && Result.isOk fresh.Body)
        Assert.Equal(1L, reused.Lowered)
        Assert.Equal(3L, fresh.Lowered)
        Assert.Equal<Map<string, int64>>(fresh.Work, reused.Work)
        Assert.Equal(Pipeline.fingerprint (Helpers.get fresh.Body), Pipeline.fingerprint (Helpers.get reused.Body))
        retained.Release()
        freshExecutor.Release()

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``actual MirLowered missing source owners refuse without replay or retained products``() =
        let source =
            "module Main; func Read(value: i32): i32 { return value; } export func Main(): i32 { return Read(42); }"

        let missing (program: HirProgram) =
            { program with
                SourceCoordinates = BodyReuse.emptySourceCoordinates }

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compileWithHir missing retained Production source
        let again = MirFamilyRun.compileWithHir missing retained Production source
        let freshExecutor = QueryExecutor(retained = true)
        let fresh = MirFamilyRun.compileWithHir missing freshExecutor Production source
        Assert.True(Result.isOk first.Body && Result.isOk again.Body && Result.isOk fresh.Body)
        Assert.Equal(2L, again.Lowered)
        Assert.Equal(fresh.Lowered, again.Lowered)
        Assert.Equal<Map<string, int64>>(fresh.Work, again.Work)
        Assert.Equal(Pipeline.fingerprint (Helpers.get fresh.Body), Pipeline.fingerprint (Helpers.get again.Body))

        Assert.DoesNotContain(
            retained.Records(),
            fun row -> row.Key.StartsWith("MirLowered:", StringComparison.Ordinal)
        )

        retained.Release()
        freshExecutor.Release()

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``actual MirLowered recommits shifted source and HIR locals against new empty retained MIR``() =
        let original =
            "module Main; func Earlier(): i32 { return 0; } func Stay(): i32 { let kept = 42; return kept; } export func Main(): i32 { return Stay(); }"

        let edited =
            original.Replace("return 0;", "let first = 0; let second = 1; _ = first; _ = second; return 0;")

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compile retained Production original
        let reused = MirFamilyRun.compile retained Production edited
        let freshExecutor = QueryExecutor(retained = true)
        Assert.Equal(0L, freshExecutor.Statistics().CacheHits)
        let fresh = MirFamilyRun.compile freshExecutor Production edited
        Assert.True(Result.isOk first.Body && Result.isOk reused.Body && Result.isOk fresh.Body)
        Assert.Equal(1L, reused.Lowered)
        Assert.Equal(3L, fresh.Lowered)
        Assert.Equal<Map<string, int64>>(fresh.Work, reused.Work)
        Assert.Equal(Pipeline.fingerprint (Helpers.get fresh.Body), Pipeline.fingerprint (Helpers.get reused.Body))
        Assert.Contains(retained.Records(), fun row -> row.Key.StartsWith("MirLowered:", StringComparison.Ordinal))
        retained.Release()
        freshExecutor.Release()

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``actual MirLowered rejects a changed HIR to MIR numbering relation``() =
        let source =
            "module Main; func Value(first: i32, second: i32): i32 { return first; } export func Main(): i32 { return Value(42, 0); }"

        let swap (program: HirProgram) =
            let target = program.Bodies |> List.find (fun body -> body.Name = "Value")
            let first, second = target.Parameters[0].LocalId, target.Parameters[1].LocalId

            let mapping =
                { BoundRewrite.identity with
                    Local =
                        fun identity ->
                            if identity = first then second
                            elif identity = second then first
                            else identity }

            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = target.FunctionId then
                            HirIdentityRewrite.body mapping body
                        else
                            body) }

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compile retained Production source
        let reused = MirFamilyRun.compileWithHir swap retained Production source
        let freshExecutor = QueryExecutor(retained = true)
        let fresh = MirFamilyRun.compileWithHir swap freshExecutor Production source
        Assert.True(Result.isOk first.Body && Result.isOk reused.Body && Result.isOk fresh.Body)
        Assert.Equal(1L, reused.Lowered)
        Assert.Equal<Map<string, int64>>(fresh.Work, reused.Work)
        Assert.Equal(Pipeline.fingerprint (Helpers.get fresh.Body), Pipeline.fingerprint (Helpers.get reused.Body))
        retained.Release()
        freshExecutor.Release()

[<Trait("Slice", "mir")>]
type MirQueryFamilyTests() =
    // A `use` of a must_drop resource with a capturing closure in a generic with two instances
    // (corpus run/mir-identity/generic-use-cleanup-guarded-alternatives.buk).
    let useCleanup (last: int) =
        "module Main; interface Gate { func Check(self): i32; } struct Code { Value: i32; } conform Code to Gate { func Check(self): i32 { return self.Value; } } struct Wide { Count: i32; } conform Wide to Gate { func Check(self): i32 { return self.Count + 1; } } @must_drop struct Resource[T] { Value: T; @cleanup func Close(take self) requires T: Gate { return; } } type Score = func(): i32; func Measure[T](take value: T, flag: i32): i32 requires T: Gate { use item = Resource[T] { Value: value }; let base = item.Value.Check(); let bonus: Score = [copy base] || base + 1; return match (flag, base) { (v, 11) | (11, v) if v == 1 => bonus(), (v, 13) | (13, v) if v > 5 => base + v, _ => 0, }; } export func Main(): i32 { return Measure(Code { Value: 11 }, 1) + Measure(Wide { Count: 12 }, "
        + string last
        + "); }"

    // A generic with a defer and a capturing closure (MirLocalNumberingTests' shapes).
    let genericDefer (start: int) =
        "module Main; type Work = func(): i32; func Apply(value: i32): i32 { var offset = value + 1; let add: Work = [copy offset] || offset + 1; defer { offset = 0; } return match add() { 0 => 1, other => other, }; } func Keep[T](take value: T): T { let kept = value; return kept; } export func Main(): i32 { let start = "
        + string start
        + "; return Apply(Keep(start)) + 1; }"

    let calls (leaf: string) =
        "module Main; "
        + leaf
        + " func Caller(value: i32): i32 { return Leaf(value); } func Other(value: i32): i32 { return value * 2; } export func Main(): i32 { return Caller(41) + Other(0); }"

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``actual lowered generic and closure graphs match fresh before further transforms``() =
        let builtins, hir, seed = MirWorkCheck.seeded (useCleanup 13)

        let fresh, freshWork =
            MirWorkCheck.lowering MirWorkCheck.maximum 0L None builtins hir |> Helpers.get

        let reused, reusedWork =
            MirWorkCheck.lowering MirWorkCheck.maximum 0L seed builtins hir |> Helpers.get

        let combined body =
            let mutable functions = []

            let observe (raw: UncheckedMir) =
                functions <- raw.Functions @ (raw.FunctionTemplates |> List.map _.Function)
                raw

            Assert.Equal(Ok(), Pipeline.tryAdmitSemanticGenericUnchecked observe body)
            functions

        Assert.Equal(freshWork, reusedWork)
        Assert.Equal(Pipeline.workTrace fresh, Pipeline.workTrace reused)
        Assert.Equal(Pipeline.fingerprint fresh, Pipeline.fingerprint reused)
        Assert.Equal(MirFacts.sharingDigest (combined fresh), MirFacts.sharingDigest (combined reused))

        Assert.Equal(
            Pipeline.fingerprint (Pipeline.instantiate fresh |> Helpers.get),
            Pipeline.fingerprint (Pipeline.instantiate reused |> Helpers.get)
        )

        seed.Value.Release()

    [<Theory; Trait("Category", "MirFamily")>]
    [<InlineData("use-cleanup")>]
    [<InlineData("generic-defer")>]
    member _.``an edited program reused charges exactly what its clean compile charges``(shape: string) =
        let original, edited =
            match shape with
            | "use-cleanup" -> useCleanup 13, useCleanup 14
            | _ -> genericDefer 20, genericDefer 21

        let first, reused, clean = MirFamilyRun.editedTwice Production original edited
        Assert.True(Result.isOk first.Body && Result.isOk reused.Body && Result.isOk clean.Body)
        Assert.Equal<Map<string, int64>>(clean.Work, reused.Work)
        Assert.True(reused.Verified < clean.Verified, $"reused {reused.Verified}, clean {clean.Verified}")

        Assert.Equal(Pipeline.fingerprint (Helpers.get clean.Body), Pipeline.fingerprint (Helpers.get reused.Body))

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a function that touches the shared substitution catalog is transient and charges once``() =
        // Measure[T]'s `item.Value.Check()` is an interface call on a type parameter: its
        // SemanticGeneric verification substitutes the method contract through the shared
        // catalog (R95). (A generic without interface calls makes no substitution request.)
        let first, reused, clean =
            MirFamilyRun.editedTwice Production (useCleanup 13) (useCleanup 14)

        Assert.True(first.Transient > 0L, $"transient {first.Transient}")
        Assert.Equal(clean.Transient, reused.Transient)
        Assert.Equal<Map<string, int64>>(clean.Work, reused.Work)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``an equal-contract body edit re-verifies one function and a contract edit propagates``() =
        let original = calls "func Leaf(value: i32): i32 { return value + 1; }"
        let bodyEdit = calls "func Leaf(value: i32): i32 { return value + 2; }"

        let contractEdit =
            calls
                "func Leaf(value: i32): i32 { let kept = value; return kept + 1; } func Unused(take value: i32): i32 { return value; }"

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compile retained Production original
        Assert.True(first.Verified >= 4L, $"verified {first.Verified}")
        let body = MirFamilyRun.compile retained Production bodyEdit
        Assert.Equal(1L + body.Transient, body.Verified)
        let unchanged = MirFamilyRun.compile retained Production bodyEdit
        Assert.Equal(unchanged.Transient, unchanged.Verified)
        let contract = MirFamilyRun.compile retained Production contractEdit
        // A new declaration changes every function's header catalog: stage 1 keys bind it whole.
        Assert.True(contract.Verified >= first.Verified, $"verified {contract.Verified}")

        Assert.Equal<Map<string, int64>>(
            (MirFamilyRun.compile (QueryExecutor()) Production contractEdit).Work,
            contract.Work
        )

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``Shadow compares every reused product and Paranoid reuses none``() =
        let _, shadow, _ =
            MirFamilyRun.editedTwice (Shadow ShadowRecord) (useCleanup 13) (useCleanup 14)

        Assert.True(shadow.Verified > 0L)
        Assert.Empty(Pipeline.shadowRejections (Helpers.get shadow.Body))

        let _, paranoid, _ =
            MirFamilyRun.editedTwice Paranoid (useCleanup 13) (useCleanup 14)

        Assert.Equal(0L, paranoid.Verified)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a long call chain verifies its functions without nesting family demands``() =
        let length = 2000

        let functions =
            [ for index in 0 .. length - 1 ->
                  if index = length - 1 then
                      $"func F{index}(value: i32): i32 {{ return value + 1; }}"
                  else
                      $"func F{index}(value: i32): i32 {{ return F{index + 1}(value) + 1; }}" ]
            |> String.concat " "

        let source =
            "module Main; "
            + functions
            + " export func Main(): i32 { return F0(0) - 1958; }"

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compile retained Production source
        Assert.True(Result.isOk first.Body)
        Assert.True(first.Verified >= int64 length)
        let again = MirFamilyRun.compile retained Production source
        Assert.Equal(again.Transient, again.Verified)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a type or callee header meaning change misses every product that reads it``() =
        let source =
            "module Main; struct Cell { Value: i32; } func First(value: i32): i32 { return value; } func Stay(value: i32): i32 { return value + 1; } export func Main(): i32 { return Stay(41); }"

        for edited in
            [ source.Replace("Value: i32", "Value: bool")
              source.Replace("First(value: i32): i32", "First(value: i64): i64")
              source.Replace("First(value: i32)", "First(take value: i32)")
              source.Replace("First(value: i32)", "First(change value: i32)") ] do
            let _, reused, clean = MirFamilyRun.editedTwice Production source edited

            Assert.Equal(Pipeline.fingerprint (Helpers.get clean.Body), Pipeline.fingerprint (Helpers.get reused.Body))

            Assert.Equal(clean.Verified, reused.Verified)
            Assert.Equal<Map<string, int64>>(clean.Work, reused.Work)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``roots that enter the shared crossing owner are transient``() =
        let source =
            "module Main; func First(value: i32): i32 { return value; } func Stay(value: i32): i32 { return value + 1; } interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } func Again(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return Stay(41); }"

        let first, reused, clean = MirFamilyRun.editedTwice Production source source
        Assert.True(first.Transient >= 2L, $"transient {first.Transient}")
        Assert.Equal(reused.Transient, reused.Verified)
        Assert.Equal<Map<string, int64>>(clean.Work, reused.Work)

        Assert.Equal(Pipeline.fingerprint (Helpers.get clean.Body), Pipeline.fingerprint (Helpers.get reused.Body))

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``an aggregate-mode edit script charges every step's mir-work exactly as a clean build``() =
        // AUDIT B6a, rulings R11, R92 Q4 and R95 (d): the comparator in aggregate-work mode over a
        // program whose SemanticGeneric verification makes substitution requests.
        let root = Helpers.testArtifactRoot "mir-family-aggregate"
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]
name = \"mir-family-aggregate\"
kind = \"executable\"
root = \"src\"
entry = \"src/main.buk\"
"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), useCleanup 13)

        let pin: IncrementalParity.Pin =
            { Name = "mir-family-aggregate"
              Root = root
              Manifest = Path.Combine(root, "buk.toml")
              Grant = None
              Run = Some { Arguments = [] } }

        let step name before after : IncrementalParity.Step =
            { Name = name
              Edits = [ IncrementalParity.Replace("src/main.buk", before, after) ]
              Regrant = false }

        let reports =
            IncrementalParity.runAggregate
                pin
                [ step "argument-edit" "Count: 12 }, 13)" "Count: 12 }, 14)"
                  step "body-edit" "return self.Count + 1;" "return self.Count + 2;"
                  { Name = "revert"
                    Edits = [ IncrementalParity.Revert ]
                    Regrant = false } ]

        for report in reports do
            let work = Map.ofList report.Retained.Work
            Assert.True(Map.tryFind "mir-work" work |> Option.exists (fun value -> value > 0L), $"%A{work}")

    // A leaf whose contract relates its result to its parameter, called by a caller with its own
    // component (Contracts(scc), T4.8). The leaf comes last, so its edits move no other body's
    // source ranges (declaration-relative ranges are stage 2, ruling R94).
    static member private Views(leaf: string) =
        "module Main; func Caller(text: StringView): StringView { return Leaf(text); } func Other(value: i32): i32 { return value * 2; } export func Main(): i32 { let text = Caller(\"abc\"); _ = text; return Other(21); } "
        + leaf

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``an equal-contract body edit infers one component and a contract edit reaches its callers``() =
        let original =
            MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { return text; }"

        let bodyEdit =
            MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { let kept = text; return kept; }"

        let contractEdit =
            MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { _ = text; return \"x\"; }"

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compile retained Production original
        Assert.True(first.Contracts >= 3L, $"contracts {first.Contracts}")
        Assert.True(first.Lowered >= 4L, $"lowered {first.Lowered}")
        let body = MirFamilyRun.compile retained Production bodyEdit
        // The edited leaf lowers and infers again; its equal contract cuts its callers off.
        Assert.True(
            (body.Lowered, body.Contracts) = (1L, 1L),
            $"first {first.Lowered}/{first.Contracts}, body edit lowered {body.Lowered}, contracts {body.Contracts}"
        )

        let clean = MirFamilyRun.compile (QueryExecutor()) Production bodyEdit
        Assert.Equal<Map<string, int64>>(clean.Work, body.Work)
        Assert.Equal(Pipeline.fingerprint (Helpers.get clean.Body), Pipeline.fingerprint (Helpers.get body.Body))
        let bodyCounts = Pipeline.reuseCounts (Helpers.get body.Body) |> Map.ofList
        let cleanCounts = Pipeline.reuseCounts (Helpers.get clean.Body) |> Map.ofList
        Assert.True(bodyCounts["summary-inference-reused-components"] > 0L)
        Assert.Equal(0L, cleanCounts["summary-inference-reused-components"])
        Assert.True(bodyCounts["summary-inference-passes"] < cleanCounts["summary-inference-passes"])

        let histogram =
            Map.filter (fun (name: string) _ ->
                name.StartsWith("summary-component-size-")
                || name.StartsWith("summary-recursive-component-size-"))

        Assert.Equal<Map<string, int64>>(histogram cleanCounts, histogram bodyCounts)
        let contract = MirFamilyRun.compile retained Production contractEdit
        // The leaf's contract changed: its caller infers again, and so does Main, which reads the
        // caller's changed contract; Other's component is reused.
        Assert.Equal(3L, contract.Contracts)
        let clean = MirFamilyRun.compile (QueryExecutor()) Production contractEdit
        Assert.Equal<Map<string, int64>>(clean.Work, contract.Work)

        Assert.Equal(Pipeline.fingerprint (Helpers.get clean.Body), Pipeline.fingerprint (Helpers.get contract.Body))

    // A test-only registered pass (R102 d).
    static member private TestPass(name, phase, cached, interprocedural, reads, rewrite) =
        { Name = name
          Check = name
          Phase = phase
          Transform =
            FunctionPass
                { Reads = reads
                  Interprocedural = interprocedural
                  Cached = cached
                  Rewrite = rewrite } }

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``registered ready-chain passes run in order and each is followed by its Paranoid hook``() =
        let log = Collections.Generic.List<string>()

        let recording name =
            MirQueryFamilyTests.TestPass(
                name,
                CodegenReady,
                false,
                false,
                (fun _ -> []),
                fun check _ function' ->
                    check ()
                    log.Add name
                    function'
            )

        let source =
            MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { return text; }"

        let chain = MirPhaseChain.ready @ [ recording "first"; recording "second" ]
        let body, _, _ = MirFamilyRun.ready (QueryExecutor()) Paranoid chain source
        Assert.True(Result.isOk body)
        let firsts = log |> Seq.filter ((=) "first") |> Seq.length
        Assert.True(firsts > 0)
        // Every function passes the first pass before any passes the second.
        Assert.Equal<string list>(List.replicate firsts "first" @ List.replicate firsts "second", List.ofSeq log)

        // A pass whose output does not verify: Paranoid rejects it at its own check, Shadow records
        // the check's name, Production skips the hook.
        let emptied =
            MirQueryFamilyTests.TestPass(
                "Emptied",
                CodegenReady,
                false,
                false,
                (fun _ -> []),
                fun _ _ function' ->
                    { function' with
                        Blocks = function'.Blocks |> List.map (fun block -> { block with Terminator = None }) }
            )

        let chain = MirPhaseChain.ready @ [ emptied ]
        let paranoid, _, _ = MirFamilyRun.ready (QueryExecutor()) Paranoid chain source
        Assert.True(Result.isError paranoid)

        let shadow, _, _ =
            MirFamilyRun.ready (QueryExecutor()) (Shadow ShadowRecord) chain source

        Assert.Contains(Pipeline.verifiedShadowRejections (Helpers.get shadow), fun (check, _) -> check = "Emptied")

        let production, _, _ = MirFamilyRun.ready (QueryExecutor()) Production chain source
        Assert.True(Result.isOk production)

    [<Theory; Trait("Category", "MirFamily")>]
    [<InlineData(true)>]
    [<InlineData(false)>]
    member _.``a cached pass replays its work and a declared callee read invalidates only by its kind``(body: bool) =
        let original =
            MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { let a = text; return a; }"

        let edited =
            MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { var a = text; return a; }"

        let kind = if body then ChainBody else ChainContract

        // Each function reads every function it calls; through the CGSCC rule, Caller reads Leaf's
        // output of this pass (a completed callee SCC).
        let rec calls (value: MirValue) =
            (match value.Kind with
             | MirCall(target, _) -> [ target ]
             | _ -> [])
            @ (MirValue.children value |> List.collect calls)

        let reads (function': MirFunction) =
            MirFacts.functionValues function'
            |> List.collect calls
            |> List.distinct
            |> List.map (fun target -> target, kind)

        let echo =
            MirQueryFamilyTests.TestPass(
                "echo",
                CodegenReady,
                true,
                true,
                reads,
                fun check read function' ->
                    check ()

                    for target, kind in reads function' do
                        read target kind |> ignore

                    function'
            )

        let chain = MirPhaseChain.ready @ [ echo ]
        let retained = QueryExecutor(retained = true)
        let first, _, firstCounts = MirFamilyRun.ready retained Production chain original
        Assert.True(Result.isOk first)
        let total = firstCounts "echo-functions"
        Assert.True(total >= 4L, $"echo computes {total}")

        let again, againWork, againCounts =
            MirFamilyRun.ready retained Production chain original

        Assert.Equal(0L, againCounts "echo-functions")
        let _, cleanWork, _ = MirFamilyRun.ready (QueryExecutor()) Production chain original
        Assert.Equal<Map<string, int64>>(cleanWork, againWork)
        Assert.Equal(Pipeline.verifiedFingerprint (Helpers.get first), Pipeline.verifiedFingerprint (Helpers.get again))

        let changed, changedWork, changedCounts =
            MirFamilyRun.ready retained Production chain edited
        // Leaf's own product misses; its caller's misses only when it reads Leaf's body.
        Assert.Equal((if body then 2L else 1L), changedCounts "echo-functions")

        let clean, cleanWork, _ =
            MirFamilyRun.ready (QueryExecutor()) Production chain edited

        Assert.Equal<Map<string, int64>>(cleanWork, changedWork)

        Assert.Equal(
            Pipeline.verifiedFingerprint (Helpers.get clean),
            Pipeline.verifiedFingerprint (Helpers.get changed)
        )

    [<Theory; Trait("Category", "MirFamily")>]
    [<InlineData(false, false)>]
    [<InlineData(false, true)>]
    [<InlineData(true, false)>]
    [<InlineData(true, true)>]
    member _.``a recursive component reads pass inputs in either member order and its callers read outputs``
        (reverse: bool, bodyRead: bool)
        =
        let left =
            "func Left(value: i32): i32 { if value == 0 { return 1; } return Right(value - 1); }"

        let right =
            "func Right(value: i32): i32 { if value == 0 { return 2; } return Left(value - 1); }"

        let source =
            "module Main; "
            + (if reverse then right + left else left + right)
            + "func Caller(value: i32): i32 { return Left(value); } export func Main(): i32 { return Caller(2); }"

        let admitted, _, _ =
            MirFamilyRun.ready (QueryExecutor()) Production MirPhaseChain.ready source

        let input = Pipeline.value (Helpers.get admitted)

        let rows =
            input.Functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let members =
            input.Functions
            |> List.filter (fun function' ->
                let key = FunctionKeys.text function'.StableKey

                key.EndsWith("/function/Left", StringComparison.Ordinal)
                || key.EndsWith("/function/Right", StringComparison.Ordinal))
            |> List.map _.FunctionId
            |> Set.ofList

        Assert.Equal(2, members.Count)

        let definitions =
            input.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let kind = if bodyRead then ChainBody else ChainContract
        let targets = MirFacts.functionFunctionTargets ignore definitions Map.empty
        let seen = Collections.Generic.HashSet<FunctionId>()
        let mutable ownReads = 0
        let mutable completedOwnReads = 0
        let mutable externalReads = 0

        let pass =
            MirQueryFamilyTests.TestPass(
                "scc-input",
                CodegenReady,
                false,
                true,
                (fun function' -> targets function' |> List.map (fun target -> target, kind)),
                fun _ read function' ->
                    for target in targets function' do
                        let row = read target kind |> Option.get
                        let original = Map.find target rows

                        if members.Contains function'.FunctionId && members.Contains target then
                            ownReads <- ownReads + 1

                            if seen.Contains target then
                                completedOwnReads <- completedOwnReads + 1

                            Assert.Equal(original.NoAlloc, row.NoAlloc)
                        else
                            externalReads <- externalReads + 1
                            Assert.True(seen.Contains target)
                            Assert.Equal(not original.NoAlloc, row.NoAlloc)

                    seen.Add function'.FunctionId |> ignore

                    { function' with
                        NoAlloc = not function'.NoAlloc }
            )

        let output =
            MirPhaseChain.apply (MirWork.unmetered ignore ignore) pass input |> Helpers.get

        Assert.Equal(input.Functions.Length, output.Functions.Length)
        Assert.Equal(2, ownReads)
        Assert.Equal(1, completedOwnReads)
        Assert.Equal(2, externalReads)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``an uncached interprocedural pass rewrites each SCC wave identically at every job width``() =
        // T5.3: one SCC is one wave. Members read their own SCC through the pass input and
        // completed callees through their outputs; dispatching the wave in parallel must keep
        // those reads, the rewritten body and the charged work identical for jobs 1, 2 and 8.
        let source =
            "module Main; func Left(value: i32): i32 { if value == 0 { return 1; } return Right(value - 1); } func Right(value: i32): i32 { if value == 0 { return 2; } return Left(value - 1); } func Caller(value: i32): i32 { return Left(value); } export func Main(): i32 { return Caller(2); }"

        let admitted, _, _ =
            MirFamilyRun.ready (QueryExecutor()) Production MirPhaseChain.ready source

        let input = Pipeline.value (Helpers.get admitted)

        let definitions =
            input.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let targets = MirFacts.functionFunctionTargets ignore definitions Map.empty

        let run jobs =
            let queries = QueryExecutor()
            queries.BeginRequest()

            let pass =
                MirQueryFamilyTests.TestPass(
                    "wave",
                    CodegenReady,
                    false,
                    true,
                    (fun function' -> targets function' |> List.map (fun target -> target, ChainContract)),
                    fun check read function' ->
                        check ()

                        let mutable anyNoAlloc = false

                        for target in targets function' do
                            check ()

                            match read target ChainContract with
                            | Some row when row.NoAlloc -> anyNoAlloc <- true
                            | _ -> ()

                        { function' with
                            NoAlloc = function'.NoAlloc <> anyNoAlloc }
                )

            let result =
                queries.Evaluate(
                    QueryKey.create<UncheckedMir> "wave",
                    System.Threading.CancellationToken.None,
                    (fun () ->
                        let work =
                            { MirWork.ofExecutor
                                  queries
                                  System.Threading.CancellationToken.None
                                  "test"
                                  true
                                  (fun () ->
                                      queries.CheckWork(
                                          System.Threading.CancellationToken.None,
                                          "mir-work",
                                          queries.Limits.MaxMirWork
                                      ))
                                  ignore with
                                Jobs = jobs }

                        MirPhaseChain.apply work pass input),
                    StructuralFingerprint.ofValue
                )
                |> function
                    | Ok body -> body
                    | Error failure -> failwithf "%A" failure

            let work =
                queries.Statistics().RequestWork
                |> Map.tryFind "mir-work"
                |> Option.defaultValue 0L

            StructuralFingerprint.ofValue result |> ContentHash.value, work

        let expected = run 1
        Assert.True(snd expected > 0L)

        for jobs in [ 2; 8 ] do
            Assert.Equal(expected, run jobs)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``the primitive stages rewrite a suspending defer body identically at every job width``() =
        // T5.3: primitive's per-function stages (disjoint validation, defer expansion, reclaim
        // insertion) dispatch as canonical waves with per-task cleanup/copy queries while
        // MirAsync.primitive stays on the caller. A body holding suspending functions and
        // defer-bearing functions must reach CodegenReady with the same body and work at
        // jobs 1, 2 and 8.
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } func PauseAgain(waiter: erased Waiter): i32 { let live = 2; return live + await waiter.Wait(); } func WithDefer(value: i32): i32 { var offset = value + 1; defer { offset = 0; } return offset + 1; } func WithDeferAgain(value: i32): i32 { var offset = value + 2; defer { offset = 0; } if offset > 40 { return offset; } return offset - 1; } func Plain(value: i32): i32 { return value * 2; } export func Main(): i32 { return WithDefer(20) + WithDeferAgain(19) - Plain(1); }"

        let run jobs =
            let body, work, _ =
                MirFamilyRun.readyWithJobs jobs (QueryExecutor()) Production MirPhaseChain.ready source

            Pipeline.value (Helpers.get body), work

        let expectedBody, expectedWork = run 1
        Assert.True(expectedBody.Functions.Length >= 6)
        Assert.True(Map.tryFind "mir-work" expectedWork |> Option.exists (fun value -> value > 0L))

        for jobs in [ 2; 8 ] do
            let body, work = run jobs
            Assert.Equal<UncheckedMir>(expectedBody, body)
            Assert.Equal<Map<string, int64>>(expectedWork, work)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``isolated contract components batch speculatively and dependent reads stay exact at every job width``() =
        // T5.3: consecutive reusable components solve speculatively over one frozen snapshot;
        // a component whose recorded reads a predecessor's final row replaced is discarded
        // (its charges never replayed) and re-solved serially. Independent leaves validate,
        // dependent callers either validate in a later batch or fall back; the admitted body
        // and work are the serial ones at jobs 1, 2 and 8.
        let source =
            "module Main; func LeafA(text: StringView): StringView { return text; } func LeafB(text: StringView): StringView { return text; } func LeafC(text: StringView): StringView { return text; } func CallerA(text: StringView): StringView { return LeafA(text); } func CallerB(text: StringView): StringView { return LeafB(text); } export func Main(): i32 { let a = CallerA(\"abc\"); let b = CallerB(a); let c = LeafC(b); _ = c; return 42; }"

        let run jobs =
            let body, work, count =
                MirFamilyRun.readyWithJobs jobs (QueryExecutor()) Production MirPhaseChain.ready source

            Pipeline.value (Helpers.get body), work, count "contracts-precomputed"

        let expectedBody, expectedWork, expectedPrecomputed = run 1
        Assert.Equal(0L, expectedPrecomputed)

        for jobs in [ 2; 8 ] do
            let body, work, precomputed = run jobs
            Assert.Equal<UncheckedMir>(expectedBody, body)
            Assert.Equal<Map<string, int64>>(expectedWork, work)
            Assert.True(precomputed >= 1L, $"no speculative contract batch was consumed at jobs {jobs}")

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``summary inference and component size counts are job independent under speculation``() =
        // BP-R18 M2: a speculative contract solve counts privately and contributes only when
        // its precomputed outcome is applied; a discarded solve counts in its serial re-run.
        // The summary-inference and component-size counts are therefore the serial ones at
        // jobs 1, 2 and 8, with at least one speculative batch consumed at width.
        let source =
            "module Main; func LeafA(text: StringView): StringView { return text; } func LeafB(text: StringView): StringView { return text; } func LeafC(text: StringView): StringView { return text; } func CallerA(text: StringView): StringView { return LeafA(text); } func CallerB(text: StringView): StringView { return LeafB(text); } export func Main(): i32 { let a = CallerA(\"abc\"); let b = CallerB(a); let c = LeafC(b); _ = c; return 42; }"

        let measured (name: string) =
            [ "summary-inference-"
              "summary-component-size-"
              "summary-recursive-component-size-" ]
            |> List.exists (fun prefix -> name.StartsWith(prefix, StringComparison.Ordinal))

        let run jobs =
            let body, _, count =
                MirFamilyRun.instantiatedWithJobs jobs (QueryExecutor()) Production source

            let counts =
                Pipeline.reuseCounts (Helpers.get body)
                |> List.filter (fst >> measured)
                |> List.sort

            counts, count "contracts-precomputed", count "contracts-speculative-discarded"

        let expected, _, _ = run 1
        Assert.NotEmpty expected

        for jobs in [ 2; 8 ] do
            let counts, precomputed, discarded = run jobs
            Assert.True(precomputed >= 1L, $"no speculative contract batch was consumed at jobs {jobs}")
            // The discard path must be exercised too: a discarded solve that counted would
            // double-count and break equality with jobs 1 (BP-R31 F6).
            Assert.True(discarded >= 1L, $"no speculative contract solve was discarded at jobs {jobs}")
            Assert.Equal<(string * int64) list>(expected, counts)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``application templates and forwarded conformances stay out of speculative contract batches``() =
        // The batch subset excludes components with applications (their passes reach the
        // shared substitution catalog) and whole bodies with a forwarded conformance (its
        // derivation between components changes later reads). Both stay exact at every width
        // with no precompute consumed for the excluded work.
        let application =
            "module Main; func Keep[T](take value: T): T { let kept = value; return kept; } export func Main(): i32 { return Keep(41) + 1; }"

        // The forwarded program is corpus/run/borrow-fix-g2b1/nongeneric-forwarded-owned-next
        // (a conformance whose ItemRelation is .Forwarded) plus two plain functions.
        let forwarded =
            "module Main; union Option[T] { None, Some(T) } view struct TestView { Value: i32; } interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { Current: TestView; Tag: i32; func Next(change self): Option[TestView] { return Option[TestView].Some(TestView { Value: 42 }); } } conform Cursor to Iterator { type Item = TestView; relation ItemRelation = .Forwarded; } func Extra(value: i32): i32 { return value + 1; } func ExtraAgain(value: i32): i32 { return value + 2; } export func Main(): i32 { var c = Cursor { Current: TestView { Value: 42 }, Tag: 1 }; let picked = match c.Next() { .None => 1, .Some(v) => v.Value, }; return picked + Extra(0) + ExtraAgain(0); }"

        for source in [ application; forwarded ] do
            let run jobs =
                let body, work, count =
                    MirFamilyRun.readyWithJobs jobs (QueryExecutor()) Production MirPhaseChain.ready source

                Pipeline.value (Helpers.get body), work, count "contracts-precomputed"

            let expectedBody, expectedWork, _ = run 1

            for jobs in [ 2; 8 ] do
                let body, work, precomputed = run jobs
                Assert.Equal<UncheckedMir>(expectedBody, body)
                Assert.Equal<Map<string, int64>>(expectedWork, work)
                Assert.Equal(0L, precomputed)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``production verification dispatches speculatively and stays exact at every job width``() =
        // T5.3 (PAR.2): each function's verification runs against private catalog forks,
        // a fresh recorded crossing state and a private constant budget; the caller
        // validates the R78 receipt and crossing roots in canonical order inside the
        // function's product or discards the outcome and verifies serially. A body mixing
        // generic instances, borrowed views and plain functions must admit identically:
        // body, work, functions verified and transience are the serial ones at jobs 1/2/8,
        // with at least one speculative outcome consumed at width.
        let source =
            "module Main; func Keep[T](take value: T): T { let kept = value; return kept; } func Leaf(text: StringView): StringView { return text; } func LeafAgain(text: StringView): StringView { return Leaf(text); } func Plain(value: i32): i32 { return value * 2; } func PlainAgain(value: i32): i32 { return Plain(value) + 1; } export func Main(): i32 { let text = LeafAgain(\"abc\"); _ = text; return Keep(41) + PlainAgain(0) + Keep(1); }"

        let counts = [ "functions-verified"; "functions-verified-transient" ]

        let run jobs =
            let body, work, count =
                MirFamilyRun.readyWithJobs jobs (QueryExecutor()) Production MirPhaseChain.ready source

            Pipeline.value (Helpers.get body), work, counts |> List.map count, count "functions-verified-speculative"

        let expectedBody, expectedWork, expectedCounts, expectedSpeculative = run 1
        Assert.Equal(0L, expectedSpeculative)
        Assert.True(expectedBody.Functions.Length >= 5)

        for jobs in [ 2; 8 ] do
            let body, work, actualCounts, speculative = run jobs
            Assert.Equal<UncheckedMir>(expectedBody, body)
            Assert.Equal<Map<string, int64>>(expectedWork, work)
            Assert.Equal<int64 list>(expectedCounts, actualCounts)
            Assert.True(speculative >= 1L, $"no speculative verification was consumed at jobs {jobs}")

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``instantiation materializes speculatively and stays exact at every job width``() =
        // T5.3 (PAR.4): eligible applications materialize against private state forks;
        // an outcome that interned nothing is validated at its canonical point (R78
        // receipt, charges replayed in the schedule's order), anything that allocated or
        // interned is discarded and materialized serially. The instantiated body - dense
        // IDs included - and the charged work are the serial ones at jobs 1/2/8.
        let source =
            "module Main; func Keep[T](take value: T): T { let kept = value; return kept; } func Pair[A, B](take first: A, take second: B): A { _ = second; return first; } func Plain(value: i32): i32 { return value * 2; } func PlainAgain(value: i32): i32 { return Plain(value) + 1; } export func Main(): i32 { return Keep(41) + Keep(1) + Pair(3, true) + PlainAgain(Keep(0)); }"

        let run jobs =
            let body, work, count =
                MirFamilyRun.readyWithJobs jobs (QueryExecutor()) Production MirPhaseChain.ready source

            Pipeline.value (Helpers.get body), work, count "functions-materialized-speculative"

        let expectedBody, expectedWork, expectedSpeculative = run 1
        Assert.Equal(0L, expectedSpeculative)

        for jobs in [ 2; 8 ] do
            let body, work, speculative = run jobs
            Assert.Equal<UncheckedMir>(expectedBody, body)
            Assert.Equal<Map<string, int64>>(expectedWork, work)
            Assert.True(speculative >= 1L, $"no speculative materialization was consumed at jobs {jobs}")

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a deep generic instance chain materializes identically at every job width``() =
        // T5.3 (PAR.4/PAR.7): a nested instance chain (each level's instance demands the
        // next, near the instantiation-growth boundary the binder admits) materializes
        // to the serial body and work at jobs 1/2/8; interning levels fall back serially
        // in demand order, so no outcome depends on the job count.
        let length = 40

        let functions =
            [ for index in 0 .. length - 1 ->
                  if index = length - 1 then
                      $"func G{index}[T](take value: T): T {{ return value; }}"
                  else
                      $"func G{index}[T](take value: T): T {{ return G{index + 1}(take value); }}" ]
            |> String.concat " "

        let source =
            "module Main; " + functions + " export func Main(): i32 { return G0(42); }"

        let run jobs =
            let body, work, _ =
                MirFamilyRun.readyWithJobs jobs (QueryExecutor()) Production MirPhaseChain.ready source

            Pipeline.value (Helpers.get body), work

        let expectedBody, expectedWork = run 1

        for jobs in [ 2; 8 ] do
            let body, work = run jobs
            Assert.Equal<UncheckedMir>(expectedBody, body)
            Assert.Equal<Map<string, int64>>(expectedWork, work)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a verification rejection is the canonical one at every job width``() =
        // T5.3 (PAR.2/PAR.7): a rejected body under dispatched verification reports the
        // serial first problem (DS1) for every job count, with the serial charged work:
        // speculative outcomes of the passing functions merge canonically and the
        // failing function's problem is its own.
        let source =
            "module Main; type Work = func(): i32; func Plain(value: i32): i32 { return value * 2; } func Mk(x: i32): (Work, i32) { return ([copy x] || x + 0, 1); } func PlainAgain(value: i32): i32 { return Plain(value) + 1; } export func Main(): i32 { let (f, k) = Mk(42); _ = PlainAgain(k); return f(); }"

        let run jobs =
            let body, work, _ =
                MirFamilyRun.readyWithJobs jobs (QueryExecutor()) Production MirPhaseChain.ready source

            body, work

        let expected, expectedWork = run 1
        Assert.True(Result.isError expected)

        for jobs in [ 2; 8 ] do
            let body, work = run jobs

            match expected, body with
            | Error expectedProblem, Error problem -> Assert.Equal(expectedProblem, problem)
            | _ -> Assert.Fail $"jobs {jobs} disagrees on rejection"

            Assert.Equal<Map<string, int64>>(expectedWork, work)

    [<Theory; Trait("Category", "MirFamily"); Trait("Category", "ExplainBorrow")>]
    [<InlineData("accepted")>]
    [<InlineData("two-functions")>]
    [<InlineData("unreachable-application")>]
    member _.``explain borrow after a build recomputes no accepted product and equals a fresh explanation``
        (shape: string)
        =
        // EXPLAIN-BORROW-QUERY-001 acceptance 3: `explain borrow`'s producer is the build's own
        // SemanticGeneric verification. Positive control: a fresh explanation verifies exactly the
        // functions a fresh build verifies (more than none). On the build's retained executor it
        // then reuses every accepted Verified(function) product (only rejected, transient ones
        // recompute, R95) and returns the fresh explanation's rejections with the fresh work, at
        // every job width. `unreachable-application` is the domain fixture: an accepted interface
        // default at the generic head's own `Crate[T]` that the build never verifies. A producer
        // that verified more than the build's set fails the positive control (its fresh count
        // exceeds the build's) and, for a non-transient product, the computes-equal-transient check.
        let prelude =
            "view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; }"

        let conflict =
            "var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value;"

        let source =
            match shape with
            | "accepted" ->
                "module Main; func Keep[T](take value: T): T { let kept = value; return kept; } func Leaf(text: StringView): StringView { return text; } func LeafAgain(text: StringView): StringView { return Leaf(text); } func Plain(value: i32): i32 { return value * 2; } export func Main(): i32 { let text = LeafAgain(\"abc\"); _ = text; return Keep(41) + Plain(0) + Keep(1); }"
            | "two-functions" ->
                "module Main; "
                + prelude
                + " func First(): i32 { "
                + conflict
                + " } func Second(): i32 { var other = Cell { Value: 1 }; let held = Borrow(other); Reset(change other); return held.Value; } export func Main(): i32 { return First() + Second(); }"
            | _ ->
                "module Main; struct Crate[T] { item: T; } interface G1 { func Get(self): i32 { return 42; } } conform[T] Crate[T] to G1; export func Main(): i32 { let c = Crate[i32] { item: 1 }; return c.Get(); }"

        let accepted = shape <> "two-functions"

        let explain jobs queries =
            let rejections, work, count =
                MirFamilyRun.explainWithJobs jobs queries Production source

            sprintf "%A" rejections, work, count

        let freshRejections, freshWork, freshCount =
            explain 1 (QueryExecutor(retained = true))

        let _, _, buildCount =
            MirFamilyRun.instantiatedWithJobs 1 (QueryExecutor(retained = true)) Production source

        Assert.True(freshCount "functions-verified" > 0L, "a fresh explanation verified no function")
        Assert.Equal(buildCount "functions-verified", freshCount "functions-verified")

        if accepted then
            Assert.Equal("[]", freshRejections)
        else
            Assert.NotEqual<string>("[]", freshRejections)

        for jobs in [ 1; 2; 8 ] do
            let retained = QueryExecutor(retained = true)

            let built, _, _ = MirFamilyRun.instantiatedWithJobs jobs retained Production source

            Assert.Equal(accepted, Result.isOk built)
            let rejections, work, count = explain jobs retained
            Assert.Equal(freshRejections, rejections)
            Assert.Equal<Map<string, int64>>(freshWork, work)
            Assert.Equal(count "functions-verified-transient", count "functions-verified")

            // Only transient products recompute (R95: rejected ones, and here the interface
            // default's application, which touches the shared substitution catalog).
            if shape = "accepted" then
                Assert.Equal(0L, count "functions-verified")
            elif accepted then
                Assert.Equal(1L, count "functions-verified")
            else
                Assert.True(count "functions-verified" > 0L, "the rejected products did not recompute")

    [<Fact; Trait("Category", "MirFamily"); Trait("Category", "ExplainBorrow")>]
    member _.``explain borrow cancelled inside its verification leaves the retained executor exact``() =
        // EXPLAIN-BORROW-QUERY-001 acceptance 2: the request is cancelled from inside the producer
        // (at its first Verified(function) compute, a caller-side count, so the cancel lands at that
        // canonical point). It surfaces Cancelled, and the next explanation on the same retained
        // executor equals a fresh one: rejections and work.
        let source =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; } func Plain(value: i32): i32 { return value * 2; } func First(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value; } export func Main(): i32 { return First() + Plain(1); }"

        let retained = QueryExecutor(retained = true)

        let cancelled, _, cancelledCount =
            MirFamilyRun.stagesCancellingAt "functions-verified" 1 retained source (fun counted builtins hir ->
                Pipeline.lowerWithWork counted builtins hir
                |> Pipeline.semanticGenericRejectionsWithWork Production counted
                |> fun rejections -> (Ok rejections: Result<MirRejection list, MirRejection>))

        Assert.True(cancelledCount "functions-verified" >= 1L, "the cancel point was never reached")

        match cancelled with
        | Error Cancelled -> ()
        | other -> Assert.Fail($"expected the explanation to surface Cancelled, got %A{other}")

        let rejections, work, _ = MirFamilyRun.explainWithJobs 1 retained Production source

        let freshRejections, freshWork, _ =
            MirFamilyRun.explainWithJobs 1 (QueryExecutor(retained = true)) Production source

        Assert.NotEmpty freshRejections
        Assert.Equal(sprintf "%A" freshRejections, sprintf "%A" rejections)
        Assert.Equal<Map<string, int64>>(freshWork, work)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``an edited body reuses retained verification products identically under dispatch``() =
        // T5.3 (PAR.2): on a retained executor the second request's Verified products hit
        // and the speculative outcomes are ignored; an edit to one function re-verifies
        // under dispatch and the edited-reused result, work and transience equal a fresh
        // serial compile of the edited source.
        let source =
            "module Main; func Leaf(text: StringView): StringView { return text; } func LeafAgain(text: StringView): StringView { return Leaf(text); } func Plain(value: i32): i32 { return value * 2; } func PlainAgain(value: i32): i32 { return Plain(value) + 1; } export func Main(): i32 { let text = LeafAgain(\"abc\"); _ = text; return PlainAgain(20); }"

        let edited = source.Replace("value * 2", "value * 3")
        let retained = QueryExecutor(retained = true)

        MirFamilyRun.readyWithJobs 8 retained Production MirPhaseChain.ready source
        |> ignore

        let reusedBody, reusedWork, reusedCount =
            MirFamilyRun.readyWithJobs 8 retained Production MirPhaseChain.ready edited

        let freshBody, freshWork, freshCount =
            MirFamilyRun.readyWithJobs 1 (QueryExecutor()) Production MirPhaseChain.ready edited

        Assert.Equal<UncheckedMir>(Pipeline.value (Helpers.get freshBody), Pipeline.value (Helpers.get reusedBody))

        Assert.Equal<Map<string, int64>>(freshWork, reusedWork)

        // The retained route recomputes only what the edit touched: strictly fewer
        // verification computes than the fresh serial compile, none of them transient
        // here, with every product it does compute validated under dispatch.
        Assert.True(reusedCount "functions-verified" < freshCount "functions-verified")
        Assert.Equal(freshCount "functions-verified-transient", reusedCount "functions-verified-transient")

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a capacity crossing inside the verification and instantiation waves is the serial crossing at every job width``
        ()
        =
        // T5.3 (PAR.7): speculate-then-validate charges only on the caller, in canonical
        // order, so a mir-work cap one unit under the serial total of lowering plus
        // instantiation crosses at the same unit, with the same capacity facts and
        // terminal work, at jobs 1/2/8 - never inside a worker.
        let source =
            "module Main; func Keep[T](take value: T): T { let kept = value; return kept; } func Leaf(text: StringView): StringView { return text; } func LeafAgain(text: StringView): StringView { return Leaf(text); } func Plain(value: i32): i32 { return value * 2; } func PlainAgain(value: i32): i32 { return Plain(value) + 1; } export func Main(): i32 { let text = LeafAgain(\"abc\"); _ = text; return Keep(41) + PlainAgain(0) + Keep(1); }"

        let run jobs maximumValue =
            MirFamilyRun.instantiateCapped jobs maximumValue (QueryExecutor()) source

        let baseline, total = run 1 2000000000

        match baseline with
        | Ok _ -> ()
        | other -> Assert.Fail($"expected the uncapped baseline to instantiate, got {other}")

        let cap = int total - 1
        let expected, expectedWork = run 1 cap

        let expectedCapacity =
            match expected with
            | Error(Capacity capacity) -> capacity
            | other -> failwithf "expected the serial run to cross capacity, got %A" other

        Assert.Equal(int64 cap + 1L, expectedWork)

        for jobs in [ 2; 8 ] do
            let actual, work = run jobs cap

            match actual with
            | Error(Capacity capacity) ->
                Assert.Equal<QueryCapacity>(
                    { expectedCapacity with
                        Key = capacity.Key },
                    capacity
                )
            | other -> Assert.Fail($"expected a capacity crossing at jobs {jobs}, got {other}")

            Assert.Equal(expectedWork, work)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a crossing node ceiling crossed by validation replay discards to the serial raise``() =
        // RM-1 (REVMIR-r1): no source program reaches the crossing ceilings inside MIR
        // verification, so this pins the owner directly. The shared crossing facts
        // already hold one long payload chain; the speculative outcome's recorded root
        // heads a second chain that crosses the node ceiling only against that shared
        // cumulative state (a fresh state answers it). Validation must discard -
        // return false, spend no receipt, advance no counter - instead of raising
        // here, where none of the function's charges have replayed; the serial query
        // of the same root then raises the serial BND001, and the first chain's
        // memoized answer is unchanged.
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let chain baseId count =
            [ for index in 0 .. count - 1 ->
                  let typeId = TypeId.create (baseId + index)

                  let next =
                      if index + 1 < count then
                          TypeId.create (baseId + index + 1)
                      else
                          builtins.Bool

                  typeId, SpeculationFixture.definition typeId (MirBox next) [] ]

        let definitions = chain 100000 16000 @ chain 200000 1000 |> Map.ofList
        let rootA = TypeId.create 100000
        let rootB = TypeId.create 200000
        let catalog = SpeculationFixture.catalog context builtins definitions
        let shared = MirFacts.createCrossingFacts builtins definitions Map.empty
        let expectedA = MirFacts.queryCrossingFacts shared rootA

        let fresh = MirFacts.createCrossingFacts builtins definitions Map.empty
        let expectedB = MirFacts.queryCrossingFacts fresh rootB
        Assert.Equal<Set<CrossingFact>>(expectedA, expectedB)

        let taskBudget = Meta.constantBudget ()
        let _, receipt = Meta.captureConstantWork taskBudget (fun () -> ())
        let speculation = SpeculationFixture.speculation receipt [ rootB, expectedB ] false
        let facts = SpeculationFixture.verificationFacts catalog shared

        Assert.False(MirFlowVerification.applySpeculation (MirWork.unmetered ignore ignore) facts speculation)
        Assert.Equal(65536, catalog.ConstantBudget.Remaining)
        Assert.Equal(0L, catalog.SubstitutionRequests)
        Assert.Equal(0L, catalog.ConstantNormalizationRequests)

        let error =
            Assert.Throws<InvalidOperationException>(fun () -> MirFacts.queryCrossingFacts shared rootB |> ignore)

        Assert.Contains("node budget", error.Message)
        Assert.Equal<Set<CrossingFact>>(expectedA, MirFacts.queryCrossingFacts shared rootA)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a crossing edge ceiling crossed by validation replay discards to the serial raise``() =
        // RM-1, the edge ceiling: aggregate chains whose member edges cross the edge
        // ceiling only against the shared cumulative state. Same disposition as the
        // node ceiling: discard at validation, the serial query raises BND001, and
        // the committed chain's answer is unchanged.
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let leaves = [ for index in 0..8 -> TypeId.create (300000 + index) ]

        let field index typeId : MirFieldDefinition =
            { FieldId = FieldId.create (index + 1)
              Name = "field"
              Type = typeId }

        let aggregates baseId count =
            [ for index in 0 .. count - 1 ->
                  let typeId = TypeId.create (baseId + index)

                  let next =
                      if index + 1 < count then
                          TypeId.create (baseId + index + 1)
                      else
                          leaves.Head

                  let fields = (next :: leaves) |> List.mapi field
                  typeId, SpeculationFixture.definition typeId MirStruct fields ]

        let definitions =
            [ for leaf in leaves -> leaf, SpeculationFixture.definition leaf MirStruct [] ]
            @ aggregates 310000 6000
            @ aggregates 320000 1000
            |> Map.ofList

        let rootA = TypeId.create 310000
        let rootB = TypeId.create 320000
        let catalog = SpeculationFixture.catalog context builtins definitions
        let shared = MirFacts.createCrossingFacts builtins definitions Map.empty
        let expectedA = MirFacts.queryCrossingFacts shared rootA

        let fresh = MirFacts.createCrossingFacts builtins definitions Map.empty
        let expectedB = MirFacts.queryCrossingFacts fresh rootB
        Assert.Equal<Set<CrossingFact>>(expectedA, expectedB)

        let taskBudget = Meta.constantBudget ()
        let _, receipt = Meta.captureConstantWork taskBudget (fun () -> ())
        let speculation = SpeculationFixture.speculation receipt [ rootB, expectedB ] false
        let facts = SpeculationFixture.verificationFacts catalog shared

        Assert.False(MirFlowVerification.applySpeculation (MirWork.unmetered ignore ignore) facts speculation)
        Assert.Equal(65536, catalog.ConstantBudget.Remaining)
        Assert.Equal(0L, catalog.SubstitutionRequests)
        Assert.Equal(0L, catalog.ConstantNormalizationRequests)

        let error =
            Assert.Throws<InvalidOperationException>(fun () -> MirFacts.queryCrossingFacts shared rootB |> ignore)

        Assert.Contains("edge budget", error.Message)
        Assert.Equal<Set<CrossingFact>>(expectedA, MirFacts.queryCrossingFacts shared rootA)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a wrote speculative verification outcome is discarded whole``() =
        // RM-2 (REVMIR-r1): the fork-write discard at its owner. The same synthetic
        // outcome - current receipt, matching crossing root - is accepted when it
        // wrote nothing (the receipt spends through the serial budget and the shared
        // counters advance by its deltas) and discarded whole when it wrote its
        // catalog forks (nothing spent, nothing advanced): consuming a wrote outcome
        // would publish fork-side identities the serial schedule never allocated, so
        // dropping the wrote check fails this fact. No compiled fixture writes a fork
        // (the binder closes its applications and ordinary verification substitutes
        // hit-only; nine candidate programs probed by MUSE-MIR-g6 all read
        // speculative-discarded = 0), so the row is unit-level at the validation owner.
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let root = TypeId.create 100000

        let definitions =
            Map.ofList [ root, SpeculationFixture.definition root (MirBox builtins.Bool) [] ]

        let run wrote =
            let catalog = SpeculationFixture.catalog context builtins definitions
            let crossing = MirFacts.createCrossingFacts builtins definitions Map.empty

            let expected =
                MirFacts.queryCrossingFacts (MirFacts.createCrossingFacts builtins definitions Map.empty) root

            let taskBudget = Meta.constantBudget ()

            let _, receipt =
                Meta.captureConstantWork taskBudget (fun () ->
                    for _ in 1..3 do
                        Meta.visitConstantWork taskBudget)

            let speculation = SpeculationFixture.speculation receipt [ root, expected ] wrote
            let facts = SpeculationFixture.verificationFacts catalog crossing

            MirFlowVerification.applySpeculation (MirWork.unmetered ignore ignore) facts speculation, catalog

        let accepted, catalog = run false
        Assert.True(accepted)
        Assert.Equal(65536 - 3, catalog.ConstantBudget.Remaining)
        Assert.Equal(5L, catalog.SubstitutionRequests)
        Assert.Equal(7L, catalog.ConstantNormalizationRequests)

        let accepted, catalog = run true
        Assert.False(accepted)
        Assert.Equal(65536, catalog.ConstantBudget.Remaining)
        Assert.Equal(0L, catalog.SubstitutionRequests)
        Assert.Equal(0L, catalog.ConstantNormalizationRequests)
        Assert.Empty(catalog.ConstantFailures)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``cancellation inside a dispatched verification wave surfaces as the request cancellation``() =
        // RM-2 (REVMIR-r1): cancellation through a dispatched verification wave, not
        // only the MirWork transport. The token cancels at the first consumed
        // speculative verification outcome (a caller-side count, so the point is
        // deterministic): the wave was dispatched and one outcome merged before the
        // request surfaces Cancelled - never a diagnostic, a capacity or a partial
        // body. At jobs 1 the count never fires and the same cancelling harness
        // completes with the baseline body.
        let source =
            "module Main; func Keep[T](take value: T): T { let kept = value; return kept; } func Leaf(text: StringView): StringView { return text; } func LeafAgain(text: StringView): StringView { return Leaf(text); } func Plain(value: i32): i32 { return value * 2; } func PlainAgain(value: i32): i32 { return Plain(value) + 1; } export func Main(): i32 { let text = LeafAgain(\"abc\"); _ = text; return Keep(41) + PlainAgain(0) + Keep(1); }"

        let result, _, count =
            MirFamilyRun.readyWithJobsCancellingAt
                "functions-verified-speculative"
                8
                (QueryExecutor())
                Production
                MirPhaseChain.ready
                source

        Assert.True(
            count "functions-verified-speculative" >= 1L,
            "the cancel point was never reached: no speculative outcome merged"
        )

        match result with
        | Error Cancelled -> ()
        | other -> Assert.Fail($"expected the cancelled wave to surface Cancelled, got {other}")

        let serial, _, serialCount =
            MirFamilyRun.readyWithJobsCancellingAt
                "functions-verified-speculative"
                1
                (QueryExecutor())
                Production
                MirPhaseChain.ready
                source

        Assert.Equal(0L, serialCount "functions-verified-speculative")

        let expectedBody =
            match serial with
            | Ok body -> Pipeline.value body
            | Error failure -> failwithf "expected the serial run to complete, got %A" failure

        let freshBody, _, _ =
            MirFamilyRun.readyWithJobs 1 (QueryExecutor()) Production MirPhaseChain.ready source

        Assert.Equal<UncheckedMir>(expectedBody, Pipeline.value (Helpers.get freshBody))


    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a request executor keys no family product and matches the retained route``() =
        // Products are kept only for a later request of a retained executor (ruling R93, K2): a
        // one-shot request executor computes every family product in place, records no
        // Verified/MirLowered/Contracts/pass query and spells no key, with the retained route's
        // body, rejection, work and computes (PR 77 review, perf F1).
        let cached =
            MirQueryFamilyTests.TestPass(
                "cached",
                CodegenReady,
                true,
                false,
                (fun _ -> []),
                fun check _ function' ->
                    check ()
                    function'
            )

        let chain = MirPhaseChain.ready @ [ cached ]
        let families = [ "Verified:"; "MirLowered:"; "Contracts:"; "cached:" ]

        let familyRecords (queries: QueryExecutor) =
            queries.Records()
            |> List.filter (fun record -> families |> List.exists record.Key.StartsWith)

        let names =
            [ "functions-verified"
              "functions-verified-transient"
              "functions-lowered"
              "contracts-inferred"
              "cached-functions" ]

        let rejected =
            "module Main; type Work = func(): i32; func Mk(x: i32): (Work, i32) { return ([copy x] || x + 0, 1); } export func Main(): i32 { let (f, k) = Mk(42); return f(); }"

        for source in
            [ MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { return text; }"
              useCleanup 13
              rejected ] do
            let oneShot = QueryExecutor(measure = true)
            let retained = QueryExecutor(measure = true, retained = true)

            let familiesOf queries =
                (MirWork.ofExecutor queries CancellationToken.None "test" true ignore ignore).Families

            Assert.False((familiesOf oneShot).Retained)
            Assert.True((familiesOf retained).Retained)
            Assert.False((MirWork.unmetered ignore ignore).Families.Retained)
            let once, onceWork, onceCounts = MirFamilyRun.ready oneShot Production chain source
            let kept, keptWork, keptCounts = MirFamilyRun.ready retained Production chain source

            Assert.Empty(familyRecords oneShot)
            Assert.Equal<Map<string, int64>>(keptWork, onceWork)
            Assert.Equal<int64 list>(names |> List.map keptCounts, names |> List.map onceCounts)

            match once, kept with
            | Ok once, Ok kept ->
                Assert.Equal(Pipeline.verifiedFingerprint kept, Pipeline.verifiedFingerprint once)
                Assert.True(onceCounts "functions-lowered" > 0L)
                Assert.True(onceCounts "cached-functions" > 0L)

                for family in [ "Verified:"; "MirLowered:"; "cached:" ] do
                    Assert.Contains(familyRecords retained, fun record -> record.Key.StartsWith family)

                // A second request: the retained executor reuses, the request executor recomputes
                // every product, and both charge the same work.
                let _, againWork, againCounts = MirFamilyRun.ready oneShot Production chain source

                let _, reusedWork, reusedCounts =
                    MirFamilyRun.ready retained Production chain source

                Assert.Empty(familyRecords oneShot)
                Assert.Equal<int64 list>(names |> List.map onceCounts, names |> List.map againCounts)
                Assert.Equal(0L, reusedCounts "functions-lowered")
                Assert.Equal(0L, reusedCounts "cached-functions")
                Assert.Equal<Map<string, int64>>(againWork, reusedWork)
            | Error once, Error kept -> Assert.Equal(kept, once)
            | once, kept -> failwithf "the routes disagree: %A against %A" (Result.isOk once) (Result.isOk kept)

        // The Views program's components are Contracts(scc) products on the retained route.
        let retained = QueryExecutor(retained = true)

        MirFamilyRun.ready
            retained
            Production
            chain
            (MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { return text; }")
        |> ignore

        Assert.Contains(familyRecords retained, fun record -> record.Key.StartsWith "Contracts:")

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a pass that reads a function outside its completed callees or its own SCC fails closed``() =
        let source =
            MirQueryFamilyTests.Views "func Leaf(text: StringView): StringView { return text; }"

        // Every function reads every other function: the first function rewritten reads one whose
        // SCC is not complete and is not its own (R102 c).
        let everything =
            MirQueryFamilyTests.TestPass(
                "everything",
                CodegenReady,
                false,
                true,
                (fun _ -> []),
                fun _ read function' ->
                    for other in 0..4096 do
                        read (FunctionId.create other) ChainContract |> ignore

                    function'
            )

        let error =
            Assert.Throws<InvalidOperationException>(fun () ->
                MirFamilyRun.ready (QueryExecutor()) Production (MirPhaseChain.ready @ [ everything ]) source
                |> ignore)

        Assert.Contains("MIR089", error.Message)

    [<Fact; Trait("Category", "MirFamily")>]
    member _.``a long chain of generic instances instantiates without nesting demands``() =
        // Instances(package): the instantiation worklist is iterative (R79). Binding dominates this
        // case's time (about 0.3 s per generic at 200), so the chain stays short.
        let length = 100

        let functions =
            [ for index in 0 .. length - 1 ->
                  if index = length - 1 then
                      $"func G{index}[T](take value: T): T {{ return value; }}"
                  else
                      $"func G{index}[T](take value: T): T {{ return G{index + 1}(take value); }}" ]
            |> String.concat " "

        let source =
            "module Main; " + functions + " export func Main(): i32 { return G0(42); }"

        let retained = QueryExecutor(retained = true)
        let first = MirFamilyRun.compile retained Production source
        Assert.True(Result.isOk first.Body)
        let again = MirFamilyRun.compile retained Production source
        Assert.Equal<Map<string, int64>>(first.Work, again.Work)

// The family adapter uses Query's existing validity, dependency and work owners. These
// small captures test the forwarding boundary independently of incomplete stable MIR maps.
[<Trait("Slice", "mir"); Trait("Category", "MirFamily")>]
type MirFamilyValidityTests() =
    let token = CancellationToken.None
    let productName = "MirLowered:validity@test/body@input"

    let workOf (queries: QueryExecutor) cancellation maximum =
        MirWork.ofExecutor
            queries
            cancellation
            "test"
            true
            (fun () -> queries.CheckWork(cancellation, "mir-work", maximum))
            ignore

    [<Fact>]
    member _.``one-shot and unmetered families invoke no retained callbacks``() =
        let queries = QueryExecutor()

        for work in [ workOf queries token 10; MirWork.unmetered ignore ignore ] do
            Assert.False work.Families.Retained

            let value =
                work.Families.Product(
                    (fun () -> invalidOp "one-shot key preparation"),
                    (fun () -> 42),
                    (fun _ -> invalidOp "one-shot fingerprint preparation"),
                    current = (fun _ -> invalidOp "one-shot validity preparation")
                )

            Assert.Equal(42, value)

        Assert.Empty(queries.Records())
        queries.Release()

    [<Fact>]
    member _.``family validity checks positive absent and unsupported reads before replay``() =
        let queries = QueryExecutor(measure = true, retained = true)
        let mutable environment = Map.ofList [ "value", 42 ]
        let mutable owners = Set.ofList [ "value"; "optional" ]
        let mutable computes = 0
        let mutable validations = 0
        let mutable scope = 0

        let run () =
            queries.BeginRequest()
            scope <- scope + 1
            let work = workOf queries token 10

            let result =
                queries.EvaluateOrRaise(
                    QueryKey.create<int> ("validity-scope/" + string scope),
                    token,
                    (fun () ->
                        work.Families.Product(
                            (fun () -> productName),
                            (fun () ->
                                computes <- computes + 1
                                work.Check()
                                work.Check()

                                let reads =
                                    [ "value"; "optional" ]
                                    |> List.map (fun key -> key, Map.tryFind key environment)

                                if reads |> List.exists (fun (key, _) -> not (owners.Contains key)) then
                                    work.Families.Count "identity-refused"
                                    work.Families.MarkTransient()

                                (reads |> List.sumBy (snd >> Option.defaultValue 0)), reads),
                            StructuralFingerprint.ofValue,
                            current =
                                (fun (_, reads) ->
                                    validations <- validations + 1

                                    reads
                                    |> List.forall (fun (key, value) ->
                                        owners.Contains key && Map.tryFind key environment = value))
                        )
                        |> fst),
                    StructuralFingerprint.ofValue,
                    QueryAccounting.Internal,
                    QueryTransience.Scope
                )

            Assert.Equal(2L, queries.Statistics().RequestWork["mir-work"])
            queries.RetainCurrent()
            result

        Assert.Equal(42, run ())
        Assert.Equal(1, computes)
        Assert.Equal(0, validations)
        Assert.Equal(42, run ())
        Assert.Equal(1, computes)
        Assert.True(validations > 0)

        environment <- Map.add "optional" 3 environment
        Assert.Equal(45, run ())
        Assert.Equal(2, computes)

        environment <- Map.remove "value" environment
        Assert.Equal(3, run ())
        Assert.Equal(3, computes)
        Assert.Equal(3, run ())
        Assert.Equal(3, computes)

        owners <- Set.remove "optional" owners
        Assert.Equal(3, run ())
        Assert.Equal(4, computes)
        Assert.Equal(None, queries.TryPeekCompleted(QueryKey.create<int * (string * int option) list> productName))
        Assert.Contains(queries.Counters(), fun (name, count) -> name = "identity-refused" && count = 1L)

        owners <- Set.add "optional" owners
        Assert.Equal(3, run ())
        Assert.Equal(5, computes)
        Assert.Equal(3, run ())
        Assert.Equal(5, computes)
        queries.Release()

    [<Fact>]
    member _.``current forwarding preserves dependency invalidation cancellation exceptions and retry``() =
        let queries = QueryExecutor(retained = true)
        let dependency = QueryKey.create<int> "validity-dependency"
        let mutable input = 42
        let mutable computes = 0
        let mutable raiseValidation = false
        let mutable raiseCompute = false

        let run cancellation =
            queries.BeginRequest()
            let work = workOf queries cancellation 10

            work.Families.Product(
                (fun () -> productName),
                (fun () ->
                    computes <- computes + 1

                    if raiseCompute then
                        invalidOp "private compute failure"

                    queries.EvaluateOrRaise(
                        dependency,
                        cancellation,
                        (fun () -> input),
                        StructuralFingerprint.ofValue,
                        QueryAccounting.Internal,
                        QueryTransience.Propagate
                    )),
                StructuralFingerprint.ofValue,
                current =
                    (fun old ->
                        if raiseValidation then
                            invalidOp "private validity failure"

                        old = input)
            )

        Assert.Equal(42, run token)
        Assert.Contains("validity-dependency", queries.Dependencies(QueryKey.create<int> productName))
        Assert.Equal(42, run token)
        Assert.Equal(1, computes)

        // Even an unchanged accepted value retains its original dependency edge.
        queries.Invalidate dependency
        Assert.Equal(42, run token)
        Assert.Equal(2, computes)

        raiseValidation <- true

        let invalid =
            Assert.Throws<InvalidOperationException>(fun () -> run token |> ignore)

        Assert.Equal("private validity failure", invalid.Message)
        raiseValidation <- false
        Assert.Equal(42, run token)
        Assert.Equal(2, computes)

        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()

        Assert.Throws<OperationCanceledException>(fun () -> run cancelled.Token |> ignore)
        |> ignore

        Assert.Equal(42, run token)
        Assert.Equal(2, computes)

        input <- 43
        queries.Invalidate dependency
        raiseCompute <- true
        let failed = Assert.Throws<InvalidOperationException>(fun () -> run token |> ignore)
        Assert.Equal("private compute failure", failed.Message)
        raiseCompute <- false
        Assert.Equal(43, run token)
        Assert.Equal(4, computes)
        queries.Release()

    [<Fact>]
    member _.``valid and refused products preserve the fresh capacity owner and partial work``() =
        let limits =
            { QueryLimits.defaults with
                MaxMirWork = 2 }

        let run (queries: QueryExecutor) prefix accept =
            queries.BeginRequest()
            let work = workOf queries token limits.MaxMirWork

            let result: Result<int, QueryError<string>> =
                queries.Evaluate(
                    QueryKey.create<int> "validity-capacity-phase",
                    token,
                    (fun () ->
                        for _ in 1..prefix do
                            work.Check()

                        work.Families.Product(
                            (fun () -> productName),
                            (fun () ->
                                work.Check()
                                work.Check()
                                42),
                            StructuralFingerprint.ofValue,
                            current = (fun _ -> accept)
                        )
                        |> Ok),
                    StructuralFingerprint.ofValue,
                    QueryAccounting.Internal,
                    QueryTransience.Scope,
                    current = (fun _ -> false),
                    ownsWork = true
                )

            result, queries.Statistics().RequestWork

        let retained = QueryExecutor(limits, retained = true)
        Assert.Equal<Result<int, QueryError<string>>>(Ok 42, fst (run retained 0 true))
        let fresh = QueryExecutor limits
        let expected, expectedWork = run fresh 1 true

        match expected with
        | Error(Capacity capacity) ->
            Assert.Equal("validity-capacity-phase", capacity.Key)
            Assert.Equal("mir-work", capacity.Limit)
            Assert.Equal(2, capacity.Maximum)
            Assert.Equal(3L, capacity.Observed)
        | _ -> invalidOp "fixture did not cross MIR work"

        Assert.Equal(3L, expectedWork["mir-work"])

        for accepted in [ true; false ] do
            let outcome, work = run retained 1 accepted
            Assert.Equal(expected, outcome)
            Assert.Equal<Map<string, int64>>(expectedWork, work)
            Assert.Equal<Result<int, QueryError<string>>>(Ok 42, fst (run retained 0 true))

        retained.Release()
        fresh.Release()
