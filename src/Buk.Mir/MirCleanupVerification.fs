// What this file is:
// MirCleanupVerification owns cleanup stack and retirement verification.
// What it does:
// Reconstructs cleanup exits and exact aggregate transfer coverage from raw instructions.
// Why and how:
// The verifier reconstructs cleanup stacks and exact product or sum retirement coverage from MIR. It checks disposition and storage obligations independently of the producer plans.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


// Aggregate retirement checks share the effective definitions and exact cleanup owners
// that the coordinator computed before transfer-placement rejection.
type internal MirRetirementFacts =
    { Builtins: BuiltinTypes
      Definitions: Map<TypeId, MirTypeDefinition>
      FixedArrays: Map<TypeId, MirFixedArray>
      ExactCleanupOwners: Set<TypeId>
      // Type parameters a `requires T: Copy` bound proves Copy (decision GC4).
      CopyBound: CopyBounds<TypeId> }

module internal MirCleanupVerification =
    open MirFacts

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

    let private borrowedStoredValue definitions borrowed movesDescriptor value =
        (borrowedProjectionRoot value
         |> Option.exists (fun root -> Set.contains root borrowed))
        || (not movesDescriptor && lendsHeldWriteToken definitions false value)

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

    // Whole-body borrowing is not permission to discard a fresh storage owner.
    // Reject mixed stores at admission, before reclaim insertion uses that fact.
    // Change roots are deliberately absent: replacing the caller's slot is valid.
    let private invalidBorrowedStorageStores definitions storageTypes sources (function': MirFunction) =
        let changeRoots =
            function'.Parameters
            |> List.filter (fun parameter -> parameter.Mode = Change)
            |> List.map _.LocalId
            |> Set.ofList

        let aliases = Set.difference sources changeRoots

        function'.Blocks
        |> List.exists (fun block ->
            block.Instructions
            |> List.exists (function
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value))
                | MirSnapshotLocal(local, value) ->
                    aliases.Contains local
                    && Set.contains value.Type storageTypes
                    && not (borrowedStoredValue definitions sources false value)
                | MirDeclareLocal _
                | MirStoreField _
                | MirEvaluate _
                | MirRetireLocal _
                | MirStorageDead _
                | MirStorageReclaim _
                | MirRegisterCleanup _
                | MirCancellationSnapshot _
                | MirSuspendPoint _
                | MirRunCleanups _
                | MirReserveArgument _
                | MirReleaseArgument _ -> false))

    let verifyCleanupFlow
        expectedPhase
        (boundaryTypes: MirBoundaryTypeFacts)
        (exactCleanupOwners: Set<TypeId>)
        (copyType: TypeId -> bool)
        (function': MirFunction)
        =
        let typeDefinitions = boundaryTypes.Definitions

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let incoming =
            Dictionary<BlockId, (CleanupId * MirCleanupAction) list * Set<LocalId>>()

        let queue = Queue<BlockId>()
        let registrations = HashSet<CleanupId>()
        let protectedAtExit = Dictionary<BlockId, Set<LocalId>>()
        let dischargedAtInstruction = Dictionary<BlockId * int, Set<LocalId>>()
        let mutable problem = None

        for block in function'.Blocks do
            for instruction in block.Instructions do
                match instruction with
                | MirRegisterCleanup(cleanupId, _) when expectedPhase <> Primitive && expectedPhase <> CodegenReady ->
                    if not (registrations.Add cleanupId) then
                        problem <- Some "MIR048 invalid cleanup registration"
                | MirRunCleanups cleanupIds when expectedPhase <> Primitive && expectedPhase <> CodegenReady ->
                    if cleanupIds.IsEmpty then
                        problem <- Some "MIR049 invalid cleanup run"
                | MirRegisterCleanup _
                | MirRunCleanups _ -> problem <- Some "MIR050 semantic cleanup reached primitive MIR"
                | _ -> ()

        let merge target stack cleaned =
            if blocks.ContainsKey target then
                match incoming.TryGetValue target with
                | true, (knownStack, _) when knownStack <> stack -> problem <- Some "MIR049 defer stack mismatch"
                | true, (knownStack, knownCleaned) ->
                    let merged = Set.union knownCleaned cleaned

                    if merged <> knownCleaned then
                        incoming[target] <- knownStack, merged
                        queue.Enqueue target
                | _ ->
                    incoming[target] <- stack, cleaned
                    queue.Enqueue target

        let rec valueLocals (value: MirValue) =
            let many values = values |> List.collect valueLocals

            match value.Kind with
            | MirLoadLocal local -> [ local ]
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _)
            | MirSumCase(_, _, values) -> many values
            | MirCallableCall(callable, values) -> many (callable :: values)
            | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirAwait nested
            | MirPass(_, _, _, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _, _) -> valueLocals nested
            | MirBinary(left, _, right) -> valueLocals left @ valueLocals right
            | MirProduct(_, fields) -> fields |> List.collect (snd >> valueLocals)
            | MirFixedArrayValue values -> many values
            | MirFixedArrayRepeat(value, _) -> valueLocals value
            | _ -> []

        // The local places a stored value holds, each with the type held: the value itself,
        // an aggregate constituent, a wrapped value, or a projection (held at the projected
        // type). A value computed from a local (a call, an operator, a Retain/Downgrade/
        // Upgrade claim) holds a fresh value, not the local (MIR052 below).
        let rec heldPlaces (value: MirValue) =
            let many values = values |> List.collect heldPlaces

            match value.Kind with
            | MirLoadLocal local -> [ local, value.Type ]
            | MirField(nested, _)
            | MirCasePayload(nested, _, _, _) -> heldPlaces nested |> List.map (fun (local, _) -> local, value.Type)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirFixedArrayRepeat(nested, _) -> heldPlaces nested
            | MirSumCase(_, _, values)
            | MirFixedArrayValue values -> many values
            | MirProduct(_, fields) -> fields |> List.map snd |> many
            | MirCall _
            | MirInterfaceCall _
            | MirCallableCall _
            | MirUnary((MirSharedRetain | MirSharedDowngrade | MirWeakUpgrade), _) -> []
            // Every other form (a read through a view, an operator) may yield the bits of a
            // local it reads: it holds each local it mentions at the value's type.
            | _ -> valueLocals value |> List.map (fun local -> local, value.Type)

        let rec retiredLocals (value: MirValue) =
            let many values = values |> List.collect retiredLocals

            match value.Kind with
            | MirTransfer(true, _, { Kind = MirLoadLocal local })
            | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> [ local ]
            | MirTransfer(true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) })
            | MirPass(_, Take, true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) -> [ local ]
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _)
            | MirSumCase(_, _, values) -> many values
            | MirCallableCall(callable, values) -> many (callable :: values)
            | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirAwait nested
            | MirPass(_, _, _, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _, _) -> retiredLocals nested
            | MirBinary(left, _, right) -> retiredLocals left @ retiredLocals right
            | MirProduct(_, fields) -> fields |> List.collect (snd >> retiredLocals)
            | MirFixedArrayValue values -> many values
            | MirFixedArrayRepeat(value, _) -> retiredLocals value
            | _ -> []

        let pinnedLocals stack =
            stack
            |> List.collect (fun (_, action) ->
                match action with
                | MirDeferredThunk(_, captures) -> captures |> List.map (fun (local, _, _, _) -> local)
                | MirStaticCleanup _
                | MirIntrinsicCleanup _
                | MirCallableCleanup _
                | MirStaticPlaceCleanup _
                | MirIntrinsicPlaceCleanup _
                | MirCallablePlaceCleanup _ -> [])
            |> Set.ofList

        let staticOwners stack =
            stack
            |> List.choose (function
                | _, MirStaticCleanup(owner, _, _)
                | _, MirIntrinsicCleanup(owner, _, _)
                | _, MirCallableCleanup(owner, _) -> Some owner
                | _, MirStaticPlaceCleanup(place, _)
                | _, MirIntrinsicPlaceCleanup(place, _)
                | _, MirCallablePlaceCleanup place -> Some place.Root
                | _ -> None)
            |> Set.ofList

        let dischargedOwners stack =
            stack
            |> List.collect (fun (_, action) ->
                match action with
                | MirStaticCleanup(owner, _, _)
                | MirIntrinsicCleanup(owner, _, _)
                | MirCallableCleanup(owner, _) -> [ owner ]
                | MirStaticPlaceCleanup(place, _)
                | MirIntrinsicPlaceCleanup(place, _)
                | MirCallablePlaceCleanup place -> [ place.Root ]
                | MirDeferredThunk(_, captures) ->
                    captures
                    |> List.choose (fun (local, mode, _, _) -> if mode = Take then Some local else None))
            |> Set.ofList

        let completeCleanupOwnerCarrier (value: MirValue) =
            match value.Kind, Map.tryFind value.Type typeDefinitions with
            | MirProduct(typeId, values), Some definition when
                typeId = value.Type
                && exactCleanupOwners.Contains typeId
                && (definition.Kind = MirStruct
                    || definition.Kind = MirViewStruct
                    || (match definition.Kind with
                        | MirTuple _ -> true
                        | _ -> false))
                && not definition.Fields.IsEmpty
                && definition.Fields.Length = values.Length
                && (values |> List.map fst |> Set.ofList) = (definition.Fields |> List.map _.FieldId |> Set.ofList)
                ->
                let fields =
                    definition.Fields
                    |> List.map (fun field -> field.FieldId, field.Type)
                    |> Map.ofList

                if
                    values
                    |> List.exists (fun (field, nested) -> Map.tryFind field fields <> Some nested.Type)
                then
                    None
                else
                    let carriers =
                        values
                        |> List.choose (fun (field, nested) ->
                            match nested.Kind with
                            | MirTransfer(true,
                                          cleanup,
                                          ({ Kind = MirField({ Kind = MirLoadLocal local
                                                               Type = owner },
                                                             projected) } as transferred)) when
                                owner = typeId && projected = field
                                ->
                                Some(field, local, cleanup, transferred)
                            | _ -> None)

                    match carriers with
                    | [ (field, local, cleanup, transferred) ] when
                        definition.Fields
                        |> List.filter (fun candidate -> candidate.FieldId <> field)
                        |> List.forall (fun candidate -> copyType candidate.Type)
                        ->
                        Some(field, local, cleanup, transferred)
                    | _ -> None
            | _ -> None

        let disarm allowCompleteOwnerCarrier stack cleanupId mode retires (passed: MirValue) =
            match mode, retires, passed.Kind with
            | Take, true, MirLoadLocal owner ->
                match stack |> List.tryFind (fun (id, _) -> id = cleanupId) with
                | Some(_, MirStaticCleanup(expectedOwner, ownerType, _))
                | Some(_, MirIntrinsicCleanup(expectedOwner, ownerType, _))
                | Some(_, MirCallableCleanup(expectedOwner, ownerType)) when
                    expectedOwner = owner && ownerType = passed.Type
                    ->
                    stack |> List.filter (fun (id, _) -> id <> cleanupId)
                | _ ->
                    problem <- Some "MIR052 invalid cleanup disarm"
                    stack
            | Take,
              true,
              MirField({ Kind = MirLoadLocal owner
                         Type = ownerType },
                       field) ->
                let exactSingleField =
                    Map.tryFind ownerType typeDefinitions
                    |> Option.exists (fun definition ->
                        (not (exactCleanupOwners.Contains ownerType) || allowCompleteOwnerCarrier)
                        && (definition.Fields
                            |> List.tryFind (fun candidate -> candidate.FieldId = field)
                            |> Option.exists (fun selected ->
                                selected.Type = passed.Type
                                && (definition.Fields
                                    |> List.filter (fun candidate -> candidate.FieldId <> field)
                                    |> List.forall (fun candidate -> copyType candidate.Type)))))

                match stack |> List.tryFind (fun (id, _) -> id = cleanupId) with
                | Some(_, MirStaticCleanup(expectedOwner, expectedType, _))
                | Some(_, MirIntrinsicCleanup(expectedOwner, expectedType, _))
                | Some(_, MirCallableCleanup(expectedOwner, expectedType)) when
                    exactSingleField && expectedOwner = owner && expectedType = ownerType
                    ->
                    stack |> List.filter (fun (id, _) -> id <> cleanupId)
                | _ ->
                    problem <- Some "MIR052 invalid cleanup disarm"
                    stack
            | _ ->
                problem <- Some "MIR052 invalid cleanup disarm"
                stack

        let rec evaluateValue stack (value: MirValue) =
            let evaluateMany values = values |> List.fold evaluateValue stack

            match value.Kind with
            | MirCall(_, arguments)
            | MirInterfaceCall(_, _, _, arguments, _) -> evaluateArguments stack arguments
            | MirCallableCall(callable, arguments) -> evaluateArguments (evaluateArguments stack [ callable ]) arguments
            | MirTransfer(retires, cleanup, nested) ->
                let stack = evaluateValue stack nested

                match cleanup with
                | Some cleanupId -> disarm false stack cleanupId Take retires nested
                | None -> stack
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirAwait nested -> evaluateValue stack nested
            | MirPass(_, _, _, Some _, _) ->
                problem <- Some "MIR052 cleanup disarm outside call entry"
                stack
            | MirPass(_, _, _, None, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _, _) -> evaluateValue stack nested
            | MirSumCase(_, _, values) -> evaluateMany values
            | MirClosedThunk(_, captures, _, _, _) -> evaluateArguments stack (captures |> List.map snd)
            | MirBinary(left, _, right) -> evaluateValue (evaluateValue stack left) right
            | MirProduct(_, fields) ->
                match completeCleanupOwnerCarrier value with
                | Some(carrierField, owner, cleanup, transferred) ->
                    fields
                    |> List.fold
                        (fun stack (field, nested) ->
                            if field <> carrierField then
                                evaluateValue stack nested
                            else
                                let stack = evaluateValue stack transferred

                                match cleanup with
                                | Some cleanupId -> disarm true stack cleanupId Take true transferred
                                | None when
                                    stack
                                    |> List.exists (fun (_, action) ->
                                        match action with
                                        | MirStaticCleanup(active, _, _)
                                        | MirIntrinsicCleanup(active, _, _)
                                        | MirCallableCleanup(active, _) -> active = owner
                                        | _ -> false)
                                    ->
                                    problem <- Some "MIR052 active cleanup owner transfers without disarm"
                                    stack
                                | None -> stack)
                        stack
                | None -> fields |> List.map snd |> List.fold evaluateValue stack
            | MirFixedArrayValue values -> values |> List.fold evaluateValue stack
            | MirFixedArrayRepeat(value, _) -> evaluateValue stack value
            | _ -> stack

        and evaluateArguments stack arguments =
            arguments
            |> List.fold
                (fun stack argument ->
                    match argument.Kind with
                    | MirPass(_, mode, retires, cleanup, passed) ->
                        let nestedCleanup =
                            match passed.Kind with
                            | MirTransfer(true, nested, _) -> nested
                            | _ -> None

                        let stack = evaluateValue stack passed

                        match cleanup with
                        | Some cleanupId when nestedCleanup <> Some cleanupId ->
                            disarm false stack cleanupId mode retires passed
                        | None -> stack
                        | Some _ -> stack
                    | _ ->
                        problem <- Some "MIR019 cleanup-flow call argument has no passing form"
                        stack)
                stack

        let evaluateInstruction stack =
            function
            | MirSnapshotLocal(_, value)
            | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
            | MirStoreField(_, _, value)
            | MirEvaluate value -> evaluateValue stack value
            | _ -> stack

        let evaluateTerminator stack =
            function
            | Some(MirInvoke(_, arguments, _, _))
            | Some(MirInvokeNoPanic(_, arguments, _))
            | Some(MirInvokePanic(_, arguments, _, _))
            | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _)) -> evaluateArguments stack arguments
            | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                evaluateArguments (evaluateArguments stack [ callable ]) arguments
            | Some(MirBoxCreate(_, _, arguments, _, _, _))
            | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) ->
                match arguments with
                | [ count; allocator; discharge; ({ Kind = MirCall _ } as initialize) ] ->
                    evaluateValue (evaluateArguments stack [ count; allocator; discharge ]) initialize
                | _ -> evaluateArguments stack arguments
            | Some(MirListReserve(receiver, additional, _, _))
            | Some(MirSystemListReserve(receiver, additional, _, _)) ->
                evaluateValue (evaluateValue stack receiver) additional
            | Some(MirCheckedBinary(left, MirListAddReserved, right, _, _, _)) ->
                evaluateArguments (evaluateValue stack left) [ right ]
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> evaluateValue (evaluateValue stack left) right
            | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                |> List.fold evaluateValue stack
            | Some(MirCheckedRefCount(_, operand, _, _, _)) -> evaluateValue stack operand
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirTryResult(value, _, _, _, _))
            | Some(MirBranch(value, _, _)) -> evaluateValue stack value
            | _ -> stack

        let instructionRetirements =
            function
            | MirSnapshotLocal(_, value)
            | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
            | MirStoreField(_, _, value)
            | MirEvaluate value -> retiredLocals value
            | MirRetireLocal(local, _) -> [ local ]
            | _ -> []

        let terminatorRetirements =
            function
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirTryResult(value, _, _, _, _))
            | Some(MirBranch(value, _, _)) -> retiredLocals value
            | Some(MirInvoke(_, arguments, _, _))
            | Some(MirInvokeNoPanic(_, arguments, _))
            | Some(MirInvokePanic(_, arguments, _, _))
            | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _))
            | Some(MirBoxCreate(_, _, arguments, _, _, _))
            | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> arguments |> List.collect retiredLocals
            | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                callable :: arguments |> List.collect retiredLocals
            | Some(MirListReserve(receiver, additional, _, _))
            | Some(MirSystemListReserve(receiver, additional, _, _))
            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                [ receiver; additional ] |> List.collect retiredLocals
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                [ receiver; index; value ] |> List.collect retiredLocals
            | Some(MirCheckedBinary(left, _, right, _, _, _))
            | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, _, _)) ->
                [ left; right ] |> List.collect retiredLocals
            | Some(MirCheckedRefCount(_, operand, _, _, _)) -> retiredLocals operand
            | _ -> []

        let drain () =
            while queue.Count > 0 && problem.IsNone do
                let block = blocks[queue.Dequeue()]
                let initialStack, initialCleaned = incoming[block.Id]
                let mutable stack = initialStack
                let mutable cleaned = initialCleaned

                for instructionIndex, instruction in List.indexed block.Instructions do
                    if problem.IsNone then
                        let used =
                            match instruction with
                            | MirSnapshotLocal(_, value)
                            | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                            | MirEvaluate value -> valueLocals value
                            | MirStoreField(local, _, value) -> local :: valueLocals value
                            | _ -> []

                        if used |> List.exists cleaned.Contains then
                            problem <- Some "MIR052 cleaned owner is used"

                        let before = stack
                        stack <- evaluateInstruction stack instruction

                        if instructionRetirements instruction |> List.exists (pinnedLocals before).Contains then
                            problem <- Some "MIR051 active defer local is retired"

                        if instructionRetirements instruction |> List.exists (staticOwners stack).Contains then
                            problem <- Some "MIR052 active cleanup owner is retired without disarm"

                        if
                            match instruction with
                            | MirSnapshotLocal(target, value)
                            | (MirInitializeLocal(target, value) | MirStoreLocal(target, value)) ->
                                heldPlaces value
                                |> List.exists (fun (source, heldType) ->
                                    source <> target
                                    && (stack
                                        |> List.exists (function
                                            | _, MirStaticCleanup(owner, ownerType, _)
                                            | _, MirIntrinsicCleanup(owner, ownerType, _) ->
                                                owner = source && ownerType = heldType
                                            | _ -> false)))
                            | _ -> false
                        then
                            problem <- Some "MIR052 active cleanup owner escapes into storage"

                        match instruction with
                        | MirSnapshotLocal(local, _)
                        | (MirInitializeLocal(local, _) | MirStoreLocal(local, _)) when
                            (staticOwners before).Contains local
                            ->
                            problem <- Some "MIR052 active cleanup owner is overwritten"
                        | MirSnapshotLocal(local, _)
                        | (MirInitializeLocal(local, _) | MirStoreLocal(local, _)) ->
                            cleaned <- Set.remove local cleaned
                        | MirRegisterCleanup(_, MirStaticCleanup(owner, _, _))
                        | MirRegisterCleanup(_, MirIntrinsicCleanup(owner, _, _)) when
                            (staticOwners stack).Contains owner || cleaned.Contains owner
                            ->
                            problem <- Some "MIR052 duplicate cleanup owner"
                        | MirRegisterCleanup(_, MirCallableCleanup(owner, _)) when
                            (staticOwners stack).Contains owner || cleaned.Contains owner
                            ->
                            problem <- Some "MIR052 duplicate cleanup owner"
                        | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) when
                            captures
                            |> List.exists (fun (local, mode, _, _) ->
                                mode = Take && (pinnedLocals stack).Contains local)
                            ->
                            problem <- Some "MIR051 active defer local is captured for retirement again"
                        | MirRegisterCleanup(cleanupId, action) -> stack <- (cleanupId, action) :: stack
                        | MirRunCleanups cleanupIds when cleanupIds.Length <= stack.Length ->
                            let mutable disarmed = Set.empty<CleanupId>
                            let mutable discharged = Set.empty<LocalId>

                            for cleanupId in cleanupIds do
                                if disarmed.Contains cleanupId then
                                    disarmed <- Set.remove cleanupId disarmed
                                else
                                    match stack with
                                    | (registered, action) :: rest when registered = cleanupId ->
                                        stack <- rest
                                        discharged <- Set.union discharged (dischargedOwners [ registered, action ])

                                        match action with
                                        | MirStaticCleanup(owner, _, _)
                                        | MirIntrinsicCleanup(owner, _, _)
                                        | MirCallableCleanup(owner, _) -> cleaned <- Set.add owner cleaned
                                        | MirStaticPlaceCleanup(place, _)
                                        | MirIntrinsicPlaceCleanup(place, _)
                                        | MirCallablePlaceCleanup place -> cleaned <- Set.add place.Root cleaned
                                        | MirDeferredThunk(_, captures) ->
                                            for local, mode, typeId, captureCleanup in captures do
                                                if mode = Take then
                                                    cleaned <- Set.add local cleaned

                                                match captureCleanup with
                                                | Some captured ->
                                                    match stack |> List.tryFind (fst >> (=) captured) with
                                                    | Some(_, MirStaticCleanup(owner, ownerType, _))
                                                    | Some(_, MirIntrinsicCleanup(owner, ownerType, _))
                                                    | Some(_, MirCallableCleanup(owner, ownerType)) when
                                                        owner = local && ownerType = typeId && mode = Take
                                                        ->
                                                        stack <-
                                                            disarm
                                                                false
                                                                stack
                                                                captured
                                                                mode
                                                                true
                                                                { Kind = MirLoadLocal local
                                                                  Type = typeId }

                                                        cleaned <- Set.add owner cleaned
                                                        disarmed <- Set.add captured disarmed
                                                    | _ -> problem <- Some "MIR052 invalid deferred cleanup disarm"
                                                | None -> ()
                                    | _ -> problem <- Some "MIR049 defer run is not exact LIFO"

                            dischargedAtInstruction[(block.Id, instructionIndex)] <- discharged
                        | MirRunCleanups cleanupIds ->
                            problem <-
                                Some
                                    $"MIR049 cleanup run exceeds active stack in bb{BlockId.value block.Id}: requested %A{cleanupIds}, active %A{stack |> List.map fst}"
                        | _ -> ()

                if problem.IsNone then
                    let used =
                        match block.Terminator with
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirTryResult(value, _, _, _, _))
                        | Some(MirBranch(value, _, _)) -> valueLocals value
                        | Some(MirInvoke(_, values, _, _))
                        | Some(MirInvokeNoPanic(_, values, _))
                        | Some(MirInvokePanic(_, values, _, _))
                        | Some(MirInvokeFailurePanic(_, values, _, _, _))
                        | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                        | Some(MirBoxCreate(_, _, values, _, _, _))
                        | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> values |> List.collect valueLocals
                        | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                            callable :: values |> List.collect valueLocals
                        | Some(MirListReserve(receiver, additional, _, _))
                        | Some(MirSystemListReserve(receiver, additional, _, _))
                        | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                            [ receiver; additional ] |> List.collect valueLocals
                        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                            [ receiver; index; value ] |> List.collect valueLocals
                        | Some(MirCheckedBinary(left, _, right, _, _, _)) -> [ left; right ] |> List.collect valueLocals
                        | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                            [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                            |> List.collect valueLocals
                        | Some(MirCheckedRefCount(_, operand, _, _, _)) -> valueLocals operand
                        | _ -> []

                    if used |> List.exists cleaned.Contains then
                        problem <- Some "MIR052 cleaned owner is used"

                    let before = stack

                    let rejectionStack =
                        match block.Terminator with
                        | Some(MirSmallListAdd(receiver, value, _, failure)) ->
                            let prefix = evaluateValue stack receiver
                            stack <- evaluateArguments prefix [ value ]
                            Some(failure, prefix)
                        | Some(MirSmallListSet(receiver, index, value, _, failure)) ->
                            let prefix = evaluateValue (evaluateValue stack receiver) index
                            stack <- evaluateArguments prefix [ value ]
                            Some(failure, prefix)
                        | _ ->
                            stack <- evaluateTerminator stack block.Terminator
                            None

                    if
                        terminatorRetirements block.Terminator
                        |> List.exists (pinnedLocals before).Contains
                    then
                        problem <- Some "MIR051 active defer local is retired"

                    if
                        terminatorRetirements block.Terminator
                        |> List.exists (staticOwners stack).Contains
                    then
                        problem <- Some "MIR052 active cleanup owner is retired without disarm"

                    protectedAtExit[block.Id] <- dischargedOwners stack

                    let successors =
                        match block.Terminator with
                        | Some(MirInvoke(_, _, success, failure))
                        | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _)) -> [ success; failure ]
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
                        | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, _)) -> [ success ]
                        | Some(MirInvokePanic(_, _, success, panic))
                        | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, _)) -> [ success; panic ]
                        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, _)) ->
                            [ success; failure; panic ]
                        | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                            success :: (failure |> Option.toList) @ (panic |> Option.toList)
                        | Some(MirGoto target) -> [ target ]
                        | Some(MirReturn _) when not stack.IsEmpty ->
                            problem <- Some "MIR049 return bypasses active defer"
                            []
                        | _ -> []

                    successors
                    |> List.iter (fun target ->
                        let edgeStack =
                            match rejectionStack with
                            | Some(failure, prefix) when target = failure -> prefix
                            | _ -> stack

                        merge target edgeStack cleaned)

        if problem.IsNone then
            incoming[function'.Blocks.Head.Id] <- [], Set.empty
            queue.Enqueue function'.Blocks.Head.Id
            drain ()

        for block in function'.Blocks do
            if problem.IsNone && not (incoming.ContainsKey block.Id) then
                incoming[block.Id] <- [], Set.empty
                queue.Enqueue block.Id
                drain ()

        match problem with
        | Some value -> Error value
        | None ->
            Ok(
                protectedAtExit |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq,
                dischargedAtInstruction
                |> Seq.map (fun pair -> pair.Key, pair.Value)
                |> Map.ofSeq
            )


    // Storage destinations must receive a transferred owner or a fresh value. Borrowed
    // aliases and held write tokens retain their separate authority and backing checks.
    let rawOwnerConstituent (definitions: Map<TypeId, MirTypeDefinition>) isCopy =
        let freshWriteTokenProjection (value: MirValue) =
            let rec root (value: MirValue) =
                match value.Kind with
                | MirField(receiver, _)
                | MirCasePayload(receiver, _, _, _) -> root receiver
                | _ -> value

            match Map.tryFind value.Type definitions |> Option.map _.Kind with
            | Some(MirMutView _ | MirMutableSpan _) -> MirValue.isProducedInPlace (root value)
            | _ -> false

        // A write token read in place out of a held field is lent, not owned
        // (OD2b), at any depth of an aggregate: the borrow solver issues its
        // reborrow loan on the component's carrier path (BorrowIssue).
        let rec hasRawOwnerConstituent (value: MirValue) =
            let any values =
                values |> List.exists hasRawOwnerConstituent

            match value.Kind with
            | MirTransfer(true, _, _)
            | MirPass(_, Take, true, _, _) -> false
            | MirField _
            | MirCasePayload _ when lendsHeldWriteToken definitions false value -> false
            // A write token read out of a value produced in place (a call result)
            // moves out of that fresh temporary: no named owner keeps a copy.
            | MirField _
            | MirCasePayload _ when freshWriteTokenProjection value -> false
            | MirLoadLocal _
            | MirField _
            | MirUnary(MirViewRead, _)
            | MirCasePayload _ -> not (isCopy value.Type)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirAwait nested
            | MirTransfer(false, _, nested) -> hasRawOwnerConstituent nested
            | MirProduct(_, fields) -> fields |> List.map snd |> any
            | MirSumCase(_, _, values)
            | MirFixedArrayValue values -> any values
            | MirFixedArrayRepeat(nested, _) -> hasRawOwnerConstituent nested
            | _ -> false

        hasRawOwnerConstituent

    let rec validTransferValue arrayLength hasRawOwnerConstituent allowTransfer (value: MirValue) =
        let validTransferValue = validTransferValue arrayLength hasRawOwnerConstituent

        let owned value =
            not (hasRawOwnerConstituent value) && validTransferValue true value

        let all allow values =
            values |> List.forall (validTransferValue allow)

        let containsTransfer value =
            BorrowPlaces.values value
            |> List.exists (fun nested ->
                match nested.Kind with
                | MirTransfer _
                | MirPass(_, Take, true, _, _) -> true
                | _ -> false)

        let mayExit value =
            BorrowPlaces.values value
            |> List.exists (fun nested ->
                match nested.Kind with
                | MirCall _
                | MirInterfaceCall _
                | MirCallableCall _
                | MirAwait _
                | MirStructuredCallbackScope _ -> true
                // The total operation table owns primitive panic/trap effects.
                | kind ->
                    MirOperation.valueEffect arrayLength kind
                    |> Option.exists (fun effect -> PrimitiveEffect.mayPanic effect || PrimitiveEffect.mayTrap effect))

        let ordered (values: MirValue list) =
            not (OwnershipObligations.transferPrecedesExit containsTransfer mayExit values)

        match value.Kind with
        | MirTransfer(retires, cleanup, nested) ->
            allowTransfer
            && nested.Type = value.Type
            && (match retires, cleanup, nested.Kind with
                | true, _, MirLoadLocal _ -> true
                | true, _, MirField _ -> true
                | true, _, MirCasePayload _ -> true
                | false, None, _ -> true
                | _ -> false)
            && validTransferValue false nested
        | MirOpaquePack(_, nested) -> validTransferValue allowTransfer nested
        | MirErasedPack(_, _, nested) -> validTransferValue false nested
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values, _) -> ordered values && all false values
        | MirCallableCall(callable, values) -> ordered (callable :: values) && all false (callable :: values)
        | MirClosedThunk(_, captures, _, _, _) ->
            let values = captures |> List.map snd
            ordered values && all false values
        | MirStructuredCallbackScope(_, [ capacity; body; discharge; storage ]) ->
            ordered [ capacity; body; discharge; storage ]
            && validTransferValue false capacity
            && (match body.Kind with
                | MirTransfer(true, None, { Kind = MirLoadLocal _ }) -> true
                | _ -> validTransferValue true body)
            && (match discharge.Kind with
                | MirTransfer(true, None, { Kind = MirLoadLocal _ }) -> true
                | _ -> validTransferValue true discharge)
            && validTransferValue false storage
        | MirStructuredCallbackScope _ -> false
        | MirSumCase(_, _, values) -> ordered values && List.forall owned values
        | MirUnary((MirListIntoIter | MirSmallListIntoIter | MirBoxIntoInner | MirFailureSetCast), nested) ->
            owned nested
        | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease | MirCallableDischarge | MirRetainedCallbackFinish _),
                   nested) -> validTransferValue true nested
        | MirBinary(left, MirFixedArrayIntoIter, right) -> owned left && validTransferValue false right
        | MirBinary(left, MirViewReplace, right) ->
            ordered [ left; right ] && validTransferValue false left && owned right
        | MirBinary(left, MirRetainedCallbackStart _, right) ->
            validTransferValue false left && validTransferValue true right
        | MirBinary(left, (MirScopeSpawn _ | MirStructuredChildStart _), right) ->
            validTransferValue false left && validTransferValue true right
        | MirPass(_, Take, _, _, nested) -> validTransferValue true nested
        | MirPass(_, _, _, _, nested)
        | MirAwait nested
        | MirUnary(_, nested)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _, _) -> validTransferValue false nested
        | MirBinary(left, MirListAddReserved, right) -> validTransferValue false left && validTransferValue true right
        | MirBinary(left, _, right) -> validTransferValue false left && validTransferValue false right
        | MirProduct(_, fields) ->
            let values = fields |> List.map snd
            ordered values && List.forall owned values
        | MirFixedArrayValue values -> ordered values && List.forall owned values
        | MirFixedArrayRepeat(value, _) -> validTransferValue false value
        | _ -> true

    let exactCleanupOwners (body: UncheckedMir) (effectiveFunctions: MirFunction list) =
        [ yield!
              effectiveFunctions
              |> List.choose (fun function' -> if function'.IsCleanup then function'.OwnerTypeId else None)
          yield!
              body.ImportedFunctions
              |> List.choose (fun function' -> if function'.IsCleanup then function'.OwnerTypeId else None) ]
        |> Set.ofList

    // Generic Option[I.Item] / adapter structs keep template FieldIds while the
    // stored local carries the substituted payload. Identity is the field, not
    // the unsubstituted parameter type.
    let rec projectionPath (context: MirRetirementFacts) local ownerType (value: MirValue) =
        match value.Kind with
        | MirLoadLocal owner when owner = local && value.Type = ownerType -> Some []
        | MirTransfer(true, None, nested) -> projectionPath context local ownerType nested
        | MirField(receiver, field) ->
            projectionPath context local ownerType receiver
            |> Option.bind (fun path ->
                Map.tryFind receiver.Type context.Definitions
                |> Option.bind (fun definition ->
                    definition.Fields |> List.tryFind (fun candidate -> candidate.FieldId = field))
                |> Option.map (fun _ -> path @ [ Choice1Of2 field ]))
        | MirCasePayload(receiver, caseId, field, _) ->
            projectionPath context local ownerType receiver
            |> Option.bind (fun path ->
                Map.tryFind receiver.Type context.Definitions
                |> Option.bind (fun definition ->
                    definition.Cases
                    |> List.tryFind (fun candidate -> candidate.CaseId = caseId)
                    |> Option.bind (fun case ->
                        case.Fields |> List.tryFind (fun candidate -> candidate.FieldId = field)))
                |> Option.map (fun _ -> path @ [ Choice2Of2(caseId, field) ]))
        | _ -> None

    let rec replaceLocalRoot source target (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local when local = source ->
            Some
                { value with
                    Kind = MirLoadLocal target }
        | MirField(receiver, field) ->
            replaceLocalRoot source target receiver
            |> Option.map (fun replaced ->
                { value with
                    Kind = MirField(replaced, field) })
        | MirCasePayload(receiver, caseId, field, consuming) ->
            replaceLocalRoot source target receiver
            |> Option.map (fun replaced ->
                { value with
                    Kind = MirCasePayload(replaced, caseId, field, consuming) })
        | _ -> None

    let caseHasOnlyCopyFields (context: MirRetirementFacts) isCopy receiverType caseId =
        Map.tryFind receiverType context.Definitions
        |> Option.bind (fun definition -> definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
        |> Option.exists (fun case -> case.Fields |> List.forall (fun field -> isCopy field.Type))

    let rec exactRetirementCover
        (context: MirRetirementFacts)
        isCopy
        (function': MirFunction)
        allowRootCleanup
        ownerType
        paths
        =
        let definition = Map.tryFind ownerType context.Definitions

        let cleanupSafe =
            not (context.ExactCleanupOwners.Contains ownerType)
            || (allowRootCleanup
                && function'.IsCleanup
                && function'.OwnerTypeId = Some ownerType)

        if paths = [ [] ] then
            definition.IsNone || cleanupSafe
        else
            match definition with
            | Some definition when cleanupSafe ->
                let exactFields select (fields: MirFieldDefinition list) =
                    not fields.IsEmpty
                    && fields
                       |> List.forall (fun field ->
                           let tails = paths |> List.choose (select field)

                           match tails with
                           | [ [] ] -> true
                           | [] -> isCopy field.Type
                           | _ when tails |> List.exists List.isEmpty -> false
                           | _ -> exactRetirementCover context isCopy function' false field.Type tails)

                match definition.Kind with
                | MirStruct
                | MirTuple _ ->
                    exactFields
                        (fun field ->
                            function
                            | Choice1Of2 head :: tail when head = field.FieldId -> Some tail
                            | _ -> None)
                        definition.Fields
                | MirOpaque _ when definition.InlineOpaque ->
                    exactFields
                        (fun field ->
                            function
                            | Choice1Of2 head :: tail when head = field.FieldId -> Some tail
                            | _ -> None)
                        definition.Fields
                | MirUnion
                | MirFailureSet _ ->
                    let caseHeads =
                        paths
                        |> List.choose (function
                            | Choice2Of2(caseId, _) :: _ -> Some caseId
                            | _ -> None)

                    match caseHeads |> List.distinct with
                    | [ caseId ] when caseHeads.Length = paths.Length ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.CaseId = caseId)
                        |> Option.exists (fun case ->
                            exactFields
                                (fun field ->
                                    function
                                    | Choice2Of2(selected, head) :: tail when
                                        selected = caseId && head = field.FieldId
                                        ->
                                        Some tail
                                    | _ -> None)
                                case.Fields)
                    | _ -> false
                | _ -> false
            | _ -> false

    let projectionPair (context: MirRetirementFacts) (block: MirBlock) local ownerType index =
        match block.Instructions |> List.tryItem index, block.Instructions |> List.tryItem (index + 1) with
        | Some(MirDeclareLocal(target, _, targetType)),
          Some((MirInitializeLocal(stored, value) | MirStoreLocal(stored, value))) when
            target = stored && targetType = value.Type
            ->
            projectionPath context local ownerType value
            |> Option.map (fun path -> path, value)
        | _ -> None

    let aggregateRetirementShape (context: MirRetirementFacts) (block: MirBlock) index local ownerType =
        let rec gather cursor projections =
            if cursor < 2 then
                cursor, projections
            else
                match projectionPair context block local ownerType (cursor - 2) with
                | Some projection -> gather (cursor - 2) (projection :: projections)
                | None -> cursor, projections

        let start, projections = gather index []
        let paths = projections |> List.map fst

        let strictPrefix
            (prefix: Choice<FieldId, CaseId * FieldId> list)
            (path: Choice<FieldId, CaseId * FieldId> list)
            =
            prefix.Length < path.Length && List.take prefix.Length path = prefix

        if
            paths.Length = (paths |> List.distinct |> List.length)
            && (paths |> List.forall (List.isEmpty >> not))
            && (paths
                |> List.forall (fun path -> paths |> List.forall (fun other -> not (strictPrefix path other))))
        then
            Some(start, projections)
        else
            None

    let private storageRoot (value: MirValue) =
        let rec root (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local -> Some(local, value.Type)
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _, _) -> root receiver
            | _ -> None

        root value

    // A projected local is a move only when this exact store is part of the
    // adjacent projection set that the retirement verifier authenticates.
    let private validAggregateProjectionStore
        expectedPhase
        (context: MirRetirementFacts)
        (block: MirBlock)
        index
        (value: MirValue)
        =
        match storageRoot value with
        | Some(owner, ownerType) when index > 0 ->
            let pairIndex = index - 1

            match projectionPair context block owner ownerType pairIndex with
            | Some(_, projected) when projected = value ->
                let rec afterPairs cursor =
                    match projectionPair context block owner ownerType cursor with
                    | Some _ -> afterPairs (cursor + 2)
                    | None -> cursor

                let markerIndex = afterPairs pairIndex

                match block.Instructions |> List.tryItem markerIndex with
                | Some(MirRetireLocal(retired, typeId)) when
                    expectedPhase <> CodegenReady && retired = owner && typeId = ownerType
                    ->
                    aggregateRetirementShape context block markerIndex owner ownerType
                    |> Option.exists (fun (start, _) -> start <= pairIndex)
                | Some(MirEvaluate { Kind = MirTransfer(true, None, { Kind = MirLoadLocal retired })
                                     Type = typeId }) when
                    expectedPhase = CodegenReady && retired = owner && typeId = ownerType
                    ->
                    aggregateRetirementShape context block markerIndex owner ownerType
                    |> Option.exists (fun (start, _) -> start <= pairIndex)
                | _ -> false
            | _ -> false
        | _ -> false

    let aggregateProjectionStoreLocations expectedPhase (context: MirRetirementFacts) (function': MirFunction) =
        function'.Blocks
        |> List.collect (fun block ->
            block.Instructions
            |> List.indexed
            |> List.choose (fun (index, instruction) ->
                match instruction with
                | (MirInitializeLocal(_, value) | MirStoreLocal(_, value)) when
                    validAggregateProjectionStore expectedPhase context block index value
                    ->
                    Some(block.Id, index)
                | _ -> None))
        |> Set.ofList

    // All retirement consumers read the same current function locations and
    // contextual Copy predicate; none independently infers descriptor moves.
    let borrowedLocalsForRetirement expectedPhase genericParameterTypes isCopy context function' =
        borrowedLocals
            expectedPhase
            genericParameterTypes
            isCopy
            context.Definitions
            (aggregateProjectionStoreLocations expectedPhase context function')
            function'

    let borrowedOwnershipLocals expectedPhase genericParameterTypes isCopy context (function': MirFunction) =
        let borrowed =
            borrowedLocalsForRetirement expectedPhase genericParameterTypes isCopy context function'

        let changeRoots =
            function'.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Change then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        Set.difference borrowed changeRoots

    // A narrowing set cast (its target members a strict subset of its source's) is
    // valid only as the selected edge of a membership test of some of those members
    // over the same receiver: the block's single predecessor branches here on that
    // test, and nothing in the block reassigns the receiver's root before the cast.
    let invalidFailureSetNarrowing (typeDefinitions: Map<TypeId, MirTypeDefinition>) (functions: MirFunction list) =
        let members typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirFailureSet members) -> members
            | _ -> [ typeId ]

        let strip (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, nested) -> nested
            | _ -> value

        // The frame local whose place the moved receiver names (the canonical place root).
        let root value =
            MirValue.argumentWindowRoot (strip value)

        functions
        |> List.exists (fun function' ->
            function'.Blocks
            |> List.exists (fun block ->
                let predecessors (target: MirBlock) =
                    function'.Blocks
                    |> List.filter (fun candidate ->
                        match candidate.Terminator with
                        | Some terminator -> MirTerminator.successors terminator |> List.contains target.Id
                        | None -> false)

                // Empty forwarding blocks between the test and the arm keep the selection.
                let rec selectedAt (current: MirBlock) visited (receiver: MirValue) target =
                    match predecessors current with
                    | [ predecessor ] when not (Set.contains predecessor.Id visited) ->
                        match predecessor.Terminator with
                        | Some(MirBranch({ Kind = MirUnary(MirFailureSetTest tested, testedReceiver) },
                                         whenTrue,
                                         whenFalse)) ->
                            whenTrue = current.Id
                            && whenFalse <> current.Id
                            && Set.isSubset (Set.ofList tested) (Set.ofList target)
                            && strip testedReceiver = strip receiver
                        | Some(MirGoto _) when predecessor.Instructions.IsEmpty ->
                            selectedAt predecessor (Set.add predecessor.Id visited) receiver target
                        | _ -> false
                    | _ -> false

                let selected receiver target =
                    selectedAt block (Set.singleton block.Id) receiver target

                let rec values (value: MirValue) =
                    value :: (MirValue.children value |> List.collect values)

                block.Instructions
                |> List.fold
                    (fun (invalid, reassigned: Set<LocalId>) instruction ->
                        let narrowing =
                            MirInstruction.values instruction
                            |> List.collect values
                            |> List.exists (fun value ->
                                match value.Kind with
                                | MirUnary(MirFailureSetCast, operand) ->
                                    let source = members operand.Type
                                    let target = members value.Type

                                    target.Length < source.Length
                                    && List.forall (fun member' -> List.contains member' source) target
                                    && (not (selected operand target)
                                        || root operand |> Option.exists reassigned.Contains)
                                | _ -> false)

                        // Any whole or field store into a local reassigns (part of) its value.
                        let reassigned =
                            MirInstruction.writtenLocal instruction
                            |> Option.fold (fun written local -> Set.add local written) reassigned

                        invalid || narrowing, reassigned)
                    (false, Set.empty)
                |> fst))

    let invalidTransferPlacement
        expectedPhase
        (builtins: BuiltinTypes)
        (effectiveTypes: MirTypeDefinition list)
        (effectiveTypeDefinitions: Map<TypeId, MirTypeDefinition>)
        (effectiveFunctions: MirFunction list)
        (genericParameterTypes: Set<TypeId>)
        (retirementFacts: MirRetirementFacts)
        (retirementCopy: TypeId -> bool)
        =
        let hasRawOwnerConstituent =
            rawOwnerConstituent effectiveTypeDefinitions retirementCopy

        let arrayLength typeId =
            Map.tryFind typeId retirementFacts.FixedArrays
            |> Option.bind (fun array -> ConstantExtent.tryValue array.Length)

        let validTransferValue = validTransferValue arrayLength hasRawOwnerConstituent
        let aggregateRetirementShape = aggregateRetirementShape retirementFacts
        let projectionPair = projectionPair retirementFacts

        let storageTypes =
            storageReachableTypes effectiveTypeDefinitions retirementFacts.FixedArrays effectiveTypes

        let invalidTransferPlacement =
            effectiveFunctions
            |> List.tryFind (fun function' ->
                let borrowedPatternLocals =
                    lazy
                        (borrowedLocalsForRetirement
                            expectedPhase
                            genericParameterTypes
                            retirementCopy
                            retirementFacts
                            function')

                let invalidMixed =
                    invalidBorrowedStorageStores
                        effectiveTypeDefinitions
                        storageTypes
                        borrowedPatternLocals.Value
                        function'

                function'.Blocks
                |> List.exists (fun block ->
                    let validReturnSpill local value =
                        validTransferValue true value
                        && (match block.Terminator with
                            | Some(MirReturn { Kind = MirLoadLocal returned }) when returned = local -> true
                            | _ -> false)
                        && (block.Instructions
                            |> List.skipWhile (function
                                | MirSnapshotLocal(stored, _)
                                | (MirInitializeLocal(stored, _) | MirStoreLocal(stored, _)) when stored = local ->
                                    false
                                | _ -> true)
                            |> function
                                | MirSnapshotLocal(stored, _) :: rest
                                | (MirInitializeLocal(stored, _) | MirStoreLocal(stored, _)) :: rest when
                                    stored = local
                                    ->
                                    rest
                                    |> List.forall (function
                                        | MirRunCleanups _ -> true
                                        | MirStorageReclaim _ -> true
                                        | _ -> false)
                                | _ -> false)

                    let validPatternTransfer (value: MirValue) =
                        match value.Kind with
                        | MirTransfer(true, None, ({ Kind = MirCasePayload _ } as payload)) ->
                            validTransferValue false payload
                        | _ -> false

                    let borrowedPatternLocals = borrowedPatternLocals.Value

                    let validBorrowedPatternProjection (value: MirValue) =
                        not (retirementCopy value.Type)
                        && (match value.Kind with
                            // A local bound to a borrowed root is its alias (D-4).
                            | MirLoadLocal local -> borrowedPatternLocals.Contains local
                            | MirField _
                            | MirUnary(MirViewRead, _)
                            | MirCasePayload _ ->
                                borrowedStoredValue effectiveTypeDefinitions borrowedPatternLocals false value
                            | _ -> false)

                    let validExplicitLocalTransfer (value: MirValue) =
                        match value.Kind with
                        | MirTransfer(true, _, _) -> validTransferValue true value
                        | _ -> false

                    let validMatchResultHandoff target (value: MirValue) =
                        match value.Kind, block.Terminator with
                        | MirTransfer(true, _, { Kind = MirLoadLocal source }), Some(MirGoto join) when
                            source <> target
                            ->
                            let incoming =
                                function'.Blocks
                                |> List.filter (fun predecessor -> predecessor.Terminator = Some(MirGoto join))

                            validTransferValue true value
                            && not incoming.IsEmpty
                            && (incoming
                                |> List.forall (fun predecessor ->
                                    match predecessor.Instructions |> List.tryLast with
                                    | Some((MirInitializeLocal(stored, candidate) | MirStoreLocal(stored, candidate))) when
                                        stored = target
                                        ->
                                        match candidate.Kind with
                                        | MirTransfer(true, _, { Kind = MirLoadLocal candidateSource }) ->
                                            candidateSource <> target && validTransferValue true candidate
                                        | _ -> false
                                    | _ -> false))
                        | _ -> false

                    let validEmptyCaseDiscard (value: MirValue) =
                        match value.Kind with
                        | MirTransfer(true, None, { Kind = MirLoadLocal local }) ->
                            function'.Blocks
                            |> List.exists (fun predecessor ->
                                match predecessor.Terminator with
                                | Some(MirBranch(condition, _, failure)) when failure = block.Id ->
                                    match condition.Kind with
                                    | MirCaseTest(subject, selectedCase) ->
                                        match subject.Kind with
                                        | MirLoadLocal tested when tested = local ->
                                            effectiveTypes
                                            |> List.tryFind (fun definition -> definition.TypeId = subject.Type)
                                            |> Option.exists (fun definition ->
                                                definition.Cases
                                                |> List.filter (fun case -> case.CaseId <> selectedCase)
                                                |> List.forall (fun case -> case.Fields.IsEmpty))
                                        | _ -> false
                                    | _ -> false
                                | _ -> false)
                        | _ -> false

                    let validProductRetirementInitializer (index: int) (local: LocalId) (value: MirValue) =
                        match value.Kind with
                        | MirTransfer(true, _, { Kind = MirLoadLocal source }) when source <> local ->
                            let rec afterPairs cursor =
                                match projectionPair block local value.Type cursor with
                                | Some _ -> afterPairs (cursor + 2)
                                | None -> cursor

                            let markerIndex = afterPairs (index + 1)

                            match block.Instructions |> List.tryItem markerIndex with
                            | Some(MirRetireLocal(retired, ownerType)) when
                                expectedPhase <> CodegenReady && retired = local && ownerType = value.Type
                                ->
                                aggregateRetirementShape block markerIndex local ownerType
                                |> Option.map fst
                                |> (=) (Some(index + 1))
                            | Some(MirEvaluate { Kind = MirTransfer(true, None, { Kind = MirLoadLocal retired })
                                                 Type = ownerType }) when
                                expectedPhase = CodegenReady && retired = local && ownerType = value.Type
                                ->
                                aggregateRetirementShape block markerIndex local ownerType
                                |> Option.map fst
                                |> (=) (Some(index + 1))
                            | _ -> false
                        | _ -> false

                    let validProductRetirementDiscard index (value: MirValue) =
                        match value.Kind with
                        | MirTransfer(true, None, { Kind = MirLoadLocal local }) when expectedPhase = CodegenReady ->
                            aggregateRetirementShape block index local value.Type |> Option.isSome
                        | _ -> false


                    let containsRetiringTransfer value =
                        BorrowPlaces.values value
                        |> List.exists (fun nested ->
                            match nested.Kind with
                            | MirTransfer(true, _, _)
                            | MirPass(_, Take, true, _, _) -> true
                            | _ -> false)

                    let validNestedOwnedTransfer value =
                        containsRetiringTransfer value
                        && not (hasRawOwnerConstituent value)
                        && validTransferValue true value

                    // The index of each local's last declaration in this block, built once
                    // per block on first use: a store at `index` precedes a declaration of
                    // its local exactly when that local's last declaration lies after it.
                    let lastDeclarations =
                        lazy
                            (let indexes = Dictionary<LocalId, int>(HashIdentity.Structural)

                             block.Instructions
                             |> List.iteri (fun index instruction ->
                                 MirInstruction.declaration instruction
                                 |> Option.iter (fun (declared, _, _) -> indexes[declared] <- index))

                             indexes)

                    let invalid =
                        (block.Instructions
                         |> List.indexed
                         |> List.exists (fun (index, instruction) ->
                             match instruction with
                             | MirSnapshotLocal(_, value) -> not (validTransferValue false value)
                             | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                 let declaredLater =
                                     match lastDeclarations.Value.TryGetValue local with
                                     | true, last -> last > index
                                     | false, _ -> false

                                 declaredLater
                                 || not (
                                     (validTransferValue false value && not (hasRawOwnerConstituent value))
                                     || validExplicitLocalTransfer value
                                     || validNestedOwnedTransfer value
                                     || validAggregateProjectionStore expectedPhase retirementFacts block index value
                                     || validMatchResultHandoff local value
                                     || validReturnSpill local value
                                     || validPatternTransfer value
                                     || validBorrowedPatternProjection value
                                     || validProductRetirementInitializer index local value
                                 )
                             | MirStoreField(_, _, value) ->
                                 let unionUpdate =
                                     Map.tryFind value.Type effectiveTypeDefinitions
                                     |> Option.exists (fun definition ->
                                         definition.Kind = MirUnion
                                         && not definition.MoveOnlyRoot
                                         && not definition.MustDropRoot)

                                 // Placement alone does not grant reclaim entitlement. Check
                                 // the same owner constituents as local/aggregate stores;
                                 // flow admission independently retires sources in order.
                                 not (
                                     (validTransferValue unionUpdate value && not (hasRawOwnerConstituent value))
                                     || validExplicitLocalTransfer value
                                     || validNestedOwnedTransfer value
                                     // A borrowed write-token descriptor carries no reclaim
                                     // entitlement. Its field assignment remains subject to
                                     // the borrow authority/retention checks (BF-G4A).
                                     || (MirParameterPassing.writeToken effectiveTypeDefinitions value.Type
                                         && validBorrowedPatternProjection value
                                         && validTransferValue false value)
                                 )
                             | MirEvaluate value ->
                                 not (
                                     validTransferValue false value
                                     || validEmptyCaseDiscard value
                                     || validProductRetirementDiscard index value
                                 )
                             | MirRetireLocal(local, ownerType) ->
                                 aggregateRetirementShape block index local ownerType |> Option.isNone
                             | _ -> false))
                        || (match block.Terminator with
                            | Some(MirReturn value)
                            | Some(MirFail value) -> not (validTransferValue true value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> not (validTransferValue false value)
                            | Some(MirInvoke(_, values, _, _))
                            | Some(MirInvokeNoPanic(_, values, _))
                            | Some(MirInvokePanic(_, values, _, _))
                            | Some(MirInvokeFailurePanic(_, values, _, _, _))
                            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                            | Some(MirBoxCreate(_, _, values, _, _, _))
                            | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) ->
                                not (
                                    validTransferValue
                                        false
                                        { Kind = MirCall(function'.FunctionId, values)
                                          Type = builtins.Unit }
                                )
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _)) ->
                                not (validTransferValue false receiver && validTransferValue false additional)
                            | Some(MirSmallListAdd(receiver, added, _, _)) ->
                                not (validTransferValue false receiver && validTransferValue true added)
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                not (
                                    validTransferValue false receiver
                                    && validTransferValue false index
                                    && validTransferValue true value
                                )
                            | _ -> false)

                    invalidMixed || invalid))

        invalidTransferPlacement |> Option.map _.FunctionId
