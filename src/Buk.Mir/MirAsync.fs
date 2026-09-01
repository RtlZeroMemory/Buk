namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal MirAsync =
    let rec private mapValue transform (value: MirValue) =
        let map = mapValue transform
        let many values = values |> List.map map

        let kind =
            match value.Kind with
            | MirTransfer(retires, cleanup, nested) -> MirTransfer(retires, cleanup, map nested)
            | MirPass(index, mode, retires, cleanup, nested) -> MirPass(index, mode, retires, cleanup, map nested)
            | MirCall(target, values) -> MirCall(target, many values)
            | MirCallableCall(callable, values) -> MirCallableCall(map callable, many values)
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                MirClosedThunk(
                    target,
                    captures |> List.map (fun (field, capture) -> field, map capture),
                    resultType,
                    failureType,
                    cleanup
                )
            | MirInterfaceCall(subject, interfaceId, target, values, interfaceArguments) ->
                MirInterfaceCall(subject, interfaceId, target, many values, interfaceArguments)
            | MirOpaquePack(typeId, nested) -> MirOpaquePack(typeId, map nested)
            | MirErasedPack(typeId, interfaceId, nested) -> MirErasedPack(typeId, interfaceId, map nested)
            | MirUnary(operation, nested) -> MirUnary(operation, map nested)
            | MirBinary(left, operation, right) -> MirBinary(map left, operation, map right)
            | MirProduct(typeId, fields) ->
                MirProduct(typeId, fields |> List.map (fun (field, nested) -> field, map nested))
            | MirFixedArrayValue values -> MirFixedArrayValue(many values)
            | MirFixedArrayRepeat(nested, length) -> MirFixedArrayRepeat(map nested, length)
            | MirField(nested, field) -> MirField(map nested, field)
            | MirSumCase(typeId, caseId, values) -> MirSumCase(typeId, caseId, many values)
            | MirCaseTest(nested, caseId) -> MirCaseTest(map nested, caseId)
            | MirCasePayload(nested, caseId, fieldId) -> MirCasePayload(map nested, caseId, fieldId)
            | MirAwait nested -> MirAwait(map nested)
            | other -> other

        transform { value with Kind = kind }

    let rec private uses (value: MirValue) =
        let many values =
            values |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

        match value.Kind with
        | MirLoadLocal local -> Set.singleton local
        | MirTransfer(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirUnary(_, nested)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _)
        | MirAwait nested -> uses nested
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values, _)
        | MirFixedArrayValue values
        | MirSumCase(_, _, values) -> many values
        | MirCallableCall(callable, values) -> many (callable :: values)
        | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
        | MirBinary(left, _, right) -> Set.union (uses left) (uses right)
        | MirProduct(_, fields) -> fields |> List.map snd |> many
        | MirFixedArrayRepeat(nested, _) -> uses nested
        | _ -> Set.empty

    let rec private containsAwait (value: MirValue) =
        let nested = mapValue id value

        match nested.Kind with
        | MirAwait _ -> true
        | _ ->
            let mutable found = false

            mapValue
                (fun child ->
                    if child.Kind <> nested.Kind then
                        match child.Kind with
                        | MirAwait _ -> found <- true
                        | _ -> ()

                    child)
                nested
            |> ignore

            found

    let private stripAwait value =
        mapValue
            (fun nested ->
                match nested.Kind with
                | MirAwait awaited -> awaited
                | _ -> nested)
            value

    let invokeBlock (value: MirValue) =
        let mutable found = None

        mapValue
            (fun nested ->
                match nested.Kind with
                | MirAwait { Kind = MirInvokeSuccess block } -> found <- Some block
                | _ -> ()

                nested)
            value
        |> ignore

        found

    let private callTargets (value: MirValue) =
        let targets = ResizeArray<FunctionId>()

        mapValue
            (fun nested ->
                match nested.Kind with
                | MirCall(target, _)
                | MirInterfaceCall(_, _, target, _, _) -> targets.Add target
                | _ -> ()

                nested)
            value
        |> ignore

        targets |> Seq.toList

    let private instructionValues =
        function
        | MirStoreLocal(_, value)
        | MirStoreField(_, _, value)
        | MirEvaluate value -> [ value ]
        | _ -> []

    let terminatorValues =
        function
        | MirReturn value
        | MirFail value
        | MirBranch(value, _, _) -> [ value ]
        | MirInvoke(_, values, _, _)
        | MirInvokeNoPanic(_, values, _)
        | MirInvokePanic(_, values, _, _)
        | MirInvokeFailurePanic(_, values, _, _, _)
        | MirInterfaceInvoke(_, _, _, values, _, _, _)
        | MirInterfaceInvokeNoPanic(_, _, _, values, _, _)
        | MirInterfaceInvokePanic(_, _, _, values, _, _, _)
        | MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _)
        | MirBoxCreate(_, _, values, _, _)
        | MirSystemBoxAllocate(_, _, values, _, _) -> values
        | MirCallableInvoke(callable, values, _, _, _) -> callable :: values
        | MirListReserve(left, right, _, _)
        | MirSystemListReserve(left, right, _, _)
        | MirSmallListAdd(left, right, _, _)
        | MirCheckedBinary(left, _, right, _, _, _) -> [ left; right ]
        | MirCheckedRefCount(_, operand, _, _, _) -> [ operand ]
        | MirSmallListSet(first, second, third, _, _) -> [ first; second; third ]
        | MirTryResult(value, _, _, _, _) -> [ value ]
        | _ -> []

    let cleanupAuthority (functions: MirFunction list) =
        functions
        |> List.map (fun function' ->
            let closures = ResizeArray<MirClosureCleanupPlan>()

            let collect value =
                mapValue
                    (fun nested ->
                        match nested.Kind with
                        | MirClosedThunk(_, _, _, _, cleanup) -> closures.Add cleanup
                        | _ -> ()

                        nested)
                    value
                |> ignore

            for block in function'.Blocks do
                block.Instructions |> List.collect instructionValues |> List.iter collect

                block.Terminator
                |> Option.map terminatorValues
                |> Option.defaultValue []
                |> List.iter collect

            let cancellations =
                function'.Frame
                |> Option.map _.AwaitPoints
                |> Option.defaultValue []
                |> List.sortBy _.Point
                |> List.map (fun point -> point.Point, point.Cancellation, point.InvokeCancellation)

            function'.FunctionId,
            { Closures = closures |> Seq.toList
              Cancellations = cancellations })
        |> Map.ofList

    let private successors =
        function
        | MirInvoke(_, _, first, second)
        | MirInterfaceInvoke(_, _, _, _, first, second, _)
        | MirBoxCreate(_, _, _, first, second)
        | MirSystemBoxAllocate(_, _, _, first, second)
        | MirListReserve(_, _, first, second)
        | MirSystemListReserve(_, _, first, second)
        | MirSmallListAdd(_, _, first, second)
        | MirSmallListSet(_, _, _, first, second)
        | MirCheckedBinary(_, _, _, _, first, second)
        | MirCheckedRefCount(_, _, _, first, second)
        | MirTryResult(_, _, first, _, second)
        | MirBranch(_, first, second) -> [ first; second ]
        | MirInvokeNoPanic(_, _, target)
        | MirInterfaceInvokeNoPanic(_, _, _, _, target, _)
        | MirGoto target -> [ target ]
        | MirInvokePanic(_, _, first, second)
        | MirInterfaceInvokePanic(_, _, _, _, first, second, _) -> [ first; second ]
        | MirInvokeFailurePanic(_, _, first, second, third)
        | MirInterfaceInvokeFailurePanic(_, _, _, _, first, second, third, _) -> [ first; second; third ]
        | MirCallableInvoke(_, _, success, failure, panic) ->
            success :: (failure |> Option.toList) @ (panic |> Option.toList)
        | _ -> []

    let private instructionUses instruction =
        instructionValues instruction
        |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

    let private instructionDefs =
        function
        | MirDeclareLocal(local, _, _)
        | MirStoreLocal(local, _) -> Set.singleton local
        | _ -> Set.empty

    let private plan (function': MirFunction) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let pendingUses values =
            let rec expand visiting (values: MirValue list) =
                let predecessors = ResizeArray<BlockId>()

                values
                |> List.iter (fun value ->
                    mapValue
                        (fun nested ->
                            match nested.Kind with
                            | MirInvokeSuccess predecessor
                            | MirInvokeFailure predecessor -> predecessors.Add predecessor
                            | _ -> ()

                            nested)
                        value
                    |> ignore)

                let direct =
                    values |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

                predecessors
                |> Seq.distinct
                |> Seq.fold
                    (fun state predecessor ->
                        if Set.contains predecessor visiting then
                            state
                        else
                            let predecessorValues =
                                blocks[predecessor].Terminator
                                |> Option.map terminatorValues
                                |> Option.defaultValue []

                            Set.union state (expand (Set.add predecessor visiting) predecessorValues))
                    direct

            expand Set.empty values

        let closureDependencies =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    let dependencies =
                        captures
                        |> List.fold
                            (fun state (_, capture) ->
                                match capture.Kind with
                                | MirPass(_, Change, _, _, passed) -> Set.union state (uses passed)
                                | _ -> state)
                            Set.empty

                    Some(local, dependencies)
                | _ -> None)
            |> List.groupBy fst
            |> List.map (fun (local, entries) ->
                local,
                entries
                |> List.fold (fun state (_, dependencies) -> Set.union state dependencies) Set.empty)
            |> Map.ofList

        let expandClosureDependencies locals =
            let rec expand current =
                let next =
                    current
                    |> Set.fold
                        (fun state local ->
                            Map.tryFind local closureDependencies
                            |> Option.map (Set.union state)
                            |> Option.defaultValue state)
                        current

                if next = current then current else expand next

            expand locals

        let liveIn = Dictionary<BlockId, Set<LocalId>>()
        let liveOut = Dictionary<BlockId, Set<LocalId>>()

        for block in function'.Blocks do
            liveIn[block.Id] <- Set.empty
            liveOut[block.Id] <- Set.empty

        let mutable changed = true

        while changed do
            changed <- false

            for block in function'.Blocks |> List.sortByDescending (fun block -> BlockId.value block.Id) do
                let output =
                    block.Terminator
                    |> Option.map successors
                    |> Option.defaultValue []
                    |> List.fold (fun state target -> Set.union state liveIn[target]) Set.empty

                let terminalUses =
                    block.Terminator
                    |> Option.map terminatorValues
                    |> Option.defaultValue []
                    |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

                let input =
                    block.Instructions
                    |> List.rev
                    |> List.fold
                        (fun live instruction ->
                            Set.union (instructionUses instruction) (Set.difference live (instructionDefs instruction)))
                        (Set.union terminalUses output)

                if output <> liveOut[block.Id] || input <> liveIn[block.Id] then
                    liveOut[block.Id] <- output
                    liveIn[block.Id] <- input
                    changed <- true

        let points = ResizeArray<MirAwaitPoint>()
        let mutable point = 0

        let emptyCancellation =
            { Origins = []
              Actions = []
              ReclaimOrigins = []
              Reclaims = [] }

        let snapshot kind (block: MirBlock) index =
            block.Instructions
            |> List.tryItem (index - 1)
            |> Option.bind (function
                | MirCancellationSnapshot(actual, origins, actions, reclaimOrigins, reclaims) when actual = kind ->
                    Some
                        { Origins = origins
                          Actions = actions
                          ReclaimOrigins = reclaimOrigins
                          Reclaims = reclaims }
                | _ -> None)

        let invokeCancellation invoke =
            invoke
            |> Option.bind (fun blockId ->
                let block = blocks[blockId]

                block.Instructions
                |> List.tryLast
                |> Option.bind (function
                    | MirCancellationSnapshot(InvokeCancellation, origins, actions, reclaimOrigins, reclaims) ->
                        Some
                            { Origins = origins
                              Actions = actions
                              ReclaimOrigins = reclaimOrigins
                              Reclaims = reclaims }
                    | _ -> None))

        let awaitCancellation block index invoke =
            match invoke with
            | Some blockId ->
                let invokeBlock = blocks[blockId]
                snapshot AwaitCancellation invokeBlock (invokeBlock.Instructions.Length - 1)
            | None -> snapshot AwaitCancellation block index

        let pendingLocals invoke fallback =
            invoke
            |> Option.map (fun block ->
                let terminatorUses =
                    blocks[block].Terminator
                    |> Option.map terminatorValues
                    |> Option.defaultValue []
                    |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

                Set.union (Set.ofList fallback) (Set.union terminatorUses liveOut[block])
                |> expandClosureDependencies
                |> Set.toList)
            |> Option.defaultValue fallback

        for block in function'.Blocks |> List.sortBy (fun block -> BlockId.value block.Id) do
            let terminalUses =
                block.Terminator
                |> Option.map terminatorValues
                |> Option.defaultValue []
                |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

            let mutable live = Set.union terminalUses liveOut[block.Id]

            if
                block.Terminator
                |> Option.exists (terminatorValues >> List.exists containsAwait)
            then
                let siteUses =
                    block.Terminator
                    |> Option.map terminatorValues
                    |> Option.defaultValue []
                    |> pendingUses

                let invoke =
                    block.Terminator |> Option.bind (terminatorValues >> List.tryPick invokeBlock)

                let liveLocals = Set.union live siteUses |> expandClosureDependencies |> Set.toList

                points.Add
                    { Point = point
                      BlockId = block.Id
                      InstructionIndex = block.Instructions.Length
                      InvokeBlockId = invoke
                      LiveLocals = liveLocals
                      PendingLiveLocals = pendingLocals invoke liveLocals
                      Cancellation =
                        awaitCancellation block block.Instructions.Length invoke
                        |> Option.defaultValue emptyCancellation
                      InvokeCancellation = invokeCancellation invoke }

                point <- point + 1

            for index in [ block.Instructions.Length - 1 .. -1 .. 0 ] do
                let instruction = block.Instructions[index]

                if instructionValues instruction |> List.exists containsAwait then
                    let invoke = instructionValues instruction |> List.tryPick invokeBlock

                    let siteUses = instructionValues instruction |> pendingUses

                    let liveLocals =
                        Set.union siteUses (Set.difference live (instructionDefs instruction))
                        |> expandClosureDependencies
                        |> Set.toList

                    points.Add
                        { Point = point
                          BlockId = block.Id
                          InstructionIndex = index
                          InvokeBlockId = invoke
                          LiveLocals = liveLocals
                          PendingLiveLocals = pendingLocals invoke liveLocals
                          Cancellation = awaitCancellation block index invoke |> Option.defaultValue emptyCancellation
                          InvokeCancellation = invokeCancellation invoke }

                    point <- point + 1

                live <- Set.union (instructionUses instruction) (Set.difference live (instructionDefs instruction))

        { AwaitPoints =
            points
            |> Seq.sortBy (fun point -> BlockId.value point.BlockId, point.InstructionIndex)
            |> Seq.toList }

    let private cancellationSnapshotsComplete (function': MirFunction) (frame: MirFramePlan) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let hasSnapshot kind (block: MirBlock) index =
            block.Instructions
            |> List.tryItem (index - 1)
            |> Option.exists (function
                | MirCancellationSnapshot(actual, _, _, _, _) -> actual = kind
                | _ -> false)

        let snapshotCounts =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirCancellationSnapshot(kind, _, _, _, _) -> Some kind
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let linkedPoints =
            frame.AwaitPoints
            |> List.filter (_.InvokeBlockId >> Option.isSome)
            |> List.length

        let exactSnapshotCounts =
            Map.tryFind AwaitCancellation snapshotCounts |> Option.defaultValue 0 = frame.AwaitPoints.Length
            && Map.tryFind InvokeCancellation snapshotCounts |> Option.defaultValue 0 = linkedPoints

        exactSnapshotCounts
        && (frame.AwaitPoints
            |> List.forall (fun point ->
                let block = blocks[point.BlockId]

                let awaitSnapshot =
                    point.InvokeBlockId
                    |> Option.map (fun invoke ->
                        let invokeBlock = blocks[invoke]
                        hasSnapshot AwaitCancellation invokeBlock (invokeBlock.Instructions.Length - 1))
                    |> Option.defaultValue (hasSnapshot AwaitCancellation block point.InstructionIndex)

                let invokeSnapshot =
                    point.InvokeBlockId
                    |> Option.exists (fun invoke ->
                        blocks[invoke].Instructions
                        |> List.tryLast
                        |> Option.exists (function
                            | MirCancellationSnapshot(InvokeCancellation, _, _, _, _) -> true
                            | _ -> false))

                awaitSnapshot && invokeSnapshot && point.InvokeCancellation.IsSome))

    let private cancellationPlansValid (function': MirFunction) (frame: MirFramePlan) =
        let localTypes =
            Seq.append
                (function'.Parameters
                 |> Seq.map (fun parameter -> parameter.LocalId, parameter.Type))
                (function'.Blocks
                 |> Seq.collect _.Instructions
                 |> Seq.choose (function
                     | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                     | _ -> None))
            |> Map.ofSeq

        let knownLocal (local, typeId) =
            Map.tryFind local localTypes = Some typeId

        let localPlace local typeId : MirRollbackPlace =
            { Root = local
              FieldPath = []
              Type = typeId }

        let knownPlace (place: MirRollbackPlace) =
            match Map.tryFind place.Root localTypes, place.FieldPath with
            | Some rootType, [] -> rootType = place.Type
            | Some rootType, (ownerType, _) :: _ -> rootType = ownerType
            | None, _ -> false

        let validPlan (plan: MirCancellationPlan) =
            let originIds = plan.Origins |> List.map fst
            let originActions = plan.Origins |> List.map snd

            let retired =
                plan.Actions
                |> List.collect (function
                    | MirDeferredThunk(_, captures) ->
                        captures
                        |> List.choose (fun (local, mode, typeId, _) ->
                            if knownLocal (local, typeId) && mode = Take then
                                Some(localPlace local typeId)
                            else
                                None)
                    | MirStaticCleanup(local, typeId, _)
                    | MirIntrinsicCleanup(local, typeId, _)
                    | MirCallableCleanup(local, typeId) ->
                        if knownLocal (local, typeId) then
                            [ localPlace local typeId ]
                        else
                            []
                    | MirStaticPlaceCleanup(place, _)
                    | MirIntrinsicPlaceCleanup(place, _)
                    | MirCallablePlaceCleanup place -> if knownPlace place then [ place ] else [])

            let actionLocalsValid =
                plan.Actions
                |> List.forall (function
                    | MirDeferredThunk(_, captures) ->
                        captures
                        |> List.forall (fun (local, _, typeId, _) -> knownLocal (local, typeId))
                    | MirStaticCleanup(local, typeId, _)
                    | MirIntrinsicCleanup(local, typeId, _)
                    | MirCallableCleanup(local, typeId) -> knownLocal (local, typeId)
                    | MirStaticPlaceCleanup(place, _)
                    | MirIntrinsicPlaceCleanup(place, _)
                    | MirCallablePlaceCleanup place -> knownPlace place)

            let reclaims = plan.Reclaims

            let originValid =
                function
                | MirRegisteredCleanup _, _ -> true
                | MirCanonicalLocalCleanup(local, typeId), MirStaticCleanup(owner, ownerType, _)
                | MirCanonicalLocalCleanup(local, typeId), MirIntrinsicCleanup(owner, ownerType, _)
                | MirCanonicalLocalCleanup(local, typeId), MirCallableCleanup(owner, ownerType) ->
                    local = owner && typeId = ownerType
                | MirCanonicalPlaceCleanup origin, MirStaticPlaceCleanup(owner, _)
                | MirCanonicalPlaceCleanup origin, MirIntrinsicPlaceCleanup(owner, _)
                | MirCanonicalPlaceCleanup origin, MirCallablePlaceCleanup owner -> origin = owner && knownPlace origin
                | MirCanonicalFieldCleanup _, _ -> false
                | _ -> false

            originIds.Length = (originIds |> Set.ofList |> Set.count)
            && originActions = plan.Actions
            && (plan.Origins |> List.forall originValid)
            && plan.ReclaimOrigins = plan.Reclaims
            && actionLocalsValid
            && (plan.Reclaims |> List.forall knownPlace)
            && retired.Length = (retired |> Set.ofList |> Set.count)
            && reclaims.Length = (reclaims |> Set.ofList |> Set.count)
            && (Set.intersect (Set.ofList retired) (Set.ofList reclaims) |> Set.isEmpty)

        frame.AwaitPoints
        |> List.forall (fun point ->
            let liveValid (locals: LocalId list) =
                locals.Length = (locals |> Set.ofList |> Set.count)
                && (locals |> List.forall localTypes.ContainsKey)

            liveValid point.LiveLocals
            && liveValid point.PendingLiveLocals
            && validPlan point.Cancellation
            && (point.InvokeCancellation |> Option.exists validPlan))

    let private closurePlacementValid (executions: Map<FunctionId, ExecutionKind>) (function': MirFunction) =
        let cancellationLocals (plan: MirCancellationPlan) =
            [ yield!
                  plan.Actions
                  |> List.collect (function
                      | MirDeferredThunk(_, captures) -> captures |> List.map (fun (local, _, _, _) -> local)
                      | MirStaticCleanup(local, _, _)
                      | MirIntrinsicCleanup(local, _, _)
                      | MirCallableCleanup(local, _) -> [ local ]
                      | MirStaticPlaceCleanup(place, _)
                      | MirIntrinsicPlaceCleanup(place, _)
                      | MirCallablePlaceCleanup place -> [ place.Root ])
              yield! plan.Reclaims |> List.map _.Root ]

        let retained =
            [ yield! function'.Parameters |> List.map _.LocalId
              yield!
                  function'.Frame
                  |> Option.map _.AwaitPoints
                  |> Option.defaultValue []
                  |> List.collect (fun point ->
                      [ yield! point.LiveLocals
                        yield! point.PendingLiveLocals
                        yield! cancellationLocals point.Cancellation
                        yield!
                            point.InvokeCancellation
                            |> Option.map cancellationLocals
                            |> Option.defaultValue [] ]) ]
            |> Set.ofList

        let retainedLayoutsValid =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) }) when retained.Contains local ->
                    captures
                    |> List.fold
                        (fun signature (_, capture) ->
                            match signature, capture.Kind with
                            | Some current, MirPass(_, mode, _, _, _) -> Some((mode, capture.Type) :: current)
                            | _ -> None)
                        (Some [])
                    |> Option.map (fun signature -> local, List.rev signature)
                | _ -> None)
            |> List.groupBy fst
            |> List.forall (fun (_, layouts) -> layouts |> List.map snd |> List.distinct |> List.length = 1)

        let rec containsRetainedCapturedClosure (value: MirValue) =
            let many (values: MirValue list) =
                values |> List.exists containsRetainedCapturedClosure

            match value.Kind with
            | MirClosedThunk(_, captures, _, _, _) -> not captures.IsEmpty
            // Direct calls complete before the current resume activation returns. Scoped
            // callable checking prevents their arguments from escaping that call.
            | MirCall _
            | MirCallableCall _ -> false
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _)
            | MirAwait nested -> containsRetainedCapturedClosure nested
            | MirInterfaceCall(_, _, _, values, _)
            | MirFixedArrayValue values
            | MirSumCase(_, _, values) -> many values
            // Scoped spawn joins before its enclosing scope leaves this activation, so
            // the closure environment remains live for the complete child lifetime.
            | MirBinary(_, (MirScopeSpawn _ | MirThreadScopeSpawn _), _) -> false
            | MirBinary(left, _, right) -> containsRetainedCapturedClosure left || containsRetainedCapturedClosure right
            | MirProduct(_, fields) -> fields |> List.map snd |> many
            | MirFixedArrayRepeat(nested, _) -> containsRetainedCapturedClosure nested
            | _ -> false

        retainedLayoutsValid
        && function'.Blocks
           |> List.forall (fun block ->
               let instructionsValid =
                   block.Instructions
                   |> List.forall (function
                       | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) when not captures.IsEmpty ->
                           captures |> List.forall (snd >> containsRetainedCapturedClosure >> not)
                       | instruction ->
                           instructionValues instruction
                           |> List.forall (containsRetainedCapturedClosure >> not))

               instructionsValid
               && (match block.Terminator with
                   | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                       let callableValid =
                           match callable.Kind with
                           | MirClosedThunk(_, captures, _, _, _) ->
                               captures |> List.forall (snd >> containsRetainedCapturedClosure >> not)
                           | _ -> not (containsRetainedCapturedClosure callable)

                       callableValid
                       && (arguments |> List.forall (containsRetainedCapturedClosure >> not))
                   | Some(MirInvoke(target, _, _, _))
                   | Some(MirInvokeNoPanic(target, _, _))
                   | Some(MirInvokePanic(target, _, _, _))
                   | Some(MirInvokeFailurePanic(target, _, _, _, _))
                   | Some(MirInterfaceInvoke(_, _, target, _, _, _, _))
                   | Some(MirInterfaceInvokeNoPanic(_, _, target, _, _, _))
                   | Some(MirInterfaceInvokePanic(_, _, target, _, _, _, _))
                   | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, _, _, _, _)) when
                       Map.tryFind target executions = Some Direct
                       ->
                       true
                   | terminator ->
                       terminator
                       |> Option.map terminatorValues
                       |> Option.defaultValue []
                       |> List.forall (containsRetainedCapturedClosure >> not)))

    let frameValid phase executions (function': MirFunction) =
        let invokeTargets =
            function'.Blocks
            |> List.choose (fun block ->
                block.Terminator
                |> Option.bind (fun terminator ->
                    match successors terminator with
                    | targets when not targets.IsEmpty -> Some(block.Id, Set.ofList targets)
                    | _ -> None))
            |> Map.ofList

        let validInvokeLinks points =
            let invokes = points |> List.choose _.InvokeBlockId

            invokes.Length = points.Length
            && invokes.Length = (invokes |> Set.ofList |> Set.count)
            && (points
                |> List.forall (fun point ->
                    point.InvokeBlockId
                    |> Option.exists (fun invoke ->
                        Map.tryFind invoke invokeTargets |> Option.exists (Set.contains point.BlockId))))

        match phase, function'.Execution, function'.Frame with
        | (SemanticGeneric | Instantiated), _, None -> true
        | (SemanticGeneric | Instantiated), _, Some _ -> false
        | (Specialized | Primitive | CodegenReady), Direct, None -> true
        | Specialized, Suspending, Some frame -> frame = plan function' && validInvokeLinks frame.AwaitPoints
        | (Primitive | CodegenReady), Suspending, Some frame ->
            let planned =
                frame.AwaitPoints
                |> List.map (fun point ->
                    point.Point,
                    point.BlockId,
                    point.InvokeBlockId,
                    point.LiveLocals,
                    point.PendingLiveLocals,
                    point.Cancellation,
                    point.InvokeCancellation)
                |> List.sortBy (fun (point, _, _, _, _, _, _) -> point)

            let emitted =
                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.choose (function
                        | MirSuspendPoint(point, invoke, locals, pending, cancellation, invokeCancellation) ->
                            Some(point, block.Id, invoke, locals, pending, cancellation, invokeCancellation)
                        | _ -> None))
                |> List.sortBy (fun (point, _, _, _, _, _, _) -> point)

            planned = emitted
            && (planned
                |> List.mapi (fun expected (point, _, _, _, _, _, _) -> expected = point)
                |> List.forall id)
            && validInvokeLinks frame.AwaitPoints
            && cancellationPlansValid function' frame
            && closurePlacementValid executions function'
        | _ -> false

    let private rewriteInstruction value =
        function
        | MirStoreLocal(local, stored) -> MirStoreLocal(local, value stored)
        | MirStoreField(local, path, stored) -> MirStoreField(local, path, value stored)
        | MirEvaluate evaluated -> MirEvaluate(value evaluated)
        | other -> other

    let private rewriteTerminator value =
        function
        | MirReturn returned -> MirReturn(value returned)
        | MirFail failed -> MirFail(value failed)
        | MirInvoke(target, values, first, second) -> MirInvoke(target, List.map value values, first, second)
        | MirInvokeNoPanic(target, values, next) -> MirInvokeNoPanic(target, List.map value values, next)
        | MirInvokePanic(target, values, first, second) -> MirInvokePanic(target, List.map value values, first, second)
        | MirInvokeFailurePanic(target, values, first, second, third) ->
            MirInvokeFailurePanic(target, List.map value values, first, second, third)
        | MirCallableInvoke(callable, values, success, failure, panic) ->
            MirCallableInvoke(value callable, List.map value values, success, failure, panic)
        | MirInterfaceInvoke(subject, interfaceId, target, values, first, second, interfaceArguments) ->
            MirInterfaceInvoke(subject, interfaceId, target, List.map value values, first, second, interfaceArguments)
        | MirInterfaceInvokeNoPanic(subject, interfaceId, target, values, first, interfaceArguments) ->
            MirInterfaceInvokeNoPanic(subject, interfaceId, target, List.map value values, first, interfaceArguments)
        | MirInterfaceInvokePanic(subject, interfaceId, target, values, first, second, interfaceArguments) ->
            MirInterfaceInvokePanic(
                subject,
                interfaceId,
                target,
                List.map value values,
                first,
                second,
                interfaceArguments
            )
        | MirInterfaceInvokeFailurePanic(subject, interfaceId, target, values, first, second, third, interfaceArguments) ->
            MirInterfaceInvokeFailurePanic(
                subject,
                interfaceId,
                target,
                List.map value values,
                first,
                second,
                third,
                interfaceArguments
            )
        | MirBoxCreate(payload, box, values, first, second) ->
            MirBoxCreate(payload, box, List.map value values, first, second)
        | MirSystemBoxAllocate(payload, box, values, first, second) ->
            MirSystemBoxAllocate(payload, box, List.map value values, first, second)
        | MirListReserve(left, right, first, second) -> MirListReserve(value left, value right, first, second)
        | MirSystemListReserve(left, right, first, second) ->
            MirSystemListReserve(value left, value right, first, second)
        | MirSmallListAdd(left, right, first, second) -> MirSmallListAdd(value left, value right, first, second)
        | MirSmallListSet(first, second, third, yes, no) ->
            MirSmallListSet(value first, value second, value third, yes, no)
        | MirCheckedBinary(left, operation, right, resultType, first, second) ->
            MirCheckedBinary(value left, operation, value right, resultType, first, second)
        | MirCheckedRefCount(operation, operand, resultType, first, second) ->
            MirCheckedRefCount(operation, value operand, resultType, first, second)
        | MirTryResult(result, okCase, first, errorCase, second) ->
            MirTryResult(value result, okCase, first, errorCase, second)
        | MirBranch(condition, first, second) -> MirBranch(value condition, first, second)
        | other -> other

    let specialize
        (types: MirTypeDefinition list)
        (fixedArrays: MirFixedArray list)
        (imports: MirImportedFunction list)
        (interfaces: MirInterface list)
        (boundaryFunctions: Set<FunctionId>)
        (functions: MirFunction list)
        =
        let declaredTypesById =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let exactDriveCarrier (function': MirFunction) =
            match function'.CompilerPrimitive, function'.Parameters with
            | Some DriveExecution, [ _; _; carrier; _; _ ] when
                (function'.Parameters |> List.map _.Role) = [ Ordinary
                                                              Ordinary
                                                              Ordinary
                                                              Ordinary
                                                              StorageDestination ]
                && (function'.Parameters |> List.map _.Mode) = [ Look; Look; Take; Look; Look ]
                ->
                match Map.tryFind carrier.Type declaredTypesById with
                | Some { Kind = MirCallable contract } when
                    contract.Scoped && not contract.Escaping && contract.Invocation = Take
                    ->
                    Some carrier.Type
                | _ -> None
            | _ -> None

        let driveCallableTypes = functions |> List.choose exactDriveCarrier |> Set.ofList

        let selectableCallableTypes =
            types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirCallable contract when contract.Execution = Selectable -> Some definition.TypeId
                | _ -> None)
            |> Set.ofList

        let callableCarriers =
            functions
            |> List.choose (fun function' ->
                let carriers =
                    function'.Parameters
                    |> List.indexed
                    |> List.choose (fun (index, parameter) ->
                        if
                            selectableCallableTypes.Contains parameter.Type
                            && (driveCallableTypes.Contains parameter.Type
                                || function'.CompilerPrimitive <> Some DriveExecution)
                        then
                            Some(index, parameter.Type)
                        else
                            None)

                if carriers.IsEmpty then
                    None
                else
                    Some(function'.FunctionId, carriers))
            |> Map.ofList

        let declaredExecutions =
            [ yield!
                  functions
                  |> List.map (fun function' -> function'.FunctionId, function'.Execution)
              yield! imports |> List.map (fun function' -> function'.FunctionId, function'.Execution)
              yield!
                  interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, method'.Execution) ]
            |> Map.ofList

        let exactCallableExecutions =
            let functionsById =
                functions
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            let parameterSlot functionId index = Choice1Of2(functionId, index)
            let valueSlot functionId typeId = Choice2Of2(functionId, typeId)

            let observations =
                Dictionary<Choice<FunctionId * int, FunctionId * TypeId>, HashSet<ExecutionKind>>()

            let openProducers = HashSet<Choice<FunctionId * int, FunctionId * TypeId>>()

            let forwardedProducers =
                Dictionary<
                    Choice<FunctionId * int, FunctionId * TypeId>,
                    HashSet<Choice<FunctionId * int, FunctionId * TypeId>>
                 >()

            let valueOccurrences =
                Dictionary<TypeId, HashSet<Choice<FunctionId * int, FunctionId * TypeId>>>()

            let authenticatedDriveDischargeUses = Dictionary<FunctionId, int>()

            let addObservation slot execution =
                match observations.TryGetValue slot with
                | true, executions -> executions.Add execution |> ignore
                | false, _ -> observations[slot] <- HashSet [ execution ]

            let addForwarding targetSlot sourceSlot =
                match forwardedProducers.TryGetValue targetSlot with
                | true, sources -> sources.Add sourceSlot |> ignore
                | false, _ -> forwardedProducers[targetSlot] <- HashSet [ sourceSlot ]

            let carrierSlots functionId =
                Map.tryFind functionId callableCarriers |> Option.defaultValue []

            boundaryFunctions
            |> Set.iter (fun functionId ->
                carrierSlots functionId
                |> List.iter (fun (index, _) -> openProducers.Add(parameterSlot functionId index) |> ignore))

            for function' in functions do
                let parameterSlotsByLocal =
                    function'.Parameters
                    |> List.indexed
                    |> List.map (fun (index, parameter) ->
                        parameter.LocalId, (function'.FunctionId, index, parameter.Type))
                    |> Map.ofList

                let stores =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirStoreLocal(local, value) -> Some(local, value)
                        | _ -> None)
                    |> List.groupBy fst
                    |> List.map (fun (local, values) -> local, (values |> List.map snd))
                    |> Map.ofList

                let rec observe targetSlot visiting (value: MirValue) =
                    match value.Kind with
                    | MirClosedThunk(target, _, _, _, _)
                    | MirFunctionAddress target ->
                        match Map.tryFind target declaredExecutions with
                        | Some execution -> addObservation targetSlot execution
                        | None -> openProducers.Add targetSlot |> ignore
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested) -> observe targetSlot visiting nested
                    | MirLoadLocal local when not (Set.contains local visiting) ->
                        match Map.tryFind local stores with
                        | Some values when not values.IsEmpty ->
                            values |> List.iter (observe targetSlot (Set.add local visiting))
                        | _ ->
                            match Map.tryFind local parameterSlotsByLocal with
                            | Some(sourceFunction, sourceIndex, sourceType) when
                                selectableCallableTypes.Contains sourceType
                                ->
                                addForwarding targetSlot (parameterSlot sourceFunction sourceIndex)
                            | _ -> openProducers.Add targetSlot |> ignore
                    | _ -> openProducers.Add targetSlot |> ignore

                let rec passIndex (value: MirValue) =
                    match value.Kind with
                    | MirPass(index, _, _, _, _) -> Some index
                    | MirTransfer(_, _, nested) -> passIndex nested
                    | _ -> None

                let inspectCall target arguments =
                    Map.tryFind target callableCarriers
                    |> Option.iter (
                        List.iter (fun (index, _) ->
                            arguments
                            |> List.tryFind (passIndex >> (=) (Some index))
                            |> Option.iter (observe (parameterSlot target index) Set.empty))
                    )

                    let rec closedThunkTarget visiting (value: MirValue) =
                        match value.Kind with
                        | MirClosedThunk(target, _, _, _, _) -> Some target
                        | MirPass(_, _, _, _, nested)
                        | MirTransfer(_, _, nested) -> closedThunkTarget visiting nested
                        | MirLoadLocal local when not (Set.contains local visiting) ->
                            Map.tryFind local stores
                            |> Option.bind (fun values ->
                                values
                                |> List.choose (closedThunkTarget (Set.add local visiting))
                                |> List.distinct
                                |> function
                                    | [ target ] -> Some target
                                    | _ -> None)
                        | _ -> None

                    Map.tryFind target functionsById
                    |> Option.bind exactDriveCarrier
                    |> Option.iter (fun bodyType ->
                        arguments
                        |> List.tryFind (passIndex >> (=) (Some 3))
                        |> Option.bind (closedThunkTarget Set.empty)
                        |> Option.iter (fun dischargeTarget ->
                            if
                                carrierSlots dischargeTarget
                                |> List.exists (fun (index, typeId) -> index = 0 && typeId = bodyType)
                            then
                                match authenticatedDriveDischargeUses.TryGetValue dischargeTarget with
                                | true, count -> authenticatedDriveDischargeUses[dischargeTarget] <- count + 1
                                | false, _ -> authenticatedDriveDischargeUses[dischargeTarget] <- 1

                                addForwarding (parameterSlot dischargeTarget 0) (parameterSlot target 2)))

                let inspect (value: MirValue) =
                    match value.Kind with
                    | MirCall(target, arguments) -> inspectCall target arguments
                    | _ -> ()

                    value

                let inspectOccurrence (value: MirValue) =
                    if selectableCallableTypes.Contains value.Type then
                        let slot = valueSlot function'.FunctionId value.Type

                        match valueOccurrences.TryGetValue value.Type with
                        | true, slots -> slots.Add slot |> ignore
                        | false, _ -> valueOccurrences[value.Type] <- HashSet [ slot ]

                        observe slot Set.empty value

                    value

                for block in function'.Blocks do
                    (block.Instructions |> List.collect instructionValues)
                    @ (block.Terminator |> Option.map terminatorValues |> Option.defaultValue [])
                    |> List.iter (mapValue inspect >> mapValue inspectOccurrence >> ignore)

                    match block.Terminator with
                    | Some(MirInvoke(target, arguments, _, _))
                    | Some(MirInvokeNoPanic(target, arguments, _))
                    | Some(MirInvokePanic(target, arguments, _, _))
                    | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> inspectCall target arguments
                    | _ -> ()

                    let markAddressIngress (value: MirValue) =
                        match value.Kind with
                        | MirFunctionAddress target ->
                            carrierSlots target
                            |> List.iter (fun (index, _) -> openProducers.Add(parameterSlot target index) |> ignore)
                        | _ -> ()

                        value

                    (block.Instructions |> List.collect instructionValues)
                    @ (block.Terminator |> Option.map terminatorValues |> Option.defaultValue [])
                    |> List.iter (mapValue markAddressIngress >> ignore)

            let closureUses = Dictionary<FunctionId, int>()

            for function' in functions do
                let countClosureUse (value: MirValue) =
                    match value.Kind with
                    | MirClosedThunk(target, _, _, _, _) ->
                        match closureUses.TryGetValue target with
                        | true, count -> closureUses[target] <- count + 1
                        | false, _ -> closureUses[target] <- 1
                    | _ -> ()

                    value

                for block in function'.Blocks do
                    (block.Instructions |> List.collect instructionValues)
                    @ (block.Terminator |> Option.map terminatorValues |> Option.defaultValue [])
                    |> List.iter (mapValue countClosureUse >> ignore)

            for KeyValue(target, uses) in closureUses do
                let authenticated =
                    match authenticatedDriveDischargeUses.TryGetValue target with
                    | true, count -> count = uses
                    | false, _ -> false

                if not authenticated then
                    carrierSlots target
                    |> List.iter (fun (index, _) -> openProducers.Add(parameterSlot target index) |> ignore)

            let markExternalCallableTypes parameterTypes resultType =
                let markExternalType externalType =
                    callableCarriers
                    |> Map.iter (fun target carriers ->
                        carriers
                        |> List.iter (fun (index, typeId) ->
                            if typeId = externalType then
                                openProducers.Add(parameterSlot target index) |> ignore))

                    match valueOccurrences.TryGetValue externalType with
                    | true, slots -> slots |> Seq.iter (fun slot -> openProducers.Add slot |> ignore)
                    | false, _ -> ()

                parameterTypes @ [ resultType ]
                |> List.filter selectableCallableTypes.Contains
                |> List.iter markExternalType

            imports
            |> List.iter (fun function' -> markExternalCallableTypes function'.ParameterTypes function'.ResultType)

            interfaces
            |> List.collect _.Methods
            |> List.iter (fun method' -> markExternalCallableTypes method'.ParameterTypes method'.ResultType)

            let mutable forwardingChanged = true

            while forwardingChanged do
                forwardingChanged <- false

                for KeyValue(targetSlot, sourceSlots) in forwardedProducers do
                    for sourceSlot in sourceSlots do
                        match observations.TryGetValue sourceSlot with
                        | true, sourceExecutions ->
                            for execution in sourceExecutions do
                                let targetExecutions =
                                    match observations.TryGetValue targetSlot with
                                    | true, executions -> executions
                                    | false, _ ->
                                        let executions = HashSet<ExecutionKind>()
                                        observations[targetSlot] <- executions
                                        executions

                                if targetExecutions.Add execution then
                                    forwardingChanged <- true
                        | false, _ -> ()

                        if openProducers.Contains sourceSlot && openProducers.Add targetSlot then
                            forwardingChanged <- true

            for KeyValue(targetSlot, sourceSlots) in forwardedProducers do
                if
                    sourceSlots
                    |> Seq.exists (fun sourceSlot ->
                        sourceSlot <> targetSlot
                        && not (observations.ContainsKey sourceSlot)
                        && not (forwardedProducers.ContainsKey sourceSlot))
                then
                    openProducers.Add targetSlot |> ignore

            selectableCallableTypes
            |> Set.toList
            |> List.choose (fun typeId ->
                let parameterSlots =
                    callableCarriers
                    |> Map.toList
                    |> List.collect (fun (functionId, carriers) ->
                        carriers
                        |> List.choose (fun (index, carrierType) ->
                            if carrierType = typeId then
                                Some(parameterSlot functionId index)
                            else
                                None))

                let occurrenceSlots =
                    match valueOccurrences.TryGetValue typeId with
                    | true, slots -> slots |> Seq.toList
                    | false, _ -> []

                let slots = parameterSlots @ occurrenceSlots |> List.distinct

                if slots.IsEmpty || slots |> List.exists openProducers.Contains then
                    None
                else
                    slots
                    |> List.map (fun slot ->
                        match observations.TryGetValue slot with
                        | true, executions when executions.Count = 1 -> Some(Seq.exactlyOne executions)
                        | _ -> None)
                    |> List.fold (Option.map2 (fun values value -> value :: values)) (Some [])
                    |> Option.bind (fun executions ->
                        match executions |> List.distinct with
                        | [ execution ] when execution <> Selectable -> Some(typeId, execution)
                        | _ -> None))
            |> Map.ofList

        let types =
            types
            |> List.map (fun definition ->
                let definition =
                    match definition.Kind, Map.tryFind definition.TypeId exactCallableExecutions with
                    | MirCallable contract, Some execution when contract.Execution = Selectable ->
                        { definition with
                            Kind = MirCallable { contract with Execution = execution } }
                    | _ -> definition

                match definition.Kind with
                | MirCallable contract ->
                    { definition with
                        MoveOnlyRoot = contract.Invocation = Take }
                | _ -> definition)

        let typesById =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArraysById =
            fixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let rec unsafeCrossing visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typesById, Map.tryFind typeId fixedArraysById with
                | Some { NoSuspendRoot = true }, _ -> true
                | Some definition, _ ->
                    let nested = unsafeCrossing (Set.add typeId visiting)

                    let structural =
                        match definition.Kind with
                        | MirBox payload
                        | MirList payload
                        | MirOwnedArray payload
                        | MirShared payload
                        | MirWeak payload
                        | MirAtomic payload
                        | MirSmallList(payload, _, _)
                        | MirOpaque payload -> nested payload
                        | _ -> false

                    structural
                    || (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.exists (fun field -> nested field.Type))
                | None, Some array -> unsafeCrossing (Set.add typeId visiting) array.ElementTypeId
                | None, None -> false

        let external = Dictionary<FunctionId, ExecutionKind>()

        imports
        |> List.iter (fun function' -> external[function'.FunctionId] <- function'.Execution)

        interfaces
        |> List.collect _.Methods
        |> List.iter (fun method' -> external[method'.FunctionId] <- method'.Execution)

        let calls (function': MirFunction) =
            if function'.CompilerPrimitive = Some DriveExecution then
                []
            else
                function'.Blocks
                |> List.collect (fun block ->
                    let values =
                        (block.Instructions |> List.collect instructionValues)
                        @ (block.Terminator |> Option.map terminatorValues |> Option.defaultValue [])

                    let terminalTargets =
                        match block.Terminator with
                        | Some(MirInvoke(target, _, _, _))
                        | Some(MirInvokeNoPanic(target, _, _))
                        | Some(MirInvokePanic(target, _, _, _))
                        | Some(MirInvokeFailurePanic(target, _, _, _, _))
                        | Some(MirInterfaceInvoke(_, _, target, _, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, target, _, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, target, _, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, _, _, _, _)) -> [ target ]
                        | _ -> []

                    terminalTargets @ (values |> List.collect callTargets))
                |> List.distinct

        let callableInvocations (function': MirFunction) =
            let executions = ResizeArray<ExecutionKind>()

            let inspect (value: MirValue) =
                match value.Kind with
                | MirCallableCall(callable, _) ->
                    Map.tryFind callable.Type typesById
                    |> Option.iter (fun definition ->
                        match definition.Kind with
                        | MirCallable contract -> executions.Add contract.Execution
                        | _ -> ())
                | _ -> ()

                value

            for block in function'.Blocks do
                (block.Instructions |> List.collect instructionValues)
                @ (block.Terminator |> Option.map terminatorValues |> Option.defaultValue [])
                |> List.iter (mapValue inspect >> ignore)

                match block.Terminator with
                | Some(MirCallableInvoke(callable, _, _, _, _)) ->
                    Map.tryFind callable.Type typesById
                    |> Option.iter (fun definition ->
                        match definition.Kind with
                        | MirCallable contract -> executions.Add contract.Execution
                        | _ -> ())
                | _ -> ()

            executions |> Seq.toList

        let executions =
            functions
            |> List.map (fun function' ->
                { FunctionId = function'.FunctionId
                  Ceiling = Inferred
                  Calls = calls function'
                  Intrinsic =
                    if function'.CompilerPrimitive = Some DriveExecution then
                        Direct
                    else
                        callableInvocations function'
                        |> List.fold
                            Execution.join
                            (function'.CompilerPrimitive
                             |> Option.map CompilerPrimitive.execution
                             |> Option.defaultValue Direct) })
            |> Execution.infer external
            |> List.map (fun (functionId, execution, _) -> functionId, execution)
            |> Map.ofList

        functions
        |> List.map (fun (function': MirFunction) ->
            let function' =
                { function' with
                    Execution = Map.find function'.FunctionId executions }

            let unresolvedTarget =
                calls function'
                |> List.exists (fun target ->
                    Map.tryFind target executions
                    |> Option.orElseWith (fun () ->
                        match external.TryGetValue target with
                        | true, execution -> Some execution
                        | _ -> None)
                    |> Option.exists ((=) Selectable))

            if unresolvedTarget || (callableInvocations function' |> List.contains Selectable) then
                Error $"MIR051 unresolved Selectable execution in function #{FunctionId.value function'.FunctionId}"
            else
                match function'.Execution with
                | Direct ->
                    Ok
                        { function' with
                            Frame = None
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions = block.Instructions |> List.map (rewriteInstruction stripAwait)
                                        Terminator = block.Terminator |> Option.map (rewriteTerminator stripAwait) }) }
                | Selectable ->
                    Error
                        $"MIR051 unresolved Selectable execution in function #{FunctionId.value function'.FunctionId}"
                | Suspending ->
                    let frame = plan function'

                    let localTypes =
                        Seq.append
                            (function'.Parameters
                             |> Seq.map (fun parameter -> parameter.LocalId, parameter.Type))
                            (function'.Blocks
                             |> Seq.collect _.Instructions
                             |> Seq.choose (function
                                 | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                                 | _ -> None))
                        |> Map.ofSeq

                    match
                        frame.AwaitPoints
                        |> List.tryPick (fun point ->
                            (point.LiveLocals @ point.PendingLiveLocals)
                            |> List.distinct
                            |> List.tryFind (fun local ->
                                Map.tryFind local localTypes |> Option.exists (unsafeCrossing Set.empty))
                            |> Option.map (fun local -> point, local))
                    with
                    | Some(point, local) ->
                        Error
                            $"MIR052 local #{LocalId.value local} has a NoSuspend value across await point {point.Point}"
                    | None -> Ok { function' with Frame = Some frame })
        |> List.fold
            (fun state next ->
                state
                |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map (List.rev >> fun functions -> types, functions)

    let primitive (functions: MirFunction list) =
        functions
        |> List.map (fun (function': MirFunction) ->
            let frame =
                match function'.Execution with
                | Direct -> None
                | Suspending -> Some(plan function')
                | Selectable -> function'.Frame

            let points =
                frame
                |> Option.map _.AwaitPoints
                |> Option.defaultValue []
                |> List.map (fun point -> (point.BlockId, point.InstructionIndex), point)
                |> Map.ofList

            match frame with
            | Some planned when not (cancellationSnapshotsComplete function' planned) ->
                Error $"MIR053 function #{FunctionId.value function'.FunctionId} lacks exact cancellation snapshots"
            | Some planned when not (cancellationPlansValid function' planned) ->
                Error $"MIR054 function #{FunctionId.value function'.FunctionId} has an invalid cancellation plan"
            | _ ->
                Ok
                    { function' with
                        Frame = frame
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                let instructions = ResizeArray<MirInstruction>()

                                block.Instructions
                                |> List.iteri (fun index instruction ->
                                    Map.tryFind (block.Id, index) points
                                    |> Option.iter (fun point ->
                                        instructions.Add(
                                            MirSuspendPoint(
                                                point.Point,
                                                point.InvokeBlockId,
                                                point.LiveLocals,
                                                point.PendingLiveLocals,
                                                point.Cancellation,
                                                point.InvokeCancellation
                                            )
                                        ))

                                    match instruction with
                                    | MirCancellationSnapshot _ -> ()
                                    | _ -> instructions.Add(rewriteInstruction stripAwait instruction))

                                Map.tryFind (block.Id, block.Instructions.Length) points
                                |> Option.iter (fun point ->
                                    instructions.Add(
                                        MirSuspendPoint(
                                            point.Point,
                                            point.InvokeBlockId,
                                            point.LiveLocals,
                                            point.PendingLiveLocals,
                                            point.Cancellation,
                                            point.InvokeCancellation
                                        )
                                    ))

                                { block with
                                    Instructions = instructions |> Seq.toList
                                    Terminator = block.Terminator |> Option.map (rewriteTerminator stripAwait) }) })
        |> List.fold
            (fun state next ->
                state
                |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map List.rev
