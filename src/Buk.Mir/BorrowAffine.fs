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

    let rec internal affineValueFor blocks (scope: AffineScope) visiting (value: MirValue) =
        let value = checkedPredecessorValue blocks value |> Option.defaultValue value

        match value.Kind with
        | MirUnsignedConstant value -> Some(AffineConstant value)
        | MirLoadLocal local when not (Set.contains local visiting) && not (scope.Ineligible.Contains local) ->
            Map.tryFind local scope.Initializers
            |> Option.bind (affineValueFor blocks scope (Set.add local visiting))
            |> Option.orElse (Some(AffineLocal local))
        | MirBinary(left, MirAdd, right) ->
            match affineValueFor blocks scope visiting left, affineValueFor blocks scope visiting right with
            | Some(AffineLocal local), Some(AffineConstant offset)
            | Some(AffineConstant offset), Some(AffineLocal local) when offset <= uint64 System.Int64.MaxValue ->
                Some(AffineLocalPlusConstant(local, int64 offset))
            | Some(AffineLocalPlusConstant(local, current)), Some(AffineConstant offset)
            | Some(AffineConstant offset), Some(AffineLocalPlusConstant(local, current)) when
                offset <= uint64 System.Int64.MaxValue
                && current <= System.Int64.MaxValue - int64 offset
                ->
                Some(AffineLocalPlusConstant(local, current + int64 offset))
            | _ -> None
        | _ -> None


    let internal successors =
        function
        | Some(MirInvoke(_, _, success, failure)) -> [ success; failure ]
        | Some(MirBoxCreate(_, _, _, success, failure, initialization))
        | Some(MirSystemBoxAllocate(_, _, _, success, failure, initialization)) ->
            MirInitializationPlan.successors success failure initialization
        | Some(MirListReserve(_, _, success, failure))
        | Some(MirSystemListReserve(_, _, success, failure))
        | Some(MirSmallListAdd(_, _, success, failure))
        | Some(MirSmallListSet(_, _, _, success, failure))
        | Some(MirCheckedBinary(_, _, _, _, success, failure))
        | Some(MirCheckedBinaryFailure(_, _, _, _, _, _, _, success, failure, _, _))
        | Some(MirCheckedRefCount(_, _, _, success, failure))
        | Some(MirTryResult(_, _, success, _, failure))
        | Some(MirBranch(_, success, failure)) -> [ success; failure ]
        | Some(MirInvokeNoPanic(_, _, success))
        | Some(MirGoto success) -> [ success ]
        | Some(MirInvokePanic(_, _, success, panic)) -> [ success; panic ]
        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
        | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _)) -> [ success; failure ]
        | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, _)) -> [ success ]
        | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, _)) -> [ success; panic ]
        | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, _)) -> [ success; failure; panic ]
        | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
            success :: (failure |> Option.toList) @ (panic |> Option.toList)
        | _ -> []

    let rec private passedLocalRoot (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _) -> passedLocalRoot nested
        | _ -> None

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
        let functions = facts.Functions
        let importedFunctions = facts.Imports

        Map.tryFind target functions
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

    let private instructionChangedRoots facts instruction =
        (instructionValues instruction |> List.collect (changedRootsInValue facts))
        @ (match instruction with
           | MirRegisterCleanup(_, action) -> cleanupChangedRoots action
           | MirCancellationSnapshot(_, origins, actions, _, _) ->
               (origins |> List.map snd) @ actions |> List.collect cleanupChangedRoots
           | MirSuspendPoint(_, _, _, _, plan, resumePlan) ->
               planChangedRoots plan
               @ (resumePlan |> Option.toList |> List.collect planChangedRoots)
           | MirDeclareLocal _
           | MirStoreLocal _
           | MirSnapshotLocal _
           | MirStoreField _
           | MirEvaluate _
           | MirRunCleanups _
           | MirRetireLocal _
           | MirStorageDead _
           | MirStorageReclaim _ -> [])

    // The one owner of affine index eligibility (see AffineScope). Stores are the only
    // changes of an eligible local; each has a point that ends the facts naming it.
    let internal affineScope
        (facts: BorrowCallFacts)
        (function': MirFunction)
        (pointIds: Dictionary<BlockId * int, PointId>)
        =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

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

                addLoads point (instructionValues instruction)

                match instruction with
                | MirStoreLocal(local, value)
                | MirSnapshotLocal(local, value) -> add stores local (point, Some value)
                | MirStoreField(local, _, _) -> add stores local (point, None)
                | MirDeclareLocal _
                | MirEvaluate _
                | MirRegisterCleanup _
                | MirRunCleanups _
                | MirRetireLocal _
                | MirStorageDead _
                | MirStorageReclaim _
                | MirCancellationSnapshot _
                | MirSuspendPoint _ -> ()

            let terminatorPoint = pointIds[(block.Id, block.Instructions.Length)]

            successorPoints[terminatorPoint] <-
                successors block.Terminator
                |> List.choose (fun target ->
                    match pointIds.TryGetValue((target, 0)) with
                    | true, point -> Some point
                    | _ -> None)

            changedRootsAfterTerminator facts block.Terminator
            |> List.iter (ineligible.Add >> ignore)

            terminatorValues block.Terminator
            |> List.collect (changedRootsInValue facts)
            |> List.iter (ineligible.Add >> ignore)

            addLoads terminatorPoint (terminatorValues block.Terminator)

        let ineligible = Set.ofSeq ineligible

        let storePoints =
            stores
            |> Seq.map (fun (KeyValue(local, entries)) -> local, entries |> Seq.map fst |> Seq.toList)
            |> Map.ofSeq

        let reachableAfter (starts: PointId seq) blocked =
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
                { Initializers = initializers |> Map.map (fun _ -> snd)
                  Ineligible = ineligible
                  Stores = storePoints }

            let stale =
                initializers
                |> Map.filter (fun local (storePoint, value) ->
                    match affineValueFor blocks scope (Set.singleton local) value with
                    | Some(AffineLocal leaf)
                    | Some(AffineLocalPlusConstant(leaf, _)) ->
                        let between = reachableAfter [ storePoint ] storePoint

                        let changes =
                            Map.tryFind leaf storePoints
                            |> Option.defaultValue []
                            |> List.filter between.Contains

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
        (pointIds: Dictionary<BlockId * int, PointId>)
        (function': MirFunction)
        =
        let point block index = pointIds[(block, index)]
        let affineValue = affineValueFor blocks scope

        let branchFacts (block: MirBlock) target =
            match block.Terminator with
            | Some(MirBranch({ Kind = MirBinary(left, operation, right) }, success, failure)) ->
                match
                    affineValue Set.empty left,
                    affineValue Set.empty right,
                    operation,
                    target = success,
                    target = failure
                with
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
            | MirStoreLocal(local, _)
            | MirStoreField(local, _, _) -> facts |> Set.filter (affineFactMentions local >> not)
            | _ -> facts

        let factsAfterInstructions facts instructions =
            instructions |> List.fold factsAfterInstruction facts

        let blockById =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let incomingBlocks = Dictionary<BlockId, ResizeArray<BlockId>>()

        for block in function'.Blocks do
            for target in successors block.Terminator do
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

                for target in successors sourceBlock.Terminator do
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
        (reachable: Map<PointId, PointId list> -> (PointId -> bool) -> PointId -> Set<PointId>)
        (successorsByPoint: Map<PointId, PointId list>)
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
            |> List.collect (fun change -> Map.tryFind change successorsByPoint |> Option.defaultValue [])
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

    // The place a call argument names. Beyond `place`, it names an element of a fixed
    // array (an unchecked index, or the success value of a checked one), so `change a[0].Y`
    // reaches a: a constant index is that element, an affine one its affine element, and
    // any other index every element. The call accesses (BorrowAccesses) and the argument
    // rule (BorrowArguments) read argument places through this one walk.
    let rec internal argumentPlace typeDefinitions blocks scope projections (value: MirValue) =
        BorrowPlaces.placeWith (argumentElementPlace typeDefinitions blocks scope) typeDefinitions projections value

    and internal argumentElementPlace typeDefinitions blocks scope projections (value: MirValue) =
        match (checkedPredecessorValue blocks value |> Option.defaultValue value).Kind with
        | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
            let projection =
                match affineValueFor blocks scope Set.empty index with
                | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue -> IndexProjection(int index)
                | Some index -> AffineIndexProjection index
                | None -> RangeProjection(0UL, System.UInt64.MaxValue)

            argumentPlace typeDefinitions blocks scope (projection :: projections) operand
        | _ -> None

    // Whether a passed value names the caller's place: a local, a field path or an
    // element of a fixed array, not a view constructed from a place.
    let rec internal namesArgumentPlace blocks (value: MirValue) =
        match value.Kind, (checkedPredecessorValue blocks value |> Option.defaultValue value).Kind with
        | (MirLoadLocal _ | MirField _), _
        | _, MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), _) -> true
        | MirUnary(MirViewRead, nested), _ -> namesArgumentPlace blocks nested
        | _ -> false
