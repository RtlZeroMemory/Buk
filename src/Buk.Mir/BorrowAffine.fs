// What this file is:
// BorrowAffine owns the affine index facts of the borrow checker.
// What it does:
// Walks the changed roots of instructions, calls, cleanups and cancellation plans, computes which index locals name an affine value and through which single stores, collects the affine facts at each point and freshens loan indices that a later store makes stale.
// Why and how:
// Affine facts prove element and range disjointness (AFFINE-INDEX-FACT-001); a local changed other than by its own stores names no affine value, so the changed-roots walk and the facts it guards live together (D3 module 4).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowAffine =
    open MirFacts
    open BorrowModel

    // The scope's resolution serves the blocks it was built over; other blocks get their own.
    let internal affineValueFor blocks (scope: AffineScope) value =
        let resolution =
            if obj.ReferenceEquals(blocks, scope.Resolution.Blocks) then
                scope.Resolution
            else
                BorrowPlaces.affineResolution blocks scope.Initializers scope.Ineligible.Contains

        BorrowPlaces.affineValueWith resolution value


    let rec private passedLocalRoot (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _) -> passedLocalRoot nested
        // Every other form names no local place. A change pass of one falls back to
        // changing every local it loads (changedRootsInValue), so the
        // affine facts of those locals are killed.
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirFloatConstant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirFloatOperation _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _
        | MirCaseTest _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    let private changedArgumentRoots (modes: PassingMode list) (arguments: MirValue list) =
        arguments
        |> List.indexed
        |> List.choose (fun (sourceIndex, argument) ->
            let parameterIndex =
                match argument.Kind with
                | MirPass(index, _, _, _, _) -> index
                | _ -> sourceIndex

            if modes |> List.tryItem parameterIndex = Some Change then
                passedLocalRoot argument
            else
                None)

    let private directChangedRoots (facts: BorrowCallFacts) target arguments =
        let importedFunctions = facts.Imports

        facts.FunctionAt target
        |> Option.map (fun callee -> callee.Parameters |> List.map _.Mode)
        |> Option.orElseWith (fun () -> Map.tryFind target importedFunctions |> Option.map _.ParameterModes)
        |> Option.map (fun modes -> changedArgumentRoots modes arguments)
        |> Option.defaultValue []

    let private interfaceChangedRoots (facts: BorrowCallFacts) target arguments =
        let interfaceMethods = facts.InterfaceMethods

        Map.tryFind target interfaceMethods
        |> Option.map (fun (_, _, method') -> changedArgumentRoots method'.ParameterModes arguments)
        |> Option.defaultValue []

    let private callableChangedRoots (facts: BorrowCallFacts) (callable: MirValue) arguments =
        Map.tryFind callable.Type facts.Definitions
        |> Option.bind (fun definition ->
            match definition.Kind with
            | MirCallable contract -> Some(changedArgumentRoots contract.ParameterModes arguments)
            | _ -> None)
        |> Option.defaultValue []

    let internal changedCallRootsInValue (facts: BorrowCallFacts) (root: MirValue) =
        let pending = Stack<MirValue>()
        let changed = ResizeArray<LocalId>()
        pending.Push root

        while pending.Count > 0 do
            let value = pending.Pop()

            match value.Kind with
            | MirCall(target, arguments) -> changed.AddRange(directChangedRoots facts target arguments)
            | MirInterfaceCall(_, _, target, arguments, _) ->
                changed.AddRange(interfaceChangedRoots facts target arguments)
            | MirCallableCall(callable, arguments) -> changed.AddRange(callableChangedRoots facts callable arguments)
            | _ -> ()

            MirValue.children value |> List.iter pending.Push

        changed |> Seq.distinct |> Seq.toList

    let internal changedRootsAfterTerminator (facts: BorrowCallFacts) terminator =
        match terminator with
        | Some(MirInvoke(target, arguments, _, _))
        | Some(MirInvokeNoPanic(target, arguments, _))
        | Some(MirInvokePanic(target, arguments, _, _))
        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> directChangedRoots facts target arguments
        | Some(MirInterfaceInvoke(_, _, target, arguments, _, _, _))
        | Some(MirInterfaceInvokeNoPanic(_, _, target, arguments, _, _))
        | Some(MirInterfaceInvokePanic(_, _, target, arguments, _, _, _))
        | Some(MirInterfaceInvokeFailurePanic(_, _, target, arguments, _, _, _, _)) ->
            interfaceChangedRoots facts target arguments
        | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> callableChangedRoots facts callable arguments
        | _ -> []

    // A container mutator terminator (List.AddReserved's checked insert, a small-list add
    // or set) changes its receiver's root as a call's Change argument does; the retention
    // it implies is MirFacts.mutatorRetention's. Store recovery counts it as a mutation, so
    // a closure body's retention into a Change capture is followed (C33 round-1 F1).
    let internal mutatorChangedRoots terminator =
        MirFacts.mutatorRetention terminator
        |> Option.map (fun ((signature: BoundarySignature), _, arguments) ->
            changedArgumentRoots signature.ParameterModes arguments)
        |> Option.defaultValue []

    // The locals a deferred action captures by `change`: it writes them wherever the
    // cleanup runs.
    let private cleanupChangedRoots (action: MirCleanupAction) =
        match action with
        | MirDeferredThunk(_, captures) ->
            captures
            |> List.choose (fun (local, mode, _, _) -> if mode = Change then Some local else None)
        | MirStaticCleanup _
        | MirIntrinsicCleanup _
        | MirCallableCleanup _
        | MirStaticPlaceCleanup _
        | MirIntrinsicPlaceCleanup _
        | MirCallablePlaceCleanup _ -> []

    let private planChangedRoots (plan: MirCancellationPlan) =
        (plan.Origins |> List.map snd) @ plan.Actions
        |> List.collect cleanupChangedRoots

    // Every local a value may change without a store of it: the root of each `change`
    // pass (an argument, or a closure's or callback's capture) and of each argument a
    // callee's Change parameter receives.
    let private changedRootsInValue facts (root: MirValue) =
        let pending = Stack<MirValue>()
        let passed = ResizeArray<LocalId>()
        pending.Push root

        while pending.Count > 0 do
            let value = pending.Pop()

            match value.Kind, passedLocalRoot value with
            | MirPass(_, Change, _, _, _), Some local -> passed.Add local
            | MirPass(_, Change, _, _, nested), None ->
                // A change pass whose root is not a local place may change any
                // local it loads.
                let loaded = Stack<MirValue>([ nested ])

                while loaded.Count > 0 do
                    let current = loaded.Pop()

                    match current.Kind with
                    | MirLoadLocal local -> passed.Add local
                    | _ -> MirValue.children current |> List.iter loaded.Push
            | _ -> ()

            MirValue.children value |> List.iter pending.Push

        changedCallRootsInValue facts root @ List.ofSeq passed

    // The locals the deferred actions an instruction registers or plans capture by `change`.
    let internal deferredChangedRoots instruction =
        match instruction with
        | MirRegisterCleanup(_, action) -> cleanupChangedRoots action
        | MirCancellationSnapshot(_, origins, actions, _, _) ->
            (origins |> List.map snd) @ actions |> List.collect cleanupChangedRoots
        | MirSuspendPoint(_, _, _, _, plan, resumePlan) ->
            planChangedRoots plan
            @ (resumePlan |> Option.toList |> List.collect planChangedRoots)
        | MirDeclareLocal _
        | (MirInitializeLocal _ | MirStoreLocal _)
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirStorageReclaim _ -> []

    let private instructionChangedRoots facts instruction =
        (MirInstruction.values instruction |> List.collect (changedRootsInValue facts))
        @ deferredChangedRoots instruction

    // The points reachable from the successors of `starts` without passing `blocked`.
    let private reachablePointsAfter
        (successorPoints: Dictionary<PointId, PointId list>)
        (starts: PointId seq)
        blocked
        =
        let reached = HashSet<PointId>()
        let pending = Stack<PointId>()

        for start in starts do
            for next in successorPoints[start] do
                pending.Push next

        while pending.Count > 0 do
            let point = pending.Pop()

            if point <> blocked && reached.Add point then
                successorPoints[point] |> List.iter pending.Push

        reached

    // A store can follow `point` only when its component index is at most point's
    // (DenseAnalysis.componentIndex), so the walk runs only for such candidates.
    let private mayFollow (components: Dictionary<PointId, int>) point candidate =
        match components.TryGetValue point, components.TryGetValue candidate with
        | (true, pointIndex), (true, candidateIndex) -> candidateIndex <= pointIndex
        | _ -> true

    // The one owner of affine index eligibility (see AffineScope). Stores are the only
    // changes of an eligible local; each has a point that ends the facts naming it.
    let internal affineScope
        (facts: BorrowCallFacts)
        (blocks: Map<BlockId, MirBlock>)
        (function': MirFunction)
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        =
        let ineligible = HashSet<LocalId>()
        let stores = Dictionary<LocalId, ResizeArray<PointId * MirValue option>>()
        let loads = Dictionary<LocalId, HashSet<PointId>>()
        let successorPoints = Dictionary<PointId, PointId list>()

        let add (table: Dictionary<LocalId, ResizeArray<PointId * MirValue option>>) local entry =
            match table.TryGetValue local with
            | true, entries -> entries.Add entry
            | _ -> table[local] <- ResizeArray [ entry ]

        let addLoads point (values: MirValue list) =
            let pending = Stack<MirValue>(values)

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirLoadLocal local ->
                    match loads.TryGetValue local with
                    | true, points -> points.Add point |> ignore
                    | _ -> loads[local] <- HashSet [ point ]
                | _ -> MirValue.children value |> List.iter pending.Push

        for block in function'.Blocks do
            for index, instruction in List.indexed block.Instructions do
                let point = pointIds[(block.Id, index)]
                successorPoints[point] <- [ pointIds[(block.Id, index + 1)] ]

                instructionChangedRoots facts instruction
                |> List.iter (ineligible.Add >> ignore)

                addLoads point (MirInstruction.values instruction)

                match instruction with
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value))
                | MirSnapshotLocal(local, value) -> add stores local (point, Some value)
                | MirStoreField(local, _, _) -> add stores local (point, None)
                | MirDeclareLocal _
                | MirEvaluate _
                | MirRegisterCleanup _
                | MirRunCleanups _
                | MirRetireLocal _
                | MirStorageDead _
                | MirReserveArgument _
                | MirReleaseArgument _
                | MirStorageReclaim _
                | MirCancellationSnapshot _
                | MirSuspendPoint _ -> ()

            let terminatorPoint = pointIds[(block.Id, block.Instructions.Length)]

            successorPoints[terminatorPoint] <-
                MirTerminator.blockSuccessors block.Terminator
                |> List.choose (fun target ->
                    match pointIds.TryGetValue((target, 0)) with
                    | true, point -> Some point
                    | _ -> None)

            changedRootsAfterTerminator facts block.Terminator
            |> List.iter (ineligible.Add >> ignore)

            MirTerminator.blockValues block.Terminator
            |> List.collect (changedRootsInValue facts)
            |> List.iter (ineligible.Add >> ignore)

            addLoads terminatorPoint (MirTerminator.blockValues block.Terminator)

        let ineligible = Set.ofSeq ineligible

        let storePoints =
            stores
            |> Seq.map (fun (KeyValue(local, entries)) -> local, entries |> Seq.map fst |> Seq.toList)
            |> Map.ofSeq

        let reachableAfter = reachablePointsAfter successorPoints

        let components =
            lazy (DenseAnalysis.componentIndex successorPoints.Keys (fun point -> successorPoints[point]))

        let singleStores =
            stores
            |> Seq.choose (fun (KeyValue(local, entries)) ->
                match List.ofSeq entries with
                | [ point, Some value ] when not (ineligible.Contains local) -> Some(local, (point, value))
                | _ -> None)
            |> Map.ofSeq

        // A store of the initializer's local that follows the local's own store and
        // precedes one of its loads makes the initializer stale there. Dropping one
        // local can expose another's leaf, so the filter runs to a fixed point.
        let rec settle (initializers: Map<LocalId, PointId * MirValue>) =
            let scope =
                let initializers = initializers |> Map.map (fun _ -> snd)

                { Initializers = initializers
                  Ineligible = ineligible
                  Stores = storePoints
                  Resolution = BorrowPlaces.affineResolution blocks initializers ineligible.Contains }

            let stale =
                initializers
                |> Map.filter (fun local (storePoint, _) ->
                    match BorrowPlaces.affineInitializerValue scope.Resolution local with
                    | Some(AffineLocal leaf)
                    | Some(AffineLocalPlusConstant(leaf, _)) ->
                        let changes =
                            match
                                Map.tryFind leaf storePoints
                                |> Option.defaultValue []
                                |> List.filter (fun candidate -> mayFollow components.Value storePoint candidate)
                            with
                            | [] -> []
                            | candidates ->
                                let between = reachableAfter [ storePoint ] storePoint
                                candidates |> List.filter between.Contains

                        not changes.IsEmpty
                        && (match loads.TryGetValue local with
                            | true, points -> (reachableAfter changes storePoint).Overlaps points
                            | _ -> false)
                    | Some(AffineConstant _)
                    | None -> false)

            if stale.IsEmpty then
                scope
            else
                settle (Map.fold (fun current local _ -> Map.remove local current) initializers stale)

        settle singleStores

    // Affine propagation owns only block facts and its queue. The existing entry/root
    // seeding, successor order, intersection joins and sticky AffineCutoff are retained.
    // A fact names only eligible locals (AffineScope), so a store of a named local is
    // the one event that ends it.
    let internal collectAffineFacts
        (blocks: Map<BlockId, MirBlock>)
        (scope: AffineScope)
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        (function': MirFunction)
        =
        let point block index = pointIds[(block, index)]
        let affineValue = affineValueFor blocks scope

        let branchFacts (block: MirBlock) target =
            match block.Terminator with
            | Some(MirBranch({ Kind = MirBinary(left, operation, right) }, success, failure)) ->
                match affineValue left, affineValue right, operation, target = success, target = failure with
                | Some left, Some right, MirNotEqual, true, _
                | Some left, Some right, MirEqual, _, true -> [ AffineNotEqual(left, right) ]
                | Some left, Some right, MirEqual, true, _ -> [ AffineEqual(left, right) ]
                | Some left, Some right, MirLess, true, _ -> [ AffineLessThan(left, right) ]
                | Some left, Some right, MirLessEqual, true, _ -> [ AffineLessOrEqual(left, right) ]
                | _ -> []
            | _ -> []

        let affineValueMentions local =
            function
            | AffineLocal candidate
            | AffineLocalPlusConstant(candidate, _) -> candidate = local
            | AffineConstant _ -> false

        let affineFactMentions local =
            function
            | AffineEqual(left, right)
            | AffineNotEqual(left, right)
            | AffineLessThan(left, right)
            | AffineLessOrEqual(left, right) -> affineValueMentions local left || affineValueMentions local right
            | AffineInterval(value, _, _) -> affineValueMentions local value
            | AffineCutoff -> false

        let factsAfterInstruction facts instruction =
            match instruction with
            | MirSnapshotLocal(local, _)
            | (MirInitializeLocal(local, _) | MirStoreLocal(local, _))
            | MirStoreField(local, _, _) -> facts |> Set.filter (affineFactMentions local >> not)
            | _ -> facts

        let factsAfterInstructions facts instructions =
            instructions |> List.fold factsAfterInstruction facts

        let blockById = blocks

        let incomingBlocks = Dictionary<BlockId, ResizeArray<BlockId>>()

        for block in function'.Blocks do
            for target in MirTerminator.blockSuccessors block.Terminator do
                match incomingBlocks.TryGetValue target with
                | true, values -> values.Add block.Id
                | _ -> incomingBlocks.Add(target, ResizeArray [ block.Id ])

        let blockFacts = Dictionary<BlockId, Set<AffineFact>>()
        let pendingFacts = Queue<BlockId>()

        for block in function'.Blocks do
            if block.Id = function'.Blocks.Head.Id || not (incomingBlocks.ContainsKey block.Id) then
                blockFacts[block.Id] <- Set.empty
                pendingFacts.Enqueue block.Id

        while pendingFacts.Count > 0 do
            let source = pendingFacts.Dequeue()

            let sourceFacts =
                match blockFacts.TryGetValue source with
                | true, facts -> facts
                | _ -> Set.empty

            match Map.tryFind source blockById with
            | None -> ()
            | Some sourceBlock ->
                let sourceFacts = factsAfterInstructions sourceFacts sourceBlock.Instructions

                for target in MirTerminator.blockSuccessors sourceBlock.Terminator do
                    if blockById.ContainsKey target then
                        let candidate = Set.union sourceFacts (branchFacts sourceBlock target |> Set.ofList)

                        let candidate =
                            if Set.count candidate <= MirDisjointness.maximumFacts then
                                candidate
                            else
                                Set.singleton AffineCutoff

                        let merged =
                            match blockFacts.TryGetValue target with
                            | true, existing when
                                Set.contains AffineCutoff existing || Set.contains AffineCutoff candidate
                                ->
                                Set.singleton AffineCutoff
                            | true, existing -> Set.intersect existing candidate
                            | _ -> candidate

                        if not (blockFacts.ContainsKey target) || merged <> blockFacts[target] then
                            blockFacts[target] <- merged
                            pendingFacts.Enqueue target

        let affineFacts =
            [ for block in function'.Blocks do
                  let mutable facts =
                      match blockFacts.TryGetValue block.Id with
                      | true, value -> value
                      | _ -> Set.empty

                  for index = 0 to block.Instructions.Length do
                      for fact in facts do
                          yield point block.Id index, fact

                      if index < block.Instructions.Length then
                          facts <- factsAfterInstruction facts block.Instructions[index] ]

        affineFacts

    // A loan's affine index names its locals' values where the loan was created,
    // or where a loan of the same authority (the loan it re-issues or partitions)
    // was. Where a store of such a local can come between that creation and a
    // use of the loan, the index no longer names the element the loan holds, so
    // the loan covers the whole indexed place (BR-04, AFFINE-INDEX-FACT-001).
    let internal freshenAffineIndices
        (reachable: DenseMap<PointId, PointId list> -> (PointId -> bool) -> PointId -> Set<PointId>)
        (successorsByPoint: DenseMap<PointId, PointId list>)
        (scope: AffineScope)
        (state: BorrowCollectedLoans)
        (loanUses: (LoanId * PointId) list)
        =
        let issues = state.Issues
        let loanKills = state.LoanKills

        let usesByLoan =
            loanUses
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let killsByLoan =
            loanKills
            |> Seq.groupBy fst
            |> Map.ofSeq
            |> Map.map (fun _ -> Seq.map snd >> Set.ofSeq)

        let partners =
            state.SameAuthorityLoans
            |> Seq.collect (fun (left, right) -> [ left, right; right, left ])
            |> Seq.groupBy fst
            |> Map.ofSeq
            |> Map.map (fun _ -> Seq.map snd >> Seq.toList)

        let issuePoints =
            issues |> Seq.map (fun (issue, _) -> issue.Loan, issue.Point) |> Map.ofSeq

        let valueLocal =
            function
            | AffineLocal local
            | AffineLocalPlusConstant(local, _) -> Some local
            | AffineConstant _ -> None

        let projectionLocals =
            function
            | AffineIndexProjection value -> valueLocal value |> Option.toList
            | AffineRangeProjection range -> [ range.Start; range.EndExclusive ] |> List.choose valueLocal
            | FieldProjection _
            | CaseFieldProjection _
            | IndexProjection _
            | RangeProjection _ -> []

        let stale (issue: LoanIssue) locals =
            let kills = Map.tryFind issue.Loan killsByLoan |> Option.defaultValue Set.empty
            let blocked = kills.Contains

            let created =
                issue.Point
                :: (Map.tryFind issue.Loan partners
                    |> Option.defaultValue []
                    |> List.choose (fun partner -> Map.tryFind partner issuePoints))
                |> List.distinct
                |> List.map (reachable successorsByPoint blocked)
                |> Set.unionMany

            let changes =
                locals
                |> List.collect (fun local -> Map.tryFind local scope.Stores |> Option.defaultValue [])
                |> List.filter created.Contains

            let uses = Map.tryFind issue.Loan usesByLoan |> Option.defaultValue Set.empty

            changes
            |> List.collect (fun change -> DenseMap.tryFind change successorsByPoint |> Option.defaultValue [])
            |> List.exists (fun next -> not (Set.intersect uses (reachable successorsByPoint blocked next)).IsEmpty)

        for index = 0 to issues.Count - 1 do
            let issue, carriers = issues[index]

            let freshPrefix =
                issue.Place.Projections
                |> List.takeWhile (fun projection -> (projectionLocals projection).IsEmpty)

            let locals =
                issue.Place.Projections |> List.collect projectionLocals |> List.distinct

            if not locals.IsEmpty && stale issue locals then
                issues[index] <-
                    { issue with
                        Place =
                            { issue.Place with
                                Projections = freshPrefix } },
                    carriers

    // The place a call argument names. BorrowPlaces owns the fixed-array
    // projection; this wrapper supplies the function's affine facts.
    let internal argumentPlace typeDefinitions blocks scope projections (value: MirValue) =
        BorrowPlaces.argumentPlace typeDefinitions blocks (affineValueFor blocks scope) projections value

    // Whether a passed value names the caller's place: a local, a field path or an
    // element of a fixed array, not a view constructed from a place.
    let rec internal namesArgumentPlace blocks (value: MirValue) =
        match value.Kind, (checkedPredecessorValue blocks value |> Option.defaultValue value).Kind with
        | (MirLoadLocal _ | MirField _), _
        | _, MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), _) -> true
        | MirUnary(MirViewRead, nested), _ -> namesArgumentPlace blocks nested
        | _ -> false
