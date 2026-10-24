// What this file is:
// Fact-plan tests for PERF-VERIFY-001 T3.2 and T3.3: the cleanup-exit plan (MirDeferPlan) and
// the reclaim-liveness plan (MirReclaimPlan) that move the defer and storage-reclaim facts of a
// body to SemanticGeneric.
// What it does:
// Checks that SemanticGeneric admission alone rejects each defer and reclaim program that only a
// later verifier rejected at the base (ruling R16), with the IDs and positions of its corpus
// header, that each plan is the same on the SemanticGeneric and Specialized bodies of every
// emitted unit (ruling R10, R29), and that the planned uses await liveness reads name the locals
// the planned executions and reclaims read at their sites (ruling R23).
// Why and how:
// Production verifies MIR once, at SemanticGeneric (VC1), only after these facts exist there. A
// case is compiled as the corpus runner compiles it; its lowered SemanticGeneric body is admitted
// through `Pipeline.verifiedContracts`, which runs only the SemanticGeneric verifier, and the
// rejection is rendered as the compiler renders it.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.SourceSyntax
open Xunit

// FactPlans owns the case lists and the SemanticGeneric-only diagnostics of one corpus case.
module internal FactPlans =
    /// The fail cases that only Primitive rejected at `efbff990` because a deferred cleanup's
    /// execution had no SemanticGeneric fact (baseline assessment §5).
    let deferCases =
        [ "fail/memory-safety/split-source-defer-read.buk"
          "fail/borrow-fix-defer-alias/defer-alias-early-return-holder-write.buk"
          "fail/borrow-fix-defer-alias/defer-alias-holder-read-while-pending.buk"
          "fail/borrow-fix-defer-alias/defer-alias-loop-body-holder-write.buk"
          "fail/borrow-fix-defer-alias/defer-alias-nested-scope-holder-write.buk"
          "fail/borrow-fix-defer-alias/defer-alias-read-after-holder-write.buk"
          "fail/borrow-fix-defer-alias/defer-alias-write-after-holder-write.buk"
          "fail/borrow-aliases/write-before-pending-defer.buk"
          // New with T3.2: an alias write pending at a loop's back edge and at a fail exit.
          "fail/borrow-fix-defer-alias/defer-alias-continue-holder-write.buk"
          "fail/borrow-fix-defer-alias/defer-alias-fail-exit-holder-write.buk" ]

    /// The fail cases that only Primitive rejected at `efbff990` because a storage reclaim or a
    /// scratch region's cleanup had no SemanticGeneric fact.
    let reclaimCases =
        [ "fail/memory-safety/g10-rr11b-scratch-list-retained-outer.buk"
          "fail/memory-safety/g10-scratch-helper-owner-escape-store.buk"
          "fail/memory-safety/g10b-add-outer-loop.buk"
          "fail/memory-safety/g10b-box-in-box-outer.buk"
          "fail/memory-safety/g10b-helper-wrap-store-outer.buk"
          "fail/memory-safety/g10b-ownedarray-set-outer.buk"
          "fail/memory-safety/g10b-smalllist-add-outer.buk"
          "fail/borrow-fix-g10b2b/g10b2b-param-allocator-store-change-param.buk"
          "fail/borrow-precision/scratch-exit-panicking-store.buk" ]

    let rows cases : obj array seq =
        cases |> Seq.map (fun (path: string) -> [| box path |])

    /// The corpus header's expected errors of fail case `path` and the diagnostics that
    /// SemanticGeneric admission alone reports for it (empty when it admits the body).
    let semanticGenericOutcome (path: string) =
        let casePath = Path.Combine(Corpus.directory (), path)

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes(Corpus.headerFile casePath))
            |> Helpers.get

        let case =
            match Corpus.parse (Text.content source) with
            | Ok case -> case
            | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

        let expected = Corpus.expectations Corpus.entryFile case.Errors
        let name = "plans-" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant()

        Helpers.withArtifactRoot name (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let session, _ = PackageCompilation.createSession manifest |> Helpers.get
            let generic = session.MirGeneric() |> Helpers.get

            let actual =
                match Pipeline.verifiedContracts Paranoid generic with
                | Ok _ -> []
                | Error rejection ->
                    match
                        MirSourceDiagnostics.failure (PackageSources.text session.Snapshot.Sources) generic rejection
                        |> CompilerFailure.localize session.Snapshot.Sources
                    with
                    | Helpers.DiagnosedIn(sources, diagnostics) ->

                        diagnostics
                        |> List.map (fun diagnostic -> diagnostic.Id, Corpus.position root sources diagnostic)
                    | failure -> failwithf "%s: SemanticGeneric admission failed internally: %A" path failure

            expected, actual)

    let assertRejectedAtSemanticGeneric path =
        let expected, actual = semanticGenericOutcome path

        if actual.IsEmpty then
            failwithf "%s: SemanticGeneric admission accepts the program" path

        match Corpus.compareErrors expected actual with
        | [] -> ()
        | mismatches ->
            failwithf "%s: SemanticGeneric diagnostics differ from the header: %A\nactual: %A" path mismatches actual

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type FactPlanTests() =
    static member DeferCases = FactPlans.rows FactPlans.deferCases
    static member ReclaimCases = FactPlans.rows FactPlans.reclaimCases

    [<Theory; MemberData(nameof FactPlanTests.DeferCases)>]
    member _.``a defer program only Primitive rejected is rejected by SemanticGeneric admission alone``(path: string) =
        FactPlans.assertRejectedAtSemanticGeneric path

    [<Theory; MemberData(nameof FactPlanTests.ReclaimCases)>]
    member _.``a reclaim or scratch program only Primitive rejected is rejected by SemanticGeneric admission alone``
        (path: string)
        =
        FactPlans.assertRejectedAtSemanticGeneric path

