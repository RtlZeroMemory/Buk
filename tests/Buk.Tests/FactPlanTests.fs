// What this file is:
// Fact-plan tests for PERF-VERIFY-001 T3.2 and T3.3: the cleanup-exit plan (MirDeferPlan) and
// the reclaim-liveness plan (MirReclaimPlan) that move the defer and storage-reclaim facts of a
// body to SemanticGeneric.
// What it does:
// Checks that SemanticGeneric admission alone rejects each defer and reclaim program that only a
// later verifier rejected at the base (ruling R16), with the IDs and positions of its corpus
// header, and that each plan is the same on the SemanticGeneric and Specialized bodies of every
// emitted unit (ruling R10, R29).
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
                match Pipeline.verifiedContracts generic with
                | Ok _ -> []
                | Error rejection ->
                    match
                        MirSourceDiagnostics.failure (PackageSources.text session.Snapshot.Sources) generic rejection
                    with
                    | UserDiagnostics diagnostics ->
                        let sources = Service.rootDiagnosticSource manifest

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
                MirTransforms.instantiateWithWork ignore builtins produced.Body
                |> Result.bind (MirTransforms.prepareSpecializationWithWork ignore builtins)
                |> Result.map fst
                |> function
                    | Ok raw -> raw
                    | Error problem -> failwithf "%s: %s" path problem

            match MirTransforms.primitiveWithWork ignore builtins raw with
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
            MirCleanupVerification.borrowedLocalsForRetirement
                Primitive
                Set.empty
                (MirFacts.copyQueries builtins definitions fixedArrays copyBound).Bound
                { Builtins = builtins
                  Definitions = definitions
                  FixedArrays = fixedArrays
                  ExactCleanupOwners = cleanupOwners
                  CopyBound = copyBound }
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
                MirTransforms.instantiateWithWork ignore builtins generic
                |> Result.bind (MirTransforms.prepareSpecializationWithWork ignore builtins)
                |> Result.map fst
                |> function
                    | Ok body -> body
                    | Error problem -> failwithf "%s: %s" path problem

            match MirTransforms.primitiveWithWork ignore builtins specialized with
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
                MirTransforms.instantiateWithWork ignore builtins generic
                |> Result.bind (fun instantiated ->
                    MirTransforms.prepareSpecializationWithWork ignore builtins instantiated
                    |> Result.map (fun (specialized, _) -> instantiated, specialized))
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
