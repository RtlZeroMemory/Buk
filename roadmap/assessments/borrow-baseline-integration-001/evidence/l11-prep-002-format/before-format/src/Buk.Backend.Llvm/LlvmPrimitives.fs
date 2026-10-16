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
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (stringViewType: LLVMTypeRef)
        (layoutsByType: Map<TypeId, PlannedTypeLayout>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (caseTags: Dictionary<CaseId, int64>)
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
        reclaimStorageBacking
        dischargeCallableEnvironment
        dischargeSmallList
        dischargeList
        sharedParts
        atomicIncrement
        releaseWeak
        (addressOf: AddressOf)
        (emitValue: EmitValue)
        (passArgument: PassArgument)
        (functionState: FunctionState)
        (value: MirValue)
        =
        let builder = functionState.Builder
        let locals = functionState.Locals

        let integerShape typeId =
            match IntegerConversion.shape unit.Builtins typeId with
            | Some shape -> Some shape
            | None ->
                match Map.tryFind typeId mirTypes with
                | Some { FiniteScalar = Some facts } -> Some(facts.Width, facts.Signed)
                | Some { Kind = MirOpaque representation } -> IntegerConversion.shape unit.Builtins representation
                | Some { Kind = MirEnum; FiniteScalar = None } ->
                    match Map.tryFind typeId layoutsByType with
                    | Some { Representation = PlannedInteger integerType } ->
                        IntegerConversion.shape unit.Builtins integerType
                    | _ -> None
                | _ -> None

        let flagsMask typeId =
            match Map.tryFind typeId mirTypes with
            | Some { FiniteScalar = Some { Kind = FlagsDomain bits } } -> Some bits
            | _ -> None

        let emitIntegerConversion operand =
            let source = emitValue functionState operand
            let targetType = llvmType value.Type

            let converted =
                match integerShape operand.Type, integerShape value.Type with
                | Some(sourceBits, sourceSigned), Some(targetBits, _) when sourceBits < targetBits ->
                    if sourceSigned then
                        builder.BuildSExt(source, targetType, "integer_extend")
                    else
                        builder.BuildZExt(source, targetType, "integer_extend")
                | Some(sourceBits, _), Some(targetBits, _) when sourceBits > targetBits ->
                    builder.BuildTrunc(source, targetType, "integer_truncate")
                | Some _, Some _ ->
                    if llvmType operand.Type = targetType then
                        source
                    else
                        builder.BuildBitCast(source, targetType, "integer_bits")
                | _ -> invalidOp $"non-integer conversion reached LLVM lowering: {operand.Type} to {value.Type}"

            match flagsMask value.Type with
            | Some mask ->
                builder.BuildAnd(converted, LLVMValueRef.CreateConstInt(targetType, mask, false), "flags_truncate")
            | None -> converted

        let intrinsic (name: string) (resultType: LLVMTypeRef) (argumentTypes: LLVMTypeRef array) =
            let functionType = LLVMTypeRef.CreateFunction(resultType, argumentTypes, false)
            let existing = llvmModule.GetNamedFunction(name)

            if existing.Handle <> IntPtr.Zero then
                existing, functionType
            else
                llvmModule.AddFunction(name, functionType), functionType

        let widthOf typeId =
            match integerShape typeId with
            | Some(width, _) -> width
            | None -> invalidOp "named integer operation has no admitted width"

        let signedOf typeId =
            match integerShape typeId with
            | Some(_, signed) -> signed
            | None -> false

        let optionCarrier () = unit.Runtime.OptionCarriers[value.Type]

        let taggedOption caseId =
            builder.BuildInsertValue(
                (llvmType value.Type).Undef,
                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
                tagIndexes[value.Type],
                "named_option_tag"
            )

        let someOption payload =
            let option = optionCarrier ()

            builder.BuildInsertValue(
                taggedOption option.SomeCase,
                payload,
                fieldIndexes[option.SomeField],
                "named_some"
            )

        let noneOption () =
            let option = optionCarrier ()
            taggedOption option.NoneCase

        let overflowCall prefix stem width operandType leftValue rightValue =
            let name = $"llvm.{prefix}{stem}.with.overflow.i{width}"
            let llvmTy = llvmType operandType
            let resultType = context.GetStructType([| llvmTy; context.Int1Type |], false)
            let fn, fnType = intrinsic name resultType [| llvmTy; llvmTy |]
            builder.BuildCall2(fnType, fn, [| leftValue; rightValue |], $"named_{stem}")

        let minValue typeId =
            let width = widthOf typeId

            if signedOf typeId then
                LLVMValueRef.CreateConstInt(llvmType typeId, 1UL <<< (width - 1), true)
            else
                LLVMValueRef.CreateConstInt(llvmType typeId, 0UL, false)

        let maxValue typeId =
            let width = widthOf typeId
            let llvmTy = llvmType typeId

            if signedOf typeId then
                LLVMValueRef.CreateConstInt(llvmTy, (1UL <<< (width - 1)) - 1UL, false)
            else if width = 64 then
                LLVMValueRef.CreateConstInt(llvmTy, UInt64.MaxValue, false)
            else
                LLVMValueRef.CreateConstInt(llvmTy, (1UL <<< width) - 1UL, false)

        let mixI32 state bits =
            let i32 = context.Int32Type
            let golden = LLVMValueRef.CreateConstInt(i32, 0x9E3779B9UL, false)
            let summed = builder.BuildAdd(state, bits, "hash_add")
            builder.BuildMul(summed, golden, "hash_mix")

        // HashState is an opaque aggregate around i32. Mix arithmetic is i32 and
        // must wrap back so calls see the nominal LLVM struct, not a raw integer.
        let usesIntegerLlvm typeId =
            match IntegerConversion.shape unit.Builtins typeId with
            | Some _ -> true
            | None ->
                match Map.tryFind typeId layoutsByType with
                | Some { Representation = PlannedInteger _ } -> true
                | _ -> false

        let asI32 operand =
            let source = emitValue functionState operand
            let i32 = context.Int32Type

            let scalar =
                if usesIntegerLlvm operand.Type then
                    source
                else
                    builder.BuildExtractValue(source, 0u, "hash_repr")

            let scalarLlvm =
                if usesIntegerLlvm operand.Type then
                    llvmType operand.Type
                else
                    scalar.TypeOf

            match integerShape operand.Type with
            | Some(width, signed) when width < 32 ->
                if signed then
                    builder.BuildSExt(scalar, i32, "hash_bits")
                else
                    builder.BuildZExt(scalar, i32, "hash_bits")
            | Some(width, _) when width > 32 ->
                let low = builder.BuildTrunc(scalar, i32, "hash_low")

                let high =
                    builder.BuildTrunc(
                        builder.BuildLShr(scalar, LLVMValueRef.CreateConstInt(scalarLlvm, 32UL, false), "hash_shift"),
                        i32,
                        "hash_high"
                    )

                builder.BuildXor(low, high, "hash_fold")
            | _ ->
                if scalar.TypeOf = i32 then
                    scalar
                else
                    builder.BuildTrunc(scalar, i32, "hash_bits")

        let wrapHashState bits =
            if usesIntegerLlvm value.Type then
                bits
            else
                builder.BuildInsertValue((llvmType value.Type).Undef, bits, 0u, "hash_state")

        let emitIntegerNamed operation operands =
            let width typeId = widthOf typeId
            let llvmTy typeId = llvmType typeId

            match operation, operands with
            | IntegerHashSeed, [ bits ] ->
                wrapHashState (mixI32 (LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)) (asI32 bits))
            | IntegerHashMix, [ state; bits ] -> wrapHashState (mixI32 (asI32 state) (asI32 bits))
            | IntegerWrappingAdd, [ left; right ] ->
                builder.BuildAdd(emitValue functionState left, emitValue functionState right, "wrapping_add")
            | IntegerWrappingSub, [ left; right ] ->
                builder.BuildSub(emitValue functionState left, emitValue functionState right, "wrapping_sub")
            | IntegerWrappingMul, [ left; right ] ->
                builder.BuildMul(emitValue functionState left, emitValue functionState right, "wrapping_mul")
            | IntegerWrappingNeg, [ operand ] -> builder.BuildNeg(emitValue functionState operand, "wrapping_neg")
            | IntegerSaturatingAdd, [ left; right ]
            | IntegerSaturatingSub, [ left; right ]
            | IntegerSaturatingMul, [ left; right ] ->
                let operandType = left.Type
                let bits = width operandType
                let unsigned = not (signedOf operandType)
                let prefix = if unsigned then "u" else "s"

                let stem =
                    match operation with
                    | IntegerSaturatingAdd -> "add"
                    | IntegerSaturatingSub -> "sub"
                    | _ -> "mul"

                let leftValue, rightValue =
                    emitValue functionState left, emitValue functionState right

                let outcome = overflowCall prefix stem bits operandType leftValue rightValue
                let wrapped = builder.BuildExtractValue(outcome, 0u, "sat_value")
                let overflowed = builder.BuildExtractValue(outcome, 1u, "sat_overflow")

                let saturated =
                    if unsigned then
                        match operation with
                        | IntegerSaturatingSub -> minValue operandType
                        | _ -> maxValue operandType
                    else
                        let nonNegative operand =
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntSGE,
                                operand,
                                LLVMValueRef.CreateConstInt(llvmTy operandType, 0UL, false),
                                "sat_sign"
                            )

                        let leftNonNegative = nonNegative leftValue

                        match operation with
                        | IntegerSaturatingMul ->
                            let sameSign =
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntEQ,
                                    leftNonNegative,
                                    nonNegative rightValue,
                                    "sat_same_sign"
                                )

                            builder.BuildSelect(sameSign, maxValue operandType, minValue operandType, "sat_bound")
                        | _ ->
                            builder.BuildSelect(
                                leftNonNegative,
                                maxValue operandType,
                                minValue operandType,
                                "sat_bound"
                            )

                builder.BuildSelect(overflowed, saturated, wrapped, "saturating")
            | IntegerCheckedAdd, [ left; right ]
            | IntegerCheckedSub, [ left; right ]
            | IntegerCheckedMul, [ left; right ] ->
                let operandType = left.Type
                let bits = width operandType
                let unsigned = not (signedOf operandType)
                let prefix = if unsigned then "u" else "s"

                let stem =
                    match operation with
                    | IntegerCheckedAdd -> "add"
                    | IntegerCheckedSub -> "sub"
                    | _ -> "mul"

                let leftValue, rightValue =
                    emitValue functionState left, emitValue functionState right

                let outcome = overflowCall prefix stem bits operandType leftValue rightValue
                let wrapped = builder.BuildExtractValue(outcome, 0u, "checked_value")
                let overflowed = builder.BuildExtractValue(outcome, 1u, "checked_overflow")
                builder.BuildSelect(overflowed, noneOption (), someOption wrapped, "checked")
            | IntegerCheckedDiv, [ left; right ] ->
                let operandType = left.Type
                let llvmTy = llvmTy operandType

                let leftValue, rightValue =
                    emitValue functionState left, emitValue functionState right

                let zero = LLVMValueRef.CreateConstInt(llvmTy, 0UL, false)

                let invalidZero =
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, rightValue, zero, "div_zero")

                let invalid =
                    if signedOf operandType then
                        let bits = width operandType
                        let minimum = LLVMValueRef.CreateConstInt(llvmTy, 1UL <<< (bits - 1), true)
                        let negativeOne = LLVMValueRef.CreateConstInt(llvmTy, UInt64.MaxValue, true)

                        builder.BuildOr(
                            invalidZero,
                            builder.BuildAnd(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, leftValue, minimum, "div_min"),
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, rightValue, negativeOne, "div_neg1"),
                                "div_overflow_pair"
                            ),
                            "div_invalid"
                        )
                    else
                        invalidZero

                let one = LLVMValueRef.CreateConstInt(llvmTy, 1UL, false)
                let safeDivisor = builder.BuildSelect(invalid, one, rightValue, "checked_div_safe")

                let quotient =
                    if signedOf operandType then
                        builder.BuildSDiv(leftValue, safeDivisor, "checked_div")
                    else
                        builder.BuildUDiv(leftValue, safeDivisor, "checked_div")

                builder.BuildSelect(invalid, noneOption (), someOption quotient, "checked_div_result")
            | IntegerCheckedShl, [ operand; count ] ->
                let operandType = operand.Type
                let bits = width operandType
                let llvmTy = llvmTy operandType
                let value' = emitValue functionState operand
                let countValue = emitValue functionState count
                let limit = LLVMValueRef.CreateConstInt(llvmType count.Type, uint64 bits, false)

                let invalid =
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntUGE, countValue, limit, "shl_oob")

                let safeCount =
                    builder.BuildSelect(
                        invalid,
                        LLVMValueRef.CreateConstInt(llvmType count.Type, 0UL, false),
                        countValue,
                        "shl_safe"
                    )

                let shiftedCount =
                    if bits = 32 then
                        safeCount
                    elif bits < 32 then
                        builder.BuildTrunc(safeCount, llvmTy, "shl_count")
                    else
                        builder.BuildZExt(safeCount, llvmTy, "shl_count")

                let shifted = builder.BuildShl(value', shiftedCount, "checked_shl")
                builder.BuildSelect(invalid, noneOption (), someOption shifted, "checked_shl_result")
            | IntegerLeadingZeros, [ operand ]
            | IntegerTrailingZeros, [ operand ]
            | IntegerPopCount, [ operand ] ->
                let operandType = operand.Type
                let bits = width operandType
                let llvmTy = llvmTy operandType
                let source = emitValue functionState operand
                let i32 = context.Int32Type

                let counted =
                    match operation with
                    | IntegerPopCount ->
                        let fn, fnType = intrinsic $"llvm.ctpop.i{bits}" llvmTy [| llvmTy |]
                        builder.BuildCall2(fnType, fn, [| source |], "popcount")
                    | IntegerLeadingZeros ->
                        let fn, fnType =
                            intrinsic $"llvm.ctlz.i{bits}" llvmTy [| llvmTy; context.Int1Type |]

                        builder.BuildCall2(
                            fnType,
                            fn,
                            [| source; LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false) |],
                            "leading_zeros"
                        )
                    | _ ->
                        let fn, fnType =
                            intrinsic $"llvm.cttz.i{bits}" llvmTy [| llvmTy; context.Int1Type |]

                        builder.BuildCall2(
                            fnType,
                            fn,
                            [| source; LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false) |],
                            "trailing_zeros"
                        )

                if bits = 32 then
                    counted
                elif bits < 32 then
                    builder.BuildZExt(counted, i32, "bitcount")
                else
                    builder.BuildTrunc(counted, i32, "bitcount")
            | IntegerRotateLeft, [ operand; count ]
            | IntegerRotateRight, [ operand; count ] ->
                let operandType = operand.Type
                let bits = width operandType
                let llvmTy = llvmTy operandType
                let source = emitValue functionState operand
                let countValue = emitValue functionState count

                let widthValue =
                    LLVMValueRef.CreateConstInt(llvmType count.Type, uint64 bits, false)

                let reduced = builder.BuildURem(countValue, widthValue, "rotate_mod")

                let mask =
                    LLVMValueRef.CreateConstInt(llvmType count.Type, uint64 (bits - 1), false)

                let inverse =
                    builder.BuildAnd(builder.BuildSub(widthValue, reduced, "rotate_inv"), mask, "rotate_safe")

                let toOperand count' =
                    if bits = 32 then
                        count'
                    elif bits < 32 then
                        builder.BuildTrunc(count', llvmTy, "rotate_count")
                    else
                        builder.BuildZExt(count', llvmTy, "rotate_count")

                let leftCount, rightCount =
                    if operation = IntegerRotateLeft then
                        toOperand reduced, toOperand inverse
                    else
                        toOperand inverse, toOperand reduced

                let leftShift = builder.BuildShl(source, leftCount, "rotate_left")

                let rightShift = builder.BuildLShr(source, rightCount, "rotate_right")

                builder.BuildOr(leftShift, rightShift, "rotate")
            | IntegerByteSwap, [ operand ] ->
                let operandType = operand.Type
                let bits = width operandType
                let llvmTy = llvmTy operandType
                let source = emitValue functionState operand

                if bits = 8 then
                    source
                else
                    let fn, fnType = intrinsic $"llvm.bswap.i{bits}" llvmTy [| llvmTy |]
                    builder.BuildCall2(fnType, fn, [| source |], "byteswap")
            | IntegerToLittleEndianBytes, [ operand ]
            | IntegerToBigEndianBytes, [ operand ] ->
                let bits = width operand.Type
                let count = bits / 8
                let source = emitValue functionState operand
                let payload = unit.Builtins.U8
                let innerType = LLVMTypeRef.CreateArray2(llvmType payload, uint64 count)

                let inner =
                    [ 0 .. count - 1 ]
                    |> List.fold
                        (fun array index ->
                            let logical =
                                if operation = IntegerToLittleEndianBytes then
                                    index
                                else
                                    count - 1 - index

                            let shifted =
                                if logical = 0 then
                                    source
                                else
                                    builder.BuildLShr(
                                        source,
                                        LLVMValueRef.CreateConstInt(llvmType operand.Type, uint64 (logical * 8), false),
                                        "endian_shift"
                                    )

                            let byte = builder.BuildTrunc(shifted, llvmType payload, "endian_byte")
                            builder.BuildInsertValue(array, byte, uint32 index, "endian_item"))
                        innerType.Undef

                builder.BuildInsertValue((llvmType value.Type).Undef, inner, 0u, "endian_array")
            | IntegerFromLittleEndianBytes, [ bytes ]
            | IntegerFromBigEndianBytes, [ bytes ] ->
                let bits = width value.Type
                let count = bits / 8
                let array = emitValue functionState bytes
                let inner = builder.BuildExtractValue(array, 0u, "endian_storage")
                let llvmTy = llvmTy value.Type

                [ 0 .. count - 1 ]
                |> List.fold
                    (fun acc index ->
                        let logical =
                            if operation = IntegerFromLittleEndianBytes then
                                index
                            else
                                count - 1 - index

                        let byte = builder.BuildExtractValue(inner, uint32 index, "endian_byte")
                        let extended = builder.BuildZExt(byte, llvmTy, "endian_ext")

                        let shifted =
                            if logical = 0 then
                                extended
                            else
                                builder.BuildShl(
                                    extended,
                                    LLVMValueRef.CreateConstInt(llvmTy, uint64 (logical * 8), false),
                                    "endian_place"
                                )

                        if index = 0 then
                            shifted
                        else
                            builder.BuildOr(acc, shifted, "endian_or"))
                    (LLVMValueRef.CreateConstInt(llvmTy, 0UL, false))
            | _ -> invalidOp $"named integer operation reached LLVM with an invalid shape: {operation}"


        let emitFloatOperation operation (operands: MirValue list) =
            let values = operands |> List.map (emitValue functionState)
            let resultType = llvmType value.Type

            let call stem =
                let suffix = if value.Type = unit.Builtins.F32 then "f32" else "f64"

                let fn, fnType =
                    intrinsic ($"llvm.{stem}.{suffix}") resultType (values |> List.map _.TypeOf |> List.toArray)

                builder.BuildCall2(fnType, fn, List.toArray values, $"float_{stem}")

            match operation, operands, values with
            | FloatNegate, _, [ source ] -> builder.BuildFNeg(source, "float_negate")
            | FloatAdd, _, [ left; right ] -> builder.BuildFAdd(left, right, "float_add")
            | FloatSubtract, _, [ left; right ] -> builder.BuildFSub(left, right, "float_subtract")
            | FloatMultiply, _, [ left; right ] -> builder.BuildFMul(left, right, "float_multiply")
            | FloatDivide, _, [ left; right ] -> builder.BuildFDiv(left, right, "float_divide")
            | FloatRemainder, _, [ left; right ] -> builder.BuildFRem(left, right, "float_remainder")
            | FloatAbs, _, _ -> call "fabs"
            | FloatSqrt, _, _ -> call "sqrt"
            | FloatRound, _, _ -> call "round"
            | FloatFloor, _, _ -> call "floor"
            | FloatCeil, _, _ -> call "ceil"
            | FloatTrunc, _, _ -> call "trunc"
            | FloatMulAdd, _, _ -> call "fma"
            | (FloatToBits | FloatFromBits), _, [ source ] -> builder.BuildBitCast(source, resultType, "float_bits")
            | FloatConvert, [ operand ], [ source ] when
                FloatOperation.cBridgeSource unit.Builtins operand.Type = Some value.Type
                || FloatOperation.cBridgeSource unit.Builtins value.Type = Some operand.Type
                ->
                source
            | FloatConvert, [ operand ], [ source ] ->
                match IntegerConversion.admitted unit.Builtins operand.Type with
                | Some(_, true) -> builder.BuildSIToFP(source, resultType, "signed_to_float")
                | Some(_, false) -> builder.BuildUIToFP(source, resultType, "unsigned_to_float")
                | None when operand.Type = value.Type -> source
                | None when operand.Type = unit.Builtins.F32 -> builder.BuildFPExt(source, resultType, "float_widen")
                | None -> builder.BuildFPTrunc(source, resultType, "float_narrow")
            | FloatIntegralConvert, _, [ source ] ->
                match IntegerConversion.admitted unit.Builtins value.Type with
                | Some(_, true) -> builder.BuildFPToSI(source, resultType, "float_to_signed")
                | Some(_, false) -> builder.BuildFPToUI(source, resultType, "float_to_unsigned")
                | _ -> invalidOp "verified float integral conversion has noninteger result"
            | _ -> invalidOp "verified float operation has invalid operands"

        match value.Kind with
        | MirFloatOperation(operation, operands) -> emitFloatOperation operation operands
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
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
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
        | MirUnary(MirBitNot, operand) ->
            match Map.tryFind operand.Type mirTypes with
            | Some { Kind = MirFlagsEnum
                     FiniteScalar = Some { Kind = FlagsDomain allBits
                                           IntegerType = integerType } } ->
                builder.BuildXor(
                    emitValue functionState operand,
                    LLVMValueRef.CreateConstInt(llvmType integerType, allBits, false),
                    "flags_complement"
                )
            | Some { Kind = MirFlagsEnum } -> invalidOp "flags complement requires finite-scalar facts"
            | _ -> builder.BuildNot(emitValue functionState operand, "bitnot")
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
        | MirUnary(MirBorrowPlace, operand) -> addressOf functionState operand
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
        // Box.IntoInner: copy the payload out of the backing, then reclaim the backing
        // through the Box's captured allocator. The payload is not discharged: it moves
        // to the result, which carries its own obligations.
        | MirUnary(MirBoxIntoInner, operand) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type && owner.FieldPath.IsEmpty)

            let box = emitValue functionState operand

            let backing =
                builder.BuildExtractValue(box, owner.BackingPointerIndex, "box_into_inner_backing")

            let payload =
                builder.BuildLoad2(llvmType value.Type, backing, "box_into_inner_payload")

            reclaimStorageBacking builder operand.Type box
            payload
        | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount), operand) ->
            builder.BuildExtractValue(emitValue functionState operand, 1u, "span_count")
        | MirUnary((MirSpanAsPointer | MirMutableSpanAsPointer), operand) ->
            builder.BuildExtractValue(emitValue functionState operand, 0u, "span_address")
        | MirUnary(MirOwnedArrayAsPointer, operand) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type)

            let payload =
                match mirTypes[operand.Type].Kind with
                | MirOwnedArray payload -> payload
                | _ -> invalidOp "verified OwnedArray address lacks an OwnedArray owner"

            LlvmStorage.listLiveElements
                builder
                owner
                (emitValue functionState operand)
                (llvmType payload)
                "owned_array_stable_address"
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

            match operation with
            | MirListCapacity ->
                // Capacity is measured from the live window's start (the cursor).
                builder.BuildSub(
                    builder.BuildExtractValue(list, owner.CapacityIndex.Value, "list_capacity"),
                    LlvmStorage.listCursor builder owner list "list_capacity",
                    "list_live_capacity"
                )
            | _ ->
                let result = builder.BuildExtractValue(list, owner.CountIndex.Value, "list_query")

                if operation = MirListIsEmpty then
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, result, zero64, "list_empty")
                else
                    result
        | MirUnary((MirListAsSpan | MirListAsMutableSpan), operand) ->
            let owner =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = operand.Type)

            let list = emitValue functionState operand

            let payload =
                match mirTypes[operand.Type].Kind with
                | MirList payload
                | MirOwnedArray payload -> payload
                | _ -> invalidOp "verified list span lacks a list-shaped owner"

            builder.BuildInsertValue(
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LlvmStorage.listLiveElements builder owner list (llvmType payload) "list_address",
                    0u,
                    "list_span_address"
                ),
                builder.BuildExtractValue(list, owner.CountIndex.Value, "list_count"),
                1u,
                "list_span_count"
            )
        | MirUnary(MirListIntoIter, operand) -> emitValue functionState operand
        // A failure-set value is {tag, one element per member payload}; a cast maps the
        // tag through the member identities and moves each shared member's element.
        | MirUnary(MirFailureSetCast, operand) ->
            let memberCases typeId =
                match Map.tryFind typeId mirTypes with
                | Some({ Kind = MirFailureSet _ } as definition) ->
                    definition.Cases
                    |> List.map (fun case ->
                        match case.Fields with
                        | [ field ] -> Some(field.Type, (case.CaseId, field.FieldId))
                        | _ -> None)
                    |> List.choose id
                    |> Some
                | _ -> None

            let source = emitValue functionState operand

            let tag caseId =
                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false)

            match memberCases operand.Type, memberCases value.Type with
            | Some sourceCases, Some targetCases ->
                let sourceTag =
                    builder.BuildExtractValue(source, tagIndexes[operand.Type], "set_tag")

                // Narrowing leaves the unselected source tags unreachable (MIR086).
                let mappedTag =
                    sourceCases
                    |> List.fold
                        (fun mapped (member', (sourceCase, _)) ->
                            match List.tryFind (fun (candidate, _) -> candidate = member') targetCases with
                            | Some(_, (targetCase, _)) ->
                                builder.BuildSelect(
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntEQ,
                                        sourceTag,
                                        tag sourceCase,
                                        "set_member"
                                    ),
                                    tag targetCase,
                                    mapped,
                                    "set_cast_tag"
                                )
                            | None -> mapped)
                        (LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false))

                targetCases
                |> List.fold
                    (fun target (member', (_, targetField)) ->
                        match List.tryFind (fun (candidate, _) -> candidate = member') sourceCases with
                        | Some(_, (_, sourceField)) ->
                            builder.BuildInsertValue(
                                target,
                                builder.BuildExtractValue(source, fieldIndexes[sourceField], "set_payload"),
                                fieldIndexes[targetField],
                                "set_cast_payload"
                            )
                        | None -> target)
                    (builder.BuildInsertValue(
                        (llvmType value.Type).Undef,
                        mappedTag,
                        tagIndexes[value.Type],
                        "set_cast"
                    ))
            | None, Some targetCases ->
                let targetCase, targetField =
                    targetCases |> List.find (fun (member', _) -> member' = operand.Type) |> snd

                builder.BuildInsertValue(
                    builder.BuildInsertValue(
                        (llvmType value.Type).Undef,
                        tag targetCase,
                        tagIndexes[value.Type],
                        "set_cast"
                    ),
                    source,
                    fieldIndexes[targetField],
                    "set_cast_payload"
                )
            | Some sourceCases, None ->
                let _, sourceField =
                    sourceCases |> List.find (fun (member', _) -> member' = value.Type) |> snd

                builder.BuildExtractValue(source, fieldIndexes[sourceField], "set_cast_member")
            | None, None -> invalidOp "verified failure-set cast has no set endpoint"
        | MirUnary(MirFailureSetTest members, operand) ->
            match Map.tryFind operand.Type mirTypes with
            | Some({ Kind = MirFailureSet _ } as definition) ->
                let sourceTag =
                    builder.BuildExtractValue(emitValue functionState operand, tagIndexes[operand.Type], "set_tag")

                definition.Cases
                |> List.filter (fun case ->
                    match case.Fields with
                    | [ field ] -> List.contains field.Type members
                    | _ -> false)
                |> List.fold
                    (fun selected case ->
                        builder.BuildOr(
                            selected,
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                sourceTag,
                                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[case.CaseId], false),
                                "set_member"
                            ),
                            "set_test"
                        ))
                    (LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false))
            | _ -> invalidOp "verified failure-set test has no set operand"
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
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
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
        | MirUnary((MirRangeIsEmpty | MirRangeTryLength | MirRangeIter | MirRangeIterRev as operation), operand) when
            (mirTypes[operand.Type].Fields |> List.exists (fun field -> field.Name = "Start"))
            ->
            let definition = mirTypes[operand.Type]
            let range = emitValue functionState operand

            let extract name =
                let field = definition.Fields |> List.find (fun field -> field.Name = name)
                builder.BuildExtractValue(range, fieldIndexes[field.FieldId], $"range_{name}")

            let start = extract "Start"

            let inclusive = definition.Fields |> List.exists (fun field -> field.Name = "Last")
            let bound = extract (if inclusive then "Last" else "End")

            let payload =
                (definition.Fields |> List.find (fun field -> field.Name = "Start")).Type

            let signed = integerShape payload |> Option.exists snd
            let bits = integerShape payload |> Option.map fst |> Option.defaultValue 64
            let payloadLlvm = llvmType payload

            let emptyPredicate =
                if inclusive then
                    if signed then
                        LLVMIntPredicate.LLVMIntSGT
                    else
                        LLVMIntPredicate.LLVMIntUGT
                else if signed then
                    LLVMIntPredicate.LLVMIntSGE
                else
                    LLVMIntPredicate.LLVMIntUGE

            let empty = builder.BuildICmp(emptyPredicate, start, bound, "range_empty")

            match operation with
            | MirRangeIsEmpty -> empty
            | MirRangeTryLength ->
                let distanceBits = builder.BuildSub(bound, start, "range_distance")

                let distanceUSize =
                    if bits = 64 then
                        distanceBits
                    else
                        builder.BuildZExt(distanceBits, context.Int64Type, "range_distance_usize")

                let emptyLength =
                    someOption (LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false))

                if inclusive then
                    let outcome =
                        overflowCall
                            "u"
                            "add"
                            64
                            unit.Builtins.USize
                            distanceUSize
                            (LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false))

                    let length = builder.BuildExtractValue(outcome, 0u, "range_inclusive_length")
                    let overflowed = builder.BuildExtractValue(outcome, 1u, "range_inclusive_overflow")

                    let occupied =
                        builder.BuildSelect(overflowed, noneOption (), someOption length, "range_inclusive_try_length")

                    builder.BuildSelect(empty, emptyLength, occupied, "range_try_length")
                else
                    builder.BuildSelect(empty, emptyLength, someOption distanceUSize, "range_try_length")
            | MirRangeIter
            | MirRangeIterRev ->
                let resultDefinition = mirTypes[value.Type]

                let fieldIndex name =
                    let field = resultDefinition.Fields |> List.find (fun field -> field.Name = name)
                    fieldIndexes[field.FieldId]

                let one = LLVMValueRef.CreateConstInt(payloadLlvm, 1UL, false)
                let lastInclusive = builder.BuildSub(bound, one, "range_last_inclusive")
                let stopValue = if inclusive then bound else lastInclusive
                let reversed = operation = MirRangeIterRev
                let nextValue = if reversed then stopValue else start
                let stop = if reversed then start else stopValue

                let ascending =
                    LLVMValueRef.CreateConstInt(context.Int1Type, (if reversed then 0UL else 1UL), false)

                let trueFlag = LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false)
                let stepOne = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

                let emptyNext = start
                let emptyStop = start

                let chosenNext = builder.BuildSelect(empty, emptyNext, nextValue, "range_iter_next")
                let chosenStop = builder.BuildSelect(empty, emptyStop, stop, "range_iter_stop")

                let chosenExhausted =
                    builder.BuildSelect(
                        empty,
                        trueFlag,
                        LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false),
                        "range_iter_exhausted"
                    )

                let insert product name fieldValue =
                    builder.BuildInsertValue(product, fieldValue, fieldIndex name, $"range_iter_{name}")

                insert
                    (insert
                        (insert
                            (insert (insert (llvmType value.Type).Undef "NextValue" chosenNext) "Stop" chosenStop)
                            "Step"
                            stepOne)
                        "Ascending"
                        ascending)
                    "Exhausted"
                    chosenExhausted
            | _ -> invalidOp "unreachable range query"
        | MirUnary(MirRangeIterRev, operand) ->
            let iteratorValue = emitValue functionState operand
            let definition = mirTypes[operand.Type]

            let fieldIndex name =
                let field = definition.Fields |> List.find (fun field -> field.Name = name)
                fieldIndexes[field.FieldId]

            let extract name =
                builder.BuildExtractValue(iteratorValue, fieldIndex name, $"range_rev_{name}")

            let insert product name fieldValue =
                builder.BuildInsertValue(product, fieldValue, fieldIndex name, $"range_rev_set_{name}")

            let nextValue = extract "NextValue"
            let stop = extract "Stop"
            let step = extract "Step"
            let ascending = extract "Ascending"
            let exhausted = extract "Exhausted"
            let prior = builder.InsertBlock
            let parent = prior.Parent
            let live = context.AppendBasicBlock(parent, "range_rev_live")
            let doneBlock = context.AppendBasicBlock(parent, "range_rev_done")
            let stepRejected = context.AppendBasicBlock(parent, "range_rev_step_zero")
            let stepValid = context.AppendBasicBlock(parent, "range_rev_step_nonzero")

            builder.BuildCondBr(exhausted, doneBlock, live) |> ignore
            builder.PositionAtEnd live

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    step,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                    "range_rev_step_is_zero"
                ),
                stepRejected,
                stepValid
            )
            |> ignore

            builder.PositionAtEnd stepRejected
            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
            builder.BuildUnreachable() |> ignore
            builder.PositionAtEnd stepValid

            let payload =
                (definition.Fields |> List.find (fun field -> field.Name = "NextValue")).Type

            let bits = integerShape payload |> Option.map fst |> Option.defaultValue 64
            let payloadLlvm = llvmType payload
            let trueFlag = LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false)
            let flipped = builder.BuildXor(ascending, trueFlag, "range_rev_ascending")

            let remainingBits =
                builder.BuildSelect(
                    ascending,
                    builder.BuildSub(stop, nextValue, "range_rev_remaining_asc"),
                    builder.BuildSub(nextValue, stop, "range_rev_remaining_desc"),
                    "range_rev_remaining_bits"
                )

            let remaining =
                if bits = 64 then
                    remainingBits
                else
                    builder.BuildZExt(remainingBits, context.Int64Type, "range_rev_remaining")

            let steps = builder.BuildUDiv(remaining, step, "range_rev_steps")
            let delta = builder.BuildMul(steps, step, "range_rev_delta")

            let deltaTrunc =
                if bits = 64 then
                    delta
                else
                    builder.BuildTrunc(delta, payloadLlvm, "range_rev_delta_trunc")

            let last =
                builder.BuildSelect(
                    ascending,
                    builder.BuildAdd(nextValue, deltaTrunc, "range_rev_last_asc"),
                    builder.BuildSub(nextValue, deltaTrunc, "range_rev_last_desc"),
                    "range_rev_last"
                )

            let reversed =
                insert (insert (insert iteratorValue "NextValue" last) "Stop" nextValue) "Ascending" flipped

            builder.BuildBr doneBlock |> ignore
            let reversedBlock = builder.InsertBlock
            builder.PositionAtEnd doneBlock
            let result = builder.BuildPhi(llvmType operand.Type, "range_rev")
            result.AddIncoming([| iteratorValue; reversed |], [| prior; reversedBlock |], 2u)
            result
        | MirUnary(MirRangeIterNext, ({ Kind = MirLoadLocal local } as operand)) ->
            let address = locals[local]
            let iterator = builder.BuildLoad2(llvmType operand.Type, address, "range_iter")
            let definition = mirTypes[operand.Type]

            let fieldIndex name =
                let field = definition.Fields |> List.find (fun field -> field.Name = name)
                fieldIndexes[field.FieldId]

            let extract name =
                builder.BuildExtractValue(iterator, fieldIndex name, $"range_iter_{name}")

            let insert product name fieldValue =
                builder.BuildInsertValue(product, fieldValue, fieldIndex name, $"range_iter_set_{name}")

            let nextValue = extract "NextValue"
            let stop = extract "Stop"
            let step = extract "Step"
            let ascending = extract "Ascending"
            let exhausted = extract "Exhausted"
            let zeroStep = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

            let liveZero =
                builder.BuildAnd(
                    builder.BuildNot(exhausted, "range_iter_live"),
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, step, zeroStep, "range_iter_step_is_zero"),
                    "range_iter_live_zero_step"
                )

            let stepValid =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "range_iter_step_nonzero")

            let stepRejected =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "range_iter_step_zero")

            builder.BuildCondBr(liveZero, stepRejected, stepValid) |> ignore

            builder.PositionAtEnd stepRejected
            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
            builder.BuildUnreachable() |> ignore
            builder.PositionAtEnd stepValid

            let payload =
                (definition.Fields |> List.find (fun field -> field.Name = "NextValue")).Type

            let signed = integerShape payload |> Option.exists snd
            let bits = integerShape payload |> Option.map fst |> Option.defaultValue 64
            let payloadLlvm = llvmType payload

            let gt =
                if signed then
                    LLVMIntPredicate.LLVMIntSGT
                else
                    LLVMIntPredicate.LLVMIntUGT

            let lt =
                if signed then
                    LLVMIntPredicate.LLVMIntSLT
                else
                    LLVMIntPredicate.LLVMIntULT

            let past =
                builder.BuildSelect(
                    ascending,
                    builder.BuildICmp(gt, nextValue, stop, "range_iter_past_asc"),
                    builder.BuildICmp(lt, nextValue, stop, "range_iter_past_desc"),
                    "range_iter_past"
                )

            let inactive = builder.BuildOr(exhausted, past, "range_iter_inactive")

            let remainingBits = builder.BuildSub(stop, nextValue, "range_iter_remaining_bits")

            let remaining =
                let magnitude =
                    builder.BuildSelect(
                        ascending,
                        remainingBits,
                        builder.BuildSub(nextValue, stop, "range_iter_remaining_desc"),
                        "range_iter_remaining_signed"
                    )

                if bits = 64 then
                    magnitude
                else
                    builder.BuildZExt(magnitude, context.Int64Type, "range_iter_remaining")

            let zeroRemaining =
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    remaining,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                    "range_iter_last"
                )

            let stridePast =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntUGT, step, remaining, "range_iter_stride_past")

            let terminate = builder.BuildOr(zeroRemaining, stridePast, "range_iter_terminate")
            let trueFlag = LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false)

            let nextExhausted =
                builder.BuildSelect(terminate, trueFlag, exhausted, "range_iter_next_exhausted")

            let stepTrunc =
                if bits = 64 then
                    step
                else
                    builder.BuildTrunc(step, payloadLlvm, "range_iter_step_trunc")

            let advanced =
                builder.BuildSelect(
                    ascending,
                    builder.BuildAdd(nextValue, stepTrunc, "range_iter_add"),
                    builder.BuildSub(nextValue, stepTrunc, "range_iter_sub"),
                    "range_iter_advanced"
                )

            let storedNext =
                builder.BuildSelect(terminate, nextValue, advanced, "range_iter_stored_next")

            let updated =
                insert (insert iterator "NextValue" storedNext) "Exhausted" nextExhausted

            builder.BuildStore(updated, address) |> ignore

            let some = someOption nextValue
            let none = noneOption ()
            builder.BuildSelect(inactive, none, some, "range_iter_item")
        | MirUnary(MirRangeIterNext, _) -> invalidOp "verified range iterator Next has no mutable local"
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
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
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
        | MirBinary(range, MirRangeContains, needle) ->
            let definition = mirTypes[range.Type]
            let rangeValue = emitValue functionState range
            let value' = emitValue functionState needle

            let extract name =
                let field = definition.Fields |> List.find (fun field -> field.Name = name)
                builder.BuildExtractValue(rangeValue, fieldIndexes[field.FieldId], $"range_{name}")

            let start = extract "Start"
            let inclusive = definition.Fields |> List.exists (fun field -> field.Name = "Last")
            let bound = extract (if inclusive then "Last" else "End")

            let payload =
                (definition.Fields |> List.find (fun field -> field.Name = "Start")).Type

            let signed = integerShape payload |> Option.exists snd

            let ge =
                if signed then
                    LLVMIntPredicate.LLVMIntSGE
                else
                    LLVMIntPredicate.LLVMIntUGE

            let lt =
                if signed then
                    LLVMIntPredicate.LLVMIntSLT
                else
                    LLVMIntPredicate.LLVMIntULT

            let le =
                if signed then
                    LLVMIntPredicate.LLVMIntSLE
                else
                    LLVMIntPredicate.LLVMIntULE

            let afterStart = builder.BuildICmp(ge, value', start, "range_contains_start")

            let beforeBound =
                if inclusive then
                    builder.BuildICmp(le, value', bound, "range_contains_last")
                else
                    builder.BuildICmp(lt, value', bound, "range_contains_end")

            builder.BuildAnd(afterStart, beforeBound, "range_contains")
        | MirBinary(_, MirRangeIterStepBy, _) -> invalidOp "nested checked range StepBy reached LLVM emission"
        | MirBinary(_, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice | MirMutableSpanSplitAt), _) ->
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
            let element, length =
                match layoutsByType[array.Type].Representation with
                | PlannedFixedArray(element, length) -> element, length
                | _ -> invalidOp "verified fixed-array projection lacks fixed-array layout"

            if index >= length || index > uint64 UInt32.MaxValue then
                invalidOp "verified fixed-array projection is outside its fixed extent"

            // A view of an element is its address; an element that is itself a view
            // (an array of views) is read as the stored descriptor.
            match mirTypes.TryGetValue value.Type with
            | true, { Kind = MirView payload }
            | true, { Kind = MirMutView payload } when payload = element && element <> value.Type ->
                let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                let storage =
                    builder.BuildStructGEP2(llvmType array.Type, addressOf functionState array, 0u, "array_storage")

                builder.BuildGEP2(
                    innerType,
                    storage,
                    [| zero64; LLVMValueRef.CreateConstInt(context.Int64Type, index, false) |],
                    "array_element_address"
                )
            | _ ->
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

            let captureArgument passing (capture: MirValue) =
                match capture.Kind with
                | MirPass _ -> passArgument functionState passing capture
                | _ -> invalidOp "verified SmallList.Drain capture has no passing mode"

            let capturePassing = unit.Abi.ParameterPassing[target] |> List.take captures.Length

            builder.BuildCall2(
                consumerType,
                consumer,
                [| yield! List.map2 captureArgument capturePassing captures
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
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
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

                    match mirTypes[spanType].Kind with
                    | MirSpan payload
                    | MirMutableSpan payload ->
                        builder.BuildExtractValue(span, 0u, "span_address"),
                        builder.BuildExtractValue(span, 1u, "span_count"),
                        payload
                    | MirList payload
                    | MirOwnedArray payload ->
                        let owner =
                            unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = spanType)

                        LlvmStorage.listLiveElements builder owner span (llvmType payload) "list_get",
                        builder.BuildExtractValue(span, owner.CountIndex.Value, "list_get_count"),
                        payload
                    | _ -> invalidOp "verified span access has no element type"

            let option = unit.Runtime.OptionCarriers[value.Type]

            let tagged caseId =
                builder.BuildInsertValue(
                    (llvmType value.Type).Undef,
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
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
        | MirIntegerNamed(operation, operands) -> emitIntegerNamed operation operands
        | MirBinary(left, operation, right) ->
            let leftType = left.Type

            let unsigned =
                left.Type = unit.Builtins.Bool
                || IntegerConversion.shape unit.Builtins left.Type
                   |> Option.exists (fun (_, signed) -> not signed)

            let left, right = emitValue functionState left, emitValue functionState right

            match operation with
            | MirAdd
            | MirSubtract
            | MirMultiply
            | MirDivide
            | MirRemainder -> invalidOp "checked arithmetic remained nested at LLVM emission"
            | MirShiftLeft
            | MirShiftRight -> invalidOp "checked shift remained nested at LLVM emission"
            | MirStructuredChildStart _ -> invalidOp "structured child start reached generic binary emission"
            | MirEqual when FloatOperation.isFloat unit.Builtins leftType ->
                builder.BuildFCmp(LLVMRealPredicate.LLVMRealOEQ, left, right, "float_eq")
            | MirNotEqual when FloatOperation.isFloat unit.Builtins leftType ->
                builder.BuildFCmp(LLVMRealPredicate.LLVMRealUNE, left, right, "float_ne")
            | MirLess when FloatOperation.isFloat unit.Builtins leftType ->
                builder.BuildFCmp(LLVMRealPredicate.LLVMRealOLT, left, right, "float_lt")
            | MirLessEqual when FloatOperation.isFloat unit.Builtins leftType ->
                builder.BuildFCmp(LLVMRealPredicate.LLVMRealOLE, left, right, "float_le")
            | MirGreater when FloatOperation.isFloat unit.Builtins leftType ->
                builder.BuildFCmp(LLVMRealPredicate.LLVMRealOGT, left, right, "float_gt")
            | MirGreaterEqual when FloatOperation.isFloat unit.Builtins leftType ->
                builder.BuildFCmp(LLVMRealPredicate.LLVMRealOGE, left, right, "float_ge")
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
            | MirBitAnd -> builder.BuildAnd(left, right, "bitand")
            | MirBitOr -> builder.BuildOr(left, right, "bitor")
            | MirBitXor -> builder.BuildXor(left, right, "bitxor")
            | MirPointerWrite ->
                builder.BuildStore(right, left) |> ignore
                LLVMValueRef.CreateConstNamedStruct(unitType, [||])
            | MirViewReplace ->
                let old = builder.BuildLoad2(llvmType value.Type, left, "view_replace_old")
                builder.BuildStore(right, left) |> ignore
                old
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
            | MirRangeContains -> invalidOp "verified range Contains missed intrinsic lowering"
            | MirRangeIterStepBy -> invalidOp "verified range StepBy missed intrinsic lowering"
            | MirSpanSlice
            | MirMutableSpanSlice -> invalidOp "verified slice missed intrinsic lowering"
        | _ -> invalidOp "verified MIR value reached the wrong LLVM emission family"
