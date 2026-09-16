// What this file is:
// The value-lowering owner for scalar, collection, storage-view and shared-owner primitives.
// What it does:
// Emits the selected primitive using admitted layouts, native helpers and the current function state.
// Why and how:
// Only the selected primitive arm requests its operands. Collection fields and reference-count transitions use their supplied representations while recursive value/address emission stays with LlvmValues.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open LLVMSharp.Interop

open LlvmState

module internal LlvmPrimitives =
    let emit
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (stringViewType: LLVMTypeRef)
        (layoutsByType: Map<TypeId, PlannedTypeLayout>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (caseTags: Dictionary<CaseId, int32>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (sharedControlPlan: TypeId -> SharedControlBlockPlan)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        processArguments
        (processArgumentCount: LLVMValueRef)
        (processArgumentValues: LLVMValueRef)
        (nativeLengthType: LLVMTypeRef)
        nativeLength
        (zero64: LLVMValueRef)
        dischargeOwnedValue
        dischargeCallableEnvironment
        dischargeSmallList
        dischargeList
        sharedParts
        atomicIncrement
        releaseWeak
        (addressOf: AddressOf)
        (emitValue: EmitValue)
        (functionState: FunctionState)
        (value: MirValue)
        =
        let builder = functionState.Builder
        let locals = functionState.Locals

        let emitIntegerConversion operand =
            let source = emitValue functionState operand
            let targetType = llvmType value.Type

            match
                IntegerConversion.shape unit.Builtins operand.Type, IntegerConversion.shape unit.Builtins value.Type
            with
            | Some(sourceBits, sourceSigned), Some(targetBits, _) when sourceBits < targetBits ->
                if sourceSigned then
                    builder.BuildSExt(source, targetType, "integer_extend")
                else
                    builder.BuildZExt(source, targetType, "integer_extend")
            | Some(sourceBits, _), Some(targetBits, _) when sourceBits > targetBits ->
                builder.BuildTrunc(source, targetType, "integer_truncate")
            | Some _, Some _ -> source
            | _ -> invalidOp $"non-integer conversion reached LLVM lowering: {operand.Type} to {value.Type}"

        match value.Kind with
        | MirUnary(MirSharedGet, operand) ->
            let payload, _, controlType, control = sharedParts "shared_get" operand
            let plan = sharedControlPlan payload
            builder.BuildStructGEP2(controlType, control, plan.PayloadIndex, "shared_payload")
        | MirUnary(MirSharedRetain, operand) ->
            let payload, owner, controlType, control = sharedParts "shared_retain" operand
            let plan = sharedControlPlan payload

            let strong =
                builder.BuildStructGEP2(controlType, control, plan.StrongCountIndex, "shared_strong_address")

            atomicIncrement "shared_strong" strong owner
        | MirUnary(MirSharedDowngrade, operand) ->
            let payload, owner, controlType, control = sharedParts "shared_downgrade" operand
            let plan = sharedControlPlan payload

            let weak =
                builder.BuildStructGEP2(controlType, control, plan.WeakCountIndex, "shared_weak_address")

            atomicIncrement "shared_weak" weak owner
            |> fun retained -> builder.BuildPointerCast(retained, llvmType value.Type, "weak_owner")
        | MirUnary(MirWeakRelease, operand) ->
            let operand =
                match operand.Kind with
                | MirTransfer(_, _, nested) -> nested
                | _ -> operand

            let payload, _, controlType, control = sharedParts "weak_release" operand
            releaseWeak "weak_release" payload controlType control
            unitType.Undef
        | MirUnary(MirCallableDischarge, operand) ->
            let operand =
                match operand.Kind with
                | MirTransfer(_, _, nested) -> nested
                | _ -> operand

            (dischargeCallableEnvironment builder) (emitValue functionState operand) "callable_discharge"
            unitType.Undef
        | MirUnary(MirSharedRelease, operand) ->
            let operand =
                match operand.Kind with
                | MirTransfer(_, _, nested) -> nested
                | _ -> operand

            let payload, _, controlType, control = sharedParts "shared_release" operand
            let plan = sharedControlPlan payload

            let strongAddress =
                builder.BuildStructGEP2(controlType, control, plan.StrongCountIndex, "shared_release_strong_address")

            let previous =
                builder.BuildAtomicRMW(
                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpSub,
                    strongAddress,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                    false
                )

            let release =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "shared_release_payload")

            let complete =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "shared_release_complete")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    previous,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                    "shared_release_last"
                ),
                release,
                complete
            )
            |> ignore

            builder.PositionAtEnd release

            let payloadValue =
                builder.BuildLoad2(
                    llvmType payload,
                    builder.BuildStructGEP2(controlType, control, plan.PayloadIndex, "shared_release_payload_address"),
                    "shared_release_payload_value"
                )

            (dischargeOwnedValue builder) payload payloadValue

            releaseWeak "shared_release_implicit_weak" payload controlType control
            builder.BuildBr(complete) |> ignore
            builder.PositionAtEnd complete
            unitType.Undef
        | MirUnary(MirWeakUpgrade, operand) ->
            let payload, owner, controlType, control = sharedParts "weak_upgrade" operand
            let plan = sharedControlPlan payload

            let strongAddress =
                builder.BuildStructGEP2(controlType, control, plan.StrongCountIndex, "weak_upgrade_strong_address")

            let functionValue = builder.InsertBlock.Parent
            let loop = context.AppendBasicBlock(functionValue, "weak_upgrade_load")
            let attempt = context.AppendBasicBlock(functionValue, "weak_upgrade_attempt")
            let absent = context.AppendBasicBlock(functionValue, "weak_upgrade_none")
            let overflow = context.AppendBasicBlock(functionValue, "weak_upgrade_overflow")
            let present = context.AppendBasicBlock(functionValue, "weak_upgrade_some")
            let complete = context.AppendBasicBlock(functionValue, "weak_upgrade_complete")
            builder.BuildBr(loop) |> ignore
            builder.PositionAtEnd loop

            let current =
                builder.BuildAtomicRMW(
                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpOr,
                    strongAddress,
                    zero64,
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                    false
                )

            let nonzero = context.AppendBasicBlock(functionValue, "weak_upgrade_nonzero")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, current, zero64, "weak_upgrade_expired"),
                absent,
                nonzero
            )
            |> ignore

            builder.PositionAtEnd nonzero

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    current,
                    LLVMValueRef.CreateConstInt(context.Int64Type, UInt64.MaxValue, false),
                    "weak_upgrade_at_limit"
                ),
                overflow,
                attempt
            )
            |> ignore

            builder.PositionAtEnd attempt

            let next =
                builder.BuildAdd(
                    current,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                    "weak_upgrade_next"
                )

            let exchanged: LLVMValueRef =
                LLVM.BuildAtomicCmpXchg(
                    LLVMBuilderRef.op_Implicit builder,
                    LLVMValueRef.op_Implicit strongAddress,
                    LLVMValueRef.op_Implicit current,
                    LLVMValueRef.op_Implicit next,
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                    0
                )
                |> LLVMValueRef.op_Implicit

            builder.BuildCondBr(builder.BuildExtractValue(exchanged, 1u, "weak_upgrade_won"), present, loop)
            |> ignore

            builder.PositionAtEnd overflow

            match functionState.CheckedRefCountPanic with
            | Some panic -> builder.BuildBr(panic) |> ignore
            | None ->
                builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                builder.BuildUnreachable() |> ignore

            let option = unit.Runtime.OptionCarriers[value.Type]

            let tagged caseId =
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                    tagIndexes[value.Type],
                    "weak_upgrade_option_tag"
                )

            builder.PositionAtEnd present

            let selected =
                builder.BuildInsertValue(
                    tagged option.SomeCase,
                    builder.BuildPointerCast(owner, llvmType option.PayloadType, "weak_upgrade_shared"),
                    fieldIndexes[option.SomeField],
                    "weak_upgrade_some"
                )

            builder.BuildBr(complete) |> ignore
            builder.PositionAtEnd absent
            let empty = tagged option.NoneCase
            builder.BuildBr(complete) |> ignore
            builder.PositionAtEnd complete
            let result = builder.BuildPhi(llvmType value.Type, "weak_upgrade")
            result.AddIncoming([| selected; empty |], [| present; absent |], 2u)
            result
        | MirUnary(MirListDischargeRemaining, operand) ->
            let operand =
                match operand.Kind with
                | MirTransfer(_, _, nested) -> nested
                | _ -> operand

            dischargeList "collection_cleanup" operand
            (llvmType value.Type).Undef
        | MirUnary(MirOwnedArrayFromList, operand) ->
            let source = emitValue functionState operand

            [ 0u .. 6u ]
            |> List.fold
                (fun converted index ->
                    builder.BuildInsertValue(
                        converted,
                        builder.BuildExtractValue(source, index, $"owned_array_field_{index}"),
                        index,
                        $"owned_array_{index}"
                    ))
                (llvmType value.Type).Undef
        | MirUnary(MirNegate, operand) -> invalidOp $"checked negation remained nested in codegen-ready MIR: {operand}"
        | MirUnary(MirNot, operand) -> builder.BuildNot(emitValue functionState operand, "not")
        | MirUnary(MirIntegerConvert _, operand) -> emitIntegerConversion operand
        | MirUnary(MirNullPointer, operand) ->
            emitValue functionState operand |> ignore
            LLVMValueRef.CreateConstNull(llvmType value.Type)
        | MirUnary(MirPointerNullable, operand) -> emitValue functionState operand
        | MirUnary(MirPointerIsNotNull, operand) ->
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntNE,
                emitValue functionState operand,
                LLVMValueRef.CreateConstNull(llvmType operand.Type),
                "pointer_is_not_null"
            )
        | MirUnary(MirViewRead, operand) ->
            builder.BuildLoad2(llvmType value.Type, emitValue functionState operand, "view_read")
        | MirUnary((MirPointerRead | MirPointerTake | MirOutTake | MirAssumeInit), operand) ->
            builder.BuildLoad2(llvmType value.Type, emitValue functionState operand, "raw_pointer_read")
        | MirUnary((MirPointerReinterpret | MirViewFromRaw _ | MirMutViewFromRaw _), operand) ->
            emitValue functionState operand
        | MirUnary(MirAssumeNonNull, operand) -> emitValue functionState operand
        | MirUnary(MirUninitCreate, operand) ->
            emitValue functionState operand |> ignore

            let payload =
                match layoutsByType[value.Type].Representation with
                | PlannedAddress payload -> payload
                | _ -> invalidOp "verified uninitialized value lacks address layout"

            builder.BuildAlloca(llvmType payload, "uninitialized_storage")
        | MirUnary((MirBoxGet | MirBoxGetMut), operand) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type)

            builder.BuildExtractValue(emitValue functionState operand, owner.BackingPointerIndex, "box_view")
        | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount), operand) ->
            builder.BuildExtractValue(emitValue functionState operand, 1u, "span_count")
        | MirUnary((MirSpanAsPointer | MirMutableSpanAsPointer), operand) ->
            builder.BuildExtractValue(emitValue functionState operand, 0u, "span_address")
        | MirUnary(MirOwnedArrayAsPointer, operand) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type)

            builder.BuildExtractValue(
                emitValue functionState operand,
                owner.BackingPointerIndex,
                "owned_array_stable_address"
            )
        | MirUnary(MirStringAsBytes, operand) ->
            let text = emitValue functionState operand

            builder.BuildInsertValue(
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    builder.BuildExtractValue(text, 0u, "text_bytes_address"),
                    0u,
                    "text_bytes_address"
                ),
                builder.BuildExtractValue(text, 1u, "text_bytes_count"),
                1u,
                "text_bytes_count"
            )
        | MirUnary(MirFixedArrayCount, operand) ->
            emitValue functionState operand |> ignore

            match layoutsByType[operand.Type].Representation with
            | PlannedFixedArray(_, length) -> LLVMValueRef.CreateConstInt(context.Int64Type, length, false)
            | _ -> invalidOp "verified fixed-array Count lacks fixed-array layout"
        | MirUnary((MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan), operand) ->
            let payload, length =
                match layoutsByType[operand.Type].Representation with
                | PlannedFixedArray(payload, length) -> payload, length
                | _ -> invalidOp "verified fixed-array span lacks fixed-array layout"

            let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

            let storage =
                builder.BuildStructGEP2(llvmType operand.Type, addressOf functionState operand, 0u, "array_storage")

            let address =
                builder.BuildGEP2(innerType, storage, [| zero64; zero64 |], "array_address")

            builder.BuildInsertValue(
                builder.BuildInsertValue((llvmType value.Type).Undef, address, 0u, "array_span_address"),
                LLVMValueRef.CreateConstInt(context.Int64Type, length, false),
                1u,
                "array_span_count"
            )
        | MirUnary((MirMutableSpanAsSpan | MirMutableSpanIter), operand) ->
            let mutableSpan = emitValue functionState operand

            builder.BuildInsertValue(
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    builder.BuildExtractValue(mutableSpan, 0u, "mutable_span_address"),
                    0u,
                    "span_address"
                ),
                builder.BuildExtractValue(mutableSpan, 1u, "mutable_span_count"),
                1u,
                "span_count"
            )
        | MirUnary(MirSpanUtf8View, operand) ->
            let bytes = emitValue functionState operand

            builder.BuildInsertValue(
                builder.BuildInsertValue(
                    stringViewType.Undef,
                    builder.BuildExtractValue(bytes, 0u, "utf8_address"),
                    0u,
                    "utf8_view_address"
                ),
                builder.BuildExtractValue(bytes, 1u, "utf8_length"),
                1u,
                "utf8_view_length"
            )
        | MirUnary((MirSpanIter | MirMutableSpanMut), operand) -> emitValue functionState operand
        | MirUnary((MirSpanNext | MirMutableSpanNext as operation), ({ Kind = MirLoadLocal local } as operand)) ->
            let checkedOperation =
                if operation = MirSpanNext then
                    MirSpanGetChecked
                else
                    MirMutableSpanGetMutChecked

            let result =
                emitValue
                    functionState
                    { Kind =
                        MirBinary(
                            operand,
                            checkedOperation,
                            { Kind = MirUnsignedConstant 0UL
                              Type = unit.Builtins.USize }
                        )
                      Type = value.Type }

            let span = emitValue functionState operand
            let address = builder.BuildExtractValue(span, 0u, "span_next_address")
            let count = builder.BuildExtractValue(span, 1u, "span_next_count")

            let hasItem =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, count, zero64, "span_next_has_item")

            let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

            let elementType =
                match mirTypes[operand.Type].Kind with
                | MirSpan payload
                | MirMutableSpan payload -> payload
                | _ -> invalidOp "verified iterator has no element type"

            let nextAddress =
                builder.BuildSelect(
                    hasItem,
                    builder.BuildGEP2(llvmType elementType, address, [| one |], "span_next_element"),
                    address,
                    "span_next_address_value"
                )

            let nextCount =
                builder.BuildSelect(
                    hasItem,
                    builder.BuildSub(count, one, "span_next_remaining"),
                    count,
                    "span_next_count_value"
                )

            let next =
                builder.BuildInsertValue(
                    builder.BuildInsertValue((llvmType operand.Type).Undef, nextAddress, 0u, "span_next_cursor_address"),
                    nextCount,
                    1u,
                    "span_next_cursor_count"
                )

            builder.BuildStore(next, locals[local]) |> ignore
            result
        | MirUnary((MirSpanNext | MirMutableSpanNext), _) -> invalidOp "verified iterator Next has no mutable local"
        | MirUnary(MirSmallListCreate, operand) ->
            builder.BuildInsertValue(
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                    1u,
                    "small_list_count"
                ),
                emitValue functionState operand,
                2u,
                "small_list_discharge"
            )
        | MirUnary((MirSmallListCount | MirSmallListCapacity as operation), operand) ->
            let _, _, capacity =
                match mirTypes[operand.Type].Kind with
                | MirSmallList(payload, storage, KnownExtent capacity) -> payload, storage, capacity
                | _ -> invalidOp "verified SmallList query lacks SmallList type"

            if operation = MirSmallListCapacity then
                LLVMValueRef.CreateConstInt(context.Int64Type, capacity, false)
            else
                builder.BuildExtractValue(emitValue functionState operand, 1u, "small_list_count")
        | MirUnary(MirSmallListClear, operand) ->
            dischargeSmallList "small_list_clear" operand
            (llvmType value.Type).Undef
        | MirUnary(MirSmallListDischargeRemaining, operand) ->
            let operand =
                match operand.Kind with
                | MirTransfer(_, _, nested) -> nested
                | _ -> operand

            dischargeSmallList "small_list_cleanup" operand
            (llvmType value.Type).Undef
        | MirUnary((MirSmallListAsSpan | MirSmallListAsMutableSpan), operand) ->
            let payload, storage, capacity =
                match mirTypes[operand.Type].Kind with
                | MirSmallList(payload, storage, KnownExtent capacity) -> payload, storage, capacity
                | _ -> invalidOp "verified SmallList span lacks SmallList type"

            let storageAddress =
                builder.BuildStructGEP2(
                    llvmType operand.Type,
                    addressOf functionState operand,
                    0u,
                    "small_list_storage"
                )

            let arrayAddress =
                builder.BuildStructGEP2(llvmType storage, storageAddress, 0u, "small_list_array")

            let address =
                builder.BuildGEP2(
                    LLVMTypeRef.CreateArray2(llvmType payload, capacity),
                    arrayAddress,
                    [| zero64; zero64 |],
                    "small_list_address"
                )

            let owner = emitValue functionState operand

            builder.BuildInsertValue(
                builder.BuildInsertValue((llvmType value.Type).Undef, address, 0u, "small_list_span_address"),
                builder.BuildExtractValue(owner, 1u, "small_list_span_count"),
                1u,
                "small_list_span_length"
            )
        | MirUnary((MirListCount | MirListCapacity | MirListIsEmpty as operation), operand) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type)

            let list = emitValue functionState operand

            let index =
                if operation = MirListCapacity then
                    owner.CapacityIndex.Value
                else
                    owner.CountIndex.Value

            let result = builder.BuildExtractValue(list, index, "list_query")

            if operation = MirListIsEmpty then
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, result, zero64, "list_empty")
            else
                result
        | MirUnary((MirListAsSpan | MirListAsMutableSpan), operand) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type)

            let list = emitValue functionState operand

            builder.BuildInsertValue(
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    builder.BuildExtractValue(list, owner.BackingPointerIndex, "list_address"),
                    0u,
                    "list_span_address"
                ),
                builder.BuildExtractValue(list, owner.CountIndex.Value, "list_count"),
                1u,
                "list_span_count"
            )
        | MirUnary(MirListIntoIter, operand) -> emitValue functionState operand
        | MirUnary(MirSmallListIntoIter, operand) ->
            builder.BuildInsertValue(
                (llvmType value.Type).Undef,
                emitValue functionState operand,
                0u,
                "small_list_into_iter"
            )
        | MirUnary(MirListNext, ({ Kind = MirLoadLocal local } as operand)) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type)

            let listAddress = locals[local]
            let list = builder.BuildLoad2(llvmType operand.Type, listAddress, "list_next_owner")

            let address =
                builder.BuildExtractValue(list, owner.BackingPointerIndex, "list_next_address")

            let count =
                builder.BuildExtractValue(list, owner.CountIndex.Value, "list_next_count")

            let cursor =
                builder.BuildExtractValue(list, owner.CursorIndex.Value, "list_next_cursor")

            let hasItem =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, count, zero64, "list_next_has_item")

            let index = cursor

            let payloadType =
                match mirTypes[operand.Type].Kind with
                | MirList payload -> payload
                | MirOwnedArray payload -> payload
                | _ -> invalidOp "verified consuming iterator has no element type"

            let option = unit.Runtime.OptionCarriers[value.Type]

            let tagged caseId =
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                    tagIndexes[value.Type],
                    "list_next_option_tag"
                )

            let hasItemBlock =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_next_some")

            let emptyBlock =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_next_none")

            let continuation =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_next_continue")

            builder.BuildCondBr(hasItem, hasItemBlock, emptyBlock) |> ignore
            builder.PositionAtEnd hasItemBlock

            let payload =
                builder.BuildLoad2(
                    llvmType payloadType,
                    builder.BuildGEP2(llvmType payloadType, address, [| index |], "list_next_element"),
                    "list_next_payload"
                )

            let selected =
                builder.BuildInsertValue(
                    tagged option.SomeCase,
                    payload,
                    fieldIndexes[option.SomeField],
                    "list_next_some"
                )

            let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

            let remaining = builder.BuildSub(count, one, "list_next_remaining")

            let updated =
                builder.BuildInsertValue(list, remaining, owner.CountIndex.Value, "list_next_updated")

            let updated =
                builder.BuildInsertValue(
                    updated,
                    builder.BuildAdd(cursor, one, "list_next_cursor_updated"),
                    owner.CursorIndex.Value,
                    "list_next_advanced"
                )

            builder.BuildStore(updated, listAddress) |> ignore
            builder.BuildBr continuation |> ignore

            builder.PositionAtEnd emptyBlock
            let empty = tagged option.NoneCase
            builder.BuildBr continuation |> ignore

            builder.PositionAtEnd continuation
            let result = builder.BuildPhi(llvmType value.Type, "list_next")
            result.AddIncoming([| selected; empty |], [| hasItemBlock; emptyBlock |], 2u)
            result
        | MirUnary(MirListNext, _) -> invalidOp "verified consuming iterator Next has no mutable local"
        | MirUnary(MirProcessArgumentCount _, operand) ->
            emitValue functionState operand |> ignore
            builder.BuildLoad2(context.Int64Type, processArgumentCount, "process_argument_count")
        | MirUnary(MirProcessArgument _, operand) ->
            let index = emitValue functionState operand

            let count =
                builder.BuildLoad2(context.Int64Type, processArgumentCount, "process_argument_count")

            let available =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "argument_index_valid")

            let rejected =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "argument_index_invalid")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "argument_in_bounds"),
                available,
                rejected
            )
            |> ignore

            builder.PositionAtEnd rejected
            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
            builder.BuildUnreachable() |> ignore
            builder.PositionAtEnd available

            let values =
                builder.BuildLoad2(pointerType, processArgumentValues, "process_argument_values")

            let slot = builder.BuildGEP2(pointerType, values, [| index |], "argument_slot")
            let address = builder.BuildLoad2(pointerType, slot, "argument_address")

            let readable =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "argument_readable")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    address,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "argument_nonnull"
                ),
                readable,
                rejected
            )
            |> ignore

            builder.PositionAtEnd readable

            let length =
                builder.BuildCall2(nativeLengthType, nativeLength, [| address |], "argument_length")

            let length =
                if processArguments.LengthBits = 32 then
                    builder.BuildZExt(length, context.Int64Type, "argument_length_size")
                else
                    length

            let terminatedLength =
                builder.BuildAdd(
                    length,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                    "argument_terminated_length"
                )

            builder.BuildInsertValue(
                builder.BuildInsertValue((llvmType value.Type).Undef, address, 0u, "argument_span_address"),
                terminatedLength,
                1u,
                "argument_span"
            )
        | MirBinary(text, MirStringGetByteChecked, index) ->
            let text = emitValue functionState text
            let index = emitValue functionState index
            let address = builder.BuildExtractValue(text, 0u, "text_address")
            let count = builder.BuildExtractValue(text, 1u, "text_count")
            let option = unit.Runtime.OptionCarriers[value.Type]

            let tagged caseId =
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                    tagIndexes[value.Type],
                    "text_option_tag"
                )

            // A select cannot guard an earlier load. Empty views may have null
            // backing, so only the in-range edge may form and read the byte address.
            // Both operands are already evaluated once, before this branch.
            let absent = tagged option.NoneCase
            let priorBlock = builder.InsertBlock
            let presentBlock = context.AppendBasicBlock(priorBlock.Parent, "text_byte_present")
            let continuation = context.AppendBasicBlock(priorBlock.Parent, "text_byte_done")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "text_in_bounds"),
                presentBlock,
                continuation
            )
            |> ignore

            builder.PositionAtEnd presentBlock

            let byte =
                builder.BuildLoad2(
                    context.Int8Type,
                    builder.BuildGEP2(context.Int8Type, address, [| index |], "text_byte_address"),
                    "text_byte"
                )

            let present =
                builder.BuildInsertValue(tagged option.SomeCase, byte, fieldIndexes[option.SomeField], "text_some")

            builder.BuildBr continuation |> ignore
            builder.PositionAtEnd continuation
            let result = builder.BuildPhi(llvmType value.Type, "text_checked")
            result.AddIncoming([| absent; present |], [| priorBlock; presentBlock |], 2u)
            result
        | MirBinary(_, (MirSpanPrefix | MirSpanSuffix | MirMutableSpanSplitAt), _) ->
            invalidOp "nested checked span partition reached LLVM emission"
        | MirBinary(array, MirFixedArrayIntoIter, discharge) ->
            let representation =
                match mirTypes[value.Type].Kind with
                | MirSmallListIterator representation -> representation
                | _ -> invalidOp "verified fixed-array IntoIter lacks iterator representation"

            let capacity =
                match mirTypes[representation].Kind with
                | MirSmallList(_, storage, KnownExtent capacity) when storage = array.Type -> capacity
                | _ -> invalidOp "verified fixed-array IntoIter lacks SmallList representation"

            let owner =
                builder.BuildInsertValue(
                    builder.BuildInsertValue(
                        builder.BuildInsertValue(
                            (llvmType representation).Undef,
                            emitValue functionState array,
                            0u,
                            "array_into_iter_storage"
                        ),
                        LLVMValueRef.CreateConstInt(context.Int64Type, capacity, false),
                        1u,
                        "array_into_iter_count"
                    ),
                    emitValue functionState discharge,
                    2u,
                    "array_into_iter_discharge"
                )

            builder.BuildInsertValue((llvmType value.Type).Undef, owner, 0u, "array_into_iter")
        | MirBinary(array, MirFixedArrayIndex, { Kind = MirUnsignedConstant index }) ->
            let length =
                match layoutsByType[array.Type].Representation with
                | PlannedFixedArray(_, length) -> length
                | _ -> invalidOp "verified fixed-array projection lacks fixed-array layout"

            if index >= length || index > uint64 UInt32.MaxValue then
                invalidOp "verified fixed-array projection is outside its fixed extent"

            let inner =
                builder.BuildExtractValue(emitValue functionState array, 0u, "array_projection")

            builder.BuildExtractValue(inner, uint32 index, "array_item")
        | MirBinary(_, MirFixedArrayIndex, _) -> invalidOp "dynamic fixed-array index reached LLVM value emission"
        | MirBinary(operand, MirSmallListDrain, { Kind = MirCall(target, captures) }) ->
            let payload, storageType, capacity =
                match mirTypes[operand.Type].Kind with
                | MirSmallList(payload, storage, KnownExtent capacity) -> payload, storage, capacity
                | _ -> invalidOp "verified SmallList.Drain lacks SmallList type"

            let ownerAddress = addressOf functionState operand

            let owner =
                builder.BuildLoad2(llvmType operand.Type, ownerAddress, "small_list_drain_owner")

            let count = builder.BuildExtractValue(owner, 1u, "small_list_drain_count")
            let functionValue = builder.InsertBlock.Parent
            let startBlock = builder.InsertBlock
            let loopBlock = context.AppendBasicBlock(functionValue, "small_list_drain_loop")
            let doneBlock = context.AppendBasicBlock(functionValue, "small_list_drain_done")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero64, "small_list_drain_empty"),
                doneBlock,
                loopBlock
            )
            |> ignore

            builder.PositionAtEnd loopBlock
            let index = builder.BuildPhi(context.Int64Type, "small_list_drain_index")
            index.AddIncoming([| zero64 |], [| startBlock |], 1u)

            let storage =
                builder.BuildStructGEP2(llvmType operand.Type, ownerAddress, 0u, "small_list_drain_storage")

            let elements =
                builder.BuildStructGEP2(llvmType storageType, storage, 0u, "small_list_drain_elements")

            let elementAddress =
                builder.BuildGEP2(
                    LLVMTypeRef.CreateArray2(llvmType payload, capacity),
                    elements,
                    [| zero64; index |],
                    "small_list_drain_element_address"
                )

            let consumer, consumerType = functions[target]

            let captureArgument (capture: MirValue) =
                match capture.Kind with
                | MirPass(_, Change, _, _, passed) -> addressOf functionState passed
                | MirPass(_, _, _, _, passed) -> emitValue functionState passed
                | _ -> invalidOp "verified SmallList.Drain capture has no passing mode"

            builder.BuildCall2(
                consumerType,
                consumer,
                [| yield! captures |> List.map captureArgument
                   yield builder.BuildLoad2(llvmType payload, elementAddress, "small_list_drain_element") |],
                "small_list_drain_consume"
            )
            |> ignore

            let next =
                builder.BuildAdd(
                    index,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                    "small_list_drain_next"
                )

            let loopTail = builder.InsertBlock

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, next, count, "small_list_drain_more"),
                loopBlock,
                doneBlock
            )
            |> ignore

            index.AddIncoming([| next |], [| loopTail |], 1u)
            builder.PositionAtEnd doneBlock

            builder.BuildStore(
                zero64,
                builder.BuildStructGEP2(llvmType operand.Type, ownerAddress, 1u, "small_list_drain_count_address")
            )
            |> ignore

            unitType.Undef
        | MirBinary(operand, MirSmallListRemove, index) ->
            let representation, payload, storageType, capacity =
                match mirTypes[operand.Type].Kind with
                | MirSmallList(payload, storage, KnownExtent capacity) -> operand.Type, payload, storage, capacity
                | MirSmallListIterator representation ->
                    match mirTypes[representation].Kind with
                    | MirSmallList(payload, storage, KnownExtent capacity) -> representation, payload, storage, capacity
                    | _ -> invalidOp "verified SmallList iterator representation is not a SmallList"
                | _ -> invalidOp "verified SmallList.Remove lacks SmallList type"

            let operandAddress = addressOf functionState operand

            let ownerAddress =
                if representation = operand.Type then
                    operandAddress
                else
                    builder.BuildStructGEP2(
                        llvmType operand.Type,
                        operandAddress,
                        0u,
                        "small_list_remove_representation"
                    )

            let owner =
                builder.BuildLoad2(llvmType representation, ownerAddress, "small_list_remove_owner")

            let count = builder.BuildExtractValue(owner, 1u, "small_list_remove_count")
            let index = emitValue functionState index
            let one64 = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)
            let option = unit.Runtime.OptionCarriers[value.Type]

            let tagged caseId =
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                    tagIndexes[value.Type],
                    "small_list_remove_tag"
                )

            let functionValue = builder.InsertBlock.Parent

            let presentBlock =
                context.AppendBasicBlock(functionValue, "small_list_remove_present")

            let loopBlock = context.AppendBasicBlock(functionValue, "small_list_remove_shift")
            let doneBlock = context.AppendBasicBlock(functionValue, "small_list_remove_done")
            let emptyBlock = context.AppendBasicBlock(functionValue, "small_list_remove_empty")

            let continuation =
                context.AppendBasicBlock(functionValue, "small_list_remove_continuation")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "small_list_remove_valid"),
                presentBlock,
                emptyBlock
            )
            |> ignore

            builder.PositionAtEnd presentBlock

            let storageAddress =
                builder.BuildStructGEP2(llvmType representation, ownerAddress, 0u, "small_list_remove_storage")

            let innerType = LLVMTypeRef.CreateArray2(llvmType payload, capacity)

            let arrayAddress =
                builder.BuildStructGEP2(llvmType storageType, storageAddress, 0u, "small_list_remove_array")

            let elementAddress itemIndex name =
                builder.BuildGEP2(innerType, arrayAddress, [| zero64; itemIndex |], name)

            let selected =
                builder.BuildLoad2(
                    llvmType payload,
                    elementAddress index "small_list_remove_selected_address",
                    "small_list_remove_selected"
                )

            let next = builder.BuildAdd(index, one64, "small_list_remove_next")

            let hasShift =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, next, count, "small_list_remove_has_shift")

            builder.BuildCondBr(hasShift, loopBlock, doneBlock) |> ignore

            builder.PositionAtEnd loopBlock
            let cursor = builder.BuildPhi(context.Int64Type, "small_list_remove_cursor")
            let priorBlock = presentBlock
            cursor.AddIncoming([| index |], [| priorBlock |], 1u)
            let sourceIndex = builder.BuildAdd(cursor, one64, "small_list_remove_source_index")

            let shifted =
                builder.BuildLoad2(
                    llvmType payload,
                    elementAddress sourceIndex "small_list_remove_source",
                    "small_list_remove_shifted"
                )

            builder.BuildStore(shifted, elementAddress cursor "small_list_remove_destination")
            |> ignore

            let following = builder.BuildAdd(sourceIndex, one64, "small_list_remove_following")

            let continueShift =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, following, count, "small_list_remove_more")

            let loopTail = builder.InsertBlock
            builder.BuildCondBr(continueShift, loopBlock, doneBlock) |> ignore
            cursor.AddIncoming([| sourceIndex |], [| loopTail |], 1u)

            builder.PositionAtEnd doneBlock
            let remaining = builder.BuildSub(count, one64, "small_list_remove_remaining")

            let countAddress =
                builder.BuildStructGEP2(llvmType representation, ownerAddress, 1u, "small_list_remove_count_address")

            builder.BuildStore(remaining, countAddress) |> ignore

            let selectedResult =
                builder.BuildInsertValue(
                    tagged option.SomeCase,
                    selected,
                    fieldIndexes[option.SomeField],
                    "small_list_remove_some"
                )

            builder.BuildBr continuation |> ignore

            builder.PositionAtEnd emptyBlock
            let emptyResult = tagged option.NoneCase
            builder.BuildBr continuation |> ignore

            builder.PositionAtEnd continuation
            let result = builder.BuildPhi(llvmType value.Type, "small_list_remove")
            result.AddIncoming([| selectedResult; emptyResult |], [| doneBlock; emptyBlock |], 2u)
            result
        | MirBinary(span, operation, index) when
            operation = MirSpanGetChecked
            || operation = MirMutableSpanGetChecked
            || operation = MirMutableSpanGetMutChecked
            || operation = MirFixedArrayGetChecked
            || operation = MirFixedArrayGetMutChecked
            || operation = MirListGetChecked
            ->
            let spanType = span.Type
            let index = emitValue functionState index

            let address, count, elementType =
                match operation with
                | MirFixedArrayGetChecked
                | MirFixedArrayGetMutChecked ->
                    let payload, length =
                        match layoutsByType[spanType].Representation with
                        | PlannedFixedArray(payload, length) -> payload, length
                        | _ -> invalidOp "verified fixed-array access lacks fixed-array layout"

                    let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                    let storage =
                        builder.BuildStructGEP2(llvmType spanType, addressOf functionState span, 0u, "array_storage")

                    builder.BuildGEP2(innerType, storage, [| zero64; zero64 |], "array_address"),
                    LLVMValueRef.CreateConstInt(context.Int64Type, length, false),
                    payload
                | _ ->
                    let span = emitValue functionState span

                    let elementType =
                        match mirTypes[spanType].Kind with
                        | MirSpan payload
                        | MirMutableSpan payload
                        | MirList payload
                        | MirOwnedArray payload -> payload
                        | _ -> invalidOp "verified span access has no element type"

                    builder.BuildExtractValue(span, 0u, "span_address"),
                    builder.BuildExtractValue(span, 1u, "span_count"),
                    elementType

            let option = unit.Runtime.OptionCarriers[value.Type]

            let tagged caseId =
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                    tagIndexes[value.Type],
                    "span_option_tag"
                )

            let some =
                builder.BuildInsertValue(
                    tagged option.SomeCase,
                    builder.BuildGEP2(llvmType elementType, address, [| index |], "span_element"),
                    fieldIndexes[option.SomeField],
                    "span_some"
                )

            builder.BuildSelect(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "span_in_bounds"),
                some,
                tagged option.NoneCase,
                "span_checked"
            )
        | MirBinary(left, operation, right) ->
            let leftType = left.Type

            let unsigned =
                left.Type = unit.Builtins.U8
                || left.Type = unit.Builtins.Bool
                || left.Type = unit.Builtins.U16
                || left.Type = unit.Builtins.U32
                || left.Type = unit.Builtins.USize

            let left, right = emitValue functionState left, emitValue functionState right

            match operation with
            | MirAdd
            | MirSubtract
            | MirMultiply
            | MirDivide
            | MirRemainder -> invalidOp "checked arithmetic remained nested at LLVM emission"
            | MirStructuredChildStart _ -> invalidOp "structured child start reached generic binary emission"
            | MirEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, left, right, "eq")
            | MirNotEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, left, right, "ne")
            | MirLess ->
                builder.BuildICmp(
                    (if unsigned then
                         LLVMIntPredicate.LLVMIntULT
                     else
                         LLVMIntPredicate.LLVMIntSLT),
                    left,
                    right,
                    "lt"
                )
            | MirLessEqual ->
                builder.BuildICmp(
                    (if unsigned then
                         LLVMIntPredicate.LLVMIntULE
                     else
                         LLVMIntPredicate.LLVMIntSLE),
                    left,
                    right,
                    "le"
                )
            | MirGreater ->
                builder.BuildICmp(
                    (if unsigned then
                         LLVMIntPredicate.LLVMIntUGT
                     else
                         LLVMIntPredicate.LLVMIntSGT),
                    left,
                    right,
                    "gt"
                )
            | MirGreaterEqual ->
                builder.BuildICmp(
                    (if unsigned then
                         LLVMIntPredicate.LLVMIntUGE
                     else
                         LLVMIntPredicate.LLVMIntSGE),
                    left,
                    right,
                    "ge"
                )
            | MirAnd -> builder.BuildAnd(left, right, "and")
            | MirPointerWrite ->
                builder.BuildStore(right, left) |> ignore
                LLVMValueRef.CreateConstNamedStruct(unitType, [||])
            | MirPointerOffset ->
                let payload =
                    match layoutsByType[leftType].Representation with
                    | PlannedAddress payload -> payload
                    | _ -> invalidOp "verified pointer offset lacks address layout"

                builder.BuildGEP2(llvmType payload, left, [| right |], "raw_pointer_offset")
            | MirSpanFromRaw _
            | MirMutableSpanFromRaw _ ->
                builder.BuildInsertValue(
                    builder.BuildInsertValue((llvmType value.Type).Undef, left, 0u, "raw_span_address"),
                    right,
                    1u,
                    "raw_span_count"
                )
            | MirStringGetByteChecked -> invalidOp "verified StringView checked byte access missed intrinsic lowering"
            | MirSpanGetChecked
            | MirMutableSpanGetChecked
            | MirMutableSpanGetMutChecked
            | MirFixedArrayGetChecked
            | MirFixedArrayGetMutChecked
            | MirSpanPrefix
            | MirSpanSuffix
            | MirMutableSpanSplitAt
            | MirMutableSpanGetDisjointMut
            | MirFixedArrayIntoIter
            | MirFixedArrayIndex
            | MirListGetChecked -> invalidOp "verified span access missed intrinsic lowering"
            | MirListAddReserved -> invalidOp "verified List.AddReserved missed intrinsic lowering"
            | MirSmallListRemove -> invalidOp "verified SmallList.Remove missed intrinsic lowering"
            | MirSmallListDrain -> invalidOp "verified SmallList.Drain missed intrinsic lowering"
            | MirRetainedCallbackStart _ -> invalidOp "verified retained callback start missed intrinsic lowering"
            | MirScopeSpawn _ -> invalidOp "verified Scope.Spawn missed intrinsic lowering"
        | _ -> invalidOp "verified MIR value reached the wrong LLVM emission family"
