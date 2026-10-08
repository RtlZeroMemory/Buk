// What this file is:
// The native discharge and backing-storage reclamation operations.
// What it does:
// Uses planned ownership sets and cleanup targets to emit aggregate, collection, callable and shared-owner cleanup.
// Why and how:
// Semantic discharge and storage reclamation remain distinct operations. Recursive emission follows member ownership and uses the captured allocator for backing storage; the emission-work counter bounds compiler expansion.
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
        allocatorReclaim
        (cleanupState: CleanupState)
        (builder: LLVMBuilderRef)
        requiresChild
        dischargeChild
        typeId
        (value: LLVMValueRef)
        =
        cleanupState.EmissionWork <- cleanupState.EmissionWork + 1

        if cleanupState.EmissionWork > 16384 then
            invalidOp "LLVM003 value cleanup emission exceeds the admitted backend work"

        let dischargeElement ownerType ownerValue payload elementValue =
            if unit.Layout.Cleanup.StorageTypes.Contains payload then
                // Storage-bearing payloads have no element-level fallback. Their
                // own recursive reclaim plan is the authenticated operation.
                dischargeChild payload elementValue
            else
                match Map.tryFind ownerType mirTypes |> Option.map _.Kind with
                | Some(MirList _)
                | Some(MirOwnedArray _) ->
                    let dispatchWord = builder.BuildExtractValue(ownerValue, 5u, "reclaim_dispatch")

                    let dispatch =
                        builder.BuildIntToPtr(dispatchWord, pointerType, "reclaim_dispatch_function")

                    let dispatchType =
                        LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

                    builder.BuildCall2(dispatchType, dispatch, [| elementValue |], "") |> ignore
                | Some(MirSmallList _) ->
                    let dispatchWord =
                        builder.BuildExtractValue(ownerValue, 2u, "reclaim_inline_dispatch")

                    let dispatch =
                        builder.BuildIntToPtr(dispatchWord, pointerType, "reclaim_inline_dispatch_function")

                    let dispatchType =
                        LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

                    builder.BuildCall2(dispatchType, dispatch, [| elementValue |], "") |> ignore
                | _ -> dischargeChild payload elementValue

        let reclaimOwner payload isList =
            let backing = builder.BuildExtractValue(value, 0u, "reclaim_backing")

            let allocated =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_allocated")

            let complete =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_complete")

            let hasBacking =
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    backing,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "reclaim_has_backing"
                )

            builder.BuildCondBr(hasBacking, allocated, complete) |> ignore
            builder.PositionAtEnd allocated

            if requiresChild payload then
                if isList then
                    let count = builder.BuildExtractValue(value, 1u, "reclaim_element_count")
                    let indexAddress = entryAlloca builder context.Int64Type "reclaim_index"
                    let remainingAddress = entryAlloca builder context.Int64Type "reclaim_remaining"

                    let owner =
                        unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = typeId)

                    let cursor =
                        owner.CursorIndex
                        |> Option.map (fun index -> builder.BuildExtractValue(value, index, "reclaim_element_cursor"))
                        |> Option.defaultValue (LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false))

                    builder.BuildStore(cursor, indexAddress) |> ignore

                    builder.BuildStore(LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false), remainingAddress)
                    |> ignore

                    let condition =
                        context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_element_condition")

                    let body = context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_element")

                    let exhausted =
                        context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_elements_done")

                    builder.BuildBr(condition) |> ignore
                    builder.PositionAtEnd condition

                    let index =
                        builder.BuildLoad2(context.Int64Type, indexAddress, "reclaim_element_index")

                    let remaining =
                        builder.BuildLoad2(context.Int64Type, remainingAddress, "reclaim_element_remaining")

                    builder.BuildCondBr(
                        builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, remaining, count, "reclaim_element_available"),
                        body,
                        exhausted
                    )
                    |> ignore

                    builder.PositionAtEnd body
                    let payloadPointer = LLVMTypeRef.CreatePointer(llvmType payload, 0u)

                    let typedBacking =
                        builder.BuildPointerCast(backing, payloadPointer, "reclaim_elements")

                    let address =
                        builder.BuildInBoundsGEP2(
                            llvmType payload,
                            typedBacking,
                            [| index |],
                            "reclaim_element_address"
                        )

                    dischargeElement
                        typeId
                        value
                        payload
                        (builder.BuildLoad2(llvmType payload, address, "reclaim_element_value"))

                    builder.BuildStore(
                        builder.BuildAdd(
                            index,
                            LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                            "reclaim_element_next"
                        ),
                        indexAddress
                    )
                    |> ignore

                    builder.BuildStore(
                        builder.BuildAdd(
                            remaining,
                            LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                            "reclaim_element_remaining_next"
                        ),
                        remainingAddress
                    )
                    |> ignore

                    builder.BuildBr(condition) |> ignore
                    builder.PositionAtEnd exhausted
                else
                    let payloadPointer = LLVMTypeRef.CreatePointer(llvmType payload, 0u)

                    let typedBacking =
                        builder.BuildPointerCast(backing, payloadPointer, "reclaim_payload")

                    dischargeChild payload (builder.BuildLoad2(llvmType payload, typedBacking, "reclaim_payload_value"))

            let providerIndex, contextIndex = if isList then 3u, 4u else 1u, 2u
            let provider = builder.BuildExtractValue(value, providerIndex, "reclaim_provider")
            let contextWord = builder.BuildExtractValue(value, contextIndex, "reclaim_context")
            (allocatorReclaim builder) provider contextWord backing "reclaim"

            builder.BuildBr(complete) |> ignore
            builder.PositionAtEnd complete

        let reclaimInline payload storageType capacity count storage =
            if capacity > 0UL then
                let storageAddress =
                    entryAlloca builder (llvmType storageType) "reclaim_inline_storage"

                builder.BuildStore(storage, storageAddress) |> ignore
                let start = builder.InsertBlock

                let loop =
                    context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_inline_element")

                let complete =
                    context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_inline_done")

                let zero = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)
                let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

                builder.BuildCondBr(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero, "reclaim_inline_empty"),
                    complete,
                    loop
                )
                |> ignore

                builder.PositionAtEnd loop
                let index = builder.BuildPhi(context.Int64Type, "reclaim_inline_index")
                index.AddIncoming([| zero |], [| start |], 1u)
                let arrayType = LLVMTypeRef.CreateArray2(llvmType payload, capacity)

                let elements =
                    builder.BuildStructGEP2(llvmType storageType, storageAddress, 0u, "reclaim_inline_elements")

                let element =
                    builder.BuildLoad2(
                        llvmType payload,
                        builder.BuildGEP2(arrayType, elements, [| zero; index |], "reclaim_inline_element_address"),
                        "reclaim_inline_element_value"
                    )

                dischargeElement typeId value payload element
                let loopTail = builder.InsertBlock
                let next = builder.BuildAdd(index, one, "reclaim_inline_next")

                builder.BuildCondBr(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, next, count, "reclaim_inline_more"),
                    loop,
                    complete
                )
                |> ignore

                index.AddIncoming([| next |], [| loopTail |], 1u)
                builder.PositionAtEnd complete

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

    let rec reclaimValue ownsStorage reclaimValueWith (builder: LLVMBuilderRef) typeId value =
        (reclaimValueWith builder)
            (ownsStorage Set.empty)
            ((reclaimValue ownsStorage reclaimValueWith) builder)
            typeId
            value

    let rec dischargeOwnedValue
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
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
        | None when needsDischarge Set.empty typeId ->
            (reclaimValueWith builder)
                (needsDischarge Set.empty)
                ((dischargeOwnedValue functions cleanupTarget needsDischarge reclaimValueWith) builder)
                typeId
                value
        | None -> ()

    let reclaimOwnedValue
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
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
        let backingLayout =
            unit.Layout.StorageOwners
            |> List.tryFind (fun owner -> owner.TypeId = typeId && owner.FieldPath.IsEmpty)
            |> Option.map (fun owner -> owner.ProviderWordIndex, owner.ContextWordIndex)

        match backingLayout with
        | Some(providerIndex, contextIndex) ->
            let backing = builder.BuildExtractValue(value, 0u, "closure_reclaim_backing")

            let allocated =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "closure_reclaim_allocated")

            let complete =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "closure_reclaim_complete")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    backing,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "closure_reclaim_has_backing"
                ),
                allocated,
                complete
            )
            |> ignore

            builder.PositionAtEnd allocated

            let provider =
                builder.BuildExtractValue(value, providerIndex, "closure_reclaim_provider")

            let contextWord =
                builder.BuildExtractValue(value, contextIndex, "closure_reclaim_context")

            (allocatorReclaim builder) provider contextWord backing "closure_reclaim"
            builder.BuildBr(complete) |> ignore
            builder.PositionAtEnd complete
        | None -> ()

    let dischargeSmallList
        (context: LLVMContextRef)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (llvmType: TypeId -> LLVMTypeRef)
        (pointerType: LLVMTypeRef)
        (zero64: LLVMValueRef)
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

        let trivial =
            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, $"{prefix}_trivial")

        builder.BuildCondBr(builder.BuildOr(empty, trivial, $"{prefix}_skip"), doneBlock, loopBlock)
        |> ignore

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

        builder.BuildCall2(dispatchType, dispatch, [| element |], "") |> ignore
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
        (zero64: LLVMValueRef)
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

        let trivial =
            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, $"{prefix}_trivial")

        builder.BuildCondBr(builder.BuildOr(empty, trivial, $"{prefix}_skip"), doneBlock, loopBlock)
        |> ignore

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

        builder.BuildCall2(dispatchType, dispatch, [| element |], "") |> ignore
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
