// What this file is:
// MirReclaimPlan owns the storage-reclaim plan of one MIR body (PERF-VERIFY-001 T3.3): which
// storage owner is reclaimed where, and which owners are available before each position.
// What it does:
// Computes the locals a body borrows rather than owns, the live set after every scope end
// (backward liveness), the available owners before every instruction and terminator (forward,
// intersecting at joins), and from them the reclaims before scope ends, owner overwrites and
// field stores, at fail, panic and return exits, at goto edges and on branch edges that leave a
// join without an owner. A body before defer expansion supplies the values of its planned
// cleanup executions per position (MirDeferPlan): they read and retire what Primitive's calls
// read and retire at the same point, so storage a deferred thunk reads stays live to its exit.
// It also owns the joint planned events of a body before Primitive (the planned executions and
// reclaims), their instructions in Primitive's order, and the locals they read (R23).
// It owns the exit spill too: spillExit evaluates an exit's returned or failed value into a fresh
// local before the exit's reclaims when that value reads a reclaimed local in place, and
// unspilled is its inverse for the borrow solve, which reads each recorded spill
// (MirFunction.ExitSpills) of that exact form as the exit value itself (VC1).
// Why and how:
// One producer serves both readers (ruling R10, R29): the SemanticGeneric borrow solve models
// each planned reclaim at its own point (BorrowAccesses.withPlannedPoints), and
// MirTransforms.addReclaims inserts the reclaims of the expanded Specialized body from the plan.
// The plan is a pure function of the body and its facts; it is recomputed where it is consumed.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirReclaimPlan =
    /// Where planned reclaims run in Primitive MIR: before an instruction, appended to the
    /// block before its terminator (an exit or a goto edge), or on a branch's yes or no edge.
    [<RequireQualifiedAccess>]
    type ReclaimSite =
        | Before of int
        | AtEnd
        | OnBranch of bool

    /// The ordinal of a branch's yes or no edge among its terminator's edges
    /// (MirTerminator.successors: the yes target, then the no target).
    let branchEdgeOrdinal taken = if taken then 0 else 1

    type ReclaimPlan =
        {
            /// Each site's reclaims, in insertion order.
            Reclaims: Map<BlockId * ReclaimSite, MirRollbackPlace list>
            /// The owners available before each instruction of a reached block.
            BeforeInstruction: IReadOnlyDictionary<BlockId * int, Set<LocalId>>
            /// The owners available before each reached block's terminator.
            BeforeTerminator: IReadOnlyDictionary<BlockId, Set<LocalId>>
        }

    type ReclaimFacts =
        {
            StorageOwnerTypes: Set<TypeId>
            RequiresCleanup: TypeId -> bool
            /// The locals the body borrows (borrowedLocals): never this body's owners.
            Borrowed: Set<LocalId>
            /// The values of the planned cleanup executions at a position of a body before defer
            /// expansion (instruction index, or the instruction count for the terminator), in
            /// order; none after expansion, where they are ordinary instructions.
            Planned: BlockId -> int -> MirValue list
        }

    /// What the planned events of a body before Primitive read (PERF-VERIFY-001 T3.2, T3.3,
    /// rulings R23, R31): the verification's work callback, which charges every plan walk over a
    /// body, and catalog-level facts: the storage-owner types and the cleanup query (products
    /// over the type definitions, uncharged like the relation catalog), the Copy predicate, the
    /// type definitions and each function's aggregate projection stores.
    type PlannedEventFacts =
        { CheckWork: unit -> unit
          Unit: TypeId
          StorageOwnerTypes: Lazy<Set<TypeId>>
          RequiresCleanup: Lazy<TypeId -> bool>
          IsCopy: TypeId -> bool
          Definitions: Map<TypeId, MirTypeDefinition>
          MovingStores: FunctionId -> Set<BlockId * int> }

    let rec private borrowedProjectionRoot (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirField(receiver, _)
        | MirCasePayload(receiver, _, _, _)
        | MirBinary(receiver, MirFixedArrayIndex, _)
        | MirUnary(MirViewRead, receiver)
        | MirOpaquePack(_, receiver)
        | MirErasedPack(_, _, receiver)
        | MirTransfer(false, _, receiver) -> borrowedProjectionRoot receiver
        | _ -> None

    /// Whether a stored value borrows: a projection of a borrowed local, or a lent write token.
    let borrowedStoredValue definitions borrowed movesDescriptor value =
        (borrowedProjectionRoot value
         |> Option.exists (fun root -> Set.contains root borrowed))
        || (not movesDescriptor && MirFacts.lendsHeldWriteToken definitions false value)

    /// The locals a body borrows: Look parameters and Change roots of a borrowed type, and
    /// every local of a borrowed type stored from a borrowed projection or a lent write
    /// token (an aggregate projection store in `movingStores` moves its descriptor).
    let borrowedLocals
        expectedPhase
        (genericParameterTypes: Set<TypeId>)
        (isCopy: TypeId -> bool)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (movingStores: Set<BlockId * int>)
        (function': MirFunction)
        =
        let localTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ (function'.Blocks
               |> List.collect (fun block ->
                   block.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                       | _ -> None)))
            |> Map.ofList

        let isBorrowedType typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirView _)
            | Some(MirMutView _) -> true
            | _ -> not (isCopy typeId)

        // A Look parameter of an unproven type parameter is borrowed like a non-Copy
        // value, and so is a local bound to one (GC4); a `requires T: Copy` bound proves
        // the value Copy, so a binding of it is a copy.
        let direct =
            function'.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Look && isBorrowedType parameter.Type then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        let changeRoots =
            function'.Parameters
            |> List.choose (fun parameter ->
                if
                    parameter.Mode = Change
                    && isBorrowedType parameter.Type
                    && not (expectedPhase = SemanticGeneric && genericParameterTypes.Contains parameter.Type)
                then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        let stores =
            function'.Blocks
            |> List.collect (fun block ->
                block.Instructions
                |> List.indexed
                |> List.choose (fun (index, instruction) ->
                    match instruction with
                    | MirSnapshotLocal(local, value)
                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                        Some(local, value, movingStores.Contains(block.Id, index))
                    | _ -> None))

        let mutable borrowed = Set.union direct changeRoots
        let mutable changed = true

        while changed do
            changed <- false

            for local, value, movesDescriptor in stores do
                if
                    borrowedStoredValue typeDefinitions borrowed movesDescriptor value
                    && Map.tryFind local localTypes |> Option.exists isBorrowedType
                then
                    let next = Set.add local borrowed

                    if next <> borrowed then
                        borrowed <- next
                        changed <- true

        borrowed

    /// The owners a value retires: a retiring transfer or Take pass of a local or of one of
    /// its fields, in evaluation order (a callable's arguments before its receiver).
    let retirements (checkWork: unit -> unit) available (value: MirValue) =
        let rec visit available (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirTransfer(true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
            | MirTransfer(true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) -> Set.remove local available
            | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
            | MirPass(_, Take, true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) ->
                Set.remove local available
            // Preserve the callable's argument-before-receiver work order.
            | MirCallableCall(callable, values) -> visit (List.fold visit available values) callable
            | _ -> MirValue.children value |> List.fold visit available

        visit available value

    let retireArguments checkWork available arguments =
        arguments |> List.fold (retirements checkWork) available

    // Reclaim liveness: a local is live after an instruction when a later instruction, planned
    // execution or terminator reads it before declaring it again. Each position's read set is
    // built once (one charge per value node) and each block folds them into a gen/kill transfer,
    // live-in = gen ∪ (live-out − kill), equal to folding the block's reads backward from
    // live-out. The fixpoint visits every block once in reverse order and again only when a
    // successor's live-in changed (one charge per block visit). The transfer is monotone and
    // every live-in starts empty, so any such fair iteration reaches the one least fixpoint. One
    // backward sweep per block then records the live set after every scope end.
    /// The locals a value reads (every `MirLoadLocal` in it).
    let rec valueReads checkWork (value: MirValue) =
        checkWork ()

        match value.Kind with
        | MirLoadLocal local -> Set.singleton local
        | _ -> MirValue.children value |> List.map (valueReads checkWork) |> Set.unionMany

    let private scopeEndLiveness checkWork (planned: BlockId -> int -> MirValue list) (function': MirFunction) =
        let reads = valueReads checkWork

        let readBefore live (declared: LocalId option, read: Set<LocalId>) =
            let live =
                match declared with
                | Some local -> Set.remove local live
                | None -> live

            Set.union read live

        let summaries =
            function'.Blocks
            |> List.map (fun block ->
                let instructions = Array.ofList block.Instructions

                let instructionReads =
                    instructions
                    |> Array.mapi (fun index instruction ->
                        MirInstruction.declaration instruction
                        |> Option.map (fun (local, _, _) -> local),
                        (planned block.Id index @ MirInstruction.values instruction)
                        |> List.map reads
                        |> Set.unionMany)

                let terminatorReads =
                    (planned block.Id instructions.Length
                     @ MirTerminator.blockValues block.Terminator)
                    |> List.map reads
                    |> Set.unionMany

                let gen =
                    Array.foldBack (fun read live -> readBefore live read) instructionReads terminatorReads

                let kill = instructionReads |> Array.choose fst |> Set.ofArray
                block, instructions, instructionReads, terminatorReads, gen, kill)

        let liveIn = Dictionary<BlockId, Set<LocalId>>()

        let liveOut (block: MirBlock) =
            MirTerminator.blockSuccessors block.Terminator
            |> List.choose (fun target ->
                match liveIn.TryGetValue target with
                | true, live -> Some live
                | _ -> None)
            |> Set.unionMany

        let predecessors = Dictionary<BlockId, ResizeArray<int>>()

        let summaries = Array.ofList summaries

        summaries
        |> Array.iteri (fun index (block, _, _, _, _, _) ->
            for target in MirTerminator.blockSuccessors block.Terminator do
                match predecessors.TryGetValue target with
                | true, sources -> sources.Add index
                | _ -> predecessors[target] <- ResizeArray [ index ])

        // Every block is visited once in reverse order; a block is visited again only when the
        // live-in of a successor changed after its last visit.
        let pending = Queue<int>([ summaries.Length - 1 .. -1 .. 0 ])
        let queued = HashSet<int>(pending)

        while pending.Count > 0 do
            let index = pending.Dequeue()
            queued.Remove index |> ignore
            let block, _, _, _, gen, kill = summaries[index]
            checkWork ()
            let live = Set.union gen (Set.difference (liveOut block) kill)

            match liveIn.TryGetValue block.Id with
            | true, known when known = live -> ()
            | _ ->
                liveIn[block.Id] <- live

                match predecessors.TryGetValue block.Id with
                | true, sources ->
                    for source in sources do
                        if queued.Add source then
                            pending.Enqueue source
                | _ -> ()

        let liveAfter = Dictionary<BlockId * int, Set<LocalId>>()

        for block, instructions, instructionReads, terminatorReads, _, _ in summaries do
            let mutable live = Set.union (liveOut block) terminatorReads

            for index in instructions.Length - 1 .. -1 .. 0 do
                if (MirInstruction.storageEnd instructions[index]).IsSome then
                    liveAfter[(block.Id, index)] <- live

                live <- readBefore live instructionReads[index]

        liveAfter

    // The owners a block's terminator passes to each successor, in successor order (merge
    // order is the old propagation order).
    let private terminatorEdges checkWork (available: Set<LocalId>) terminator =
        let retirements = retirements checkWork
        let retireArguments = retireArguments checkWork

        match terminator with
        | Some(MirInvoke(_, arguments, success, failure)) ->
            let next = retireArguments available arguments
            [ success, next; failure, next ]
        | Some(MirBoxCreate(_, _, arguments, success, failure, initialization))
        | Some(MirSystemBoxAllocate(_, _, arguments, success, failure, initialization)) ->
            let next = retireArguments available arguments

            MirInitializationPlan.successors success failure initialization
            |> List.map (fun target -> target, next)
        | Some(MirListReserve(receiver, additional, success, failure))
        | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
            let next = retirements (retirements available receiver) additional
            [ success, next; failure, next ]
        | Some(MirSmallListAdd(receiver, added, success, failure)) ->
            let next = retirements available receiver
            [ success, retirements next added; failure, next ]
        | Some(MirSmallListSet(receiver, index, value, success, failure)) ->
            let next = retirements (retirements available receiver) index
            [ success, retirements next value; failure, next ]
        | Some(MirCheckedBinary(left, _, right, _, success, panic)) ->
            let next = retirements (retirements available left) right
            [ success, next; panic, next ]
        | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, success, failure, _, _)) ->
            let next = retirements (retirements available left) right
            [ success, next; failure, next ]
        | Some(MirCheckedRefCount(_, operand, _, success, panic)) ->
            let next = retirements available operand
            [ success, next; panic, next ]
        | Some(MirInvokeNoPanic(_, arguments, success)) -> [ success, retireArguments available arguments ]
        | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, success, _)) ->
            [ success, retireArguments available arguments ]
        | Some(MirInvokePanic(_, arguments, success, panic)) ->
            let next = retireArguments available arguments
            [ success, next; panic, next ]
        | Some(MirInvokeFailurePanic(_, arguments, success, failure, panic)) ->
            let next = retireArguments available arguments
            [ success, next; failure, next; panic, next ]
        | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) ->
            let next = retireArguments (retirements available callable) arguments

            success :: (failure |> Option.toList) @ (panic |> Option.toList)
            |> List.map (fun target -> target, next)
        | Some(MirTryResult(value, _, success, _, failure)) ->
            let next = retirements available value
            [ success, next; failure, next ]
        | Some(MirBranch(value, yes, no)) ->
            let next = retirements available value
            [ yes, next; no, next ]
        | Some(MirGoto target) -> [ target, available ]
        | _ -> []

    // The availability products of one body: each reached block's incoming owners, and the
    // owners before each of its instructions and before its terminator.
    type private Availability =
        { Incoming: Dictionary<BlockId, Set<LocalId>>
          BeforeTerminator: Dictionary<BlockId, Set<LocalId>>
          BeforeInstruction: Dictionary<BlockId * int, Set<LocalId>> }

    // The owners one instruction leaves available. A scope end retires its owner only when
    // the local is dead after it (`reclaimedAtScopeEnd`).
    let private instructionAvailability
        checkWork
        (facts: ReclaimFacts)
        (localTypes: Map<LocalId, TypeId>)
        reclaimedAtScopeEnd
        (blockId: BlockId)
        index
        available
        instruction
        =
        match instruction with
        | MirDeclareLocal(local, _, _) -> Set.remove local available
        | MirSnapshotLocal(local, value)
        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
            let available = retirements checkWork available value

            if
                not (facts.Borrowed.Contains local)
                && (Map.tryFind local localTypes |> Option.exists facts.StorageOwnerTypes.Contains)
            then
                Set.add local available
            else
                available
        | MirStoreField(_, _, value) -> retirements checkWork available value
        | MirEvaluate value -> retirements checkWork available value
        | MirRetireLocal(local, _) -> Set.remove local available
        | MirStorageDead local when reclaimedAtScopeEnd blockId index local -> Set.remove local available
        | MirStorageDead _ -> available
        | MirStorageReclaim place when place.FieldPath.IsEmpty -> Set.remove place.Root available
        | MirStorageReclaim _
        | MirRegisterCleanup _
        | MirCancellationSnapshot _
        | MirSuspendPoint _
        | MirRunCleanups _
        | MirReserveArgument _
        | MirReleaseArgument _ -> available

    // The forward availability fixpoint: a Take or Change parameter of a storage-owner type is
    // available at entry; joins intersect. A position's planned executions retire what their
    // Primitive calls retire, before the position's own instruction or terminator.
    let private availability
        checkWork
        (facts: ReclaimFacts)
        (localTypes: Map<LocalId, TypeId>)
        reclaimedAtScopeEnd
        (function': MirFunction)
        =
        let state =
            { Incoming = Dictionary()
              BeforeTerminator = Dictionary()
              BeforeInstruction = Dictionary() }

        let queue = Queue<BlockId>()
        let entry = function'.Blocks.Head.Id

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        // A Take parameter's owner is this body's; a Change parameter's lent place holds the
        // caller's owner until the body moves it out (GC4), and a store restores it. Tracking
        // both means an overwrite reclaims only a present value, never a moved-out one (A40).
        state.Incoming[entry] <-
            function'.Parameters
            |> List.choose (fun parameter ->
                if
                    (parameter.Mode = Take || parameter.Mode = Change)
                    && facts.StorageOwnerTypes.Contains parameter.Type
                then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        queue.Enqueue entry

        let merge target available =
            match state.Incoming.TryGetValue target with
            | true, known ->
                let next = Set.intersect known available

                if next <> known then
                    state.Incoming[target] <- next
                    queue.Enqueue target
            | _ ->
                state.Incoming[target] <- available
                queue.Enqueue target

        let planned blockId index available =
            facts.Planned blockId index |> List.fold (retirements checkWork) available

        while queue.Count > 0 do
            checkWork ()
            let block = blocks[queue.Dequeue()]
            let mutable available = state.Incoming[block.Id]

            for index, instruction in block.Instructions |> List.indexed do
                checkWork ()
                available <- planned block.Id index available
                state.BeforeInstruction[(block.Id, index)] <- available

                available <-
                    instructionAvailability
                        checkWork
                        facts
                        localTypes
                        reclaimedAtScopeEnd
                        block.Id
                        index
                        available
                        instruction

            available <- planned block.Id block.Instructions.Length available
            state.BeforeTerminator[block.Id] <- available

            for target, next in terminatorEdges checkWork available block.Terminator do
                merge target next

        state

    // The reclaim one instruction is preceded by: a scope end of an available owner that is dead
    // after it, an overwrite of an available owner, and a field store of a storage owner that
    // needs no cleanup (a MustDrop value's admitted field store owns nothing).
    let private instructionReclaims
        (facts: ReclaimFacts)
        (changedParameters: Set<LocalId>)
        (localTypes: Map<LocalId, TypeId>)
        reclaimedAtScopeEnd
        (blockId: BlockId)
        index
        (before: Set<LocalId>)
        instruction
        =
        match instruction with
        | MirStorageDead local when
            before.Contains local
            && reclaimedAtScopeEnd blockId index local
            && not (changedParameters.Contains local)
            ->
            [ { Root = local
                FieldPath = []
                Type = localTypes[local] } ]
        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) when
            facts.StorageOwnerTypes.Contains value.Type && before.Contains local
            ->
            [ { Root = local
                FieldPath = []
                Type = value.Type } ]
        | MirStoreField(local, path, value) when
            facts.StorageOwnerTypes.Contains value.Type
            && not (facts.RequiresCleanup value.Type)
            ->
            [ { Root = local
                FieldPath = path
                Type = value.Type } ]
        | _ -> []

    // The reclaims at a block's end and on its edges. Exits reclaim every available owner,
    // latest declared first; a Change parameter's owner is the caller's at an exit, but on an
    // edge into a join that drops it (moved out on another path) its present value is this
    // body's to reclaim, since the body must restore the place before it exits (GC4).
    let private terminatorReclaims
        checkWork
        (facts: ReclaimFacts)
        (changedParameters: Set<LocalId>)
        (localTypes: Map<LocalId, TypeId>)
        order
        (state: Availability)
        (block: MirBlock)
        (available: Set<LocalId>)
        =
        let reclaimsWith includeChanged keep =
            order
            |> List.rev
            |> List.choose (fun local ->
                if keep local && (includeChanged || not (changedParameters.Contains local)) then
                    Some
                        { Root = local
                          FieldPath = []
                          Type = localTypes[local] }
                else
                    None)

        // The owners an edge carries into `target` that the join there does not keep.
        let droppedAt (available: Set<LocalId>) target local =
            available.Contains local && not (state.Incoming[target].Contains local)

        match block.Terminator with
        | Some(MirReturn value)
        | Some(MirFail value) ->
            let available = retirements checkWork available value

            // The returned owner leaves with its backing, whether the exit reads its local or
            // transfers it without retiring it (the success value of a `catch` over a MustDrop
            // Box.Create, BOX-TAKE-PAYLOAD-001).
            let available =
                match value.Kind with
                | MirLoadLocal local
                | MirTransfer(_, _, { Kind = MirLoadLocal local }) when facts.StorageOwnerTypes.Contains value.Type ->
                    Set.remove local available
                | _ -> available

            [ ReclaimSite.AtEnd, reclaimsWith false available.Contains ]
        | Some MirPanic -> [ ReclaimSite.AtEnd, reclaimsWith false available.Contains ]
        | Some(MirGoto target) -> [ ReclaimSite.AtEnd, reclaimsWith true (droppedAt available target) ]
        | Some(MirBranch(condition, yes, no)) ->
            let available = retirements checkWork available condition

            [ ReclaimSite.OnBranch true, reclaimsWith true (droppedAt available yes)
              ReclaimSite.OnBranch false, reclaimsWith true (droppedAt available no) ]
        | _ -> []

    /// The body's locals with their types, parameters first.
    let localTypes (function': MirFunction) =
        (function'.Parameters
         |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
        @ (function'.Blocks
           |> List.collect _.Instructions
           |> List.choose (function
               | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
               | _ -> None))
        |> Map.ofList

    /// The body's locals in declaration order, parameters first: reclaims run latest first.
    let declarationOrder (function': MirFunction) =
        (function'.Parameters |> List.map _.LocalId)
        @ (function'.Blocks
           |> List.collect _.Instructions
           |> List.choose (function
               | MirDeclareLocal(local, _, _) -> Some local
               | _ -> None))

    /// Whether any reclaim can exist: a local or a stored field of a storage-owner type.
    let hasStorageOwners (storageOwnerTypes: Set<TypeId>) (function': MirFunction) =
        function'.Parameters
        |> List.exists (fun parameter -> storageOwnerTypes.Contains parameter.Type)
        || function'.Blocks
           |> List.exists (fun block ->
               block.Instructions
               |> List.exists (function
                   | MirDeclareLocal(_, _, typeId) -> storageOwnerTypes.Contains typeId
                   | MirStoreField(_, _, value) -> storageOwnerTypes.Contains value.Type
                   | _ -> false))

    /// The reclaim plan of one body. Instruction reclaims are planned in every block (a field
    /// store's reclaim is unconditional); end and edge reclaims in every reached block.
    let plan checkWork (facts: ReclaimFacts) (function': MirFunction) : ReclaimPlan =
        let changedParameters =
            function'.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Change then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        let localTypes = localTypes function'
        let order = declarationOrder function'

        // A scope end reclaims its owner only when no later instruction reads the local
        // before it is declared again: an owner whose cleanup runs after its scope end (a
        // `for` loop's iterator, dropped at the function's exit) is retired by that cleanup.
        let liveAfterScopeEnd = scopeEndLiveness checkWork facts.Planned function'

        let reclaimedAtScopeEnd (blockId: BlockId) index local =
            not (liveAfterScopeEnd[(blockId, index)].Contains local)

        let state = availability checkWork facts localTypes reclaimedAtScopeEnd function'

        let reclaims =
            [ for block in function'.Blocks do
                  for index, instruction in List.indexed block.Instructions do
                      let before =
                          match state.BeforeInstruction.TryGetValue((block.Id, index)) with
                          | true, available -> available
                          | _ -> Set.empty

                      match
                          instructionReclaims
                              facts
                              changedParameters
                              localTypes
                              reclaimedAtScopeEnd
                              block.Id
                              index
                              before
                              instruction
                      with
                      | [] -> ()
                      | places -> yield (block.Id, ReclaimSite.Before index), places

                  match state.BeforeTerminator.TryGetValue block.Id with
                  | true, available ->
                      for site, places in
                          terminatorReclaims checkWork facts changedParameters localTypes order state block available do
                          if not places.IsEmpty then
                              yield (block.Id, site), places
                  | _ -> () ]
            |> Map.ofList

        { Reclaims = reclaims
          BeforeInstruction = state.BeforeInstruction
          BeforeTerminator = state.BeforeTerminator }

    /// The reclaim plan of a body before defer expansion (MirDeferPlan): availability and
    /// liveness over the values Primitive MIR evaluates at each position
    /// (MirDeferPlan.expandedValues), with each site's planned executions before it; the
    /// borrowed locals are those of that body (`borrowedOf`).
    let beforeExpansion
        checkWork
        unitType
        (storageOwnerTypes: Set<TypeId>)
        requiresCleanup
        (borrowedOf: MirFunction -> Set<LocalId>)
        (deferPlan: MirDeferPlan.DeferPlan)
        (executions: Map<BlockId * int, MirValue list>)
        (function': MirFunction)
        =
        let expanded = MirDeferPlan.expandedValues checkWork unitType deferPlan function'

        plan
            checkWork
            { StorageOwnerTypes = storageOwnerTypes
              RequiresCleanup = requiresCleanup
              Borrowed = borrowedOf expanded
              Planned = fun blockId index -> Map.tryFind (blockId, index) executions |> Option.defaultValue [] }
            expanded

    /// The phase whose borrowed set reclaims read: reclaims are inserted into the Specialized body
    /// on its way to Primitive, where no type parameter remains, so no Change root of a
    /// type-parameter type is exempt (borrowedLocals' SemanticGeneric rule); the SemanticGeneric
    /// solve plans the same reclaims (ruling R10).
    let reclaimPhase = Primitive

    /// The locals a body's reclaims treat as borrowed, not owned: the one builder reclaim
    /// insertion and the SemanticGeneric solve read (`movingStores`: the body's aggregate
    /// projection stores, which move their descriptor).
    let reclaimBorrowed isCopy definitions movingStores (function': MirFunction) =
        borrowedLocals reclaimPhase Set.empty isCopy definitions movingStores function'

    /// The planned-event facts over one type catalog.
    let plannedEventFacts
        checkWork
        (builtins: BuiltinTypes)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        isCopy
        movingStores
        : PlannedEventFacts =
        { CheckWork = checkWork
          Unit = builtins.Unit
          StorageOwnerTypes =
            lazy
                (MirStorageOwners.reachingWithWork
                    ignore
                    (definitions |> Map.values |> List.ofSeq)
                    (fixedArrays |> Map.values |> List.ofSeq))
          // A MustDrop value's only admitted field store owns nothing to reclaim
          // (MirTransforms.primitiveWithWork's query over the same definitions).
          RequiresCleanup =
            lazy
                (MirFacts.cleanupQuery
                    builtins
                    { Definitions = definitions
                      TypeApplications = Map.empty
                      ApplicationTemplates = Map.empty
                      ConstructorTemplates = Map.empty
                      Templates = Map.empty
                      FixedArrays = fixedArrays })
          IsCopy = isCopy
          Definitions = definitions
          MovingStores = movingStores }

    /// The planned cleanup executions (Primitive call forms, by site position: an instruction
    /// index, or the instruction count for the unwinding terminator) and storage reclaims of a
    /// body before Primitive. A body that registers no cleanup and has no storage owner has
    /// none; a body whose defer plan has a problem gets none (defer expansion rejects it in every
    /// mode).
    let plannedEvents (facts: PlannedEventFacts) (function': MirFunction) =
        let storageOwnerTypes = facts.StorageOwnerTypes.Value
        let owners = hasStorageOwners storageOwnerTypes function'

        if not owners && not (MirDeferPlan.registersCleanups function') then
            Map.empty, Map.empty
        else
            let plan = MirDeferPlan.plan facts.CheckWork function'

            if plan.Problem.IsSome then
                Map.empty, Map.empty
            else
                let executions =
                    MirDeferPlan.executionValues facts.CheckWork facts.Unit storageOwnerTypes.Contains plan function'

                let borrowedOf (body: MirFunction) =
                    reclaimBorrowed facts.IsCopy facts.Definitions (facts.MovingStores body.FunctionId) body

                executions,
                if owners then
                    (beforeExpansion
                        facts.CheckWork
                        facts.Unit
                        storageOwnerTypes
                        facts.RequiresCleanup.Value
                        borrowedOf
                        plan
                        executions
                        function')
                        .Reclaims
                else
                    Map.empty

    /// The planned instructions of a body before Primitive, in Primitive's order, as
    /// MirFacts.withPlannedPoints places them: at each position (an instruction index, or the
    /// instruction count for the terminator) the planned executions' call forms, then the
    /// reclaims before that instruction (at the terminator: the end reclaims, after the
    /// unwinding executions); on each branch edge, by its ordinal, that edge's reclaims.
    let plannedInstructions
        (executions: Map<BlockId * int, MirValue list>)
        (reclaims: Map<BlockId * ReclaimSite, MirRollbackPlace list>)
        (function': MirFunction)
        =
        let reclaimsAt site =
            Map.tryFind site reclaims
            |> Option.defaultValue []
            |> List.map MirStorageReclaim

        let executionsAt position =
            Map.tryFind position executions
            |> Option.defaultValue []
            |> List.map MirEvaluate

        [ for block in function'.Blocks do
              for index in 0 .. block.Instructions.Length - 1 do
                  yield
                      (block.Id, index),
                      executionsAt (block.Id, index) @ reclaimsAt (block.Id, ReclaimSite.Before index)

              let terminator = block.Id, block.Instructions.Length
              yield terminator, executionsAt terminator @ reclaimsAt (block.Id, ReclaimSite.AtEnd) ],
        [ for block in function'.Blocks do
              for taken in [ true; false ] do
                  yield
                      (block.Id, block.Instructions.Length),
                      branchEdgeOrdinal taken,
                      reclaimsAt (block.Id, ReclaimSite.OnBranch taken) ]

    // PERF-VERIFY-001 R23, R29: the locals the planned cleanup executions and storage reclaims
    // of a body before Primitive read, in the coordinates of that body, for MirAsync.plan's
    // await liveness. `exitUses[(b, Some s)]`: read on the edge b -> s (a goto edge's end
    // reclaims, a branch edge's reclaims); `exitUses[(b, None)]`: read when the function exits
    // through b's terminator (the unwinding executions before a fail or panic, the end
    // reclaims of a return, fail or panic). `pointUses[(b, i)]`: read immediately before
    // position i (the executions of the `MirRunCleanups` at i, the reclaims before
    // instruction i). An execution reads the locals its Primitive call form loads; a reclaim
    // reads its place's root. A body with no planned event gives two empty maps.
    let plannedUses
        (facts: PlannedEventFacts)
        : MirFunction -> Map<BlockId * BlockId option, Set<LocalId>> * Map<BlockId * int, Set<LocalId>> =
        fun function' ->
            let executions, reclaims = plannedEvents facts function'

            let add key locals uses =
                if Set.isEmpty locals then
                    uses
                else
                    uses
                    |> Map.change key (function
                        | Some known -> Some(Set.union known locals)
                        | None -> Some locals)

            let roots (places: MirRollbackPlace list) = places |> List.map _.Root |> Set.ofList

            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let exitUses, pointUses =
                executions
                |> Map.fold
                    (fun (exitUses, pointUses) (blockId, index) values ->
                        let read = values |> List.map (valueReads facts.CheckWork) |> Set.unionMany

                        if index = blocks[blockId].Instructions.Length then
                            add (blockId, None) read exitUses, pointUses
                        else
                            exitUses, add (blockId, index) read pointUses)
                    (Map.empty, Map.empty)

            reclaims
            |> Map.fold
                (fun (exitUses, pointUses) (blockId, site) places ->
                    let read = roots places

                    // End reclaims are planned at exits (no successor) and goto edges (one); edge
                    // reclaims at branches, whose successors are the yes and the no target.
                    let successors = MirTerminator.blockSuccessors blocks[blockId].Terminator

                    match site with
                    | ReclaimSite.Before index -> exitUses, add (blockId, index) read pointUses
                    | ReclaimSite.AtEnd -> add (blockId, List.tryExactlyOne successors) read exitUses, pointUses
                    | ReclaimSite.OnBranch taken ->
                        add (blockId, Some successors[branchEdgeOrdinal taken]) read exitUses, pointUses)
                (exitUses, pointUses)

    /// An exit whose value reads in place a local the exit reclaims (a direct `return it.Next()`):
    /// `spill`, a fresh local, takes the value before the exit's `reclaims`, and the exit returns
    /// or fails with it, so the exit never reads reclaimed storage. MirTransforms.addReclaims
    /// records `spill` in the function's ExitSpills; `unspilled` is the inverse the solve reads.
    let spillExit (spill: LocalId) (block: MirBlock) (value: MirValue) (reclaims: MirInstruction list) exit =
        { block with
            Instructions =
                block.Instructions
                @ [ MirDeclareLocal(spill, false, value.Type); MirInitializeLocal(spill, value) ]
                @ reclaims
            Terminator =
                Some(
                    exit
                        { Kind = MirLoadLocal spill
                          Type = value.Type }
                ) }

    /// The body as the borrow solve reads it (MirBorrow.collectBoundaryLoans): each exit
    /// spillExit spilled evaluates its value in the terminator again, after the exit's reclaims,
    /// which is the form the SemanticGeneric solve checked with those reclaims at planned points.
    /// So a spill local is read as the exit value itself and every verification mode reaches the
    /// same verdict (VC1). The spill's initialization becomes its storage end, so every
    /// instruction keeps its position (point ids and witness locations). Only a local the
    /// function records in ExitSpills, in spillExit's exact form, is resolved; any other exit is
    /// read as it stands.
    let unspilled (function': MirFunction) =
        if function'.ExitSpills.IsEmpty then
            function'
        else
            let spills = Set.ofList function'.ExitSpills

            // The position and value of a recorded spill's initialization, in spillExit's form: it
            // directly follows the spill's immutable declaration, and only the exit's reclaims
            // follow it.
            let spilledValue (instructions: MirInstruction array) spill =
                instructions
                |> Array.tryFindIndex (fun instruction ->
                    instruction.IsMirInitializeLocal
                    && MirInstruction.wholeDefinition instruction |> Option.exists (fst >> (=) spill))
                |> Option.filter (fun index ->
                    index > 0
                    && MirInstruction.declaration instructions[index - 1]
                       |> Option.exists (fun (local, mutable', _) -> local = spill && not mutable')
                    && instructions[index + 1 ..] |> Array.forall _.IsMirStorageReclaim)
                |> Option.bind (fun index ->
                    MirInstruction.wholeDefinition instructions[index]
                    |> Option.map (fun (_, value) -> index, value))

            let unspill (block: MirBlock) =
                block.Terminator
                |> Option.filter (fun terminator -> terminator.IsMirReturn || terminator.IsMirFail)
                |> Option.bind (fun terminator ->
                    MirTerminator.values terminator
                    |> List.tryExactlyOne
                    |> Option.filter _.Kind.IsMirLoadLocal
                    |> Option.bind MirValue.argumentWindowRoot
                    |> Option.filter spills.Contains
                    |> Option.bind (fun spill ->
                        let instructions = Array.ofList block.Instructions

                        spilledValue instructions spill
                        |> Option.map (fun (index, value) ->
                            instructions[index] <- MirStorageDead spill

                            { block with
                                Instructions = List.ofArray instructions
                                Terminator =
                                    Some(
                                        if terminator.IsMirReturn then
                                            MirReturn value
                                        else
                                            MirFail value
                                    ) })))
                |> Option.defaultValue block

            { function' with
                Blocks = List.map unspill function'.Blocks
                ExitSpills = [] }