// PrimitiveOrigins checks the relocation that locates a Primitive rejection (ruling R33).
module internal PrimitiveOrigins =
    let private identity instruction =
        match instruction with
        | MirDeclareLocal(local, _, _) -> Some("declare", local)
        | MirInitializeLocal(local, _) -> Some("initialize", local)
        | MirStoreLocal(local, _) -> Some("store", local)
        | MirStorageDead local -> Some("storage end", local)
        | _ -> None

    /// The number of relocated positions of corpus case `path`'s Primitive body, and every
    /// declaration, store or storage end whose relocated Specialized position does not hold the
    /// same instruction form of the same local.
    let check path =
        PrimitiveParity.caseSession "plans-origins" path (fun session ->
            let builtins = Helpers.builtins (Helpers.semanticContext ())
            let hir = session.Hir() |> Helpers.get

            let produced =
                MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir)

            let raw =
                MirTransforms.instantiateWithWork ignore None builtins produced.Body
                |> Result.bind (MirTransforms.prepareSpecializationWithWork ignore builtins)
                |> Result.map (fst >> fst)
                |> function
                    | Ok raw -> raw
                    | Error problem -> failwithf "%s: %s" path problem

            match MirTransforms.primitiveWithWork (MirWork.unmetered ignore ignore) builtins raw with
            | Error problem -> failwithf "%s: %s" path problem
            | Ok(primitive, origins) ->
                let origin =
                    origins
                    |> List.map (fun (functionId, blockId, index, origin) -> (functionId, blockId, index), origin)
                    |> Map.ofList

                let sources =
                    raw.Functions
                    |> List.collect (fun function' ->
                        function'.Blocks
                        |> List.map (fun block -> (function'.FunctionId, block.Id), block))
                    |> Map.ofList

                let mismatches =
                    [ for function' in primitive.Functions do
                          for block in function'.Blocks do
                              match Map.tryFind (function'.FunctionId, block.Id) sources with
                              | Some source ->
                                  for index, instruction in List.indexed block.Instructions do
                                      match identity instruction with
                                      | Some expected ->
                                          let relocated =
                                              Map.tryFind (function'.FunctionId, block.Id, index) origin
                                              |> Option.defaultValue index

                                          let actual =
                                              List.tryItem relocated source.Instructions |> Option.bind identity

                                          if actual <> Some expected then
                                              yield function'.FunctionId, block.Id, index, relocated
                                      | None -> ()
                              | None -> () ]

                origins.Length, mismatches)

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type PrimitiveOriginTests() =
    [<Theory>]
    // A registered cleanup and its run precede later instructions (defer expansion's shift).
    [<InlineData("run/borrow-fix-defer-alias/defer-alias-early-return-valid.buk")>]
    // A `use` cleanup in a suspending function (defer expansion's and MirAsync's moves).
    [<InlineData("run/closure-environment/a35-await-taken-callable-use.buk")>]
    member _.``a Primitive position relocates to the Specialized instruction it came from``(path: string) =
        let relocated, mismatches = PrimitiveOrigins.check path
        Assert.True(relocated > 0, $"{path}: no relocated position")
        Assert.Empty(mismatches)


// PlanEquality checks ruling R10 (R29 Q3): the plan the SemanticGeneric solve reads equals the
// plan defer expansion reads, for every emitted unit. A non-generic function's Specialized body
// is compared with its SemanticGeneric body; an application's with its materialized
// Instantiated body (instantiation materializes the applications SemanticGeneric verified).
module internal PlanEquality =
    let private functionsById (body: UncheckedMir) : Map<FunctionId, MirFunction> =
        body.Functions
        |> List.map (fun function' -> function'.FunctionId, function')
        |> Map.ofList

    /// The solve's part of one body's defer plan: every planned execution and the problem.
    let private deferPlan (function': MirFunction) =
        let plan = MirDeferPlan.plan ignore function'
        plan.Executions, plan.Problem

    /// One body's reclaim plan, with the facts reclaim insertion builds from its body
    /// (MirTransforms.primitiveWithWork) and the values of the body's planned executions.
    let reclaimPlan builtins (body: UncheckedMir) (function': MirFunction) =
        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let storageOwnerTypes =
            MirStorageOwners.reachingWithWork ignore body.Types body.FixedArrays

        let copyBound = MirFacts.copyBoundTypes body

        let cleanupOwners =
            (body.Functions
             |> List.choose (fun candidate -> if candidate.IsCleanup then candidate.OwnerTypeId else None))
            @ (body.ImportedFunctions
               |> List.choose (fun candidate -> if candidate.IsCleanup then candidate.OwnerTypeId else None))
            |> Set.ofList

        let borrowedOf body =
            MirReclaimPlan.reclaimBorrowed
                (MirFacts.copyQueries builtins definitions fixedArrays copyBound).Bound
                definitions
                (MirCleanupVerification.aggregateProjectionStoreLocations
                    MirReclaimPlan.reclaimPhase
                    { Builtins = builtins
                      Definitions = definitions
                      FixedArrays = fixedArrays
                      ExactCleanupOwners = cleanupOwners
                      CopyBound = copyBound }
                    body)
                body

        let deferPlan = MirDeferPlan.plan ignore function'

        let executions =
            MirDeferPlan.executionValues ignore builtins.Unit storageOwnerTypes.Contains deferPlan function'

        (MirReclaimPlan.beforeExpansion
            ignore
            builtins.Unit
            storageOwnerTypes
            (MirFacts.cleanupQuery
                builtins
                { Definitions = definitions
                  TypeApplications = Map.empty
                  ApplicationTemplates = Map.empty
                  ConstructorTemplates = Map.empty
                  Templates = Map.empty
                  FixedArrays = fixedArrays })
            borrowedOf
            deferPlan
            executions
            function')
            .Reclaims

    // The edge index a branch-edge reclaim is compared at: yes -1, no -2.
    let private edgeIndex taken = if taken then -1 else -2

    // Primitive's inserted reclaims of one function at their Specialized position: a reclaim
    // before an instruction at the instruction's index, one appended at a block's end at its
    // terminator's, one in a branch edge block at that edge; reclaims the Specialized body
    // already has are not inserted.
    let private insertedReclaims
        (specialized: MirFunction)
        (primitive: MirFunction)
        (origins: Map<FunctionId * BlockId * int, int>)
        =
        let specializedBlocks =
            specialized.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let existing =
            [ for block in specialized.Blocks do
                  for index, instruction in List.indexed block.Instructions do
                      match instruction with
                      | MirStorageReclaim place -> yield (block.Id, index), place
                      | _ -> () ]

        let edges =
            [ for block in primitive.Blocks do
                  match block.Terminator with
                  | Some(MirBranch(_, yes, no)) ->
                      yield yes, (block.Id, edgeIndex true)
                      yield no, (block.Id, edgeIndex false)
                  | _ -> () ]
            |> List.filter (fun (target, _) -> not (specializedBlocks.ContainsKey target))
            |> Map.ofList

        let located =
            [ for block in primitive.Blocks do
                  for index, instruction in List.indexed block.Instructions do
                      match instruction with
                      | MirStorageReclaim place ->
                          if specializedBlocks.ContainsKey block.Id then
                              let origin =
                                  Map.tryFind (primitive.FunctionId, block.Id, index) origins
                                  |> Option.defaultValue index

                              yield (block.Id, origin), place
                          else
                              match Map.tryFind block.Id edges with
                              | Some site -> yield site, place
                              | None -> yield (block.Id, Int32.MinValue), place
                      | _ -> () ]

        located
        |> List.filter (fun located -> not (List.contains located existing))
        |> List.sort

    let private plannedReclaims
        (specialized: MirFunction)
        (plan: Map<BlockId * MirReclaimPlan.ReclaimSite, MirRollbackPlace list>)
        =
        plan
        |> Map.toList
        |> List.collect (fun ((blockId, site), places) ->
            let index =
                match site with
                | MirReclaimPlan.ReclaimSite.Before index -> index
                | MirReclaimPlan.ReclaimSite.AtEnd ->
                    (specialized.Blocks |> List.find (fun block -> block.Id = blockId)).Instructions.Length
                | MirReclaimPlan.ReclaimSite.OnBranch taken -> edgeIndex taken

            places |> List.map (fun place -> (blockId, index), place))
        |> List.sort

    /// The functions of corpus case `path` whose Specialized reclaim plan differs from the
    /// reclaims Primitive's reclaim insertion made.
    let primitiveDifferences path =
        PrimitiveParity.caseSession "plans-r10p" path (fun session ->
            let builtins = Helpers.builtins (Helpers.semanticContext ())
            let hir = session.Hir() |> Helpers.get

            let generic =
                (MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir)).Body

            let specialized =
                MirTransforms.instantiateWithWork ignore None builtins generic
                |> Result.bind (MirTransforms.prepareSpecializationWithWork ignore builtins)
                |> Result.map (fst >> fst)
                |> function
                    | Ok body -> body
                    | Error problem -> failwithf "%s: %s" path problem

            match MirTransforms.primitiveWithWork (MirWork.unmetered ignore ignore) builtins specialized with
            | Error problem -> failwithf "%s: %s" path problem
            | Ok(primitive, origins) ->
                let origins =
                    origins
                    |> List.map (fun (functionId, blockId, index, origin) -> (functionId, blockId, index), origin)
                    |> Map.ofList

                let primitiveFunctions = functionsById primitive

                specialized.Functions
                |> List.choose (fun (function': MirFunction) ->
                    Map.tryFind function'.FunctionId primitiveFunctions
                    |> Option.bind (fun final ->
                        let expected = insertedReclaims function' final origins
                        let actual = plannedReclaims function' (reclaimPlan builtins specialized function')

                        if expected = actual then
                            None
                        else
                            Some(FunctionId.value function'.FunctionId, expected, actual))))

    /// The number of compared units of corpus case `path` and those whose plans differ.
    let differences path =
        PrimitiveParity.caseSession "plans-r10" path (fun session ->
            let builtins = Helpers.builtins (Helpers.semanticContext ())
            let hir = session.Hir() |> Helpers.get

            let generic =
                (MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir)).Body

            let instantiated, specialized =
                MirTransforms.instantiateWithWork ignore None builtins generic
                |> Result.bind (fun instantiated ->
                    MirTransforms.prepareSpecializationWithWork ignore builtins instantiated
                    |> Result.map (fun ((specialized, _), _) -> instantiated, specialized))
                |> function
                    | Ok bodies -> bodies
                    | Error problem -> failwithf "%s: %s" path problem

            let genericFunctions = functionsById generic
            let instantiatedFunctions = functionsById instantiated

            let compared =
                specialized.Functions
                |> List.choose (fun (function': MirFunction) ->
                    // A SemanticGeneric body reads the type catalog its verification
                    // materializes (applied types included), which the Instantiated body holds.
                    Map.tryFind function'.FunctionId genericFunctions
                    |> Option.map (fun source -> instantiated, source)
                    |> Option.orElse (
                        Map.tryFind function'.FunctionId instantiatedFunctions
                        |> Option.map (fun source -> instantiated, source)
                    )
                    |> Option.map (fun source -> function', source))

            compared.Length,
            compared
            |> List.choose (fun (function': MirFunction, (sourceBody, source)) ->
                if
                    deferPlan source = deferPlan function'
                    && reclaimPlan builtins sourceBody source = reclaimPlan builtins specialized function'
                then
                    None
                else
                    Some(
                        FunctionId.value function'.FunctionId,
                        deferPlan source = deferPlan function',
                        reclaimPlan builtins sourceBody source,
                        reclaimPlan builtins specialized function'
                    )))

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type PlanEqualityTests() =
    static member Cases: obj array seq =
        Seq.append (PrimitiveParity.golden "t3-2" |> Map.keys) (PrimitiveParity.golden "t3-3" |> Map.keys)
        // New with T3.3: a deferred thunk is the last reader of a scratch owner.
        |> Seq.append [ "run/memory-safety/defer-reads-scratch-until-exit.buk" ]
        |> Seq.distinct
        |> Seq.map (fun path -> [| box path |])

    [<Theory; MemberData(nameof PlanEqualityTests.Cases)>]
    member _.``the SemanticGeneric plans of every emitted unit equal its Specialized plans``(path: string) =
        let compared, differences = PlanEquality.differences path
        Assert.True(compared > 0, $"{path}: no emitted unit compared")

        if not differences.IsEmpty then
            failwithf "%s: %A" path differences

    [<Theory; MemberData(nameof PlanEqualityTests.Cases)>]
    member _.``the Specialized reclaim plan is the reclaims Primitive inserts``(path: string) =
        match PlanEquality.primitiveDifferences path with
        | [] -> ()
        | differences -> failwithf "%s: %A" path differences

// PlannedUses checks the R23 producer (MirReclaimPlan.plannedUses): the locals the planned
// cleanup executions and storage reclaims of a SemanticGeneric body read, in the coordinates
// MirAsync.plan's await liveness takes.
module internal PlannedUses =
    // The planned-event facts of SemanticGeneric verification over the catalog of `catalog` (the
    // Instantiated body: applied types, as SemanticGeneric verification's effective catalog
    // holds them), with each function's aggregate projection stores.
    let private facts builtins (catalog: UncheckedMir) =
        let definitions =
            catalog.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList

        let arrays =
            catalog.FixedArrays |> List.map (fun row -> row.TypeId, row) |> Map.ofList

        let copyBound = MirFacts.copyBoundTypes catalog

        let retirementFacts: MirRetirementFacts =
            { Builtins = builtins
              Definitions = definitions
              FixedArrays = arrays
              ExactCleanupOwners = Set.empty
              CopyBound = copyBound }

        let functions =
            catalog.Functions |> List.map (fun row -> row.FunctionId, row) |> Map.ofList

        MirReclaimPlan.plannedEventFacts
            ignore
            builtins
            definitions
            arrays
            (MirFacts.copyQueries builtins definitions arrays copyBound).Bound
            (fun functionId ->
                Map.tryFind functionId functions
                |> Option.map (
                    MirCleanupVerification.aggregateProjectionStoreLocations SemanticGeneric retirementFacts
                )
                |> Option.defaultValue Set.empty)

    /// Every non-generic SemanticGeneric function of corpus case `path` by its source name, with
    /// `project builtins instantiated facts function'` over its planned-event facts.
    let ofCaseWith path project =
        PrimitiveParity.caseSession "plans-uses" path (fun session ->
            let builtins = Helpers.builtins (Helpers.semanticContext ())
            let hir = session.Hir() |> Helpers.get

            let produced =
                MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir)

            let instantiated =
                MirTransforms.instantiateWithWork ignore None builtins produced.Body
                |> function
                    | Ok body -> body
                    | Error problem -> failwithf "%s: %s" path problem

            let facts = facts builtins instantiated

            let names =
                (Buk.Semantics.Hir.value hir).Bodies
                |> List.map (fun (row: Buk.Semantics.HirBody) -> row.FunctionId, row.Name)
                |> Map.ofList

            produced.Body.Functions
            |> List.choose (fun function' ->
                Map.tryFind function'.FunctionId names
                |> Option.map (fun name -> name, project builtins instantiated facts function'))
            |> Map.ofList)

    /// The same functions with their planned uses (exit uses, point uses) and reclaim plan.
    let ofCase path =
        ofCaseWith path (fun builtins instantiated facts function' ->
            function',
            MirReclaimPlan.plannedUses facts function',
            PlanEquality.reclaimPlan builtins instantiated function')

    /// The blocks of `function'` whose terminator satisfies `exits`.
    let blocksEnding exits (function': MirFunction) =
        function'.Blocks
        |> List.filter (fun block -> block.Terminator |> Option.exists exits)

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type PlannedUsesTests() =
    [<Fact>]
    member _.``a deferred read keeps its storage live to the exit and both are planned uses``() =
        let cases =
            PlannedUses.ofCase "run/memory-safety/defer-reads-scratch-until-exit.buk"

        let exits =
            function
            | MirReturn _
            | MirFail _ -> true
            | _ -> false

        for name in [ "Work"; "Fails" ] do
            let function', (exitUses, pointUses), reclaims = cases[name]

            // The scratch List is the one owner reclaimed, and only where the function exits
            // (after the deferred read), never before an instruction.
            let roots = reclaims |> Map.values |> Seq.concat |> Seq.map _.Root |> Set.ofSeq

            Assert.True(roots.Count = 1, $"{name}: reclaimed owners {roots}")
            let scratch = Seq.exactlyOne roots

            for KeyValue((_, site), _) in reclaims do
                Assert.Equal(MirReclaimPlan.ReclaimSite.AtEnd, site)

            // The exit reclaim reads the owner when the function leaves through its exit.
            Assert.True(
                PlannedUses.blocksEnding exits function'
                |> List.exists (fun block ->
                    Map.tryFind (block.Id, None) exitUses
                    |> Option.exists (fun read -> read.Contains scratch)),
                $"{name}: no exit use of the reclaimed owner: {exitUses}"
            )

            for KeyValue((blockId, index), read) in pointUses do
                let block = function'.Blocks |> List.find (fun block -> block.Id = blockId)
                Assert.InRange(index, 0, block.Instructions.Length)
                Assert.False(read.IsEmpty)

            match name with
            | "Work" ->
                // The defer runs at the return's `MirRunCleanups`: the thunk's call reads the
                // scratch List immediately before that instruction.
                let runSites =
                    [ for block in function'.Blocks do
                          for index, instruction in List.indexed block.Instructions do
                              match instruction with
                              | MirRunCleanups(_ :: _) -> yield block.Id, index
                              | _ -> () ]

                Assert.True(
                    runSites
                    |> List.exists (fun site ->
                        Map.tryFind site pointUses |> Option.exists (fun read -> read.Contains scratch)),
                    $"Work: no point use of the deferred read at {runSites}: {pointUses}"
                )
            | _ ->
                // The defer runs while unwinding at the fail: an exit use of that block.
                let failing =
                    PlannedUses.blocksEnding
                        (function
                        | MirFail _ -> true
                        | _ -> false)
                        function'

                Assert.NotEmpty(failing)

                for block in failing do
                    Assert.True(
                        Map.tryFind (block.Id, None) exitUses
                        |> Option.exists (fun read -> read.Contains scratch),
                        $"Fails: no exit use at the unwinding fail: {exitUses}"
                    )

    [<Fact>]
    member _.``every planned reclaim is the use its site names``() =
        // Exit, goto-edge and branch-edge reclaims (edge-reclaim run cases).
        let directory = Path.Combine(Corpus.directory (), "run", "edge-reclaim")
        let mutable gotoEdges = 0
        let mutable branchEdges = 0

        for file in Directory.GetFiles(directory, "*.buk") |> Array.sort do
            let path = "run/edge-reclaim/" + Path.GetFileName file

            for KeyValue(name, (function': MirFunction, (exitUses, pointUses), reclaims)) in PlannedUses.ofCase path do
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                for KeyValue((blockId, site), places) in reclaims do
                    let read =
                        match site, blocks[blockId].Terminator with
                        | MirReclaimPlan.ReclaimSite.Before index, _ -> Map.tryFind (blockId, index) pointUses
                        | MirReclaimPlan.ReclaimSite.AtEnd, Some(MirGoto target) ->
                            gotoEdges <- gotoEdges + 1
                            Map.tryFind (blockId, Some target) exitUses
                        | MirReclaimPlan.ReclaimSite.AtEnd, _ -> Map.tryFind (blockId, None) exitUses
                        | MirReclaimPlan.ReclaimSite.OnBranch taken, Some(MirBranch(_, yes, no)) ->
                            branchEdges <- branchEdges + 1
                            Map.tryFind (blockId, Some(if taken then yes else no)) exitUses
                        | MirReclaimPlan.ReclaimSite.OnBranch _, _ ->
                            failwithf "%s %s: a branch-edge reclaim off a branch" path name
                        |> Option.defaultValue Set.empty

                    for place in places do
                        Assert.True(
                            read.Contains place.Root,
                            $"{path} {name}: the reclaim of {place.Root} at {site} is no use"
                        )

        Assert.True(
            gotoEdges > 0 && branchEdges > 0,
            $"edge reclaims in run/edge-reclaim: goto {gotoEdges}, branch {branchEdges}"
        )

    [<Fact>]
    member _.``the planned instructions place every execution and reclaim at its site, edge reclaims on their edge``() =
        let directory = Path.Combine(Corpus.directory (), "run", "edge-reclaim")
        let mutable branchEdges = 0

        for file in Directory.GetFiles(directory, "*.buk") |> Array.sort do
            let path = "run/edge-reclaim/" + Path.GetFileName file

            let cases =
                PlannedUses.ofCaseWith path (fun _ _ facts function' ->
                    let executions, reclaims = MirReclaimPlan.plannedEvents facts function'
                    function', executions, reclaims, MirReclaimPlan.plannedInstructions executions reclaims function')

            for KeyValue(_, (function', executions, reclaims, (planned, edges))) in cases do
                let plannedAt = Map.ofList planned

                let edgeAt =
                    edges
                    |> List.map (fun (site, ordinal, instructions) -> (site, ordinal), instructions)
                    |> Map.ofList

                let reclaimed places = places |> List.map MirStorageReclaim

                for block in function'.Blocks do
                    let terminator = block.Id, block.Instructions.Length

                    let executionsAt position =
                        Map.tryFind position executions
                        |> Option.defaultValue []
                        |> List.map MirEvaluate

                    let reclaimsAt site =
                        Map.tryFind (block.Id, site) reclaims |> Option.defaultValue [] |> reclaimed

                    for index in 0 .. block.Instructions.Length - 1 do
                        Assert.Equal<MirInstruction list>(
                            executionsAt (block.Id, index)
                            @ reclaimsAt (MirReclaimPlan.ReclaimSite.Before index),
                            plannedAt[(block.Id, index)]
                        )

                    Assert.Equal<MirInstruction list>(
                        executionsAt terminator @ reclaimsAt MirReclaimPlan.ReclaimSite.AtEnd,
                        plannedAt[terminator]
                    )

                    match block.Terminator with
                    | Some(MirBranch _) ->
                        for taken, ordinal in [ true, 0; false, 1 ] do
                            let expected = reclaimsAt (MirReclaimPlan.ReclaimSite.OnBranch taken)

                            if not expected.IsEmpty then
                                branchEdges <- branchEdges + 1

                            Assert.Equal<MirInstruction list>(expected, edgeAt[(terminator, ordinal)])
                    | _ -> ()


        Assert.True(branchEdges > 0, "no branch-edge reclaim in run/edge-reclaim")

// HandBodies lowers small Std-free programs to SemanticGeneric MIR for hand-built plan and graph
// tests, and edits their bodies.
module internal HandBodies =
    /// The SemanticGeneric body of function `name` of `source`.
    let lowered (source: string) name =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let hir =
            Buk.Semantics.Hir.lower bound
            |> Buk.Semantics.Hir.verify builtins
            |> Helpers.get

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithWork ignore builtins

        let id =
            (Buk.Semantics.Hir.value hir).Bodies
            |> List.find (fun (row: Buk.Semantics.HirBody) -> row.Name = name)
            |> _.FunctionId

        produced.Body.Functions |> List.find (fun row -> row.FunctionId = id)

    /// `function'` with the first block that satisfies `selects` changed by `change`.
    let editBlock (selects: MirBlock -> bool) (change: MirBlock -> MirBlock) (function': MirFunction) =
        let target = function'.Blocks |> List.find selects

        { function' with
            Blocks =
                function'.Blocks
                |> List.map (fun block -> if block.Id = target.Id then change block else block) }

    let runs (block: MirBlock) =
        block.Instructions
        |> List.choose (function
            | MirRunCleanups ids -> Some ids
            | _ -> None)

    let endsWith (selects: MirTerminator -> bool) (block: MirBlock) =
        block.Terminator |> Option.exists selects

    /// A value of the body to wrap in malformed forms: the first returned value.
    let returnedValue (function': MirFunction) =
        function'.Blocks
        |> List.pick (fun block ->
            match block.Terminator with
            | Some(MirReturn value) -> Some value
            | _ -> None)

    let problem (function': MirFunction) =
        (MirDeferPlan.plan ignore function').Problem

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type PlannedPointsTests() =
    static let source =
        "module Main; func F(c: bool): i32 { if c { return 1; } return 2; } export func Main(): i32 { return F(true) + 40; }"

    static let graphOf (function': MirFunction) =
        (MirFacts.functionStructures () function').Cfg.Graph.Value

    static let marker n =
        MirStorageDead(LocalId.create (90000 + n))

    static let branch (function': MirFunction) =
        function'.Blocks
        |> List.pick (fun block ->
            match block.Terminator with
            | Some(MirBranch(_, yes, no)) -> Some(block, yes, no)
            | _ -> None)

    // The planned point that evaluates `instruction`.
    static let pointOf (graph: MirFunctionGraph) instruction =
        graph.Entries
        |> DenseMap.toSeq
        |> Seq.find (fun (_, (planned, _)) -> planned = Some instruction)
        |> fst

    [<Fact>]
    member _.``a site's planned points run in order before it and take every edge into it``() =
        let function' = HandBodies.lowered source "F"
        let graph = graphOf function'
        let branchBlock, yes, _ = branch function'
        let entrySite = function'.Blocks.Head.Id, 0
        let yesSite = yes, 0
        let terminator = graph.PointIds[(branchBlock.Id, branchBlock.Instructions.Length)]

        let extended, locations =
            MirFacts.withPlannedPoints graph [ entrySite, [ marker 1; marker 2 ]; yesSite, [ marker 3 ] ] []

        let first, second, third =
            pointOf extended (marker 1), pointOf extended (marker 2), pointOf extended (marker 3)

        // The function's entry is the first planned point of its entry site.
        Assert.Equal(first, extended.Entry)
        Assert.Contains((first, second), extended.FlowEdges)
        Assert.Contains((second, graph.PointIds[entrySite]), extended.FlowEdges)
        // The branch's yes edge enters the yes site's chain, not the site itself.
        Assert.Contains((terminator, third), extended.FlowEdges)
        Assert.Contains((third, graph.PointIds[yesSite]), extended.FlowEdges)
        Assert.DoesNotContain((terminator, graph.PointIds[yesSite]), extended.FlowEdges)
        Assert.Contains((first, Some second, Some(marker 1), MirInstruction.values (marker 1)), extended.FlowEntries)
        // Planned points are keyed (block, -1 - ordinal) and located at their site.
        Assert.Equal(first, extended.PointIds[(fst entrySite, -1)])
        Assert.Equal(second, extended.PointIds[(fst entrySite, -2)])
        Assert.Equal(entrySite, locations[(fst entrySite, -1)])
        Assert.Equal(entrySite, locations[(fst entrySite, -2)])
        Assert.Equal(yesSite, locations[(yes, -1)])
        // The base graph every other consumer reads is unchanged.
        Assert.Equal(graph.PointIds[entrySite], graph.Entry)
        Assert.Contains((terminator, graph.PointIds[yesSite]), graph.FlowEdges)

    [<Fact>]
    member _.``a branch edge's planned points run on that edge only, into the target's chain``() =
        let function' = HandBodies.lowered source "F"
        let graph = graphOf function'
        let branchBlock, yes, no = branch function'
        let site = branchBlock.Id, branchBlock.Instructions.Length
        let terminator = graph.PointIds[site]
        let yesSite, noSite = (yes, 0), (no, 0)

        let extended, locations =
            MirFacts.withPlannedPoints
                graph
                [ yesSite, [ marker 3 ] ]
                [ site, MirReclaimPlan.branchEdgeOrdinal true, [ marker 4 ]
                  site, MirReclaimPlan.branchEdgeOrdinal false, [ marker 5 ] ]

        let yesChain, yesEdge, noEdge =
            pointOf extended (marker 3), pointOf extended (marker 4), pointOf extended (marker 5)

        // The yes edge's point flows into the yes site's chain (retargeted), the no edge's
        // point into the no target.
        Assert.Contains((terminator, yesEdge), extended.FlowEdges)
        Assert.Contains((yesEdge, yesChain), extended.FlowEdges)
        Assert.Contains((terminator, noEdge), extended.FlowEdges)
        Assert.Contains((noEdge, graph.PointIds[noSite]), extended.FlowEdges)
        Assert.DoesNotContain((terminator, graph.PointIds[noSite]), extended.FlowEdges)
        Assert.DoesNotContain((terminator, yesChain), extended.FlowEdges)
        Assert.DoesNotContain((yesEdge, graph.PointIds[noSite]), extended.FlowEdges)
        Assert.Equal<PointId list>([ yesEdge; noEdge ], extended.FlowSuccessors[terminator])

        Assert.Contains(
            (yesEdge, Some yesChain, Some(marker 4), MirInstruction.values (marker 4)),
            extended.FlowEntries
        )
        // An edge's points are located at the branch terminator.
        let keyOf point =
            (extended.PointIds |> Seq.find (fun pair -> pair.Value = point)).Key

        Assert.Equal(site, locations[keyOf yesEdge])
        Assert.Equal(site, locations[keyOf noEdge])

// The borrow solve reads an exit spill (MirReclaimPlan.spillExit) as the exit value only in
// spillExit's exact form and only for a local the function records in ExitSpills
// (MirReclaimPlan.unspilled, VC1): a user's `let` that is returned, a spill whose form another
// instruction breaks and an unrecorded local are read as they stand.
[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type ExitSpillTests() =
    static let main () =
        HandBodies.lowered "module Main; export func Main(): i32 { return 42; }" "Main"

    static let spill = LocalId.create 90001

    // Main with its return spilled into `spill` (spillExit's own form) and `recorded` as ExitSpills.
    static let spilled recorded =
        let function' = main ()
        let value = HandBodies.returnedValue function'

        let function' =
            HandBodies.editBlock
                (HandBodies.endsWith _.IsMirReturn)
                (fun block -> MirReclaimPlan.spillExit spill block value [] MirReturn)
                function'

        { function' with ExitSpills = recorded }, value

    [<Fact>]
    member _.``a recorded spill in spillExit's form is read as its exit value``() =
        let function', value = spilled [ spill ]
        let read = MirReclaimPlan.unspilled function'
        let block = read.Blocks |> List.find (HandBodies.endsWith _.IsMirReturn)
        let original = function'.Blocks |> List.find (HandBodies.endsWith _.IsMirReturn)
        Assert.Equal(Some(MirReturn value), block.Terminator)
        Assert.Equal(original.Instructions.Length, block.Instructions.Length)
        Assert.Equal(MirStorageDead spill, List.last block.Instructions)
        Assert.Empty(read.ExitSpills)

    [<Fact>]
    member _.``an unrecorded local in spillExit's form is read as it stands``() =
        // A user's `let` returned directly has the spill's shape but is not recorded.
        let unrecorded, _ = spilled []
        Assert.Equal(unrecorded, MirReclaimPlan.unspilled unrecorded)
        let other, _ = spilled [ LocalId.create 90002 ]
        Assert.Equal<MirBlock list>(other.Blocks, (MirReclaimPlan.unspilled other).Blocks)

    [<Fact>]
    member _.``a recorded spill whose form another instruction breaks is read as it stands``() =
        let recorded, _ = spilled [ spill ]

        // A non-reclaim instruction after the initialization.
        let trailing =
            HandBodies.editBlock
                (HandBodies.endsWith _.IsMirReturn)
                (fun block ->
                    { block with
                        Instructions = block.Instructions @ [ MirStorageDead(LocalId.create 90003) ] })
                recorded

        Assert.Equal<MirBlock list>(trailing.Blocks, (MirReclaimPlan.unspilled trailing).Blocks)

        // A mutable declaration.
        let mutableSpill =
            HandBodies.editBlock
                (HandBodies.endsWith _.IsMirReturn)
                (fun block ->
                    { block with
                        Instructions =
                            block.Instructions
                            |> List.map (function
                                | MirDeclareLocal(local, false, typeId) when local = spill ->
                                    MirDeclareLocal(local, true, typeId)
                                | instruction -> instruction) })
                recorded

        Assert.Equal<MirBlock list>(mutableSpill.Blocks, (MirReclaimPlan.unspilled mutableSpill).Blocks)

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type DeferPlanTests() =
    static let twoDefers =
        "module Main; func Nop() { return; } func F(c: bool): i32 { defer { Nop(); } defer { Nop(); } if c { return 1; } return 2; } export func Main(): i32 { return F(true) + 40; }"

    static let loop =
        "module Main; func Nop() { return; } func L(n: i32): i32 { var i: i32 = 0; while i < n { defer { Nop(); } i = i + 1; } return i; } export func Main(): i32 { return L(2) + 40; }"

    static let exits =
        "module Main; union E { Bad } func Nop() { return; } func G(c: bool): i32 fails E { defer { Nop(); } if c { fail E.Bad; } return 0; } func P(c: bool): i32 { defer { Nop(); } if c { panic; } return 0; } export func Main(): i32 { let g = G(false) catch { _ => 1, }; return g + P(false) + 42; }"

    static let isRun (block: MirBlock) = not (HandBodies.runs block).IsEmpty

    [<Fact>]
    member _.``each run executes its cleanups in exact LIFO order at its own site``() =
        let function' = HandBodies.lowered twoDefers "F"
        let plan = MirDeferPlan.plan ignore function'
        Assert.Equal(None, plan.Problem)
        let mutable sites = 0

        for block in function'.Blocks do
            for index, instruction in List.indexed block.Instructions do
                match instruction with
                | MirRunCleanups ids when not ids.IsEmpty ->
                    sites <- sites + 1
                    let planned = plan.Executions[(block.Id, MirDeferPlan.DeferSite.RunAt index)]
                    Assert.Equal<CleanupId list>(ids, planned |> List.map _.Cleanup)
                    Assert.Equal<int list>([ 0 .. ids.Length - 1 ], planned |> List.map _.Order)
                | _ -> ()

        Assert.True(sites >= 2, $"runs planned: {sites}")

    [<Fact>]
    member _.``a run out of LIFO order is MIR049``() =
        let function' = HandBodies.lowered twoDefers "F"

        let reversed =
            function'
            |> HandBodies.editBlock
                (fun block -> HandBodies.runs block |> List.exists (fun ids -> ids.Length >= 2))
                (fun block ->
                    // A panic exit unwinds what the run left without a check of its own, so the
                    // run's problem is the plan's (a return would report its bypass last).
                    { block with
                        Instructions =
                            block.Instructions
                            |> List.map (function
                                | MirRunCleanups ids -> MirRunCleanups(List.rev ids)
                                | instruction -> instruction)
                        Terminator = Some MirPanic })

        Assert.Equal(Some "MIR049 defer run is not exact LIFO", HandBodies.problem reversed)

    [<Fact>]
    member _.``a run of more cleanups than are active is MIR049``() =
        let function' = HandBodies.lowered twoDefers "F"
        let runBlock = function'.Blocks |> List.find isRun

        let longer =
            function'
            |> HandBodies.editBlock isRun (fun block ->
                { block with
                    Instructions =
                        block.Instructions
                        |> List.map (function
                            | MirRunCleanups ids ->
                                MirRunCleanups(ids @ [ CleanupId.create 999; CleanupId.create 998 ])
                            | instruction -> instruction)
                    Terminator = Some MirPanic })

        let active = (HandBodies.runs runBlock).Head.Length

        Assert.Equal(
            Some
                $"MIR049 cleanup run exceeds active stack in bb{BlockId.value runBlock.Id}: requested {active + 2}, active {active}",
            HandBodies.problem longer
        )

    [<Fact>]
    member _.``a return with active cleanups is MIR049``() =
        let function' = HandBodies.lowered twoDefers "F"

        let bypassed =
            function'
            |> HandBodies.editBlock
                (fun block ->
                    isRun block
                    && HandBodies.endsWith
                        (function
                        | MirReturn _ -> true
                        | _ -> false)
                        block)
                (fun block ->
                    { block with
                        Instructions =
                            block.Instructions
                            |> List.filter (fun instruction -> not instruction.IsMirRunCleanups) })

        Assert.Equal(Some "MIR049 return bypasses active defer", HandBodies.problem bypassed)

    [<Fact>]
    member _.``a disarm of a cleanup that is not active is MIR052``() =
        let function' = HandBodies.lowered twoDefers "F"
        let value = HandBodies.returnedValue function'

        let disarmed =
            function'
            |> HandBodies.editBlock isRun (fun block ->
                { block with
                    Instructions =
                        MirEvaluate
                            { value with
                                Kind = MirTransfer(true, Some(CleanupId.create 999), value) }
                        :: block.Instructions })

        Assert.Equal(Some "MIR052 invalid cleanup disarm", HandBodies.problem disarmed)

    [<Fact>]
    member _.``a call argument without a passing form is MIR019``() =
        let function' = HandBodies.lowered twoDefers "F"
        let value = HandBodies.returnedValue function'

        let unpassed =
            function'
            |> HandBodies.editBlock isRun (fun block ->
                { block with
                    Instructions =
                        MirEvaluate
                            { value with
                                Kind = MirCall(function'.FunctionId, [ value ]) }
                        :: block.Instructions })

        Assert.Equal(Some "MIR019 defer-expansion call argument has no passing form", HandBodies.problem unpassed)

    [<Fact>]
    member _.``a loop body's run executes on the back edge; a back edge with an active cleanup is MIR049``() =
        let function' = HandBodies.lowered loop "L"
        let plan = MirDeferPlan.plan ignore function'
        Assert.Equal(None, plan.Problem)

        let backEdge (block: MirBlock) =
            isRun block
            && HandBodies.endsWith
                (function
                | MirGoto _ -> true
                | _ -> false)
                block

        let body = function'.Blocks |> List.find backEdge

        let index =
            body.Instructions
            |> List.findIndex (fun instruction -> instruction.IsMirRunCleanups)

        Assert.Equal(1, plan.Executions[(body.Id, MirDeferPlan.DeferSite.RunAt index)].Length)

        let leaked =
            function'
            |> HandBodies.editBlock backEdge (fun block ->
                { block with
                    Instructions =
                        block.Instructions
                        |> List.filter (fun instruction -> not instruction.IsMirRunCleanups) })

        Assert.Equal(Some "MIR049 defer stack mismatch", HandBodies.problem leaked)

    [<Theory>]
    [<InlineData("G")>]
    [<InlineData("P")>]
    member _.``a fail or panic exit unwinds the active cleanups at its terminator``(name: string) =
        let function' = HandBodies.lowered exits name
        let plan = MirDeferPlan.plan ignore function'
        Assert.Equal(None, plan.Problem)

        let unwinding =
            function'.Blocks
            |> List.filter (
                HandBodies.endsWith (function
                    | MirFail _
                    | MirPanic -> true
                    | _ -> false)
            )

        Assert.NotEmpty(unwinding)

        for block in unwinding do
            match Map.tryFind (block.Id, MirDeferPlan.DeferSite.Unwind) plan.Executions with
            | Some [ execution ] -> Assert.Equal(0, execution.Order)
            | planned -> failwithf "%s: bb%d unwinds %A" name (BlockId.value block.Id) planned

// WitnessUses checks rulings R58 and R59: a conflict's "used later" related span names a real use
// of the borrower at a source point, never a planned cleanup execution or reclaim point, and a
// planned execution never replaces the user statement's access in the message.
module internal WitnessUses =
    /// Every diagnostic of fail case `path`, mapped with the source content it names.
    let private rejected (path: string) map =
        let casePath = Path.Combine(Corpus.directory (), path)

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes(Corpus.headerFile casePath))
            |> Helpers.get

        let case =
            match Corpus.parse (Text.content source) with
            | Ok case -> case
            | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

        let name = "plans-uses-" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant()

        Helpers.withArtifactRoot name (fun root ->
            let manifest = Corpus.writePackage root casePath case

            match Service.build manifest (Path.Combine(root, "out")) with
            | Error(Helpers.DiagnosedIn(sources, diagnostics)) ->

                diagnostics
                |> List.map (fun diagnostic ->
                    let content =
                        diagnostic.FileId
                        |> Option.bind (Buk.Semantics.Diagnostics.lookup sources)
                        |> Option.map _.Content
                        |> Option.defaultWith (fun () -> failwithf "%s: %s has no source" path diagnostic.Id)

                    map diagnostic content)
            | Error failure -> failwithf "%s: compiler failure: %A" path failure
            | Ok _ -> failwithf "%s: expected a rejection" path)

    /// Every diagnostic of fail case `path` with its "… is used later here" related spans as
    /// (borrower, line, column, the source line's text).
    let usedLater (path: string) =
        rejected path (fun diagnostic content ->
            let lines = (Text.content content).Split('\n')

            diagnostic.Id,
            diagnostic.Related
            |> List.filter (fun related -> related.Label.EndsWith(" is used later here", StringComparison.Ordinal))
            |> List.map (fun related ->
                let line, column = Text.lineAndColumn related.Span.Start content
                let borrower = related.Label.Split('\'')[1]
                borrower, line, column, lines[line - 1]))

    /// Every diagnostic of fail case `path` as (id, message, notes, related labels).
    let messages (path: string) =
        rejected path (fun diagnostic _ ->
            diagnostic.Id, diagnostic.Message, diagnostic.Notes, diagnostic.Related |> List.map _.Label)

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirPlans")>]
type WitnessUseTests() =
    [<Fact>]
    member _.``a scratch escape's used-later span is the real read after the region, not a planned reclaim``() =
        // Before R58 the planned reclaim point before `let c = Clobber();` (19:13) won the witness
        // choice over the read in `return i32.Truncate(Head(outer.AsSpan()));` (20:5).
        let diagnostics =
            WitnessUses.usedLater "fail/borrow-fix-g10b2/g10b2-temp-direct-escapes.buk"

        match diagnostics with
        | [ "SEM329", [ "outer", 20, 5, _ ] ] -> ()
        | other -> failwithf "unexpected diagnostics: %A" other

    [<Theory>]
    [<InlineData("fail/borrow-fix-g10b2/g10b2-temp-aggregate-escapes.buk")>]
    [<InlineData("fail/borrow-fix-g10b2/g10b2-temp-case-escapes.buk")>]
    [<InlineData("fail/borrow-fix-g10b2/g10b2-temp-tuple-escapes.buk")>]
    [<InlineData("fail/borrow-fix-g10b2/g10b2-temp-let-result-escapes.buk")>]
    member _.``every used-later span of a scratch escape is a line that names the borrower``(path: string) =
        let spans = WitnessUses.usedLater path |> List.collect snd
        Assert.NotEmpty(spans)

        for borrower, line, column, text in spans do
            Assert.True(text.Contains borrower, $"{path}: '{borrower}' used later at {line}:{column}: {text}")

    // R59: overwriting a borrowed holder also runs the overwritten value's planned cleanup
    // (a move) at the same point; before the fix that planned move was reported as
    // "'h' is moved here" instead of the user's assignment. The two field holders name the changed field
    // 'h.A' since WITNESS over the FN4 solver (818ad7bf6, BP-R268): the more precise place.
    [<Theory>]
    [<InlineData("fail/borrow-cleanup/n33-var-holder-is-overwrite-live.buk", "h.A", "a", "an exclusive")>]
    [<InlineData("fail/borrow-precision/field-alias-holder-replaced-live.buk", "h.A", "a", "an exclusive")>]
    [<InlineData("fail/borrow-fix-g4b2b1/g4b2b1-intoiter-reassign-then-read.buk", "arr", "v", "a shared")>]
    member _.``an overwritten borrowed holder is reported as the user's change, not the planned cleanup move``
        (path: string, holder: string, item: string, kind: string)
        =
        match WitnessUses.messages path with
        | [ "SEM202", message, notes, _ ] ->
            Assert.Equal($"'{holder}' is changed here while '{item}', which borrows from it, is still live", message)

            Assert.Equal<string list>(
                [ $"'{item}' holds {kind} borrow of '{holder}'"
                  $"help: end that use of '{item}' before '{holder}' is changed, or borrow from '{holder}' again after it"
                  "no automatic fix: the two repairs compile and observe different values (the value before the change, or after it)" ],
                notes
            )
        | other -> failwithf "%s: unexpected diagnostics: %A" path other

    // R59 (U2): the planned cleanup move at the overwrite adds no "… also borrows …" span for a
    // second view whose conflict the user's assignment already reports.
    [<Theory>]
    [<InlineData("fail/memory-safety/g4b-z8-span-escapes-then-overwrite.buk")>]
    [<InlineData("fail/memory-safety/g4b-z9-span-live-overwrite-inside.buk")>]
    [<InlineData("fail/borrow-fix-g4b2b5/g4b2b5-ba10-alias-span-outlives-alias-holder-write.buk")>]
    member _.``an overwrite's planned cleanup adds no other-borrow span``(path: string) =
        match WitnessUses.messages path with
        | [ "SEM202", message, _, labels ] ->
            Assert.Contains("is changed here", message)
            Assert.DoesNotContain(labels, fun label -> label.Contains " also borrows ")
        | other -> failwithf "%s: unexpected diagnostics: %A" path other
