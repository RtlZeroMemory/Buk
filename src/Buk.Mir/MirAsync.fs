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
// Await plans (`MirFunction.AwaitPlan`, PERF-VERIFY-001 T3.4) are a property of the body:
// lowering plans every Suspending body's awaits (semanticPlan) over the type facts the
// SemanticGeneric frame check reads (MirMaterialization.semanticClosureTypes), instantiation
// re-plans them, specialization keeps Suspending plans and erases Direct ones. A Selectable
// body plans none before specialization: specialization reports the Selectable functions it
// resolves Suspending, whose suspensions the Specialized verifier checks (R21's fallback, R63).
// The borrow solver reads every body through awaitStripped, the same rewrite specialization
// (Direct) and primitive lowering apply, so its loans equal the lowered form's (R20, R28).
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

    /// Whether a value awaits: the one await detection of MIR (R23).
    let internal containsAwait (value: MirValue) =
        let pending = Stack<MirValue>()
        let mutable found = false
        pending.Push value

        while pending.Count > 0 && not found do
            let current = pending.Pop()

            match current.Kind with
            | MirAwait _ -> found <- true
            | _ -> MirValue.children current |> List.iter pending.Push

        found

    /// Whether a body has an await site.
    let private bodyAwaits (function': MirFunction) =
        function'.Blocks
        |> List.exists (fun block ->
            (block.Instructions
             |> List.exists (MirInstruction.values >> List.exists containsAwait))
            || (block.Terminator
                |> Option.exists (MirTerminator.values >> List.exists containsAwait)))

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
                function'.AwaitPlan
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

    let private maxClosureDependencyNodes = 16384
    let private maxClosureDependencyEdges = 65536
    let private maxClosurePlanningDequeues = 1048576

    let private closurePlanningBudgetError = MirClosureEnvironments.budgetError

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

    // The locals a frame retains for its live closures: the live locals, the locals their
    // environments borrow (transitively), and those of escaped environments.
    let private expandClosureDependencies (flow: ClosureEnvironmentFlow) locals =
        closeClosureDependencies flow.Dependencies (Set.union locals flow.EscapedDependencies)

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

    // The closure sites a suspension keeps in the frame: those held by a retained local
    // (live, pending, or named by a cancellation plan) or escaped, at the current flow and at
    // the pending invoke's, and those in flight in the awaited values and the pending invoke.
    let private frameClosureSitesAt
        (analysis: ClosureEnvironmentAnalysis)
        (function': MirFunction)
        currentFlow
        currentRetained
        pendingFlow
        pendingRetained
        (awaitedBlock, awaitedPosition)
        (invoke: BlockId option)
        =
        let terminatorPosition block =
            function'.Blocks
            |> List.tryFind (fun candidate -> candidate.Id = block)
            |> Option.map _.Instructions.Length

        let inFlight =
            Set.union
                (MirClosureEnvironments.sitesAt analysis function' awaitedBlock awaitedPosition)
                (invoke
                 |> Option.bind (fun block ->
                     terminatorPosition block
                     |> Option.map (MirClosureEnvironments.sitesAt analysis function' block))
                 |> Option.defaultValue Set.empty)

        Set.unionMany
            [ MirClosureEnvironments.held currentFlow currentRetained
              MirClosureEnvironments.held pendingFlow pendingRetained
              inFlight ]
        |> Set.toList
        |> List.sortBy (fun site -> BlockId.value site.Block, site.Position, site.Ordinal)

    // Backward local liveness and forward closure flow solve different questions.
    // At each await, expand both resumed and pending locals through the matching
    // closure flow, then retain the closure sites the retained locals hold (with those in
    // flight and those named by cancellation) in the frame. Budget failure is retained and
    // prevents publishing a partial frame.
    //
    // Planned uses (R23) are reads a later transform materializes in this body's coordinates:
    // `exitUses[(b, Some s)]` are the locals a planned execution reads on the edge b -> s and
    // `exitUses[(b, None)]` those read when the function exits through b's terminator; both
    // join b's live-out set. `pointUses[(b, i)]` are the locals read immediately before
    // position i of b (instruction i, or the terminator when i is the instruction count):
    // live before i, but no operand of position i, so an await at i keeps them only when
    // they are also live after it. A body whose transforms already ran passes empty maps.
    let internal plan
        (types: ClosureEnvironmentTypes)
        (exitUses: Map<BlockId * BlockId option, Set<LocalId>>)
        (pointUses: Map<BlockId * int, Set<LocalId>>)
        (function': MirFunction)
        =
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

        let analysis =
            match MirClosureEnvironments.analyze types function' with
            | Ok analysis -> analysis
            | Error problem ->
                planningError <- Some problem

                { Sites = Dictionary<MirValue, MirClosureSite>(HashIdentity.Reference)
                  Flows = Dictionary<BlockId * int, ClosureEnvironmentFlow>()
                  Repeated = Set.empty
                  Shared = Set.empty }

        let flows = analysis.Flows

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

        // Locals a planned read keeps live immediately before position `index` of `block`.
        let plannedBefore block index live =
            match Map.tryFind (block, index) pointUses with
            | Some locals -> Set.union locals live
            | None -> live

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
                |> List.fold
                    (fun state target ->
                        let edge =
                            Map.tryFind (block.Id, Some target) exitUses |> Option.defaultValue Set.empty

                        Set.union state (Set.union liveIn[target] edge))
                    (Map.tryFind (block.Id, None) exitUses |> Option.defaultValue Set.empty)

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

            input <- plannedBefore block.Id block.Instructions.Length input

            for index in [ block.Instructions.Length - 1 .. -1 .. 0 ] do
                let instruction = block.Instructions[index]
                let instructionUses = instructionUses instruction
                let instructionDefs = instructionDefs instruction

                livenessWork <-
                    livenessWork
                    + int64 input.Count
                    + int64 instructionUses.Count
                    + int64 instructionDefs.Count

                if livenessWork <= int64 maxClosurePlanningDequeues then
                    input <-
                        Set.union instructionUses (Set.difference input instructionDefs)
                        |> plannedBefore block.Id index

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

        let frameClosureSites
            awaited
            invoke
            currentFlow
            currentLocals
            cancellation
            pendingFlow
            pendingLocals
            invokeCancellation
            =
            let currentRetained =
                Set.union currentLocals (cancellationLocals cancellation |> Set.ofList)

            let pendingRetained =
                Set.union
                    pendingLocals
                    (invokeCancellation
                     |> Option.map cancellationLocals
                     |> Option.defaultValue []
                     |> Set.ofList)

            frameClosureSitesAt
                analysis
                function'
                currentFlow
                currentRetained
                pendingFlow
                pendingRetained
                awaited
                invoke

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
                      FrameClosureSites =
                        frameClosureSites
                            (block.Id, block.Instructions.Length)
                            invoke
                            flow
                            liveLocals
                            cancellation
                            pendingFlow
                            pendingLocals
                            invokeCancellation
                      Cancellation = cancellation
                      InvokeCancellation = invokeCancellation }

                point <- point + 1

            live <- plannedBefore block.Id block.Instructions.Length live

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
                          FrameClosureSites =
                            frameClosureSites
                                (block.Id, index)
                                invoke
                                flow
                                liveLocals
                                cancellation
                                pendingFlow
                                pendingLocals
                                invokeCancellation
                          Cancellation = cancellation
                          InvokeCancellation = invokeCancellation }

                    point <- point + 1

                live <-
                    Set.union (instructionUses instruction) (Set.difference live (instructionDefs instruction))
                    |> plannedBefore block.Id index

        match planningError with
        | Some problem -> Error problem
        | None ->
            Ok(
                points
                |> Seq.sortBy (fun point -> BlockId.value point.BlockId, point.InstructionIndex)
                |> Seq.toList
            )

    let private cancellationSnapshotsComplete (function': MirFunction) (planned: MirAwaitPoint list) =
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
            planned |> List.filter (_.InvokeBlockId >> Option.isSome) |> List.length

        let exactSnapshotCounts =
            Map.tryFind AwaitCancellation snapshotCounts |> Option.defaultValue 0 = planned.Length
            && Map.tryFind InvokeCancellation snapshotCounts |> Option.defaultValue 0 = linkedPoints

        exactSnapshotCounts
        && (planned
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
    let private cancellationPlansValid (function': MirFunction) (planned: MirAwaitPoint list) =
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

        planned
        |> List.forall (fun point ->
            let liveValid (locals: LocalId list) =
                locals.Length = (locals |> Set.ofList |> Set.count)
                && (locals |> List.forall localTypes.ContainsKey)

            liveValid point.LiveLocals
            && liveValid point.PendingLiveLocals
            && validPlan point.Cancellation
            && (point.InvokeCancellation |> Option.exists validPlan))

    // A suspending function's closure environments: every frame site names a closure whose
    // captures all have passing modes, no frame site is repeated (one frame slot would hold
    // two live environments) or shares its occurrence with another position, and no exit
    // returns or fails with a capturing closure, whose environment would outlive the frame.
    let private closurePlacementValid
        (analysis: ClosureEnvironmentAnalysis)
        (function': MirFunction)
        (planned: MirAwaitPoint list)
        =
        let frameSites = planned |> List.collect _.FrameClosureSites |> Set.ofList

        let capturing site =
            match MirClosureEnvironments.thunkAt function' site |> Option.map _.Kind with
            | Some(MirClosedThunk(_, captures, _, _, _)) -> not captures.IsEmpty
            | _ -> false

        let layoutsValid =
            frameSites
            |> Set.forall (fun site ->
                match MirClosureEnvironments.thunkAt function' site |> Option.map _.Kind with
                | Some(MirClosedThunk(_, captures, _, _, _)) ->
                    captures
                    |> List.forall (fun (_, capture) ->
                        match capture.Kind with
                        | MirPass _ -> true
                        | _ -> false)
                | _ -> false)

        let exitsValid =
            function'.Blocks
            |> List.forall (fun block ->
                match block.Terminator with
                | Some(MirReturn _)
                | Some(MirFail _) ->
                    MirClosureEnvironments.sitesAt analysis function' block.Id block.Instructions.Length
                    |> Set.forall (capturing >> not)
                | _ -> true)

        layoutsValid
        && Set.intersect frameSites analysis.Repeated |> Set.isEmpty
        && Set.intersect frameSites analysis.Shared |> Set.isEmpty
        && exitsValid

    // After primitive lowering each suspend marker precedes its awaited instruction (or the
    // terminator): the frame sites recomputed from the marker's retained locals and the
    // laid-out flow must equal the planned ones.
    let private emittedFrameClosureSitesValid
        (analysis: ClosureEnvironmentAnalysis)
        (function': MirFunction)
        (planned: MirAwaitPoint list)
        =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let retained locals cancellation =
            Set.union (Set.ofList locals) (cancellationLocals cancellation |> Set.ofList)

        let expected =
            function'.Blocks
            |> List.collect (fun block ->
                block.Instructions
                |> List.indexed
                |> List.choose (fun (index, instruction) ->
                    match instruction with
                    | MirSuspendPoint(point, invoke, locals, pending, cancellation, invokeCancellation) ->
                        let currentFlow = analysis.Flows[(block.Id, index)]

                        let pendingFlow =
                            invoke
                            |> Option.map (fun invokeBlock ->
                                analysis.Flows[(invokeBlock, blocks[invokeBlock].Instructions.Length)])
                            |> Option.defaultValue currentFlow

                        let pendingRetained =
                            invokeCancellation
                            |> Option.map (retained pending)
                            |> Option.defaultValue (Set.ofList pending)

                        Some(
                            point,
                            frameClosureSitesAt
                                analysis
                                function'
                                currentFlow
                                (retained locals cancellation)
                                pendingFlow
                                pendingRetained
                                (block.Id, index + 1)
                                invoke
                        )
                    | _ -> None))
            |> List.sortBy fst

        let planned =
            planned
            |> List.map (fun point -> point.Point, point.FrameClosureSites)
            |> List.sortBy fst

        planned = expected

    /// The await plan of a body before specialization (SemanticGeneric, Instantiated): the
    /// await points of a Suspending body, planned from the body as it is. A Direct body plans
    /// none, and so does a Selectable one: specialization may still resolve it Direct (its
    /// awaits erased), so its suspensions demand nothing yet; specialization reports the
    /// Selectable functions it resolves Suspending, and the Specialized verifier checks them
    /// (R21's fallback, R63). A planning budget failure plans none here: specialization
    /// re-plans a Suspending body and reports it (MIR065), as before.
    ///
    /// The planned defer executions and reclaims of the body (R23) enter `plan` here: `uses`
    /// gives a function's planned uses (MirVerification.semanticPlannedUses, forced only for a
    /// function that needs a plan), so its suspension demands keep the locals Primitive's
    /// expanded body reads after the await.
    let internal semanticPlan
        (types: Lazy<ClosureEnvironmentTypes>)
        (uses: Lazy<MirFunction -> Map<BlockId * BlockId option, Set<LocalId>> * Map<BlockId * int, Set<LocalId>>>)
        (function': MirFunction)
        =
        if function'.Execution <> Suspending || not (bodyAwaits function') then
            []
        else
            let exitUses, pointUses = uses.Value function'
            plan types.Value exitUses pointUses function' |> Result.defaultValue []

    /// A body's functions and templates with their semantic plans, over the type facts its
    /// verification reads (`types`, forced only when a function needs a plan): at lowering
    /// MirMaterialization.semanticClosureTypesOf (SemanticGeneric), after instantiation the
    /// instantiated body's own definitions (Instantiated).
    let internal withSemanticPlans (types: Lazy<ClosureEnvironmentTypes>) uses (body: UncheckedMir) =
        let planned (function': MirFunction) =
            { function' with
                AwaitPlan = semanticPlan types uses function' }

        { body with
            Functions = body.Functions |> List.map planned
            FunctionTemplates =
                body.FunctionTemplates
                |> List.map (fun template ->
                    { template with
                        Function = planned template.Function }) }

    // Before specialization a body's plan must be its semantic plan. Specialized plans are
    // checked by replanning source-shaped awaits; after primitive lowering the emitted
    // markers, cancellation records and closure-store evidence must match instead.
    let frameValid (types: Lazy<ClosureEnvironmentTypes>) uses phase (function': MirFunction) =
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

        let planned = function'.AwaitPlan

        match phase, function'.Execution with
        | (SemanticGeneric | Instantiated), _ -> semanticPlan types uses function' = planned
        | (Specialized | Primitive | CodegenReady), Direct -> planned.IsEmpty
        | Specialized, Suspending ->
            // Defers are still registered at Specialized: the planned uses enter the plan as
            // they do before specialization (R23, R68).
            let exitUses, pointUses = uses.Value function'

            plan types.Value exitUses pointUses function' = Ok planned
            && validInvokeLinks planned
        | (Primitive | CodegenReady), Suspending ->
            let expected =
                planned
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

            expected = emitted
            && (expected
                |> List.mapi (fun index (point, _, _, _, _, _, _) -> index = point)
                |> List.forall id)
            && validInvokeLinks planned
            && cancellationPlansValid function' planned
            && (match MirClosureEnvironments.analyze types.Value function' with
                | Ok analysis ->
                    emittedFrameClosureSitesValid analysis function' planned
                    && closurePlacementValid analysis function' planned
                | Error _ -> false)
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

    /// The body with every await wrapper replaced by its awaited value: the form a body has
    /// once its awaits are lowered (a Direct body at specialization, a suspending body at
    /// Primitive), and the form the borrow solver analyses at every phase (R20, R28), so an
    /// awaited call's result forms the loans its invoke's contract gives at SemanticGeneric
    /// exactly as after lowering. Positions do not move. A body without an await is
    /// returned as it is (the same reference).
    let internal awaitStripped (function': MirFunction) =
        if bodyAwaits function' then
            { function' with
                Blocks =
                    function'.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions = block.Instructions |> List.map (rewriteInstruction stripAwait)
                            Terminator = block.Terminator |> Option.map (rewriteTerminator stripAwait) }) }
        else
            function'

    /// The borrow solver's arm for an await wrapper: unreachable, because the solver analyses
    /// only `awaitStripped` bodies (`MirBorrow.deriveBoundaryLoans`, R28). Reaching it is an
    /// internal invariant failure, never a borrow fact.
    let internal unstrippedAwait (value: MirValue) : 'T =
        invalidOp
            $"the borrow solver read an await wrapper of type %A{value.Type}; it analyses await-stripped bodies only"

    // A frame keeps one slot per closure site, so a site that runs again while an earlier
    // environment from it is held cannot keep that environment across a suspension: SEM349 at
    // the suspension, naming a retained local that holds it (or the closure's own local).
    let private repeatedFrameClosures types (function': MirFunction) (planned: MirAwaitPoint list) =
        MirClosureEnvironments.analyze types function'
        |> Result.bind (fun analysis ->
            let invalid = Set.union analysis.Repeated analysis.Shared

            // The local a site's closure is stored into directly, when it is one.
            let storedInto site =
                function'.Blocks
                |> List.tryFind (fun block -> block.Id = site.Block)
                |> Option.bind (fun block -> block.Instructions |> List.tryItem site.Position)
                |> Option.bind MirInstruction.wholeDefinition
                |> Option.bind (fun (local, value) ->
                    match value.Kind with
                    | MirClosedThunk _ when site.Ordinal = 0 -> Some local
                    | _ -> None)

            planned
            |> List.collect (fun point ->
                point.FrameClosureSites
                |> List.filter invalid.Contains
                |> List.map (fun site -> point, site))
            |> List.fold
                (fun state (point, site) ->
                    state
                    |> Result.bind (fun conflicts ->
                        let flow = analysis.Flows[(point.BlockId, point.InstructionIndex)]

                        let holder =
                            point.LiveLocals @ point.PendingLiveLocals
                            |> List.filter (fun local ->
                                Map.tryFind local flow.Holders |> Option.exists (Set.contains site))
                            |> List.sortBy LocalId.value
                            |> List.tryHead
                            |> Option.orElseWith (fun () -> storedInto site)

                        match holder with
                        | Some local ->
                            Ok(
                                ({ FunctionId = function'.FunctionId
                                   Place = { Root = local; Projections = [] }
                                   Location = point.BlockId, point.InstructionIndex
                                   Requirement = ClosureEnvironmentRequirement },
                                 $"MIR052 closure site {BlockId.value site.Block}:{site.Position}:{site.Ordinal} runs again while an environment it created is held across await point {point.Point}")
                                :: conflicts
                            )
                        | None ->
                            Error
                                $"MIR087 repeated closure site {BlockId.value site.Block}:{site.Position}:{site.Ordinal} crosses await point {point.Point} without a holder in function #{FunctionId.value function'.FunctionId}"))
                (Ok [])
            |> Result.map List.rev)

    let prepareSpecialization
        (types: MirTypeDefinition list)
        (fixedArrays: MirFixedArray list)
        (imports: MirImportedFunction list)
        (interfaces: MirInterface list)
        (dischargeProtocol: InterfaceId option)
        (selections: MirSpecializationSelection list)
        (boundaryFunctions: Set<FunctionId>)
        (uses: Lazy<MirFunction -> Map<BlockId * BlockId option, Set<LocalId>> * Map<BlockId * int, Set<LocalId>>>)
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

            // A read out of an aggregate place produces no new callable: the value was stored
            // by a construction or store that is itself an observed occurrence of the type
            // (the refinement is per type over the whole instantiated program). Such a slot is
            // aggregate-only, unless a value of the type can enter inside an aggregate from
            // outside: an import, interface method or boundary parameter type, or a raw or C
            // function pointer, that contains it (aggregate-external; the read stays open).
            let aggregateReads = HashSet<Choice<FunctionId * int, FunctionId * TypeId>>()

            let aggregateExternal =
                let fixedArrayElements =
                    fixedArrays
                    |> List.map (fun array -> array.TypeId, array.ElementTypeId)
                    |> Map.ofList

                let children typeId =
                    match Map.tryFind typeId fixedArrayElements with
                    | Some element -> [ element ]
                    | None ->
                        match Map.tryFind typeId declaredTypesById with
                        | Some definition ->
                            let members =
                                (definition.Fields |> List.map _.Type)
                                @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type))

                            match definition.Kind with
                            | MirTuple elements -> elements @ members
                            | MirOpaque payload
                            | MirBox payload
                            | MirView payload
                            | MirMutView payload
                            | MirSpan payload
                            | MirMutableSpan payload
                            | MirList payload
                            | MirSmallListIterator payload
                            | MirOwnedArray payload
                            | MirShared payload
                            | MirWeak payload
                            | MirAtomic payload
                            | MirRawPointer(_, payload) -> payload :: members
                            | MirSmallList(payload, _, _) -> payload :: members
                            | MirCFunctionPointer(_, parameters, result) -> result :: parameters @ members
                            | MirStruct
                            | MirViewStruct
                            | MirEnum
                            | MirFlagsEnum
                            | MirUnion
                            | MirFailureSet _
                            | MirErasedInterface _
                            | MirCallable _ -> members
                        | None -> []

                // Every type strictly inside one of the roots.
                let contained (roots: TypeId seq) =
                    let reached = HashSet<TypeId>()
                    let pending = Stack<TypeId>()

                    for root in roots do
                        for child in children root do
                            pending.Push child

                    while pending.Count > 0 do
                        let typeId = pending.Pop()

                        if reached.Add typeId then
                            for child in children typeId do
                                pending.Push child

                    reached

                let pointerRoots =
                    types
                    |> List.choose (fun definition ->
                        match definition.Kind with
                        | MirRawPointer _
                        | MirCFunctionPointer _ -> Some definition.TypeId
                        | _ -> None)

                let boundaryRoots =
                    functions
                    |> List.filter (fun function' -> boundaryFunctions.Contains function'.FunctionId)
                    |> List.collect (fun function' -> function'.Parameters |> List.map _.Type)

                let importRoots =
                    (imports
                     |> List.collect (fun function' -> function'.ResultType :: function'.ParameterTypes))
                    @ (interfaces
                       |> List.collect _.Methods
                       |> List.collect (fun method' -> method'.ResultType :: method'.ParameterTypes))

                contained (pointerRoots @ boundaryRoots @ importRoots)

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
                        | MirField _
                        | MirCasePayload _
                        | MirUnary(MirViewRead, _)
                        | MirBinary(_, MirFixedArrayIndex, _) when not (aggregateExternal.Contains value.Type) ->
                            aggregateReads.Add targetSlot |> ignore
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

                // An aggregate-only slot without an observation reads values other slots
                // produce. A closed type whose slots observe no producer at all has no value
                // at run time: no invocation of it can execute, so Direct is vacuously exact.
                let producing =
                    slots
                    |> List.filter (fun slot -> observations.ContainsKey slot || not (aggregateReads.Contains slot))

                if slots.IsEmpty || slots |> List.exists openProducers.Contains then
                    None
                elif producing.IsEmpty then
                    Some(typeId, Direct)
                else
                    producing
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

        let closureTypes = MirClosureEnvironments.types types fixedArrays

        // Runtime-erased Selectable dispatch, which the language rejects
        // (language/async-execution.md): an invocation of a callable whose type stays Selectable
        // after refinement, or a call of an imported function whose execution is Selectable (no
        // single implementation exists for the call). Each site is a located SEM421 carried with
        // the planner's conflicts; the program is rejected with them before any later phase.
        let selectableCallable (callable: MirValue) =
            match Map.tryFind callable.Type typesById |> Option.map _.Kind with
            | Some(MirCallable contract) -> contract.Execution = Selectable
            | _ -> false

        let externalSelectable target =
            not (Map.containsKey target executions)
            && (match external.TryGetValue target with
                | true, execution -> execution = Selectable
                | _ -> false)

        // Each erased site of a function: its location and the invoked value, if any.
        let erasedSites (function': MirFunction) =
            let sites = ResizeArray<(BlockId * int) * MirValue option>()

            let inspect location (value: MirValue) =
                match value.Kind with
                | MirCallableCall(callable, _) when selectableCallable callable -> sites.Add(location, Some callable)
                | MirCall(target, _) when externalSelectable target -> sites.Add(location, None)
                | _ -> ()

            for block in function'.Blocks do
                block.Instructions
                |> List.iteri (fun index instruction ->
                    MirInstruction.values instruction
                    |> List.iter (iterValue (inspect (block.Id, index))))

                let terminal = block.Id, block.Instructions.Length

                match block.Terminator with
                | Some terminator ->
                    MirTerminator.values terminator |> List.iter (iterValue (inspect terminal))

                    match terminator with
                    | MirCallableInvoke(callable, _, _, _, _) when selectableCallable callable ->
                        sites.Add(terminal, Some callable)
                    | MirInvoke(target, _, _, _)
                    | MirInvokeNoPanic(target, _, _)
                    | MirInvokePanic(target, _, _, _)
                    | MirInvokeFailurePanic(target, _, _, _, _) when externalSelectable target ->
                        sites.Add(terminal, None)
                    | _ -> ()
                | None -> ()

            sites |> Seq.distinct |> Seq.toList

        // With any erased site the program is rejected, so a function Selectable only through
        // one (a caller of an erased function) is not an invariant failure of its own.
        let erasedSelectable =
            functions |> List.exists (fun function' -> not (erasedSites function').IsEmpty)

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

            let sites = erasedSites function'

            if not sites.IsEmpty then
                let rec root (value: MirValue) =
                    match value.Kind with
                    | MirLoadLocal local -> Some local
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _, _)
                    | MirUnary(MirViewRead, nested) -> root nested
                    | _ -> None

                // A call names no invoked value; its conflict is located by the call alone
                // (a root no local has, so no value is labelled).
                let fallback = LocalId.create -1

                for location, invoked in sites do
                    suspensionConflicts.Add(
                        { FunctionId = function'.FunctionId
                          Place =
                            { Root = invoked |> Option.bind root |> Option.defaultValue fallback
                              Projections = [] }
                          Location = location
                          Requirement = ErasedSelectableDispatchRequirement },
                        $"SEM421 runtime-erased Selectable dispatch in function #{FunctionId.value function'.FunctionId}"
                    )

                Ok { function' with AwaitPlan = [] }
            elif
                erasedSelectable
                && (not selectableTargets.IsEmpty || function'.Execution = Selectable)
            then
                Ok { function' with AwaitPlan = [] }
            elif not selectableTargets.IsEmpty || not selectableCallables.IsEmpty then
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
                        { awaitStripped function' with
                            AwaitPlan = [] }
                | Selectable ->
                    Error
                        $"MIR051 unresolved Selectable execution in function #{FunctionId.value function'.FunctionId}"
                | Suspending ->
                    // The planned defer executions and reclaims the body still registers enter
                    // the plan (R23): a local only a pending defer keeps live across an await
                    // is demanded here, for a function specialization resolved Suspending
                    // too (R68).
                    let exitUses, pointUses = uses.Value function'

                    plan closureTypes exitUses pointUses function'
                    |> Result.bind (fun planned ->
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

                        for point in planned do
                            for local in (point.LiveLocals @ point.PendingLiveLocals) |> List.distinct do
                                if Map.tryFind local localTypes |> Option.exists unsafeCrossingTypes.Contains then
                                    suspensionConflicts.Add(
                                        { FunctionId = function'.FunctionId
                                          Place = { Root = local; Projections = [] }
                                          Location = point.BlockId, point.InstructionIndex
                                          Requirement = NoSuspendRequirement },
                                        $"MIR052 local #{LocalId.value local} has a NoSuspend value across await point {point.Point}"
                                    )

                        repeatedFrameClosures closureTypes function' planned
                        |> Result.map (fun conflicts ->
                            suspensionConflicts.AddRange conflicts
                            { function' with AwaitPlan = planned })))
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
    let primitive (types: ClosureEnvironmentTypes) (functions: MirFunction list) =
        functions
        |> List.map (fun (function': MirFunction) ->
            let planResult =
                match function'.Execution with
                | Direct -> Ok []
                | Suspending -> plan types Map.empty Map.empty function'
                | Selectable ->
                    Error
                        $"MIR051 unresolved Selectable execution in function #{FunctionId.value function'.FunctionId} at primitive lowering"

            planResult
            |> Result.bind (fun planned ->
                let points =
                    planned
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

                let checkedPlan = function'.Execution <> Direct

                if checkedPlan && not (cancellationSnapshotsComplete function' planned) then
                    Error
                        $"MIR053 function #{FunctionId.value function'.FunctionId} lacks exact cancellation snapshots"
                elif checkedPlan && not (cancellationPlansValid function' planned) then
                    Error $"MIR054 function #{FunctionId.value function'.FunctionId} has an invalid cancellation plan"
                else
                    let laidOut =
                        (awaitStripped function').Blocks
                        |> List.map (fun block ->
                            let instructions = ResizeArray<MirInstruction * int>()

                            block.Instructions
                            |> List.iteri (fun index instruction ->
                                Map.tryFind (block.Id, index) points
                                |> Option.iter (fun point -> instructions.Add(suspend point, index))

                                match instruction with
                                | MirCancellationSnapshot _ -> ()
                                | _ -> instructions.Add(instruction, index))

                            Map.tryFind (block.Id, block.Instructions.Length) points
                            |> Option.iter (fun point -> instructions.Add(suspend point, block.Instructions.Length))

                            block, List.ofSeq instructions)

                    let origins =
                        laidOut
                        |> List.collect (fun (block, instructions) ->
                            instructions
                            |> List.mapi (fun index (_, origin) -> function'.FunctionId, block.Id, index, origin)
                            |> List.filter (fun (_, _, index, origin) -> index <> origin))

                    // A frame closure site names a position of the laid-out block: the
                    // Specialized index of the instruction (or the terminator) moves past the
                    // markers inserted before it and the snapshots dropped before it, so codegen's
                    // frame layout and the emitted-site check read the closure planned there
                    // (ASYNC-GENERIC-CLOSURE-FRAME-001).
                    let laidOutPositions =
                        laidOut
                        |> List.map (fun (block, instructions) ->
                            let moved =
                                instructions
                                |> List.indexed
                                |> List.choose (fun (index, (instruction, origin)) ->
                                    match instruction with
                                    | MirSuspendPoint _ -> None
                                    | _ -> Some(origin, index))

                            block.Id, Map.ofList ((block.Instructions.Length, instructions.Length) :: moved))
                        |> Map.ofList

                    let laidOutSite (site: MirClosureSite) =
                        Map.tryFind site.Block laidOutPositions
                        |> Option.bind (Map.tryFind site.Position)
                        |> Option.map (fun position -> { site with Position = position })

                    // A site that names no laid-out instruction fails closed here, located at
                    // its await point, before codegen reads the frame.
                    let unplaced =
                        planned
                        |> List.tryPick (fun point ->
                            point.FrameClosureSites
                            |> List.tryFind (laidOutSite >> Option.isNone)
                            |> Option.map (fun site -> point, site))

                    match unplaced with
                    | Some(point, site) ->
                        Error
                            $"MIR051 frame closure site {BlockId.value site.Block}:{site.Position}:{site.Ordinal} of await point {point.Point} names no laid-out position in function #{FunctionId.value function'.FunctionId}"
                    | None ->
                        let planned =
                            planned
                            |> List.map (fun point ->
                                { point with
                                    FrameClosureSites = point.FrameClosureSites |> List.choose laidOutSite })

                        Ok(
                            { function' with
                                AwaitPlan = planned
                                Blocks =
                                    laidOut
                                    |> List.map (fun (block, instructions) ->
                                        { block with
                                            Instructions = instructions |> List.map fst }) },
                            origins
                        )))
        |> List.fold
            (fun state next ->
                state
                |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map (fun results -> results |> List.rev |> List.map fst, results |> List.collect snd)
