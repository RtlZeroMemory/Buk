// What this file is:
// MirAsync owns execution specialization and semantic MIR suspension plans.
// What it does:
// Finds live frame values and closure stores, validates cancellation facts and emits suspend markers.
// Why and how:
// Per-function CFG flows retain borrowed closure dependencies across suspension;
// closed producer observations refine Selectable execution before frame planning.
// Observations walk original value occurrences in postorder; only transformations
// rebuild trees. Explicit stacks retain child order and handle deep operands.
// Frame/cancellation facts are checked again at phase boundaries, not treated as
// physical backend layout or a general async-runtime implementation.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal MirAsync =
    let private rebuildValue (value: MirValue) children =
        let one () = List.exactlyOne children

        let kind =
            match value.Kind with
            | MirTransfer(retires, cleanup, _) -> MirTransfer(retires, cleanup, one ())
            | MirPass(index, mode, retires, cleanup, _) -> MirPass(index, mode, retires, cleanup, one ())
            | MirCall(target, _) -> MirCall(target, children)
            | MirCallableCall _ -> MirCallableCall(children.Head, children.Tail)
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                MirClosedThunk(target, List.zip (captures |> List.map fst) children, resultType, failureType, cleanup)
            | MirInterfaceCall(subject, interfaceId, target, _, interfaceArguments) ->
                MirInterfaceCall(subject, interfaceId, target, children, interfaceArguments)
            | MirOpaquePack(typeId, _) -> MirOpaquePack(typeId, one ())
            | MirErasedPack(typeId, interfaceId, _) -> MirErasedPack(typeId, interfaceId, one ())
            | MirUnary(operation, _) -> MirUnary(operation, one ())
            | MirBinary(_, operation, _) -> MirBinary(children[0], operation, children[1])
            | MirAtomicOperation(operation, plan, _) -> MirAtomicOperation(operation, plan, children)
            | MirFloatOperation(operation, _) -> MirFloatOperation(operation, children)
            | MirIntegerNamed(operation, _) -> MirIntegerNamed(operation, children)
            | MirProduct(typeId, fields) -> MirProduct(typeId, List.zip (fields |> List.map fst) children)
            | MirFixedArrayValue _ -> MirFixedArrayValue children
            | MirFixedArrayRepeat(_, length) -> MirFixedArrayRepeat(one (), length)
            | MirField(_, field) -> MirField(one (), field)
            | MirSumCase(typeId, caseId, _) -> MirSumCase(typeId, caseId, children)
            | MirCaseTest(_, caseId) -> MirCaseTest(one (), caseId)
            | MirCasePayload(_, caseId, fieldId, consuming) -> MirCasePayload(one (), caseId, fieldId, consuming)
            | MirAwait _ -> MirAwait(one ())
            | other -> other

        { value with Kind = kind }

    // Explicit enter/exit stacks rebuild children before their parent. Reversing
    // both scheduling and popped children preserves MirValue.children field order
    // without recursive descent through deeply nested value trees.
    let private mapValue transform (value: MirValue) =
        let pending = Stack<bool * MirValue>()
        let mapped = Stack<MirValue>()
        pending.Push(false, value)

        while pending.Count > 0 do
            let exiting, current = pending.Pop()

            if exiting then
                let count = MirValue.children current |> List.length
                let children = [ for _ in 1..count -> mapped.Pop() ] |> List.rev
                mapped.Push(transform (rebuildValue current children))
            else
                pending.Push(true, current)

                MirValue.children current
                |> List.rev
                |> List.iter (fun child -> pending.Push(false, child))

        mapped.Pop()

    // Observation callbacks used to rebuild every node despite returning it
    // unchanged. Visit the original occurrences in the same children-first order;
    // sharing is deliberately not deduplicated because each occurrence can charge
    // specialization work or contribute a distinct cleanup/call observation.
    let private iterValue observe (value: MirValue) =
        let pending = Stack<struct (bool * MirValue)>()
        pending.Push(struct (false, value))

        while pending.Count > 0 do
            let struct (exiting, current) = pending.Pop()

            if exiting then
                observe current
            else
                pending.Push(struct (true, current))

                MirValue.children current
                |> List.rev
                |> List.iter (fun child -> pending.Push(struct (false, child)))

    let private uses (value: MirValue) =
        let pending = Stack<MirValue>()
        let locals = HashSet<LocalId>()
        pending.Push value

        while pending.Count > 0 do
            let current = pending.Pop()

            match current.Kind with
            | MirLoadLocal local -> locals.Add local |> ignore
            | _ -> MirValue.children current |> List.iter pending.Push

        locals |> Set.ofSeq

    let private containsAwait (value: MirValue) =
        let pending = Stack<MirValue>()
        let mutable found = false
        pending.Push value

        while pending.Count > 0 && not found do
            let current = pending.Pop()

            match current.Kind with
            | MirAwait _ -> found <- true
            | _ -> MirValue.children current |> List.iter pending.Push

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

        iterValue
            (fun nested ->
                match nested.Kind with
                | MirAwait { Kind = MirInvokeSuccess block } -> found <- Some block
                | _ -> ())
            value

        found

    let private callTargets (value: MirValue) =
        let targets = ResizeArray<FunctionId>()

        iterValue
            (fun nested ->
                match nested.Kind with
                | MirCall(target, _)
                | MirInterfaceCall(_, _, target, _, _) -> targets.Add target
                | _ -> ())
            value

        targets |> Seq.toList

    // Capture closure cleanup records and point-ordered cancellation plans for
    // the authority comparison. This inventory is an observation of supplied MIR,
    // not an independent proof that the cleanup records are valid.
    let cleanupAuthority (functions: MirFunction list) =
        functions
        |> List.map (fun function' ->
            let closures = ResizeArray<MirClosureCleanupPlan>()

            let collect value =
                iterValue
                    (fun nested ->
                        match nested.Kind with
                        | MirClosedThunk(_, _, _, _, cleanup) -> closures.Add cleanup
                        | _ -> ())
                    value

            for block in function'.Blocks do
                block.Instructions |> List.collect MirInstruction.values |> List.iter collect

                block.Terminator
                |> Option.map MirTerminator.values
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

    let private instructionUses instruction =
        match instruction with
        | MirStorageReclaim place -> Set.singleton place.Root
        | _ ->
            MirInstruction.values instruction
            |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

    let private instructionDefs =
        function
        | MirDeclareLocal(local, _, _)
        | MirSnapshotLocal(local, _)
        | (MirInitializeLocal(local, _) | MirStoreLocal(local, _)) -> Set.singleton local
        | _ -> Set.empty

    // Each program point tracks possible borrowed-local dependencies and reaching
    // closure-store sites by carrier local. Taking an existing closure forwards
    // its inherited dependencies; it does not require the moved carrier itself
    // to remain live after transfer.
    type private ClosureFlow = Map<LocalId, Set<LocalId>> * Map<LocalId, Set<BlockId * int>>

    let private maxClosureDependencyNodes = 16384
    let private maxClosureDependencyEdges = 65536
    let private maxClosurePlanningDequeues = 1048576

    let private closurePlanningBudgetError =
        "MIR065 closure planning exceeded its bounded graph budget"

    let private movedLocal (value: MirValue) =
        let mutable current = value
        let mutable result = None
        let mutable searching = true

        while searching do
            match current.Kind with
            | MirTransfer(true, _, nested)
            | MirPass(_, Take, true, _, nested) -> current <- nested
            | MirLoadLocal local ->
                result <- Some local
                searching <- false
            | _ -> searching <- false

        result

    let private closureCaptureDependencies (captures: (FieldId * MirValue) list) =
        captures
        |> List.fold
            (fun (borrowed, taken) (_, capture) ->
                match capture.Kind with
                | MirPass(_, Take, _, _, passed) -> borrowed, Set.union taken (uses passed)
                | MirPass(_, (Look | Change), _, _, passed) -> Set.union borrowed (uses passed), taken
                | _ -> borrowed, taken)
            (Set.empty, Set.empty)

    let private transferClosureFlow blockId index ((dependencies, stores): ClosureFlow) instruction =
        let replace local values map =
            if Set.isEmpty values then
                Map.remove local map
            else
                Map.add local values map

        match instruction with
        | MirSnapshotLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) })
        | (MirInitializeLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) }) | MirStoreLocal(local,
                                                                                                      { Kind = MirClosedThunk(_,
                                                                                                                              captures,
                                                                                                                              _,
                                                                                                                              _,
                                                                                                                              _) })) ->
            let borrowed, taken = closureCaptureDependencies captures

            let capturedDependencies =
                taken
                |> Set.fold
                    (fun state capture ->
                        if Map.containsKey capture stores then
                            Set.union state (Map.tryFind capture dependencies |> Option.defaultValue Set.empty)
                        else
                            Set.add capture state)
                    borrowed

            let capturedStores =
                Set.union borrowed taken
                |> Set.fold
                    (fun state capture -> Set.union state (Map.tryFind capture stores |> Option.defaultValue Set.empty))
                    (Set.singleton (blockId, index))

            replace local capturedDependencies dependencies, Map.add local capturedStores stores
        | MirSnapshotLocal(target, value)
        | (MirInitializeLocal(target, value) | MirStoreLocal(target, value)) ->
            match
                movedLocal value
                |> Option.bind (fun source -> Map.tryFind source stores |> Option.map (fun sites -> source, sites))
            with
            | Some(source, sites) ->
                let inherited = Map.tryFind source dependencies |> Option.defaultValue Set.empty
                replace target inherited dependencies, Map.add target sites stores
            | None -> Map.remove target dependencies, Map.remove target stores
        | MirDeclareLocal(local, _, _) -> Map.remove local dependencies, Map.remove local stores
        | _ -> dependencies, stores

    // Forward may-flow unions predecessor dependencies/store sites, then applies
    // ordered overwrite/transfer effects. Changed blocks alone requeue successors.
    // Block/edge, retained-fact and cumulative work limits reject incomplete flows;
    // only a settled flow is expanded into per-instruction snapshots.
    let private closureFlows (function': MirFunction) =
        let mergeMap (left: Map<LocalId, Set<'a>>) (right: Map<LocalId, Set<'a>>) =
            right
            |> Map.fold
                (fun state local values ->
                    Map.add local (Set.union values (Map.tryFind local state |> Option.defaultValue Set.empty)) state)
                left

        let merge (leftDependencies, leftStores) (rightDependencies, rightStores) =
            mergeMap leftDependencies rightDependencies, mergeMap leftStores rightStores

        let predecessors =
            function'.Blocks
            |> List.collect (fun block ->
                block.Terminator
                |> Option.map MirTerminator.successors
                |> Option.defaultValue []
                |> List.map (fun target -> target, block.Id))
            |> List.groupBy fst
            |> List.map (fun (target, entries) -> target, entries |> List.map snd)
            |> Map.ofList

        let blockCount = function'.Blocks.Length

        let edgeCount =
            function'.Blocks
            |> List.sumBy (fun block ->
                block.Terminator
                |> Option.map MirTerminator.successors
                |> Option.defaultValue []
                |> List.length)

        if blockCount > maxClosureDependencyNodes || edgeCount > maxClosureDependencyEdges then
            Error closurePlanningBudgetError
        else
            let successorsByBlock =
                function'.Blocks
                |> List.map (fun block ->
                    block.Id,
                    block.Terminator
                    |> Option.map MirTerminator.successors
                    |> Option.defaultValue [])
                |> Map.ofList

            let inputs = Dictionary<BlockId, ClosureFlow>()
            let outputs = Dictionary<BlockId, ClosureFlow>()
            let empty: ClosureFlow = Map.empty, Map.empty

            for block in function'.Blocks do
                inputs[block.Id] <- empty
                outputs[block.Id] <- empty

            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let pending = Queue<BlockId>()
            let queued = HashSet<BlockId>()

            let enqueue block =
                if queued.Add block then
                    pending.Enqueue block

            function'.Blocks
            |> List.sortBy (fun block -> BlockId.value block.Id)
            |> List.iter (_.Id >> enqueue)

            let mutable dequeues = 0
            let mutable boundedFlows = true
            let mutable factWork = 0L

            let flowWithinBudget (dependencies, stores) =
                let locals =
                    Set.union (dependencies |> Map.keys |> Set.ofSeq) (stores |> Map.keys |> Set.ofSeq)

                let facts =
                    (dependencies |> Map.toSeq |> Seq.sumBy (snd >> Set.count))
                    + (stores |> Map.toSeq |> Seq.sumBy (snd >> Set.count))

                factWork <- factWork + int64 locals.Count + int64 facts

                locals.Count <= maxClosureDependencyNodes
                && facts <= maxClosureDependencyEdges
                && factWork <= int64 maxClosurePlanningDequeues

            while boundedFlows && pending.Count > 0 && dequeues < maxClosurePlanningDequeues do
                let blockId = pending.Dequeue()
                queued.Remove blockId |> ignore
                dequeues <- dequeues + 1
                let block = blocks[blockId]

                let input =
                    Map.tryFind block.Id predecessors
                    |> Option.defaultValue []
                    |> function
                        | [] -> empty
                        | [ predecessor ] -> outputs[predecessor]
                        | predecessors ->
                            predecessors
                            |> List.fold (fun state predecessor -> merge state outputs[predecessor]) empty

                let output =
                    block.Instructions
                    |> List.indexed
                    |> List.fold
                        (fun state (index, instruction) -> transferClosureFlow block.Id index state instruction)
                        input

                if input <> inputs[block.Id] || output <> outputs[block.Id] then
                    boundedFlows <- flowWithinBudget input && flowWithinBudget output
                    inputs[block.Id] <- input
                    outputs[block.Id] <- output

                    Map.tryFind block.Id successorsByBlock
                    |> Option.defaultValue []
                    |> List.iter enqueue

            if not boundedFlows || pending.Count > 0 then
                Error closurePlanningBudgetError
            else
                let flows = Dictionary<BlockId * int, ClosureFlow>()

                for block in function'.Blocks do
                    let mutable state = inputs[block.Id]

                    for index, instruction in block.Instructions |> List.indexed do
                        flows[(block.Id, index)] <- state
                        state <- transferClosureFlow block.Id index state instruction

                    flows[(block.Id, block.Instructions.Length)] <- state

                Ok flows

    let closeClosureDependencies (dependencies: Map<LocalId, Set<LocalId>>) (locals: Set<LocalId>) =
        let visited = HashSet<LocalId>(locals)
        let pending = Queue<LocalId>(locals)
        let mutable edges = 0
        let mutable bounded = visited.Count <= maxClosureDependencyNodes

        while bounded && pending.Count > 0 do
            let local = pending.Dequeue()

            match Map.tryFind local dependencies with
            | Some nested ->
                edges <- edges + nested.Count
                bounded <- edges <= maxClosureDependencyEdges

                if bounded then
                    for dependency in nested do
                        if visited.Add dependency then
                            bounded <- visited.Count <= maxClosureDependencyNodes

                            if bounded then
                                pending.Enqueue dependency
            | None -> ()

        if bounded then
            Ok(visited |> Set.ofSeq)
        else
            Error closurePlanningBudgetError

    let private expandClosureDependencies ((dependencies, _): ClosureFlow) locals =
        closeClosureDependencies dependencies locals

    let private reachingClosureStores ((_, stores): ClosureFlow) locals =
        locals
        |> Set.fold
            (fun state local ->
                Map.tryFind local stores
                |> Option.map (Set.union state)
                |> Option.defaultValue state)
            Set.empty

    let private cancellationLocals (plan: MirCancellationPlan) =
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

    let private valueGraphWithinBudget (function': MirFunction) =
        let pending = Stack<MirValue>()

        function'.Blocks
        |> List.collect (fun block ->
            [ yield! block.Instructions |> List.collect MirInstruction.values
              yield! block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [] ])
        |> List.iter pending.Push

        let mutable visits = 0

        while pending.Count > 0 && visits < maxClosurePlanningDequeues do
            let value = pending.Pop()
            visits <- visits + 1
            MirValue.children value |> List.iter pending.Push

        pending.Count = 0

    // Backward local liveness and forward closure flow solve different questions.
    // At each await, expand both resumed and pending locals through the matching
    // closure flow, then retain stores used by cancellation as well as ordinary
    // liveness. Budget failure is retained and prevents publishing a partial frame.
    let internal plan (function': MirFunction) =
        let mutable planningError =
            if valueGraphWithinBudget function' then
                None
            else
                Some closurePlanningBudgetError

        let expand flow locals =
            match expandClosureDependencies flow locals with
            | Ok expanded -> expanded
            | Error problem ->
                planningError <- Some problem
                locals

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        // An invoke-result placeholder omits the invocation operands. Walk its
        // predecessor chain to retain those operands while completion is pending;
        // visited blocks and the planning limit stop repeated/cyclic expansion.
        let pendingUses values =
            let predecessors values =
                let predecessors = ResizeArray<BlockId>()

                values
                |> List.iter (fun value ->
                    iterValue
                        (fun nested ->
                            match nested.Kind with
                            | MirInvokeSuccess predecessor
                            | MirInvokeFailure predecessor -> predecessors.Add predecessor
                            | _ -> ())
                        value)

                predecessors |> Seq.distinct |> Seq.toList

            let mutable result =
                values |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

            let pending = Queue<BlockId>(predecessors values)
            let visited = HashSet<BlockId>()
            let mutable visits = 0

            while pending.Count > 0 && visits < maxClosurePlanningDequeues do
                let predecessor = pending.Dequeue()

                if visited.Add predecessor then
                    visits <- visits + 1

                    let predecessorValues =
                        blocks[predecessor].Terminator
                        |> Option.map MirTerminator.values
                        |> Option.defaultValue []

                    result <-
                        predecessorValues
                        |> List.fold (fun state value -> Set.union state (uses value)) result

                    predecessors predecessorValues |> List.iter pending.Enqueue

            if pending.Count > 0 then
                planningError <- Some closurePlanningBudgetError

            result

        let flows =
            match closureFlows function' with
            | Ok flows -> flows
            | Error problem ->
                planningError <- Some problem
                Dictionary<BlockId * int, ClosureFlow>()

        let liveIn = Dictionary<BlockId, Set<LocalId>>()
        let liveOut = Dictionary<BlockId, Set<LocalId>>()

        for block in function'.Blocks do
            liveIn[block.Id] <- Set.empty
            liveOut[block.Id] <- Set.empty

        let predecessors =
            function'.Blocks
            |> List.collect (fun block ->
                block.Terminator
                |> Option.map MirTerminator.successors
                |> Option.defaultValue []
                |> List.map (fun target -> target, block.Id))
            |> List.groupBy fst
            |> List.map (fun (target, entries) -> target, entries |> List.map snd)
            |> Map.ofList

        let pendingLiveness = Queue<BlockId>()
        let queuedLiveness = HashSet<BlockId>()

        let enqueueLiveness block =
            if queuedLiveness.Add block then
                pendingLiveness.Enqueue block

        function'.Blocks
        |> List.sortByDescending (fun block -> BlockId.value block.Id)
        |> List.iter (_.Id >> enqueueLiveness)

        let mutable livenessDequeues = 0
        let mutable livenessWork = 0L

        while pendingLiveness.Count > 0
              && livenessDequeues < maxClosurePlanningDequeues
              && livenessWork <= int64 maxClosurePlanningDequeues do
            let blockId = pendingLiveness.Dequeue()
            queuedLiveness.Remove blockId |> ignore
            livenessDequeues <- livenessDequeues + 1
            let block = blocks[blockId]

            let output =
                block.Terminator
                |> Option.map MirTerminator.successors
                |> Option.defaultValue []
                |> function
                    | [] -> Set.empty
                    | [ target ] -> liveIn[target]
                    | targets ->
                        targets
                        |> List.fold (fun state target -> Set.union state liveIn[target]) Set.empty

            let terminalUses =
                block.Terminator
                |> Option.map MirTerminator.values
                |> Option.defaultValue []
                |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

            let mutable input =
                if terminalUses.IsEmpty then
                    output
                else
                    Set.union terminalUses output

            for instruction in List.rev block.Instructions do
                let instructionUses = instructionUses instruction
                let instructionDefs = instructionDefs instruction

                livenessWork <-
                    livenessWork
                    + int64 input.Count
                    + int64 instructionUses.Count
                    + int64 instructionDefs.Count

                if livenessWork <= int64 maxClosurePlanningDequeues then
                    input <- Set.union instructionUses (Set.difference input instructionDefs)

            livenessWork <- livenessWork + int64 output.Count + int64 terminalUses.Count + int64 input.Count

            if output <> liveOut[block.Id] || input <> liveIn[block.Id] then
                liveOut[block.Id] <- output
                liveIn[block.Id] <- input

                Map.tryFind block.Id predecessors
                |> Option.defaultValue []
                |> List.iter enqueueLiveness

        if pendingLiveness.Count > 0 || livenessWork > int64 maxClosurePlanningDequeues then
            planningError <- Some closurePlanningBudgetError

        let points = ResizeArray<MirAwaitPoint>()
        let mutable point = 0

        let emptyCancellation =
            { Origins = []
              Actions = []
              ReclaimOrigins = []
              Reclaims = [] }

        // Lowering places snapshots immediately before their corresponding await
        // or invoke boundary. Planning reads those positions; completeness and
        // origin/action checks below decide whether the snapshot is admissible.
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

        let pendingDetails invoke fallback currentFlow =
            match invoke with
            | Some block ->
                let terminatorUses =
                    blocks[block].Terminator
                    |> Option.map MirTerminator.values
                    |> Option.defaultValue []
                    |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

                let flow = flows[(block, blocks[block].Instructions.Length)]

                Set.union fallback (Set.union terminatorUses liveOut[block]) |> expand flow, flow
            | None -> fallback, currentFlow

        let frameClosureStores currentFlow currentLocals cancellation pendingFlow pendingLocals invokeCancellation =
            let currentRetained =
                Set.union currentLocals (cancellationLocals cancellation |> Set.ofList)

            let pendingRetained =
                Set.union
                    pendingLocals
                    (invokeCancellation
                     |> Option.map cancellationLocals
                     |> Option.defaultValue []
                     |> Set.ofList)

            Set.union
                (reachingClosureStores currentFlow currentRetained)
                (reachingClosureStores pendingFlow pendingRetained)
            |> Set.toList
            |> List.sortBy (fun (block, index) -> BlockId.value block, index)

        for block in
            (if planningError.IsNone then
                 function'.Blocks |> List.sortBy (fun block -> BlockId.value block.Id)
             else
                 []) do
            let terminalUses =
                block.Terminator
                |> Option.map MirTerminator.values
                |> Option.defaultValue []
                |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

            let mutable live = Set.union terminalUses liveOut[block.Id]

            if
                block.Terminator
                |> Option.exists (MirTerminator.values >> List.exists containsAwait)
            then
                let siteUses =
                    block.Terminator
                    |> Option.map MirTerminator.values
                    |> Option.defaultValue []
                    |> pendingUses

                let invoke =
                    block.Terminator
                    |> Option.bind (MirTerminator.values >> List.tryPick invokeBlock)

                let flow = flows[(block.Id, block.Instructions.Length)]
                let liveLocals = Set.union live siteUses |> expand flow
                let pendingLocals, pendingFlow = pendingDetails invoke liveLocals flow

                let cancellation =
                    awaitCancellation block block.Instructions.Length invoke
                    |> Option.defaultValue emptyCancellation

                let invokeCancellation = invokeCancellation invoke

                points.Add
                    { Point = point
                      BlockId = block.Id
                      InstructionIndex = block.Instructions.Length
                      InvokeBlockId = invoke
                      LiveLocals = liveLocals |> Set.toList
                      PendingLiveLocals = pendingLocals |> Set.toList
                      FrameClosureStores =
                        frameClosureStores flow liveLocals cancellation pendingFlow pendingLocals invokeCancellation
                      Cancellation = cancellation
                      InvokeCancellation = invokeCancellation }

                point <- point + 1

            for index in [ block.Instructions.Length - 1 .. -1 .. 0 ] do
                let instruction = block.Instructions[index]

                if MirInstruction.values instruction |> List.exists containsAwait then
                    let invoke = MirInstruction.values instruction |> List.tryPick invokeBlock

                    let siteUses = MirInstruction.values instruction |> pendingUses

                    let flow = flows[(block.Id, index)]

                    let liveLocals =
                        Set.union siteUses (Set.difference live (instructionDefs instruction))
                        |> expand flow

                    let pendingLocals, pendingFlow = pendingDetails invoke liveLocals flow

                    let cancellation =
                        awaitCancellation block index invoke |> Option.defaultValue emptyCancellation

                    let invokeCancellation = invokeCancellation invoke

                    points.Add
                        { Point = point
                          BlockId = block.Id
                          InstructionIndex = index
                          InvokeBlockId = invoke
                          LiveLocals = liveLocals |> Set.toList
                          PendingLiveLocals = pendingLocals |> Set.toList
                          FrameClosureStores =
                            frameClosureStores flow liveLocals cancellation pendingFlow pendingLocals invokeCancellation
                          Cancellation = cancellation
                          InvokeCancellation = invokeCancellation }

                    point <- point + 1

                live <- Set.union (instructionUses instruction) (Set.difference live (instructionDefs instruction))

        match planningError with
        | Some problem -> Error problem
        | None ->
            Ok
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

    // Origins must reproduce the ordered cleanup actions and reclaims exactly.
    // Known local/root types and disjoint retirement/reclaim sets prevent one
    // cancellation plan from consuming or reclaiming an owner twice.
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

            let semanticReclaims =
                plan.Actions
                |> List.choose (function
                    | MirStaticCleanup(local, typeId, _)
                    | MirIntrinsicCleanup(local, typeId, _) -> Some(localPlace local typeId)
                    | MirStaticPlaceCleanup(place, _)
                    | MirIntrinsicPlaceCleanup(place, _) -> Some place
                    | _ -> None)
                |> Set.ofList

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
            // A semantic cleanup and its storage reclaim intentionally share the
            // owner: element discharge clears the live payload before backing is
            // released. Other action/reclaim overlap remains forbidden.
            && (Set.intersect (Set.difference (Set.ofList retired) semanticReclaims) (Set.ofList reclaims)
                |> Set.isEmpty)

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
        let frameClosureStores =
            function'.Frame
            |> Option.map _.AwaitPoints
            |> Option.defaultValue []
            |> List.collect _.FrameClosureStores
            |> Set.ofList

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let successorsByBlock =
            function'.Blocks
            |> List.map (fun block ->
                block.Id,
                (block.Terminator
                 |> Option.map MirTerminator.successors
                 |> Option.defaultValue []))
            |> Map.ofList

        let retiredLocals value =
            let mutable retired = Set.empty

            iterValue
                (fun nested ->
                    match nested.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal local })
                    | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> retired <- Set.add local retired
                    | _ -> ())
                value

            retired

        let mutable generationVisits = 0

        // A frame slot cannot hold overlapping generations of the same closure
        // store. Follow each generation's aliases through transfers and retirement;
        // reaching the store again with a surviving alias rejects reuse. The
        // visit counter is shared across stores in this placement check.
        let generationRetiredBeforeReentry ((storeBlock, storeIndex) as store) =
            match blocks[storeBlock].Instructions[storeIndex] with
            | MirSnapshotLocal(target, { Kind = MirClosedThunk(_, _, _, _, cleanup) })
            | (MirInitializeLocal(target, { Kind = MirClosedThunk(_, _, _, _, cleanup) }) | MirStoreLocal(target,
                                                                                                          { Kind = MirClosedThunk(_,
                                                                                                                                  _,
                                                                                                                                  _,
                                                                                                                                  _,
                                                                                                                                  cleanup) })) ->
                let obligated = not cleanup.Actions.IsEmpty || not cleanup.Reclaims.IsEmpty
                let pending = Stack<BlockId * int * Set<LocalId>>()
                let visited = HashSet<BlockId * int * Set<LocalId>>()
                let mutable valid = generationVisits < maxClosurePlanningDequeues
                pending.Push(storeBlock, storeIndex + 1, Set.singleton target)

                while valid && pending.Count > 0 do
                    let blockId, index, aliases = pending.Pop()

                    if Set.isEmpty aliases then
                        ()
                    elif (blockId, index) = store then
                        valid <- false
                    elif visited.Add(blockId, index, aliases) then
                        generationVisits <- generationVisits + 1
                        valid <- generationVisits <= maxClosurePlanningDequeues
                        let block = blocks[blockId]

                        if index < block.Instructions.Length then
                            match block.Instructions[index] with
                            | MirRetireLocal(local, _) -> pending.Push(blockId, index + 1, Set.remove local aliases)
                            | MirSnapshotLocal(local, value)
                            | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                match movedLocal value with
                                | Some source when Set.contains source aliases ->
                                    pending.Push(
                                        blockId,
                                        index + 1,
                                        aliases |> Set.remove source |> Set.remove local |> Set.add local
                                    )
                                | _ when obligated && Set.contains local aliases -> valid <- false
                                | _ ->
                                    pending.Push(
                                        blockId,
                                        index + 1,
                                        Set.difference aliases (retiredLocals value) |> Set.remove local
                                    )
                            | MirStoreField(_, _, value) when
                                not (Set.intersect aliases (retiredLocals value) |> Set.isEmpty)
                                ->
                                valid <- false
                            | instruction ->
                                let retired =
                                    MirInstruction.values instruction
                                    |> List.fold (fun state value -> Set.union state (retiredLocals value)) Set.empty

                                pending.Push(blockId, index + 1, Set.difference aliases retired)
                        else
                            let retired =
                                block.Terminator
                                |> Option.map MirTerminator.values
                                |> Option.defaultValue []
                                |> List.fold (fun state value -> Set.union state (retiredLocals value)) Set.empty

                            let remaining = Set.difference aliases retired

                            Map.tryFind blockId successorsByBlock
                            |> Option.defaultValue []
                            |> List.iter (fun successor -> pending.Push(successor, 0, remaining))

                valid
            | _ -> false

        let repeatableStoresRejected =
            frameClosureStores |> Set.forall generationRetiredBeforeReentry

        let retainedLayoutsValid =
            function'.Blocks
            |> List.collect (fun block ->
                block.Instructions
                |> List.indexed
                |> List.map (fun (index, instruction) -> block.Id, index, instruction))
            |> List.forall (fun (block, index, instruction) ->
                match instruction with
                | MirSnapshotLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) })
                | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) | MirStoreLocal(_,
                                                                                                          { Kind = MirClosedThunk(_,
                                                                                                                                  captures,
                                                                                                                                  _,
                                                                                                                                  _,
                                                                                                                                  _) })) when
                    Set.contains (block, index) frameClosureStores
                    ->
                    captures
                    |> List.forall (fun (_, capture) ->
                        match capture.Kind with
                        | MirPass _ -> true
                        | _ -> false)
                | _ -> true)

        let containsRetainedCapturedClosure (value: MirValue) =
            let pending = Stack<MirValue>()
            let mutable found = false
            let mutable work = 0
            pending.Push value

            while pending.Count > 0 && not found do
                work <- work + 1

                if work > 1048576 then
                    found <- true
                else
                    let current = pending.Pop()

                    match current.Kind with
                    | MirClosedThunk(_, captures, _, _, _) -> found <- not captures.IsEmpty
                    // Direct calls complete before the current resume activation returns. Scoped
                    // callable checking prevents their arguments from escaping that call.
                    | MirCall _
                    | MirCallableCall _ -> ()
                    // Scoped spawn joins before its enclosing scope leaves this activation, so
                    // the closure environment remains live for the complete child lifetime.
                    | MirBinary(_, MirScopeSpawn _, _) -> ()
                    | _ -> MirValue.children current |> List.iter pending.Push

            found

        repeatableStoresRejected
        && retainedLayoutsValid
        && function'.Blocks
           |> List.forall (fun block ->
               let instructionsValid =
                   block.Instructions
                   |> List.forall (function
                       | MirSnapshotLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) })
                       | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) | MirStoreLocal(_,
                                                                                                                 { Kind = MirClosedThunk(_,
                                                                                                                                         captures,
                                                                                                                                         _,
                                                                                                                                         _,
                                                                                                                                         _) })) when
                           not captures.IsEmpty
                           ->
                           captures |> List.forall (snd >> containsRetainedCapturedClosure >> not)
                       | instruction ->
                           MirInstruction.values instruction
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
                       |> Option.map MirTerminator.values
                       |> Option.defaultValue []
                       |> List.forall (containsRetainedCapturedClosure >> not)))

    let private emittedFrameClosureStoresValid (function': MirFunction) (frame: MirFramePlan) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let flows = closureFlows function' |> Result.toOption

        let stores flow locals cancellation =
            Set.union (Set.ofList locals) (cancellationLocals cancellation |> Set.ofList)
            |> reachingClosureStores flow

        let emptyCancellation =
            { Origins = []
              Actions = []
              ReclaimOrigins = []
              Reclaims = [] }

        let expected =
            flows
            |> Option.map (fun flows ->
                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.indexed
                    |> List.choose (fun (index, instruction) ->
                        match instruction with
                        | MirSuspendPoint(point, invoke, locals, pending, cancellation, invokeCancellation) ->
                            let currentFlow = flows[(block.Id, index)]

                            let pendingFlow =
                                invoke
                                |> Option.map (fun invokeBlock ->
                                    flows[(invokeBlock, blocks[invokeBlock].Instructions.Length)])
                                |> Option.defaultValue currentFlow

                            let sites =
                                Set.union
                                    (stores currentFlow locals cancellation)
                                    (stores
                                        pendingFlow
                                        pending
                                        (invokeCancellation |> Option.defaultValue emptyCancellation))
                                |> Set.toList
                                |> List.sortBy (fun (storeBlock, storeIndex) -> BlockId.value storeBlock, storeIndex)

                            Some(point, sites)
                        | _ -> None))
                |> List.sortBy fst)
            |> Option.defaultValue []

        let planned =
            frame.AwaitPoints
            |> List.map (fun point -> point.Point, point.FrameClosureStores)
            |> List.sortBy fst

        let sitesAreClosureStores =
            planned
            |> List.collect snd
            |> List.forall (fun (block, index) ->
                blocks
                |> Map.tryFind block
                |> Option.bind (fun owner -> owner.Instructions |> List.tryItem index)
                |> Option.exists (function
                    | MirSnapshotLocal(_, { Kind = MirClosedThunk _ })
                    | (MirInitializeLocal(_, { Kind = MirClosedThunk _ }) | MirStoreLocal(_,
                                                                                          { Kind = MirClosedThunk _ })) ->
                        true
                    | _ -> false))

        flows.IsSome && planned = expected && sitesAreClosureStores

    // Before specialization frames are absent. Specialized frames can be checked
    // by replanning source-shaped awaits; after primitive lowering the emitted
    // markers, cancellation records and closure-store evidence must match instead.
    let frameValid phase executions (function': MirFunction) =
        let invokeTargets =
            function'.Blocks
            |> List.choose (fun block ->
                block.Terminator
                |> Option.bind (fun terminator ->
                    match MirTerminator.successors terminator with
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
        | Specialized, Suspending, Some frame -> plan function' = Ok frame && validInvokeLinks frame.AwaitPoints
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
            && emittedFrameClosureStoresValid function' frame
            && closurePlacementValid executions function'
        | _ -> false

    let private rewriteInstruction value =
        function
        | MirSnapshotLocal(local, stored) -> MirSnapshotLocal(local, value stored)
        | MirInitializeLocal(local, stored) -> MirInitializeLocal(local, value stored)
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
        | MirBoxCreate(payload, box, values, first, second, initialization) ->
            MirBoxCreate(payload, box, List.map value values, first, second, initialization)
        | MirSystemBoxAllocate(payload, box, values, first, second, initialization) ->
            MirSystemBoxAllocate(payload, box, List.map value values, first, second, initialization)
        | MirListReserve(left, right, first, second) -> MirListReserve(value left, value right, first, second)
        | MirSystemListReserve(left, right, first, second) ->
            MirSystemListReserve(value left, value right, first, second)
        | MirSmallListAdd(left, right, first, second) -> MirSmallListAdd(value left, value right, first, second)
        | MirSmallListSet(first, second, third, yes, no) ->
            MirSmallListSet(value first, value second, value third, yes, no)
        | MirCheckedBinary(left, operation, right, resultType, first, second) ->
            MirCheckedBinary(value left, operation, value right, resultType, first, second)
        | MirCheckedBinaryFailure(left,
                                  operation,
                                  right,
                                  resultType,
                                  failureType,
                                  outOfBounds,
                                  duplicate,
                                  first,
                                  second,
                                  bounds,
                                  distinct) ->
            let bounds = bounds |> Option.map value
            let distinct = distinct |> Option.map value

            MirCheckedBinaryFailure(
                value left,
                operation,
                value right,
                resultType,
                failureType,
                outOfBounds,
                duplicate,
                first,
                second,
                bounds,
                distinct
            )
        | MirCheckedRefCount(operation, operand, resultType, first, second) ->
            MirCheckedRefCount(operation, value operand, resultType, first, second)
        | MirTryResult(result, okCase, first, errorCase, second) ->
            MirTryResult(value result, okCase, first, errorCase, second)
        | MirBranch(condition, first, second) -> MirBranch(value condition, first, second)
        | other -> other

    let prepareSpecialization
        (types: MirTypeDefinition list)
        (fixedArrays: MirFixedArray list)
        (imports: MirImportedFunction list)
        (interfaces: MirInterface list)
        (dischargeProtocol: InterfaceId option)
        (selections: MirSpecializationSelection list)
        (boundaryFunctions: Set<FunctionId>)
        (functions: MirFunction list)
        =
        let declaredTypesById =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let exactRuntimeHostCarrier (function': MirFunction) =
            match function'.ConcurrencyPrimitive, function'.Parameters with
            | Some RuntimeHostEntry, [ _; carrier; _; _ ] when
                (function'.Parameters |> List.map _.Role) = [ Ordinary; Ordinary; UsingCapability; StorageDestination ]
                && (function'.Parameters |> List.map _.Mode) = [ Look; Take; Look; Look ]
                ->
                match Map.tryFind carrier.Type declaredTypesById with
                | Some { Kind = MirCallable contract } when
                    contract.Scoped && not contract.Escaping && contract.Invocation = Take
                    ->
                    Some carrier.Type
                | _ -> None
            | _ -> None

        let runtimeHostCallableTypes =
            functions |> List.choose exactRuntimeHostCarrier |> Set.ofList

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
                        if not (selectableCallableTypes.Contains parameter.Type) then
                            None
                        elif function'.ConcurrencyPrimitive = Some RuntimeHostEntry then
                            // RuntimeHost.Run's body is `func take ... suspends`, not a
                            // scoped carrier. Still observe the operand so Direct bodies
                            // refine that Selectable parameter instead of failing MIR051.
                            if index = 1 || runtimeHostCallableTypes.Contains parameter.Type then
                                Some(index, parameter.Type)
                            else
                                None
                        else
                            Some(index, parameter.Type))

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

        let suspensionConflicts = ResizeArray<SuspensionConflict * string>()
        let mutable specializationProblem: string option = None
        let mutable specializationWork = 0

        let chargeSpecialization amount =
            specializationWork <- specializationWork + amount

            if specializationWork > maxClosurePlanningDequeues then
                specializationProblem <- Some closurePlanningBudgetError

        // Refine a Selectable callable only when every observed carrier/value slot
        // is closed and agrees on one non-Selectable execution. Boundary ingress,
        // unknown producers and ordinary closure/address escapes keep slots open;
        // the exact runtime discharge forwarding case has its own counted evidence.
        let exactCallableExecutions =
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

            let authenticatedRuntimeDischargeUses = Dictionary<FunctionId, int>()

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
                        | MirSnapshotLocal(local, value)
                        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) -> Some(local, value)
                        | _ -> None)
                    |> List.groupBy fst
                    |> List.map (fun (local, values) -> local, (values |> List.map snd))
                    |> Map.ofList

                exactRuntimeHostCarrier function'
                |> Option.iter (fun bodyType ->
                    stores
                    |> Map.values
                    |> Seq.collect id
                    |> Seq.choose (fun value ->
                        match value.Kind with
                        | MirFunctionAddress target when
                            selections
                            |> List.exists (fun selection ->
                                Some selection.InterfaceId = dischargeProtocol
                                && selection.SubjectTypeId = function'.Parameters[2].Type
                                && selection.BoundFunctionId = target)
                            ->
                            Some target
                        | _ -> None)
                    |> Seq.filter (fun target ->
                        carrierSlots target
                        |> List.exists (fun (index, typeId) -> index = 0 && typeId = bodyType))
                    |> Seq.iter (fun dischargeTarget ->
                        match authenticatedRuntimeDischargeUses.TryGetValue dischargeTarget with
                        | true, count -> authenticatedRuntimeDischargeUses[dischargeTarget] <- count + 1
                        | false, _ -> authenticatedRuntimeDischargeUses[dischargeTarget] <- 1

                        addForwarding (parameterSlot dischargeTarget 0) (parameterSlot function'.FunctionId 1)))

                let observe targetSlot (root: MirValue) =
                    let pending = Stack<MirValue>()
                    let visitedLocals = HashSet<LocalId>()
                    pending.Push root

                    while pending.Count > 0 && specializationProblem.IsNone do
                        chargeSpecialization 1
                        let value = pending.Pop()

                        match value.Kind with
                        | MirClosedThunk(target, _, _, _, _)
                        | MirFunctionAddress target ->
                            match Map.tryFind target declaredExecutions with
                            | Some execution -> addObservation targetSlot execution
                            | None -> openProducers.Add targetSlot |> ignore
                        | MirTransfer(_, _, nested)
                        | MirPass(_, _, _, _, nested) -> pending.Push nested
                        | MirLoadLocal local when visitedLocals.Add local ->
                            match Map.tryFind local stores with
                            | Some values when not values.IsEmpty -> values |> List.iter pending.Push
                            | _ ->
                                match Map.tryFind local parameterSlotsByLocal with
                                | Some(sourceFunction, sourceIndex, sourceType) when
                                    selectableCallableTypes.Contains sourceType
                                    ->
                                    addForwarding targetSlot (parameterSlot sourceFunction sourceIndex)
                                | _ -> openProducers.Add targetSlot |> ignore
                        | MirLoadLocal _ -> ()
                        | _ -> openProducers.Add targetSlot |> ignore

                let passIndex (value: MirValue) =
                    let mutable current = value
                    let mutable result = None
                    let mutable searching = true

                    while searching do
                        match current.Kind with
                        | MirPass(index, _, _, _, _) ->
                            result <- Some index
                            searching <- false
                        | MirTransfer(_, _, nested) -> current <- nested
                        | _ -> searching <- false

                    result

                let inspectCall target arguments =
                    Map.tryFind target callableCarriers
                    |> Option.iter (
                        List.iter (fun (index, _) ->
                            arguments
                            |> List.tryFind (passIndex >> (=) (Some index))
                            |> Option.orElseWith (fun () -> List.tryItem index arguments)
                            |> Option.iter (observe (parameterSlot target index)))
                    )


                let inspect (value: MirValue) =
                    match value.Kind with
                    | MirCall(target, arguments) -> inspectCall target arguments
                    | _ -> ()

                let inspectOccurrence (value: MirValue) =
                    if selectableCallableTypes.Contains value.Type then
                        let slot = valueSlot function'.FunctionId value.Type

                        match valueOccurrences.TryGetValue value.Type with
                        | true, slots -> slots.Add slot |> ignore
                        | false, _ -> valueOccurrences[value.Type] <- HashSet [ slot ]

                        observe slot value

                for block in function'.Blocks do
                    (block.Instructions |> List.collect MirInstruction.values)
                    @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])
                    |> List.iter (fun value ->
                        iterValue inspect value
                        iterValue inspectOccurrence value)

                    match block.Terminator with
                    | Some(MirInvoke(target, arguments, _, _))
                    | Some(MirInvokeNoPanic(target, arguments, _))
                    | Some(MirInvokePanic(target, arguments, _, _))
                    | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> inspectCall target arguments
                    | _ -> ()

            let addressAndClosureUses = Dictionary<FunctionId, int>()

            for function' in functions do
                let countAddressOrClosureUse (value: MirValue) =
                    match value.Kind with
                    | MirClosedThunk(target, _, _, _, _)
                    | MirFunctionAddress target ->
                        match addressAndClosureUses.TryGetValue target with
                        | true, count -> addressAndClosureUses[target] <- count + 1
                        | false, _ -> addressAndClosureUses[target] <- 1
                    | _ -> ()

                for block in function'.Blocks do
                    (block.Instructions |> List.collect MirInstruction.values)
                    @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])
                    |> List.iter (iterValue countAddressOrClosureUse)

            for KeyValue(target, uses) in addressAndClosureUses do
                let authenticated =
                    match authenticatedRuntimeDischargeUses.TryGetValue target with
                    | true, count -> count = uses
                    | false, _ -> false

                if not authenticated then
                    carrierSlots target
                    |> List.iter (fun (index, _) -> openProducers.Add(parameterSlot target index) |> ignore)

            let runtimeHostBodyTypes =
                functions
                |> List.choose (fun function' ->
                    match function'.ConcurrencyPrimitive, function'.Parameters with
                    | Some RuntimeHostEntry, _ :: body :: _ -> Some body.Type
                    | _ -> None)
                |> Set.ofList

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
                |> List.filter (fun typeId -> not (runtimeHostBodyTypes.Contains typeId))
                |> List.iter markExternalType

            imports
            |> List.iter (fun function' -> markExternalCallableTypes function'.ParameterTypes function'.ResultType)

            interfaces
            |> List.collect _.Methods
            |> List.iter (fun method' -> markExternalCallableTypes method'.ParameterTypes method'.ResultType)

            for KeyValue(targetSlot, sourceSlots) in forwardedProducers do
                if
                    sourceSlots
                    |> Seq.exists (fun sourceSlot ->
                        sourceSlot <> targetSlot
                        && not (observations.ContainsKey sourceSlot)
                        && not (forwardedProducers.ContainsKey sourceSlot))
                then
                    openProducers.Add targetSlot |> ignore

            let dependents =
                let result =
                    Dictionary<
                        Choice<FunctionId * int, FunctionId * TypeId>,
                        HashSet<Choice<FunctionId * int, FunctionId * TypeId>>
                     >()

                for KeyValue(targetSlot, sourceSlots) in forwardedProducers do
                    for sourceSlot in sourceSlots do
                        match result.TryGetValue sourceSlot with
                        | true, targets -> targets.Add targetSlot |> ignore
                        | false, _ -> result[sourceSlot] <- HashSet [ targetSlot ]

                result

            // Forward observations and openness along reverse producer edges.
            // Sets grow monotonically and only changes requeue dependent slots;
            // this loop shares the specialization observation-work budget.
            let pendingForwarding = Queue<Choice<FunctionId * int, FunctionId * TypeId>>()
            let queuedForwarding = HashSet<Choice<FunctionId * int, FunctionId * TypeId>>()

            let enqueueForwarding slot =
                if queuedForwarding.Add slot then
                    pendingForwarding.Enqueue slot

            observations.Keys |> Seq.iter enqueueForwarding
            openProducers |> Seq.iter enqueueForwarding

            while pendingForwarding.Count > 0 && specializationProblem.IsNone do
                let sourceSlot = pendingForwarding.Dequeue()
                queuedForwarding.Remove sourceSlot |> ignore

                match dependents.TryGetValue sourceSlot with
                | true, targets ->
                    chargeSpecialization targets.Count

                    for targetSlot in targets do
                        let mutable changed = false

                        match observations.TryGetValue sourceSlot with
                        | true, sourceExecutions ->
                            let targetExecutions =
                                match observations.TryGetValue targetSlot with
                                | true, executions -> executions
                                | false, _ ->
                                    let executions = HashSet<ExecutionKind>()
                                    observations[targetSlot] <- executions
                                    executions

                            for execution in sourceExecutions do
                                changed <- targetExecutions.Add execution || changed
                        | false, _ -> ()

                        if openProducers.Contains sourceSlot then
                            changed <- openProducers.Add targetSlot || changed

                        if changed then
                            enqueueForwarding targetSlot
                | false, _ -> ()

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
                        MoveOnlyRoot = CallableContract.moveOnlyRoot contract
                        MustDropRoot = CallableContract.mustDropRoot contract }
                | _ -> definition)

        let typesById =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArraysById =
            fixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let crossingFacts =
            Concurrency.crossingFacts (fun _ -> false) (fun typeId ->
                match Map.tryFind typeId typesById, Map.tryFind typeId fixedArraysById with
                | Some definition, _ ->
                    let noSend, noSuspend = definition.NoSendRoot, definition.NoSuspendRoot
                    let fields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                    match definition.Kind with
                    | MirBox payload
                    | MirList payload
                    | MirOwnedArray payload
                    | MirShared payload
                    | MirWeak payload
                    | MirSmallList(payload, _, _) -> Some(CrossingPayload(noSend, noSuspend, payload))
                    | MirAtomic payload -> Some(CrossingAtomicPayload(noSend, noSuspend, payload))
                    | MirView payload
                    | MirSpan payload -> Some(CrossingSharePayload(noSend, noSuspend, payload))
                    | MirMutView _
                    | MirMutableSpan _
                    | MirRawPointer _
                    | MirCFunctionPointer _ -> Some(CrossingNone(noSend, noSuspend))
                    | MirOpaque representation when fields.IsEmpty ->
                        Some(CrossingPayload(noSend, noSuspend, representation))
                    | _ -> Some(CrossingAggregate(noSend, noSuspend, fields |> List.map _.Type))
                | None, Some array -> Some(CrossingPayload(false, false, array.ElementTypeId))
                | _ -> None)

        let unsafeCrossingTypes =
            HashSet<TypeId>(
                Seq.append typesById.Keys fixedArraysById.Keys
                |> Seq.filter (fun typeId -> crossingFacts typeId |> Set.contains NoSuspendRequired)
            )

        let external = Dictionary<FunctionId, ExecutionKind>()

        imports
        |> List.iter (fun function' -> external[function'.FunctionId] <- function'.Execution)

        interfaces
        |> List.collect _.Methods
        |> List.iter (fun method' -> external[method'.FunctionId] <- method'.Execution)

        let calls (function': MirFunction) =
            if function'.ConcurrencyPrimitive = Some RuntimeHostEntry then
                []
            else
                function'.Blocks
                |> List.collect (fun block ->
                    let values =
                        (block.Instructions |> List.collect MirInstruction.values)
                        @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])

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

        let callableInvocations (typesById: Map<TypeId, MirTypeDefinition>) (function': MirFunction) =
            let executions = ResizeArray<ExecutionKind * TypeId>()

            let inspect (value: MirValue) =
                match value.Kind with
                | MirCallableCall(callable, _) ->
                    Map.tryFind callable.Type typesById
                    |> Option.iter (fun definition ->
                        match definition.Kind with
                        | MirCallable contract -> executions.Add(contract.Execution, callable.Type)
                        | _ -> ())
                | _ -> ()

            for block in function'.Blocks do
                (block.Instructions |> List.collect MirInstruction.values)
                @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])
                |> List.iter (iterValue inspect)

                match block.Terminator with
                | Some(MirCallableInvoke(callable, _, _, _, _)) ->
                    Map.tryFind callable.Type typesById
                    |> Option.iter (fun definition ->
                        match definition.Kind with
                        | MirCallable contract -> executions.Add(contract.Execution, callable.Type)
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
                    if function'.ConcurrencyPrimitive = Some RuntimeHostEntry then
                        Direct
                    else
                        callableInvocations typesById function'
                        |> List.map fst
                        |> List.fold
                            Execution.join
                            (function'.CompilerPrimitive
                             |> Option.map CompilerPrimitive.execution
                             |> Option.defaultValue Direct)
                  EntersRuntimeHost = function'.ConcurrencyPrimitive = Some RuntimeHostEntry })
            |> Execution.infer external
            |> List.map (fun (functionId, execution, _) -> functionId, execution)
            |> Map.ofList

        let runtimeHostBodyTypesByFunction =
            functions
            |> List.choose (fun function' ->
                match function'.ConcurrencyPrimitive, function'.Parameters with
                | Some RuntimeHostEntry, _ :: body :: _ -> Some(function'.FunctionId, body.Type)
                | _ -> None)
            |> Map.ofList

        let inferredRuntimeHostBodies = Dictionary<TypeId, HashSet<ExecutionKind>>()

        let recordRuntimeHostBody typeId execution =
            if execution <> Selectable then
                match inferredRuntimeHostBodies.TryGetValue typeId with
                | true, recorded -> recorded.Add execution |> ignore
                | false, _ -> inferredRuntimeHostBodies[typeId] <- HashSet [ execution ]

        let rec thunkTarget (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, _, _, _, _)
            | MirFunctionAddress target -> Some target
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested) -> thunkTarget nested
            | _ -> None

        let considerRuntimeHostCall target arguments =
            match Map.tryFind target runtimeHostBodyTypesByFunction, List.tryItem 1 arguments with
            | Some bodyType, Some argument ->
                match thunkTarget argument with
                | Some bodyFunction ->
                    match Map.tryFind bodyFunction executions with
                    | Some execution ->
                        recordRuntimeHostBody bodyType execution
                        recordRuntimeHostBody argument.Type execution
                    | None -> ()
                | None -> ()
            | _ -> ()

        for function' in functions do
            for block in function'.Blocks do
                (block.Instructions |> List.collect MirInstruction.values)
                @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])
                |> List.iter (fun value ->
                    match value.Kind with
                    | MirCall(target, arguments) -> considerRuntimeHostCall target arguments
                    | _ -> ())

                match block.Terminator with
                | Some(MirInvoke(target, arguments, _, _))
                | Some(MirInvokeNoPanic(target, arguments, _))
                | Some(MirInvokePanic(target, arguments, _, _))
                | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> considerRuntimeHostCall target arguments
                | _ -> ()

        let types =
            types
            |> List.map (fun definition ->
                match definition.Kind, inferredRuntimeHostBodies.TryGetValue definition.TypeId with
                | MirCallable contract, (true, recorded) when contract.Execution = Selectable && recorded.Count = 1 ->
                    { definition with
                        Kind =
                            MirCallable
                                { contract with
                                    Execution = Seq.exactlyOne recorded } }
                | _ -> definition)

        let typesById =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        functions
        |> List.map (fun (function': MirFunction) ->
            let function' =
                { function' with
                    Execution = Map.find function'.FunctionId executions }

            let selectableTargets =
                calls function'
                |> List.filter (fun target ->
                    Map.tryFind target executions
                    |> Option.orElseWith (fun () ->
                        match external.TryGetValue target with
                        | true, execution -> Some execution
                        | _ -> None)
                    |> Option.exists ((=) Selectable))

            let selectableCallables =
                callableInvocations typesById function'
                |> List.choose (fun (execution, typeId) -> if execution = Selectable then Some typeId else None)

            if not selectableTargets.IsEmpty || not selectableCallables.IsEmpty then
                let targetIds =
                    selectableTargets
                    |> List.map (fun target -> string (FunctionId.value target))
                    |> String.concat ","

                let callableIds =
                    selectableCallables
                    |> List.map (fun typeId -> string (TypeId.value typeId))
                    |> String.concat ","

                Error
                    $"MIR051 unresolved Selectable execution in function #{FunctionId.value function'.FunctionId} execution={function'.Execution} primitive={function'.ConcurrencyPrimitive} targets=[{targetIds}] callables=[{callableIds}]"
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
                    plan function'
                    |> Result.bind (fun frame ->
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

                        for point in frame.AwaitPoints do
                            for local in (point.LiveLocals @ point.PendingLiveLocals) |> List.distinct do
                                if Map.tryFind local localTypes |> Option.exists unsafeCrossingTypes.Contains then
                                    suspensionConflicts.Add(
                                        { FunctionId = function'.FunctionId
                                          Place = { Root = local; Projections = [] }
                                          Location = point.BlockId, point.InstructionIndex
                                          Requirement = NoSuspendRequirement },
                                        $"MIR052 local #{LocalId.value local} has a NoSuspend value across await point {point.Point}"
                                    )

                        Ok { function' with Frame = Some frame }))
        |> List.fold
            (fun state next ->
                state
                |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map (List.rev >> fun functions -> types, functions, List.ofSeq suspensionConflicts)
        |> Result.bind (fun result ->
            match specializationProblem with
            | Some problem -> Error problem
            | None -> Ok result)

    // Materialize suspend markers at planned instruction/terminator boundaries
    // only after exact cancellation snapshots pass. Snapshot instructions and
    // MirAwait wrappers then disappear; the plan carries their checked facts.
    //
    // The layout changes: a suspend marker is inserted before its awaited
    // instruction and snapshots are dropped. The result therefore also returns, for
    // each moved instruction, its Specialized index (`function, block, primitive
    // index, specialized index`; a marker takes the index of the instruction it
    // precedes). Source points stay keyed by the Specialized layout, so admission
    // locates a Primitive-phase rejection through these origins.
    let primitive (functions: MirFunction list) =
        functions
        |> List.map (fun (function': MirFunction) ->
            let frameResult =
                match function'.Execution with
                | Direct -> Ok None
                | Suspending -> plan function' |> Result.map Some
                | Selectable -> Ok function'.Frame

            frameResult
            |> Result.bind (fun frame ->
                let points =
                    frame
                    |> Option.map _.AwaitPoints
                    |> Option.defaultValue []
                    |> List.map (fun point -> (point.BlockId, point.InstructionIndex), point)
                    |> Map.ofList

                let suspend (point: MirAwaitPoint) =
                    MirSuspendPoint(
                        point.Point,
                        point.InvokeBlockId,
                        point.LiveLocals,
                        point.PendingLiveLocals,
                        point.Cancellation,
                        point.InvokeCancellation
                    )

                match frame with
                | Some planned when not (cancellationSnapshotsComplete function' planned) ->
                    Error
                        $"MIR053 function #{FunctionId.value function'.FunctionId} lacks exact cancellation snapshots"
                | Some planned when not (cancellationPlansValid function' planned) ->
                    Error $"MIR054 function #{FunctionId.value function'.FunctionId} has an invalid cancellation plan"
                | _ ->
                    let laidOut =
                        function'.Blocks
                        |> List.map (fun block ->
                            let instructions = ResizeArray<MirInstruction * int>()

                            block.Instructions
                            |> List.iteri (fun index instruction ->
                                Map.tryFind (block.Id, index) points
                                |> Option.iter (fun point -> instructions.Add(suspend point, index))

                                match instruction with
                                | MirCancellationSnapshot _ -> ()
                                | _ -> instructions.Add(rewriteInstruction stripAwait instruction, index))

                            Map.tryFind (block.Id, block.Instructions.Length) points
                            |> Option.iter (fun point -> instructions.Add(suspend point, block.Instructions.Length))

                            block, List.ofSeq instructions)

                    let origins =
                        laidOut
                        |> List.collect (fun (block, instructions) ->
                            instructions
                            |> List.mapi (fun index (_, origin) -> function'.FunctionId, block.Id, index, origin)
                            |> List.filter (fun (_, _, index, origin) -> index <> origin))

                    Ok(
                        { function' with
                            Frame = frame
                            Blocks =
                                laidOut
                                |> List.map (fun (block, instructions) ->
                                    { block with
                                        Instructions = instructions |> List.map fst
                                        Terminator = block.Terminator |> Option.map (rewriteTerminator stripAwait) }) },
                        origins
                    )))
        |> List.fold
            (fun state next ->
                state
                |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map (fun results -> results |> List.rev |> List.map fst, results |> List.collect snd)
