// What this file is:
// The native discharge and backing-storage reclamation operations.
// What it does:
// Uses planned ownership sets and cleanup targets to emit aggregate, collection, callable and shared-owner cleanup.
// Why and how:
// Semantic discharge and storage reclamation remain distinct operations. Recursive emission follows member ownership and uses the captured allocator for backing storage; the emission-work counter bounds compiler expansion. A storage-recursive component is reclaimed by one emitted routine per module (RS4): every wrapper cuts to it at the component's owners, so expansion never follows a cycle.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open LLVMSharp.Interop

open LlvmState

module internal LlvmCleanup =
    let ownsStorage (storageTypes: Set<TypeId>) (_: Set<TypeId>) (typeId: TypeId) = storageTypes.Contains typeId

    let cleanupTarget (cleanupTargets: Map<TypeId, FunctionId>) typeId = Map.tryFind typeId cleanupTargets

    let needsDischarge (dischargeTypes: Set<TypeId>) (_: Set<TypeId>) (typeId: TypeId) = dischargeTypes.Contains typeId

    // `body` once for each offset in [0, count), as a phi loop; the body may add blocks.
    let countedLoop (context: LLVMContextRef) (builder: LLVMBuilderRef) (count: LLVMValueRef) (prefix: string) body =
        let zero = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)
        let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)
        let start = builder.InsertBlock
        let loop = context.AppendBasicBlock(start.Parent, prefix + "_element")
        let complete = context.AppendBasicBlock(start.Parent, prefix + "_done")

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero, prefix + "_empty"),
            complete,
            loop
        )
        |> ignore

        builder.PositionAtEnd loop
        let offset = builder.BuildPhi(context.Int64Type, prefix + "_offset")
        offset.AddIncoming([| zero |], [| start |], 1u)
        body offset
        let tail = builder.InsertBlock
        let next = builder.BuildAdd(offset, one, prefix + "_next")

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, next, count, prefix + "_more"),
            loop,
            complete
        )
        |> ignore

        offset.AddIncoming([| next |], [| tail |], 1u)
        builder.PositionAtEnd complete

    // The words of a Box, List or OwnedArray owner value, read through the planned
    // storage-owner layout: the one owner-body reader, so no emitter hard-codes an index.
    type OwnerWords =
        { Layout: StorageOwnerLayout
          Backing: LLVMValueRef
          Count: LLVMValueRef option
          Cursor: LLVMValueRef option
          Provider: LLVMValueRef
          Context: LLVMValueRef }

    let tryOwnerLayout (unit: CodegenUnit) typeId =
        unit.Layout.StorageOwners
        |> List.tryFind (fun owner -> owner.TypeId = typeId && owner.FieldPath.IsEmpty)

    let ownerLayout (unit: CodegenUnit) typeId =
        match tryOwnerLayout unit typeId with
        | Some layout -> layout
        | None -> invalidOp "storage owner has no planned owner layout"

    let readOwner (layout: StorageOwnerLayout) (builder: LLVMBuilderRef) (value: LLVMValueRef) (prefix: string) =
        { Layout = layout
          Backing = builder.BuildExtractValue(value, layout.BackingPointerIndex, prefix + "_backing")
          Count =
            layout.CountIndex
            |> Option.map (fun index -> builder.BuildExtractValue(value, index, prefix + "_count"))
          Cursor =
            layout.CursorIndex
            |> Option.map (fun index -> builder.BuildExtractValue(value, index, prefix + "_cursor"))
          Provider = builder.BuildExtractValue(value, layout.ProviderWordIndex, prefix + "_provider")
          Context = builder.BuildExtractValue(value, layout.ContextWordIndex, prefix + "_context") }

    // The address of element `offset` past the owner's cursor.
    let ownerElement (builder: LLVMBuilderRef) (elementType: LLVMTypeRef) (words: OwnerWords) offset (prefix: string) =
        let index =
            match words.Cursor with
            | Some cursor -> builder.BuildAdd(cursor, offset, prefix + "_index")
            | None -> offset

        let elements =
            builder.BuildPointerCast(words.Backing, LLVMTypeRef.CreatePointer(elementType, 0u), prefix + "_elements")

        builder.BuildInBoundsGEP2(elementType, elements, [| index |], prefix + "_address")

    // Whether a collection reclaims an element's storage itself: the payload owns storage
    // and is not MustDrop. A MustDrop element is disposed only through the collection's
    // captured Discharge policy, which the binder requires for a MustDrop payload, so no
    // element storage reclaim is emitted for one (coordinator ruling K46 (B)), and a
    // policy-disposed recursive payload never reaches the recursive cut. Every element
    // disposal site applies this and `requirePolicyWord`: (1) the implicit element drop of
    // List, OwnedArray and SmallList (`dischargeElement` in `reclaimValueWith`); (2) the
    // remaining elements of DischargeRemaining, SmallList.Clear and a dropped SmallList
    // iterator (`dischargeList`, `dischargeSmallList`); (3) the AddReserved overflow Panic
    // edge and (4) the initialized prefix of a panicking OwnedArray initializer (both in
    // LlvmTerminators).
    let reclaimsElementStorage (unit: CodegenUnit) payload =
        unit.Layout.Cleanup.StorageTypes.Contains payload
        && not (unit.Layout.Cleanup.MustDropTypes.Contains payload)

    // A MustDrop element's captured policy word is never zero: the binder requires a
    // Discharge policy for a MustDrop payload (K46 (B)). A zero word traps instead of
    // skipping the element's disposal, so a broken guarantee fails closed.
    let requirePolicyWord
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (builder: LLVMBuilderRef)
        (dispatchWord: LLVMValueRef)
        (prefix: string)
        =
        let functionValue = builder.InsertBlock.Parent
        let missing = context.AppendBasicBlock(functionValue, prefix + "_policy_missing")
        let present = context.AppendBasicBlock(functionValue, prefix + "_policy_present")

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntEQ,
                dispatchWord,
                LLVMValueRef.CreateConstInt(dispatchWord.TypeOf, 0UL, false),
                prefix + "_policy_zero"
            ),
            missing,
            present
        )
        |> ignore

        builder.PositionAtEnd missing
        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
        builder.BuildUnreachable() |> ignore
        builder.PositionAtEnd present

    // The one native route that disposes of a callable environment: null-check the descriptor's
    // cleanup word and call it with the environment pointer. `use` (MirCallableDischarge), the
    // storage reclaim of a callable owner or member (reclaimValueWith) and a nested callable
    // capture in a closure's own cleanup (LlvmCallables.emitClosureCleanup) all call it.
    let dischargeCallableEnvironment
        (context: LLVMContextRef)
        (pointerType: LLVMTypeRef)
        (builder: LLVMBuilderRef)
        (callable: LLVMValueRef)
        (prefix: string)
        =
        let environment = builder.BuildExtractValue(callable, 1u, prefix + "_environment")
        let cleanup = builder.BuildExtractValue(callable, 2u, prefix + "_cleanup")
        let function' = builder.InsertBlock.Parent
        let invoke = context.AppendBasicBlock(function', prefix + "_invoke")
        let complete = context.AppendBasicBlock(function', prefix + "_complete")

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntNE,
                cleanup,
                LLVMValueRef.CreateConstNull(pointerType),
                prefix + "_has_cleanup"
            ),
            invoke,
            complete
        )
        |> ignore

        builder.PositionAtEnd invoke

        let cleanupType =
            LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

        builder.BuildCall2(cleanupType, cleanup, [| environment |], "") |> ignore
        builder.BuildBr(complete) |> ignore
        builder.PositionAtEnd complete

    let reclaimValueWith
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (caseTags: Dictionary<CaseId, int64>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (unitType: LLVMTypeRef)
        (pointerType: LLVMTypeRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        allocatorReclaim
        (cleanupState: CleanupState)
        (builder: LLVMBuilderRef)
        requiresChild
        dischargeChild
        typeId
        (value: LLVMValueRef)
        =
        cleanupState.EmissionWork <- cleanupState.EmissionWork + 1

        let owner = builder.InsertBlock.Parent.Name

        let operations =
            match cleanupState.Operations.TryGetValue owner with
            | true, operations -> operations
            | false, _ ->
                let operations = ResizeArray<CleanupWorkOperation>()
                cleanupState.Owners.Add owner
                cleanupState.Operations.Add(owner, operations)
                operations

        operations.Add { TypeKey = Buk.Semantics.StableKey.value (cleanupState.TypeKey typeId) }

        // A private incomplete prefix stops unbounded lowering. Only the canonical plan
        // merge decides admission, including work from cached partitions and shared helpers.
        if cleanupState.EmissionWork > EmissionPlan.CleanupWorkLimit then
            raise (BackendLimitFailure EmissionPlan.CleanupWorkFailure)

        let dischargeElement ownerType ownerValue payload elementValue =
            let mustDropPayload = unit.Layout.Cleanup.MustDropTypes.Contains payload

            if reclaimsElementStorage unit payload then
                // An obligation-free storage-bearing payload has the no-op policy: its own
                // (recursive) reclaim plan is the authenticated operation. A MustDrop
                // payload's captured policy disposes of the element.
                dischargeChild payload elementValue
            else
                match Map.tryFind ownerType mirTypes |> Option.map _.Kind with
                | Some(MirList _)
                | Some(MirOwnedArray _) ->
                    let dispatchWord =
                        builder.BuildExtractValue(
                            ownerValue,
                            (ownerLayout unit ownerType).DischargeWordIndex.Value,
                            "reclaim_dispatch"
                        )

                    if mustDropPayload then
                        requirePolicyWord context trapType trapFunction builder dispatchWord "reclaim"

                    let dispatch =
                        builder.BuildIntToPtr(dispatchWord, pointerType, "reclaim_dispatch_function")

                    let dispatchType =
                        LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

                    builder.BuildCall2(dispatchType, dispatch, [| elementValue |], "") |> ignore
                | Some(MirSmallList _) ->
                    let dispatchWord =
                        builder.BuildExtractValue(ownerValue, 2u, "reclaim_inline_dispatch")

                    if mustDropPayload then
                        requirePolicyWord context trapType trapFunction builder dispatchWord "reclaim_inline"

                    let dispatch =
                        builder.BuildIntToPtr(dispatchWord, pointerType, "reclaim_inline_dispatch_function")

                    let dispatchType =
                        LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

                    builder.BuildCall2(dispatchType, dispatch, [| elementValue |], "") |> ignore
                | _ -> dischargeChild payload elementValue

        let reclaimOwner payload isList =
            let words = readOwner (ownerLayout unit typeId) builder value "reclaim"

            let allocated =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_allocated")

            let complete =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_complete")

            let hasBacking =
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    words.Backing,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "reclaim_has_backing"
                )

            builder.BuildCondBr(hasBacking, allocated, complete) |> ignore
            builder.PositionAtEnd allocated

            if requiresChild payload then
                if isList then
                    countedLoop context builder words.Count.Value "reclaim_element" (fun offset ->
                        let address = ownerElement builder (llvmType payload) words offset "reclaim_element"

                        dischargeElement
                            typeId
                            value
                            payload
                            (builder.BuildLoad2(llvmType payload, address, "reclaim_element_value")))
                else
                    let payloadPointer = LLVMTypeRef.CreatePointer(llvmType payload, 0u)

                    let typedBacking =
                        builder.BuildPointerCast(words.Backing, payloadPointer, "reclaim_payload")

                    dischargeChild payload (builder.BuildLoad2(llvmType payload, typedBacking, "reclaim_payload_value"))

            (allocatorReclaim builder) words.Provider words.Context words.Backing "reclaim"

            builder.BuildBr(complete) |> ignore
            builder.PositionAtEnd complete

        let reclaimInline payload storageType capacity count storage =
            if capacity > 0UL then
                let storageAddress =
                    entryAlloca builder (llvmType storageType) "reclaim_inline_storage"

                builder.BuildStore(storage, storageAddress) |> ignore
                let arrayType = LLVMTypeRef.CreateArray2(llvmType payload, capacity)
                let zero = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

                countedLoop context builder count "reclaim_inline" (fun index ->
                    let elements =
                        builder.BuildStructGEP2(llvmType storageType, storageAddress, 0u, "reclaim_inline_elements")

                    let element =
                        builder.BuildLoad2(
                            llvmType payload,
                            builder.BuildGEP2(arrayType, elements, [| zero; index |], "reclaim_inline_element_address"),
                            "reclaim_inline_element_value"
                        )

                    dischargeElement typeId value payload element)

        match Map.tryFind typeId mirTypes with
        | Some { Kind = MirBox payload } -> reclaimOwner payload false
        // An unmarked callable owner (CE1): its cleanup word reclaims what the environment
        // owns; the environment's own memory belongs to its placement owner.
        | Some { Kind = MirCallable _ } ->
            dischargeCallableEnvironment context pointerType builder value "reclaim_callable"
        | Some { Kind = MirList payload }
        | Some { Kind = MirOwnedArray payload } -> reclaimOwner payload true
        | Some { Kind = MirSmallList(_, _, DependentExtent _) } ->
            invalidOp "dependent SmallList capacity reached LLVM cleanup"
        | Some { Kind = MirSmallList(payload, storageType, KnownExtent capacity) } when requiresChild payload ->
            reclaimInline
                payload
                storageType
                capacity
                (builder.BuildExtractValue(value, 1u, "reclaim_inline_count"))
                (builder.BuildExtractValue(value, 0u, "reclaim_inline_owner_storage"))
        // A SmallList iterator holds its SmallList, whose count is the elements not yet
        // moved out (Next removes the first), so its remaining elements are reclaimed as the
        // SmallList's (RS7).
        | Some { Kind = MirSmallListIterator representation } when requiresChild representation ->
            dischargeChild representation (builder.BuildExtractValue(value, 0u, "reclaim_iterator_owner"))
        | Some { Kind = MirStruct; Fields = fields }
        | Some { Kind = MirViewStruct
                 Fields = fields }
        | Some { Kind = MirTuple _; Fields = fields }
        | Some { Kind = MirOpaque _; Fields = fields } ->
            fields
            |> List.iter (fun field ->
                if requiresChild field.Type then
                    dischargeChild
                        field.Type
                        (builder.BuildExtractValue(value, fieldIndexes[field.FieldId], "reclaim_field")))
        // A failure set has the union's {tag, one element per member} layout, so a caught
        // value whose selected member owns storage or needs discharge is reclaimed alike.
        | Some { Kind = MirUnion; Cases = unionCases }
        | Some { Kind = MirFailureSet _
                 Cases = unionCases } ->
            let relevant =
                unionCases
                |> List.filter (fun case -> case.Fields |> List.exists (fun field -> requiresChild field.Type))

            if not relevant.IsEmpty then
                let continuation =
                    context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_union_done")

                let tag = builder.BuildExtractValue(value, tagIndexes[typeId], "reclaim_union_tag")

                for index, case in relevant |> List.indexed do
                    let selected =
                        context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_union_case")

                    let next =
                        if index = relevant.Length - 1 then
                            continuation
                        else
                            context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_union_next")

                    builder.BuildCondBr(
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntEQ,
                            tag,
                            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[case.CaseId], false),
                            "reclaim_union_matches"
                        ),
                        selected,
                        next
                    )
                    |> ignore

                    builder.PositionAtEnd selected

                    case.Fields
                    |> List.iter (fun field ->
                        if requiresChild field.Type then
                            dischargeChild
                                field.Type
                                (builder.BuildExtractValue(value, fieldIndexes[field.FieldId], "reclaim_case_field")))

                    builder.BuildBr(continuation) |> ignore
                    builder.PositionAtEnd next

                builder.PositionAtEnd continuation
        | _ ->
            match Map.tryFind typeId fixedArrays with
            | Some array when requiresChild array.ElementTypeId ->
                let length =
                    match array.Length with
                    | KnownExtent length -> length
                    | DependentExtent _ -> invalidOp "dependent fixed-array extent reached LLVM cleanup"

                reclaimInline
                    array.ElementTypeId
                    typeId
                    length
                    (LLVMValueRef.CreateConstInt(context.Int64Type, length, false))
                    value
            | _ -> ()

    // RS4: the StorageReclaim of a storage-recursive component is one routine per LLVM
    // module, `(i32 owner, ptr value)`, named from its members' stable type keys
    // (`__buk_helper_...`, NativeSymbols), created on first use with private linkage. It visits the node an owner holds in pre-order over its inline
    // representation (fields and the active case in declaration order, elements in index
    // order), expanding the component's non-owner members inline and offering each of its
    // owners. An offered owner that is empty is reclaimed on the spot; of the occupied ones,
    // every one but the last is reclaimed by a bounded recursive call, and the last becomes
    // the next iteration, so list-shaped data takes constant native stack. Storage outside
    // the component is reclaimed inline; another component's owner cuts to its own routine.
    //
    // `cut` is what every cleanup wrapper asks first: an owner of an unblocked recursive
    // component is reclaimed by calling its routine on an entry-block copy, and an owner of
    // a blocked (obligation-carrying) component fails closed with LLVM003, wherever the
    // expansion started, so no expansion runs past a component's inline weight.
    let recursiveCut
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (llvmType: TypeId -> LLVMTypeRef)
        (sizeOf: TypeId -> uint64)
        (pointerType: LLVMTypeRef)
        allocatorReclaim
        reclaimValueWith
        (naming: HelperNaming)
        (routines: Dictionary<int, LLVMValueRef * LLVMTypeRef>)
        =
        let plan = unit.Layout.Cleanup.Recursive

        let components =
            plan.Components
            |> List.map (fun component' -> component'.Id, component')
            |> Map.ofList

        let storageTypes = unit.Layout.Cleanup.StorageTypes

        let routineType =
            LLVMTypeRef.CreateFunction(context.VoidType, [| context.Int32Type; pointerType |], false)

        let ownerIndex (component': RecursiveCleanupComponent) typeId =
            component'.Owners |> List.findIndex ((=) typeId)

        let callRoutine (builder: LLVMBuilderRef) (routine: LLVMValueRef) index (address: LLVMValueRef) =
            builder.BuildCall2(
                routineType,
                routine,
                [| LLVMValueRef.CreateConstInt(context.Int32Type, uint64 index, false)
                   address |],
                ""
            )
            |> ignore

        let rec routineFor (component': RecursiveCleanupComponent) =
            if component'.Blocked then
                raise (
                    BackendLimitFailure
                        "LLVM003 reclaim routine requested for an obligation-carrying recursive component"
                )

            match routines.TryGetValue component'.Id with
            | true, (routine, _) -> routine
            | _ ->
                // Named by its members' stable type keys, never by the component's ordinal.
                let mutable routine =
                    addUniqueFunction
                        llvmModule
                        (keyedHelperName
                            naming
                            "reclaim-recursive"
                            (component'.Members
                             |> List.map (naming.TypeKey >> StableKey.value)
                             |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))))
                        routineType

                shareHelper naming llvmModule routine
                routines[component'.Id] <- (routine, routineType)
                emitRoutine component' routine
                routine

        and emitRoutine (component': RecursiveCleanupComponent) (routine: LLVMValueRef) =
            use builder = context.CreateBuilder()
            let entry = context.AppendBasicBlock(routine, "entry")
            builder.PositionAtEnd entry
            let none = LLVMValueRef.CreateConstInt(context.Int32Type, UInt64.MaxValue, true)
            let largest = component'.Owners |> List.maxBy sizeOf |> llvmType
            let slotA = builder.BuildAlloca(largest, "recursive_slot_a")
            let slotB = builder.BuildAlloca(largest, "recursive_slot_b")
            let currentAddress = builder.BuildAlloca(pointerType, "recursive_current")
            let pendingAddress = builder.BuildAlloca(pointerType, "recursive_pending")
            let kindAddress = builder.BuildAlloca(context.Int32Type, "recursive_kind")

            let pendingKindAddress =
                builder.BuildAlloca(context.Int32Type, "recursive_pending_kind")

            builder.BuildStore(routine.GetParam(1u), currentAddress) |> ignore
            builder.BuildStore(slotA, pendingAddress) |> ignore
            builder.BuildStore(routine.GetParam(0u), kindAddress) |> ignore
            let loop = context.AppendBasicBlock(routine, "recursive_loop")
            let next = context.AppendBasicBlock(routine, "recursive_next")
            let advance = context.AppendBasicBlock(routine, "recursive_advance")
            let complete = context.AppendBasicBlock(routine, "recursive_complete")
            builder.BuildBr(loop) |> ignore
            builder.PositionAtEnd loop
            builder.BuildStore(none, pendingKindAddress) |> ignore

            let kind =
                builder.BuildLoad2(context.Int32Type, kindAddress, "recursive_owner_kind")

            let current = builder.BuildLoad2(pointerType, currentAddress, "recursive_owner")
            let switch = builder.BuildSwitch(kind, complete, uint32 component'.Owners.Length)

            let isNull (pointer: LLVMValueRef) (name: string) =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, pointer, LLVMValueRef.CreateConstNull(pointerType), name)

            // An owner of this component in the node being visited: empty ones are leaves,
            // and the previous occupied one, now known not to be the last, recurses.
            let offer ownerType (value: LLVMValueRef) =
                let index = ownerIndex component' ownerType
                let words = readOwner (ownerLayout unit ownerType) builder value "recursive_offer"

                let occupied =
                    match words.Count with
                    | Some count ->
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntNE,
                            count,
                            LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                            "recursive_offer_occupied"
                        )
                    | None -> builder.BuildNot(isNull words.Backing "recursive_offer_empty", "recursive_offer_occupied")

                let occupiedBlock = context.AppendBasicBlock(routine, "recursive_offer_occupied")
                let emptyBlock = context.AppendBasicBlock(routine, "recursive_offer_empty")
                let flushBlock = context.AppendBasicBlock(routine, "recursive_offer_flush")
                let keepBlock = context.AppendBasicBlock(routine, "recursive_offer_keep")
                let doneBlock = context.AppendBasicBlock(routine, "recursive_offer_done")
                builder.BuildCondBr(occupied, occupiedBlock, emptyBlock) |> ignore
                builder.PositionAtEnd emptyBlock

                match words.Count with
                | Some _ ->
                    let reclaimBlock = context.AppendBasicBlock(routine, "recursive_offer_reclaim")

                    builder.BuildCondBr(isNull words.Backing "recursive_offer_unallocated", doneBlock, reclaimBlock)
                    |> ignore

                    builder.PositionAtEnd reclaimBlock
                    (allocatorReclaim builder) words.Provider words.Context words.Backing "recursive_offer"
                    builder.BuildBr(doneBlock) |> ignore
                | None -> builder.BuildBr(doneBlock) |> ignore

                builder.PositionAtEnd occupiedBlock

                let pendingKind =
                    builder.BuildLoad2(context.Int32Type, pendingKindAddress, "recursive_pending_kind")

                builder.BuildCondBr(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, pendingKind, none, "recursive_no_pending"),
                    keepBlock,
                    flushBlock
                )
                |> ignore

                builder.PositionAtEnd flushBlock

                let pending =
                    builder.BuildLoad2(pointerType, pendingAddress, "recursive_pending_owner")

                builder.BuildCall2(routineType, routine, [| pendingKind; pending |], "")
                |> ignore

                builder.BuildBr(keepBlock) |> ignore
                builder.PositionAtEnd keepBlock

                let pending =
                    builder.BuildLoad2(pointerType, pendingAddress, "recursive_pending_slot")

                builder.BuildStore(value, pending) |> ignore

                builder.BuildStore(
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 index, false),
                    pendingKindAddress
                )
                |> ignore

                builder.BuildBr(doneBlock) |> ignore
                builder.PositionAtEnd doneBlock

            // Step 6: the routine only visits obligation-free members (an unblocked component
            // and the children it reaches); a member with an obligation is a planning defect.
            let rec visit typeId (value: LLVMValueRef) =
                if plan.ObligationTypes.Contains typeId then
                    invalidOp "recursive reclaim routine visits a member that reaches a cleanup obligation"

                if Map.tryFind typeId plan.OwnerComponent = Some component'.Id then
                    offer typeId value
                elif not (cut builder typeId value) then
                    (reclaimValueWith builder) storageTypes.Contains visit typeId value

            for index, ownerType in List.indexed component'.Owners do
                let block = context.AppendBasicBlock(routine, "recursive_owner_case")
                switch.AddCase(LLVMValueRef.CreateConstInt(context.Int32Type, uint64 index, false), block)
                builder.PositionAtEnd block
                let value = builder.BuildLoad2(llvmType ownerType, current, "recursive_owner_value")
                let words = readOwner (ownerLayout unit ownerType) builder value "recursive"
                let allocated = context.AppendBasicBlock(routine, "recursive_allocated")

                builder.BuildCondBr(isNull words.Backing "recursive_unallocated", next, allocated)
                |> ignore

                builder.PositionAtEnd allocated

                match mirTypes[ownerType].Kind with
                | MirBox payload ->
                    let typedBacking =
                        builder.BuildPointerCast(
                            words.Backing,
                            LLVMTypeRef.CreatePointer(llvmType payload, 0u),
                            "recursive_payload"
                        )

                    visit payload (builder.BuildLoad2(llvmType payload, typedBacking, "recursive_payload_value"))
                | MirList payload
                | MirOwnedArray payload ->
                    countedLoop context builder words.Count.Value "recursive_element" (fun offset ->
                        let address =
                            ownerElement builder (llvmType payload) words offset "recursive_element"

                        visit payload (builder.BuildLoad2(llvmType payload, address, "recursive_element_value")))
                | _ -> invalidOp "recursive cleanup owner is not a storage owner"

                (allocatorReclaim builder) words.Provider words.Context words.Backing "recursive"
                builder.BuildBr(next) |> ignore

            builder.PositionAtEnd next

            let pendingKind =
                builder.BuildLoad2(context.Int32Type, pendingKindAddress, "recursive_next_kind")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, pendingKind, none, "recursive_finished"),
                complete,
                advance
            )
            |> ignore

            // The last occupied owner is the next iteration: its slot becomes current and
            // the other slot (never the caller's owner) takes the next pending owner.
            builder.PositionAtEnd advance

            let pending =
                builder.BuildLoad2(pointerType, pendingAddress, "recursive_next_owner")

            builder.BuildStore(pending, currentAddress) |> ignore

            builder.BuildStore(
                builder.BuildSelect(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, pending, slotA, "recursive_was_a"),
                    slotB,
                    slotA,
                    "recursive_other_slot"
                ),
                pendingAddress
            )
            |> ignore

            builder.BuildStore(pendingKind, kindAddress) |> ignore
            builder.BuildBr(loop) |> ignore
            builder.PositionAtEnd complete
            builder.BuildRetVoid() |> ignore

        and cut (builder: LLVMBuilderRef) typeId (value: LLVMValueRef) =
            match Map.tryFind typeId plan.OwnerComponent with
            | None -> false
            | Some id ->
                let component' = components[id]

                if component'.Blocked then
                    raise (BackendLimitFailure "LLVM003 obligation-carrying recursive cleanup graph")

                let routine = routineFor component'
                let address = entryAlloca builder (llvmType typeId) "recursive_owner"
                builder.BuildStore(value, address) |> ignore
                callRoutine builder routine (ownerIndex component' typeId) address
                true

        cut

    let rec reclaimValue cut ownsStorage reclaimValueWith (builder: LLVMBuilderRef) typeId value =
        if not (cut builder typeId value) then
            (reclaimValueWith builder)
                (ownsStorage Set.empty)
                ((reclaimValue cut ownsStorage reclaimValueWith) builder)
                typeId
                value

    let rec dischargeOwnedValue
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        cut
        cleanupTarget
        needsDischarge
        reclaimValueWith
        (builder: LLVMBuilderRef)
        typeId
        value
        =
        match cleanupTarget typeId with
        | Some target ->
            let targetFunction, targetType = functions[target]
            builder.BuildCall2(targetType, targetFunction, [| value |], "") |> ignore
        | None ->
            if not (cut builder typeId value) && needsDischarge Set.empty typeId then
                (reclaimValueWith builder)
                    (needsDischarge Set.empty)
                    ((dischargeOwnedValue functions cut cleanupTarget needsDischarge reclaimValueWith) builder)
                    typeId
                    value

    let reclaimOwnedValue
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        cut
        cleanupTarget
        ownsStorage
        needsDischarge
        reclaimValueWith
        (builder: LLVMBuilderRef)
        typeId
        value
        =
        let rec reclaim childType childValue =
            let requiresChild nestedType =
                ownsStorage Set.empty nestedType || needsDischarge Set.empty nestedType

            let dischargeChild nestedType nestedValue =
                match cleanupTarget nestedType, ownsStorage Set.empty nestedType with
                | Some target, false ->
                    let targetFunction, targetType = functions[target]
                    builder.BuildCall2(targetType, targetFunction, [| nestedValue |], "") |> ignore
                | _ -> reclaim nestedType nestedValue

            if not (cut builder childType childValue) then
                (reclaimValueWith builder) requiresChild dischargeChild childType childValue

        // Storage reclaim is the root operation; a root cleanup target is a child-level
        // semantic discharge entry and must not recursively invoke itself.
        reclaim typeId value

    // The provider and context words come from the planned storage-owner layout, the
    // one owner of where a Box, List or OwnedArray keeps them (G12: OwnedArray shares
    // List's layout, not Box's).
    let reclaimStorageBacking
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        allocatorReclaim
        (pointerType: LLVMTypeRef)
        (builder: LLVMBuilderRef)
        typeId
        value
        =
        match tryOwnerLayout unit typeId with
        | Some layout ->
            let words = readOwner layout builder value "closure_reclaim"

            let allocated =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "closure_reclaim_allocated")

            let complete =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "closure_reclaim_complete")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    words.Backing,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "closure_reclaim_has_backing"
                ),
                allocated,
                complete
            )
            |> ignore

            builder.PositionAtEnd allocated
            (allocatorReclaim builder) words.Provider words.Context words.Backing "closure_reclaim"
            builder.BuildBr(complete) |> ignore
            builder.PositionAtEnd complete
        | None -> ()

    // RS7: how DischargeRemaining and SmallList.Clear dispose of one remaining element. A
    // non-zero dispatch word is the collection's discharge policy and runs unchanged. A zero
    // word is the default no-op policy, which only an obligation-free payload carries; when
    // that payload owns storage (`reclaimsElementStorage`), the element's storage is still
    // reclaimed, through the recursive reclaim routine where one applies (StorageReclaim,
    // not semantic discharge). A MustDrop payload always runs its policy (K46 (B)).
    let private disposeRemainingElement
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (builder: LLVMBuilderRef)
        reclaimOwnedValue
        (mustDropPayload: bool)
        (storagePayload: bool)
        (dispatchWord: LLVMValueRef)
        (zero64: LLVMValueRef)
        (dispatchType: LLVMTypeRef)
        (dispatch: LLVMValueRef)
        payload
        (element: LLVMValueRef)
        (prefix: string)
        =
        if storagePayload then
            let functionValue = builder.InsertBlock.Parent
            let policy = context.AppendBasicBlock(functionValue, $"{prefix}_policy")
            let reclaim = context.AppendBasicBlock(functionValue, $"{prefix}_reclaim")
            let disposed = context.AppendBasicBlock(functionValue, $"{prefix}_disposed")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, $"{prefix}_storage_only"),
                reclaim,
                policy
            )
            |> ignore

            builder.PositionAtEnd policy
            builder.BuildCall2(dispatchType, dispatch, [| element |], "") |> ignore
            builder.BuildBr(disposed) |> ignore
            builder.PositionAtEnd reclaim
            (reclaimOwnedValue builder) payload element
            builder.BuildBr(disposed) |> ignore
            builder.PositionAtEnd disposed
        else
            if mustDropPayload then
                requirePolicyWord context trapType trapFunction builder dispatchWord prefix

            builder.BuildCall2(dispatchType, dispatch, [| element |], "") |> ignore

    let dischargeSmallList
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (llvmType: TypeId -> LLVMTypeRef)
        (pointerType: LLVMTypeRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (zero64: LLVMValueRef)
        reclaimOwnedValue
        (addressOf: AddressOf)
        (functionState: FunctionState)
        prefix
        (operand: MirValue)
        =
        let builder = functionState.Builder

        let representation, payload, storageType, capacity =
            match mirTypes[operand.Type].Kind with
            | MirSmallList(payload, storage, KnownExtent capacity) -> operand.Type, payload, storage, capacity
            | MirSmallListIterator representation ->
                match mirTypes[representation].Kind with
                | MirSmallList(payload, storage, KnownExtent capacity) -> representation, payload, storage, capacity
                | _ -> invalidOp "verified SmallList iterator representation is not a SmallList"
            | _ -> invalidOp "verified SmallList discharge lacks SmallList type"

        let operandAddress = addressOf functionState operand

        let ownerAddress =
            if representation = operand.Type then
                operandAddress
            else
                builder.BuildStructGEP2(llvmType operand.Type, operandAddress, 0u, $"{prefix}_representation")

        let owner =
            builder.BuildLoad2(llvmType representation, ownerAddress, $"{prefix}_owner")

        let count = builder.BuildExtractValue(owner, 1u, $"{prefix}_count")
        let dispatchWord = builder.BuildExtractValue(owner, 2u, $"{prefix}_dispatch")

        let dispatchType =
            LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

        let dispatch =
            builder.BuildIntToPtr(dispatchWord, pointerType, $"{prefix}_function")

        let functionValue = builder.InsertBlock.Parent
        let startBlock = builder.InsertBlock
        let loopBlock = context.AppendBasicBlock(functionValue, $"{prefix}_loop")
        let doneBlock = context.AppendBasicBlock(functionValue, $"{prefix}_done")

        let empty =
            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero64, $"{prefix}_empty")

        let storagePayload = reclaimsElementStorage unit payload
        let mustDropPayload = unit.Layout.Cleanup.MustDropTypes.Contains payload

        let skip =
            if storagePayload || mustDropPayload then
                empty
            else
                builder.BuildOr(
                    empty,
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, $"{prefix}_trivial"),
                    $"{prefix}_skip"
                )

        builder.BuildCondBr(skip, doneBlock, loopBlock) |> ignore

        builder.PositionAtEnd loopBlock
        let remaining = builder.BuildPhi(context.Int64Type, $"{prefix}_remaining")
        remaining.AddIncoming([| count |], [| startBlock |], 1u)
        let one64 = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)
        let index = builder.BuildSub(remaining, one64, $"{prefix}_index")

        let storage =
            builder.BuildStructGEP2(llvmType representation, ownerAddress, 0u, $"{prefix}_storage")

        let elements =
            builder.BuildStructGEP2(llvmType storageType, storage, 0u, $"{prefix}_elements")

        let elementAddress =
            builder.BuildGEP2(
                LLVMTypeRef.CreateArray2(llvmType payload, capacity),
                elements,
                [| zero64; index |],
                $"{prefix}_element_address"
            )

        let element =
            builder.BuildLoad2(llvmType payload, elementAddress, $"{prefix}_element")

        disposeRemainingElement
            context
            trapType
            trapFunction
            builder
            reclaimOwnedValue
            mustDropPayload
            storagePayload
            dispatchWord
            zero64
            dispatchType
            dispatch
            payload
            element
            prefix

        let loopTail = builder.InsertBlock

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, index, zero64, $"{prefix}_complete"),
            doneBlock,
            loopBlock
        )
        |> ignore

        remaining.AddIncoming([| index |], [| loopTail |], 1u)
        builder.PositionAtEnd doneBlock

        builder.BuildStore(builder.BuildInsertValue(owner, zero64, 1u, $"{prefix}_cleared"), ownerAddress)
        |> ignore

    let dischargeList
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (llvmType: TypeId -> LLVMTypeRef)
        (pointerType: LLVMTypeRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (zero64: LLVMValueRef)
        reclaimOwnedValue
        (addressOf: AddressOf)
        (functionState: FunctionState)
        prefix
        (operand: MirValue)
        =
        let builder = functionState.Builder

        let payload =
            match mirTypes[operand.Type].Kind with
            | MirList payload
            | MirOwnedArray payload -> payload
            | _ -> invalidOp "verified collection discharge lacks an owning collection type"

        let layout =
            unit.Layout.StorageOwners
            |> List.find (fun owner -> owner.TypeId = operand.Type)

        let ownerAddress = addressOf functionState operand

        let owner =
            builder.BuildLoad2(llvmType operand.Type, ownerAddress, $"{prefix}_owner")

        let count =
            builder.BuildExtractValue(owner, layout.CountIndex.Value, $"{prefix}_count")

        let cursor =
            builder.BuildExtractValue(owner, layout.CursorIndex.Value, $"{prefix}_cursor")

        let dispatchWord =
            builder.BuildExtractValue(owner, layout.DischargeWordIndex.Value, $"{prefix}_dispatch")

        let dispatchType =
            LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

        let dispatch =
            builder.BuildIntToPtr(dispatchWord, pointerType, $"{prefix}_function")

        let functionValue = builder.InsertBlock.Parent
        let startBlock = builder.InsertBlock
        let loopBlock = context.AppendBasicBlock(functionValue, $"{prefix}_loop")
        let doneBlock = context.AppendBasicBlock(functionValue, $"{prefix}_done")

        let empty =
            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero64, $"{prefix}_empty")

        let storagePayload = reclaimsElementStorage unit payload
        let mustDropPayload = unit.Layout.Cleanup.MustDropTypes.Contains payload

        let skip =
            if storagePayload || mustDropPayload then
                empty
            else
                builder.BuildOr(
                    empty,
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, $"{prefix}_trivial"),
                    $"{prefix}_skip"
                )

        builder.BuildCondBr(skip, doneBlock, loopBlock) |> ignore

        builder.PositionAtEnd loopBlock
        let remaining = builder.BuildPhi(context.Int64Type, $"{prefix}_remaining")
        remaining.AddIncoming([| count |], [| startBlock |], 1u)
        let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)
        let next = builder.BuildSub(remaining, one, $"{prefix}_next")
        let index = builder.BuildAdd(cursor, next, $"{prefix}_index")

        let backing =
            builder.BuildPointerCast(
                builder.BuildExtractValue(owner, layout.BackingPointerIndex, $"{prefix}_backing"),
                LLVMTypeRef.CreatePointer(llvmType payload, 0u),
                $"{prefix}_elements"
            )

        let element =
            builder.BuildLoad2(
                llvmType payload,
                builder.BuildGEP2(llvmType payload, backing, [| index |], $"{prefix}_element_address"),
                $"{prefix}_element"
            )

        disposeRemainingElement
            context
            trapType
            trapFunction
            builder
            reclaimOwnedValue
            mustDropPayload
            storagePayload
            dispatchWord
            zero64
            dispatchType
            dispatch
            payload
            element
            prefix

        let loopTail = builder.InsertBlock

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, next, zero64, $"{prefix}_complete"),
            doneBlock,
            loopBlock
        )
        |> ignore

        remaining.AddIncoming([| next |], [| loopTail |], 1u)
        builder.PositionAtEnd doneBlock

        builder.BuildStore(
            builder.BuildInsertValue(owner, zero64, layout.CountIndex.Value, $"{prefix}_cleared"),
            ownerAddress
        )
        |> ignore

    let sharedParts
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (sharedControlType: TypeId -> LLVMTypeRef)
        (emitValue: EmitValue)
        (functionState: FunctionState)
        prefix
        (operand: MirValue)
        =
        let builder = functionState.Builder

        let payload =
            match mirTypes[operand.Type].Kind with
            | MirShared payload
            | MirWeak payload -> payload
            | _ -> invalidOp "verified shared intrinsic lacks a shared owner"

        let owner = emitValue functionState operand
        let controlType = sharedControlType payload

        let control =
            builder.BuildPointerCast(owner, LLVMTypeRef.CreatePointer(controlType, 0u), $"{prefix}_control")

        payload, owner, controlType, control

    let atomicIncrement
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (zero64: LLVMValueRef)
        (functionState: FunctionState)
        prefix
        address
        owner
        =
        let builder = functionState.Builder
        let functionValue = builder.InsertBlock.Parent
        let loop = context.AppendBasicBlock(functionValue, $"{prefix}_increment")
        let attempt = context.AppendBasicBlock(functionValue, $"{prefix}_attempt")
        let overflow = context.AppendBasicBlock(functionValue, $"{prefix}_overflow")
        let complete = context.AppendBasicBlock(functionValue, $"{prefix}_complete")
        builder.BuildBr(loop) |> ignore
        builder.PositionAtEnd loop

        let current =
            builder.BuildAtomicRMW(
                LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpOr,
                address,
                zero64,
                LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                false
            )

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntEQ,
                current,
                LLVMValueRef.CreateConstInt(context.Int64Type, UInt64.MaxValue, false),
                $"{prefix}_at_limit"
            ),
            overflow,
            attempt
        )
        |> ignore

        builder.PositionAtEnd attempt

        let next =
            builder.BuildAdd(current, LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false), $"{prefix}_next")

        let exchanged: LLVMValueRef =
            LLVM.BuildAtomicCmpXchg(
                LLVMBuilderRef.op_Implicit builder,
                LLVMValueRef.op_Implicit address,
                LLVMValueRef.op_Implicit current,
                LLVMValueRef.op_Implicit next,
                LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                0
            )
            |> LLVMValueRef.op_Implicit

        builder.BuildCondBr(builder.BuildExtractValue(exchanged, 1u, $"{prefix}_won"), complete, loop)
        |> ignore

        builder.PositionAtEnd overflow

        match functionState.CheckedRefCountPanic with
        | Some panic -> builder.BuildBr(panic) |> ignore
        | None ->
            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
            builder.BuildUnreachable() |> ignore

        builder.PositionAtEnd complete
        owner

    let freeShared
        (context: LLVMContextRef)
        (sharedControlPlan: TypeId -> SharedControlBlockPlan)
        (pointerType: LLVMTypeRef)
        allocatorReclaim
        (functionState: FunctionState)
        prefix
        payload
        controlType
        control
        =
        let builder = functionState.Builder
        let plan = sharedControlPlan payload

        let provider =
            builder.BuildLoad2(
                context.Int64Type,
                builder.BuildStructGEP2(controlType, control, plan.ProviderWordIndex, $"{prefix}_provider_address"),
                $"{prefix}_provider"
            )

        let contextWord =
            builder.BuildLoad2(
                context.Int64Type,
                builder.BuildStructGEP2(controlType, control, plan.ContextWordIndex, $"{prefix}_context_address"),
                $"{prefix}_context"
            )

        (allocatorReclaim builder)
            provider
            contextWord
            (builder.BuildPointerCast(control, pointerType, $"{prefix}_backing"))
            prefix

    let releaseWeak
        (context: LLVMContextRef)
        (sharedControlPlan: TypeId -> SharedControlBlockPlan)
        freeShared
        (functionState: FunctionState)
        prefix
        payload
        controlType
        control
        =
        let builder = functionState.Builder
        let plan = sharedControlPlan payload

        let weakAddress =
            builder.BuildStructGEP2(controlType, control, plan.WeakCountIndex, $"{prefix}_weak_address")

        let previous =
            builder.BuildAtomicRMW(
                LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpSub,
                weakAddress,
                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                false
            )

        let release = context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_free")

        let complete =
            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_complete")

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntEQ,
                previous,
                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                $"{prefix}_last"
            ),
            release,
            complete
        )
        |> ignore

        builder.PositionAtEnd release
        freeShared prefix payload controlType control
        builder.BuildBr(complete) |> ignore
        builder.PositionAtEnd complete
