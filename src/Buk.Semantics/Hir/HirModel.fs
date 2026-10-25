// What this file is:
// The raw HIR schema.
// What it does:
// Defines typed semantic operations, declarations, and primitive authority.
// Why and how:
// Raw values carry no admission witness; semantic IDs and ordered children retain their existing meanings.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type HirUnaryOperator =
    | HirNegate
    | HirNot
    | HirBitNot
    | HirIntegerConvert of IntegerConversionMode
    | HirNullPointer
    | HirPointerNullable
    | HirPointerIsNotNull
    | HirViewRead
    | HirBorrowPlace
    | HirPointerRead
    | HirPointerTake
    | HirOwnedArrayAsPointer
    | HirPointerReinterpret
    | HirViewFromRaw of UnsafeReconstructionEvidence
    | HirMutViewFromRaw of UnsafeReconstructionEvidence
    | HirAssumeNonNull
    | HirOutTake
    | HirAssumeInit
    | HirUninitCreate
    | HirStringByteCount
    | HirStringAsBytes
    | HirBoxGet
    | HirBoxGetMut
    | HirBoxIntoInner
    | HirSharedGet
    | HirSharedRetain
    | HirSharedDowngrade
    | HirSharedRelease
    | HirWeakUpgrade
    | HirWeakRelease
    | HirSpanCount
    | HirMutableSpanCount
    | HirMutableSpanAsSpan
    | HirSpanAsPointer
    | HirMutableSpanAsPointer
    | HirSpanUtf8View
    | HirSpanIter
    | HirMutableSpanIter
    | HirMutableSpanMut
    | HirSpanNext
    | HirMutableSpanNext
    | HirFixedArrayCount
    | HirFixedArrayAsSpan
    | HirFixedArrayAsMutableSpan
    | HirListCount
    | HirListCapacity
    | HirListIsEmpty
    | HirListAsSpan
    | HirListAsMutableSpan
    | HirListIntoIter
    | HirListNext
    | HirListDischargeRemaining
    | HirOwnedArrayFromList
    | HirSmallListCreate
    | HirSmallListDischargeRemaining
    | HirSmallListCount
    | HirSmallListCapacity
    | HirSmallListClear
    | HirSmallListIntoIter
    | HirSmallListAsSpan
    | HirSmallListAsMutableSpan
    | HirRetainedCallbackFinish of FunctionId
    | HirProcessArgumentCount of FunctionId
    | HirProcessArgument of FunctionId
    | HirRangeIsEmpty
    | HirRangeTryLength
    | HirRangeIter
    | HirRangeIterNext
    | HirRangeIterRev

type HirFailureConversion =
    | HirFailureIdentity
    | HirFailureFrom of FunctionId
    | HirFailureSetConversion of source: TypeId * target: TypeId * members: (TypeId * FunctionId option) list

[<RequireQualifiedAccess>]
module HirFailureConversion =
    let targets =
        function
        | HirFailureIdentity -> []
        | HirFailureFrom target -> [ target ]
        | HirFailureSetConversion(_, _, members) -> members |> List.choose snd

type HirCallFailure =
    | HirPropagate of HirFailureConversion
    | HirCapture

type HirBinaryOperator =
    | HirAnd
    | HirOr
    | HirAdd
    | HirSubtract
    | HirMultiply
    | HirDivide
    | HirRemainder
    | HirBitAnd
    | HirBitOr
    | HirBitXor
    | HirShiftLeft
    | HirShiftRight
    | HirEqual
    | HirNotEqual
    | HirLess
    | HirLessEqual
    | HirGreater
    | HirGreaterEqual
    | HirPointerWrite
    | HirPointerOffset
    | HirStringGetByteChecked
    | HirSpanPrefix
    | HirSpanSuffix
    | HirMutableSpanSplitAt
    | HirMutableSpanGetDisjointMut
    | HirSpanFromRaw of UnsafeReconstructionEvidence
    | HirMutableSpanFromRaw of UnsafeReconstructionEvidence
    | HirSpanGetChecked
    | HirMutableSpanGetChecked
    | HirMutableSpanGetMutChecked
    | HirFixedArrayGetChecked
    | HirFixedArrayGetMutChecked
    /// The checked element place of a fixed array or of a MutableSpan.
    | HirFixedArrayIndex
    | HirViewSet
    | HirViewReplace
    | HirFixedArrayIntoIter
    | HirListGetChecked
    | HirListAddReserved
    | HirSmallListRemove
    | HirSmallListDrain
    | HirRetainedCallbackStart of FunctionId
    | HirScopeSpawn of FunctionId
    | HirStructuredChildStart of FunctionId
    | HirRangeContains
    | HirRangeIterStepBy
    | HirSpanSlice
    | HirMutableSpanSlice

type HirPattern =
    | HirWildcard
    | HirBinding of LocalId * bool * TextRange
    /// An inclusive scalar interval over the named integer or Rune type; a literal has
    /// lower = upper. The verifier checks the type, carrier signedness, fit and order.
    | HirScalarPattern of TypeId * ScalarPatternValue * ScalarPatternValue
    | HirBooleanPattern of bool
    | HirCasePattern of TypeId * CaseId * HirPattern list
    | HirProductPattern of TypeId * (FieldId * HirPattern) list
    | HirAlternativePattern of HirPattern list

// HIR's coverage adapter preserves the same pattern algebra as the binder.
[<RequireQualifiedAccess>]
module HirPattern =
    let rec coverage =
        function
        | HirWildcard
        | HirBinding _ -> CoverAny
        | HirScalarPattern(_, lower, upper) -> CoverInterval(ScalarPattern.key lower, ScalarPattern.key upper)
        | HirBooleanPattern value -> CoverBoolean value
        | HirCasePattern(_, case, payload) -> CoverCase(case, List.map coverage payload)
        | HirProductPattern(_, fields) -> CoverProduct(fields |> List.map (fun (field, child) -> field, coverage child))
        | HirAlternativePattern members -> CoverAlternative(List.map coverage members)

type HirMatchArm =
    {
        Pattern: HirPattern
        /// A source type-ascribed arm's selected member; verified against the pattern.
        Selection: TypeId option
        Condition: HirExpression option
        Value: HirExpression
        Origin: TextRange
    }

and HirExpressionKind =
    | HirConstantParameter of TypeId
    | HirAssociatedConstant of AssociatedConstantSelection
    | HirInt32Constant of int32
    | HirFloatConstant of uint64
    | HirInt64Constant of int64
    | HirUnsignedConstant of uint64
    | HirStringConstant of ImmutableBytes
    | HirBooleanConstant of bool
    | HirUnitConstant
    | HirLocal of LocalId
    | HirFunctionAddress of FunctionId
    | HirInterfaceMethodAddress of TypeId * InterfaceId * FunctionId * TypeId list
    | HirTransfer of bool * CleanupId option * HirExpression
    | HirPass of int * PassingMode * bool * CleanupId option * HirExpression
    | HirCall of FunctionId * TypeId option * HirCallFailure option * HirExpression list
    | HirCallableCall of HirExpression * TypeId option * HirCallFailure option * HirExpression list
    | HirClosedThunk of FunctionId * (FieldId * HirExpression) list * TypeId * TypeId option
    | HirBoxCreate of TypeId * HirCallFailure * HirExpression list
    | HirListReserve of HirExpression * HirExpression * HirCallFailure
    | HirListAdd of bool * HirExpression * HirExpression * TypeId * FieldId * FieldId * HirCallFailure
    | HirSmallListSet of HirExpression * HirExpression * HirExpression * TypeId * FieldId * FieldId * HirCallFailure
    | HirInterfaceCall of
        TypeId *
        InterfaceId *
        FunctionId *
        TypeId option *
        HirCallFailure option *
        HirExpression list *
        TypeId list
    | HirOpaquePack of TypeId * HirExpression
    | HirErasedPack of TypeId * InterfaceId * HirExpression
    | HirUnary of HirUnaryOperator * HirExpression
    | HirBinary of HirExpression * HirBinaryOperator * HirExpression
    | HirAtomicOperation of AtomicOperation * AtomicSemanticPlan * HirExpression list
    | HirIntegerNamed of IntegerNamedOperation * HirExpression list
    | HirFloatOperation of FloatOperation * HirExpression list
    | HirStructuredCallbackScope of FunctionId * HirExpression list
    // The checked operation carries the ordinary failure edge while preserving
    // the authenticated, atomic disjoint-view result contract.
    | HirMutableSpanGetDisjointMutChecked of HirExpression * HirExpression * TypeId * CaseId * CaseId * HirCallFailure
    | HirProduct of TypeId * (FieldId * HirExpression) list
    | HirFixedArray of HirExpression list
    | HirFixedArrayRepeat of HirExpression * ConstantExtent
    | HirField of HirExpression * FieldId
    | HirSumCase of TypeId * CaseId * HirExpression list
    | HirMatch of HirExpression * LocalId * HirMatchArm list * LocalId
    | HirBlockValue of HirStatement list * HirExpression
    | HirIs of HirExpression * LocalId * HirPattern * LocalId * bool
    | HirFail of LocalId * HirExpression * TypeId * HirCallFailure
    | HirCatch of HirExpression * LocalId * HirExpression * LocalId
    | HirAttempt of HirExpression * CaseId * CaseId * LocalId * LocalId
    | HirTryResult of HirExpression * CaseId * FieldId * CaseId * FieldId * LocalId * TypeId * HirCallFailure
    | HirAwait of AwaitSite * HirExpression
    | HirScratchAllocator of LocalId * ConstantExtent
    | HirPanic
    | HirTrap

and HirExpression =
    { Kind: HirExpressionKind
      Type: TypeId
      Origin: TextRange }

and HirStatement =
    | HirLocalDeclaration of LocalId * bool * HirExpression * TextRange
    | HirAssignment of LocalId * HirExpression * TextRange
    | HirFieldAssignment of HirExpression * HirExpression * TextRange
    | HirExpressionStatement of HirExpression * TextRange
    | HirReturn of LocalId * HirExpression * TextRange
    | HirIf of HirExpression * HirStatement list * HirStatement list * TextRange
    | HirWhile of HirExpression * HirStatement list * TextRange
    | HirLoop of HirStatement list * TextRange
    | HirBreak of TextRange
    | HirContinue of TextRange
    | HirDefer of CleanupId * FunctionId * (LocalId * PassingMode * TypeId * CleanupId option) list * TextRange
    | HirUse of CleanupId * LocalId * CleanupTarget * HirExpression * TextRange
    | HirAwaitFor of HirStatement list * TextRange
    | HirBlock of HirStatement list * TextRange

// HIR's operator adapter onto the canonical PrimitiveEffect table (BA4); OwnershipAgreementTests
// checks that it agrees with BoundOperation and MirOperation on every operator.
[<RequireQualifiedAccess>]
module HirOperation =
    let unaryEffect =
        function
        | HirNegate -> PrimitiveEffect.CheckedArithmetic
        | HirNot
        | HirBitNot
        | HirIntegerConvert _
        | HirNullPointer
        | HirPointerNullable
        | HirPointerIsNotNull
        | HirViewRead
        | HirBorrowPlace
        | HirPointerRead
        | HirPointerTake
        | HirOwnedArrayAsPointer
        | HirPointerReinterpret
        | HirViewFromRaw _
        | HirMutViewFromRaw _
        | HirAssumeNonNull
        | HirOutTake
        | HirAssumeInit
        | HirUninitCreate
        | HirStringByteCount
        | HirStringAsBytes
        | HirBoxGet
        | HirBoxGetMut
        | HirBoxIntoInner
        | HirSharedGet
        | HirSharedRelease
        | HirWeakRelease
        | HirSpanCount
        | HirMutableSpanCount
        | HirMutableSpanAsSpan
        | HirSpanAsPointer
        | HirMutableSpanAsPointer
        | HirSpanUtf8View
        | HirSpanIter
        | HirMutableSpanIter
        | HirMutableSpanMut
        | HirSpanNext
        | HirMutableSpanNext
        | HirFixedArrayCount
        | HirFixedArrayAsSpan
        | HirFixedArrayAsMutableSpan
        | HirListCount
        | HirListCapacity
        | HirListIsEmpty
        | HirListAsSpan
        | HirListAsMutableSpan
        | HirListIntoIter
        | HirListNext
        | HirListDischargeRemaining
        | HirOwnedArrayFromList
        | HirSmallListCreate
        | HirSmallListDischargeRemaining
        | HirSmallListCount
        | HirSmallListCapacity
        | HirSmallListClear
        | HirSmallListIntoIter
        | HirSmallListAsSpan
        | HirSmallListAsMutableSpan
        | HirRetainedCallbackFinish _
        | HirProcessArgumentCount _
        | HirRangeIsEmpty
        | HirRangeTryLength
        | HirRangeIter
        | HirRangeIterNext
        | HirRangeIterRev -> PrimitiveEffect.Total
        | HirSharedRetain
        | HirSharedDowngrade
        | HirWeakUpgrade -> PrimitiveEffect.ClaimCount
        | HirProcessArgument _ -> PrimitiveEffect.ProcessArgument

    let binaryEffect =
        function
        | HirAnd
        | HirOr
        | HirBitAnd
        | HirBitOr
        | HirBitXor
        | HirEqual
        | HirNotEqual
        | HirLess
        | HirLessEqual
        | HirGreater
        | HirGreaterEqual
        | HirViewReplace
        | HirViewSet
        | HirPointerWrite
        | HirPointerOffset
        | HirStringGetByteChecked
        | HirSpanFromRaw _
        | HirMutableSpanFromRaw _
        | HirSpanGetChecked
        | HirMutableSpanGetChecked
        | HirMutableSpanGetMutChecked
        | HirFixedArrayGetChecked
        | HirFixedArrayGetMutChecked
        | HirFixedArrayIntoIter
        | HirListGetChecked
        | HirSmallListRemove
        | HirSmallListDrain
        | HirRetainedCallbackStart _
        | HirScopeSpawn _
        | HirStructuredChildStart _
        | HirRangeContains -> PrimitiveEffect.Total
        | HirAdd
        | HirSubtract
        | HirMultiply
        | HirDivide
        | HirRemainder
        | HirShiftLeft
        | HirShiftRight -> PrimitiveEffect.CheckedArithmetic
        | HirSpanPrefix
        | HirSpanSuffix
        | HirMutableSpanSplitAt
        | HirMutableSpanGetDisjointMut
        | HirFixedArrayIndex
        | HirSpanSlice
        | HirMutableSpanSlice -> PrimitiveEffect.CheckedIndex
        | HirListAddReserved -> PrimitiveEffect.CheckedCapacity
        | HirRangeIterStepBy -> PrimitiveEffect.CheckedStep

    /// The primitive effect of an expression's own operation, or None for a form that is not a
    /// primitive operation (calls, callable calls, panic and trap have their own contracts).
    let expressionEffect (arrayLength: TypeId -> uint64 option) (kind: HirExpressionKind) =
        match kind with
        | HirFloatOperation _ -> Some PrimitiveEffect.Total
        | HirUnary(operation, _) -> Some(unaryEffect operation)
        | HirBinary(left, HirFixedArrayIndex, { Kind = HirUnsignedConstant index }) ->
            Some(PrimitiveEffect.checkedIndex (arrayLength left.Type) (Some index))
        | HirBinary(_, operation, _) -> Some(binaryEffect operation)
        | HirListAdd(false, _, _, _, _, _, _) -> Some PrimitiveEffect.CheckedCapacity
        | HirScratchAllocator _ -> Some PrimitiveEffect.ScratchExhaustion
        | _ -> None

    /// Whether a unary operator's result is a view of its operand's storage, so write authority
    /// in the result reaches the operand's referent (CO-R125; BoundOperation's table).
    /// Exhaustive (BA3).
    let unaryDerivesFromOperand =
        function
        | (HirBorrowPlace | HirBoxGet | HirBoxGetMut | HirSharedGet)
        | (HirStringAsBytes | HirMutableSpanAsSpan | HirSpanUtf8View | HirSpanIter)
        | (HirMutableSpanIter | HirMutableSpanMut | HirSpanNext | HirMutableSpanNext)
        | (HirFixedArrayAsSpan | HirFixedArrayAsMutableSpan | HirListAsSpan | HirListAsMutableSpan)
        | (HirSmallListAsSpan | HirSmallListAsMutableSpan) -> true
        | (HirNegate | HirNot | HirBitNot | HirIntegerConvert _)
        | (HirNullPointer | HirPointerNullable | HirPointerIsNotNull | HirViewRead)
        | (HirPointerRead | HirPointerTake | HirOwnedArrayAsPointer | HirPointerReinterpret)
        | (HirViewFromRaw _ | HirMutViewFromRaw _ | HirAssumeNonNull | HirOutTake)
        | (HirAssumeInit | HirUninitCreate | HirStringByteCount | HirBoxIntoInner)
        | (HirSharedRelease | HirWeakRelease | HirSpanCount | HirMutableSpanCount)
        | (HirSpanAsPointer | HirMutableSpanAsPointer | HirFixedArrayCount | HirListCount)
        | (HirListCapacity | HirListIsEmpty | HirListIntoIter | HirListNext)
        | (HirListDischargeRemaining | HirOwnedArrayFromList | HirSmallListCreate | HirSmallListDischargeRemaining)
        | (HirSmallListCount | HirSmallListCapacity | HirSmallListClear | HirSmallListIntoIter)
        | (HirRetainedCallbackFinish _ | HirProcessArgumentCount _ | HirRangeIsEmpty | HirRangeTryLength)
        | (HirRangeIter | HirRangeIterNext | HirRangeIterRev | HirSharedRetain)
        | (HirSharedDowngrade | HirWeakUpgrade | HirProcessArgument _) -> false

    /// Whether a binary operator's result is a view of its receiver's storage, so write
    /// authority in the result reaches the receiver's referent (CO-R125; BoundOperation's
    /// table; element reads are not derivations, rev-c6-3 R1-5). Exhaustive (BA3).
    let binaryDerivesFromReceiver =
        function
        | HirMutableSpanGetMutChecked
        | HirFixedArrayGetMutChecked
        | HirSpanPrefix
        | HirSpanSuffix
        | HirMutableSpanSplitAt
        | HirMutableSpanGetDisjointMut
        | HirFixedArrayIndex
        | HirSpanSlice
        | HirMutableSpanSlice -> true
        | HirAnd
        | HirOr
        | HirBitAnd
        | HirBitOr
        | HirBitXor
        | HirEqual
        | HirNotEqual
        | HirLess
        | HirLessEqual
        | HirGreater
        | HirGreaterEqual
        | HirViewReplace
        | HirViewSet
        | HirPointerWrite
        | HirPointerOffset
        | HirStringGetByteChecked
        | HirSpanFromRaw _
        | HirMutableSpanFromRaw _
        | HirFixedArrayIntoIter
        | HirSmallListRemove
        | HirSmallListDrain
        | HirRetainedCallbackStart _
        | HirScopeSpawn _
        | HirStructuredChildStart _
        | HirSpanGetChecked
        | HirMutableSpanGetChecked
        | HirFixedArrayGetChecked
        | HirListGetChecked
        | HirRangeContains
        | HirAdd
        | HirSubtract
        | HirMultiply
        | HirDivide
        | HirRemainder
        | HirShiftLeft
        | HirShiftRight
        | HirListAddReserved
        | HirRangeIterStepBy -> false

    /// The operands a primitive view derivation reads its referent from (CO-R125): Some [source]
    /// for a derivation, Some [] for any other primitive operation, and None for a form that is
    /// not a primitive operation.
    let derivationSources (expression: HirExpression) =
        match expression.Kind with
        | HirUnary(operation, operand) ->
            Some(
                if unaryDerivesFromOperand operation then
                    [ operand ]
                else
                    []
            )
        | HirBinary(receiver, operation, _) ->
            Some(
                if binaryDerivesFromReceiver operation then
                    [ receiver ]
                else
                    []
            )
        | HirMutableSpanGetDisjointMutChecked(receiver, _, _, _, _, _) -> Some [ receiver ]
        | (HirConstantParameter _ | HirAssociatedConstant _)
        | (HirInt32Constant _ | HirFloatConstant _ | HirInt64Constant _ | HirUnsignedConstant _)
        | (HirStringConstant _ | HirBooleanConstant _ | HirUnitConstant | HirLocal _)
        | (HirFunctionAddress _ | HirInterfaceMethodAddress _ | HirTransfer _ | HirPass _)
        | (HirCall _ | HirCallableCall _ | HirClosedThunk _ | HirBoxCreate _)
        | (HirListReserve _ | HirListAdd _ | HirSmallListSet _ | HirInterfaceCall _)
        | (HirOpaquePack _ | HirErasedPack _ | HirAtomicOperation _ | HirIntegerNamed _)
        | (HirFloatOperation _ | HirStructuredCallbackScope _ | HirProduct _ | HirFixedArray _)
        | (HirFixedArrayRepeat _ | HirField _ | HirSumCase _ | HirMatch _)
        | (HirBlockValue _ | HirIs _ | HirFail _ | HirCatch _)
        | (HirAttempt _ | HirTryResult _ | HirAwait _ | HirScratchAllocator _)
        | (HirPanic | HirTrap) -> None

type HirUnsafeCallTarget =
    | HirUnsafeFunction of FunctionId
    | HirUnsafeCallable of TypeId

type HirUnsafeCallSite =
    { Target: HirUnsafeCallTarget
      Origin: TextRange
      Reason: string }

/// One immediate structural part of a HIR node: an operand expression or, for a
/// value block and a compound statement, a nested statement.
[<RequireQualifiedAccess>]
type HirPart =
    | Expression of HirExpression
    | Statement of HirStatement

// What this module is:
// HirValueIf is the one HIR encoding of a value `if c { a } else { b }`.
// What it does:
// Recognizes `match true { true if c => a, _ => b }` and returns its condition and arms.
// Why and how:
// The binder emits this shape for a value `if` and binds `c` as an ordinary condition
// (it may retire owners; both branches see its effects). Every later phase that gives
// the condition statement-`if` semantics (HIR ownership and cleanup verification, MIR
// lowering) recognizes it here. A source `match` guard cannot retire (SEM126), so the
// shape written by hand only ever carries a non-retiring condition.
[<RequireQualifiedAccess>]
module HirValueIf =
    let tryParts (subject: HirExpression) (arms: HirMatchArm list) =
        if subject.Kind = HirBooleanConstant true && arms.Length = 2 then
            let yes, no = arms[0], arms[1]

            if
                yes.Pattern = HirBooleanPattern true
                && no.Pattern = HirWildcard
                && no.Condition.IsNone
            then
                yes.Condition |> Option.map (fun condition -> condition, yes, no)
            else
                None
        else
            None

// What this module is:
// HirExpression is the structural child view of raw HIR expressions.
// What it does:
// Returns immediate expression operands in their existing source/operation order.
// Why and how:
// Shared collectors use one explicit case split without assigning new identities
// or interpreting calls, ownership or effects.
[<RequireQualifiedAccess>]
module HirExpression =
    let failureDisposition (expression: HirExpression) =
        match expression.Kind with
        | HirCall(_, _, failure, _)
        | HirCallableCall(_, _, failure, _)
        | HirInterfaceCall(_, _, _, _, failure, _, _) -> failure
        | HirBoxCreate(_, failure, _)
        | HirListReserve(_, _, failure)
        | HirListAdd(_, _, _, _, _, _, failure)
        | HirSmallListSet(_, _, _, _, _, _, failure)
        | HirMutableSpanGetDisjointMutChecked(_, _, _, _, _, failure)
        | HirFail(_, _, _, failure)
        | HirTryResult(_, _, _, _, _, _, _, failure) -> Some failure
        // Every other form carries no failure disposition of its own; handlers (catch,
        // attempt) and wrappers hold their operands' dispositions on those operands (BA3).
        | HirConstantParameter _
        | HirAssociatedConstant _
        | HirInt32Constant _
        | HirFloatConstant _
        | HirInt64Constant _
        | HirUnsignedConstant _
        | HirStringConstant _
        | HirBooleanConstant _
        | HirUnitConstant
        | HirLocal _
        | HirFunctionAddress _
        | HirInterfaceMethodAddress _
        | HirTransfer _
        | HirPass _
        | HirClosedThunk _
        | HirOpaquePack _
        | HirErasedPack _
        | HirUnary _
        | HirBinary _
        | HirAtomicOperation _
        | HirStructuredCallbackScope _
        | HirProduct _
        | HirFixedArray _
        | HirFixedArrayRepeat _
        | HirIntegerNamed _
        | HirFloatOperation _
        | HirField _
        | HirSumCase _
        | HirMatch _
        | HirBlockValue _
        | HirIs _
        | HirCatch _
        | HirAttempt _
        | HirAwait _
        | HirScratchAllocator _
        | HirPanic
        | HirTrap -> None

    let conversionTargets expression =
        match failureDisposition expression with
        | Some(HirPropagate conversion) -> HirFailureConversion.targets conversion
        | _ -> []

    let rec statementRoots =
        function
        | HirLocalDeclaration(_, _, value, _)
        | HirAssignment(_, value, _)
        | HirExpressionStatement(value, _)
        | HirReturn(_, value, _)
        | HirUse(_, _, _, value, _) -> [ value ]
        | HirFieldAssignment(target, value, _) -> [ target; value ]
        | HirIf(condition, yes, no, _) ->
            condition :: (List.collect statementRoots yes @ List.collect statementRoots no)
        | HirWhile(condition, body, _) -> condition :: List.collect statementRoots body
        | HirLoop(body, _)
        | HirAwaitFor(body, _)
        | HirBlock(body, _) -> List.collect statementRoots body
        | HirBreak _
        | HirContinue _
        | HirDefer _ -> []

    /// The immediate parts of an expression, in one exhaustive case split. A value
    /// block yields its statements as statements (never flattened into their
    /// expressions) and then its tail, so a walker that owns statement facts
    /// (declarations, writes, cleanups, exits) routes them through its statement case.
    let parts (expression: HirExpression) =
        let expressions values = List.map HirPart.Expression values

        match expression.Kind with
        | HirBlockValue(statements, tail) -> List.map HirPart.Statement statements @ [ HirPart.Expression tail ]
        | HirTransfer(_, _, value)
        | HirPass(_, _, _, _, value)
        | HirOpaquePack(_, value)
        | HirErasedPack(_, _, value)
        | HirUnary(_, value)
        | HirFixedArrayRepeat(value, _)
        | HirField(value, _)
        | HirIs(value, _, _, _, _)
        | HirFail(_, value, _, _)
        | HirAwait(_, value)
        | HirAttempt(value, _, _, _, _)
        | HirTryResult(value, _, _, _, _, _, _, _) -> [ HirPart.Expression value ]
        | HirCall(_, _, _, values)
        | HirStructuredCallbackScope(_, values)
        | HirBoxCreate(_, _, values)
        | HirInterfaceCall(_, _, _, _, _, values, _)
        | HirAtomicOperation(_, _, values)
        | HirFloatOperation(_, values)
        | HirIntegerNamed(_, values)
        | HirFixedArray values
        | HirSumCase(_, _, values) -> expressions values
        | HirCallableCall(callable, _, _, values) -> expressions (callable :: values)
        | HirClosedThunk(_, captures, _, _)
        | HirProduct(_, captures) -> captures |> List.map (snd >> HirPart.Expression)
        | HirMutableSpanGetDisjointMutChecked(left, right, _, _, _, _)
        | HirListReserve(left, right, _)
        | HirBinary(left, _, right)
        | HirListAdd(_, left, right, _, _, _, _)
        | HirCatch(left, _, right, _) -> expressions [ left; right ]
        | HirSmallListSet(first, second, third, _, _, _, _) -> expressions [ first; second; third ]
        | HirMatch(subject, _, arms, _) ->
            subject
            :: (arms |> List.collect (fun arm -> Option.toList arm.Condition @ [ arm.Value ]))
            |> expressions
        | HirConstantParameter _
        | HirAssociatedConstant _
        | HirFloatConstant _
        | HirInt32Constant _
        | HirInt64Constant _
        | HirUnsignedConstant _
        | HirStringConstant _
        | HirBooleanConstant _
        | HirUnitConstant
        | HirLocal _
        | HirFunctionAddress _
        | HirInterfaceMethodAddress _
        | HirScratchAllocator _
        | HirPanic
        | HirTrap -> []

    /// The expression-only view of `parts`: every nested operand once, with a value
    /// block's statements reduced to their root expressions (statement facts dropped).
    let children (expression: HirExpression) =
        parts expression
        |> List.collect (function
            | HirPart.Statement statement -> statementRoots statement
            | HirPart.Expression operand -> [ operand ])

    /// The immediate parts of a statement, shallow: its own operand expressions
    /// and its directly nested statements, in source order.
    let statementParts statement =
        match statement with
        | HirLocalDeclaration(_, _, value, _)
        | HirAssignment(_, value, _)
        | HirExpressionStatement(value, _)
        | HirReturn(_, value, _)
        | HirUse(_, _, _, value, _) -> [ HirPart.Expression value ]
        | HirFieldAssignment(target, value, _) -> [ HirPart.Expression target; HirPart.Expression value ]
        | HirIf(condition, yes, no, _) -> HirPart.Expression condition :: List.map HirPart.Statement (yes @ no)
        | HirWhile(condition, body, _) -> HirPart.Expression condition :: List.map HirPart.Statement body
        | HirLoop(body, _)
        | HirAwaitFor(body, _)
        | HirBlock(body, _) -> List.map HirPart.Statement body
        | HirBreak _
        | HirContinue _
        | HirDefer _ -> []

type HirParameter =
    { LocalId: LocalId
      Role: ParameterRole
      Mode: PassingMode
      Type: TypeId
      Origin: TextRange }

type HirBody =
    { BodyId: BodyId
      FunctionId: FunctionId
      ModuleName: string
      Name: string
      // The function's stable key (FunctionKeys): MIR and native symbols read it.
      StableKey: FunctionKey
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      UnsafeCallerObligation: bool
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      // The binder's published exit and failure claims (FunctionSummaries.finalizeFunction);
      // HirCallSummaries checks them against the body and its callees' claims (T3.9).
      Infallible: bool
      NoPanic: bool
      NoTrap: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      CompilerPrimitive: CompilerPrimitive option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      ActualExecution: ExecutionKind
      PublishedExecution: ExecutionKind
      EntersRuntimeHost: bool
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      Parameters: HirParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      // The binder's Take retention summaries (C6 B2, TakeRetentions.compute), read by the owner walk.
      TakeRetentions: (int * TakeRetention) list
      ResultType: TypeId
      FailureType: TypeId option
      UnsafeCalls: HirUnsafeCallSite list
      Statements: HirStatement list
      Origin: TextRange }

type HirFieldDefinition =
    { FieldId: FieldId
      Name: string
      Type: TypeId }

type HirTypeKind =
    | HirStruct
    | HirViewStruct
    | HirEnum
    | HirFlagsEnum
    | HirUnion
    | HirFailureSet of TypeId list
    | HirTuple of TypeId list
    | HirOpaque of TypeId
    | HirErasedInterface of InterfaceId
    | HirBox of TypeId
    | HirView of TypeId
    | HirMutView of TypeId
    | HirSpan of TypeId
    | HirMutableSpan of TypeId
    | HirList of TypeId
    | HirSmallList of TypeId * TypeId * ConstantExtent
    | HirSmallListIterator of TypeId
    | HirOwnedArray of TypeId
    | HirShared of TypeId
    | HirWeak of TypeId
    | HirAtomic of TypeId
    | HirRawPointer of CPointerKind * TypeId
    | HirCFunctionPointer of CCallingConvention * TypeId list * TypeId
    | HirCallable of CallableContract

[<RequireQualifiedAccess>]
module HirTypeKind =
    let isUnion =
        function
        | HirUnion
        | HirFailureSet _ -> true
        | _ -> false

type HirCaseDefinition =
    { CaseId: CaseId
      Name: string
      Fields: HirFieldDefinition list
      DiscriminantBits: uint64 option
      FlagsRole: FiniteScalarCaseRole }

type HirTypeDefinition =
    {
        TypeId: TypeId
        Name: string
        Kind: HirTypeKind
        Representation: CRepresentation option
        Sealed: bool
        InlineOpaque: bool
        ModuleOwned: bool
        MoveOnlyRoot: bool
        MustDropRoot: bool
        NoSendRoot: bool
        NoSuspendRoot: bool
        /// The empty-case update exception fact (R2-5): recorded at lowering from the declared
        /// roots by OwnershipObligations.emptyCaseUpdateEligible and kept unchanged when
        /// verified HIR closes MoveOnlyRoot over members.
        EmptyCaseUpdateEligible: bool
        Fields: HirFieldDefinition list
        Cases: HirCaseDefinition list
        FiniteScalar: FiniteScalarFacts option
    }

type HirGenericParameter =
    { TypeId: TypeId
      Kind: SemanticGenericKind }

type HirConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

type HirTypeTemplate =
    { Definition: HirTypeDefinition
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list }

type HirTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type HirFixedArray =
    { TypeId: TypeId
      ElementTypeId: TypeId
      Length: ConstantExtent }

[<RequireQualifiedAccess>]
module HirTypeDefinition =
    /// HIR's adapter onto the ownership catalog (BA4): a HirTypeKind as an ownership
    /// representation, the twin of OwnershipObligations.semanticRepresentation.
    let ownershipRepresentation kind inlineOpaque =
        match kind with
        | HirStruct
        | HirViewStruct
        | HirEnum
        | HirFlagsEnum
        | HirUnion
        | HirFailureSet _
        | HirTuple _
        | HirCallable _
        | HirCFunctionPointer _ -> DeclaredRepresentation
        | HirOpaque _ when inlineOpaque -> DeclaredRepresentation
        | HirOpaque representation -> OpaqueRepresentation representation
        | HirErasedInterface _ -> ErasedRepresentation
        | HirBox payload -> BuiltinRepresentation(BuiltinTypeIdentity.Box, [ payload ])
        | HirView payload -> BuiltinRepresentation(BuiltinTypeIdentity.View, [ payload ])
        | HirMutView payload -> BuiltinRepresentation(BuiltinTypeIdentity.MutView, [ payload ])
        | HirSpan payload -> BuiltinRepresentation(BuiltinTypeIdentity.Span, [ payload ])
        | HirMutableSpan payload -> BuiltinRepresentation(BuiltinTypeIdentity.MutableSpan, [ payload ])
        | HirList payload -> BuiltinRepresentation(BuiltinTypeIdentity.List, [ payload ])
        | HirSmallList(payload, _, _) -> BuiltinRepresentation(BuiltinTypeIdentity.SmallList, [ payload ])
        | HirSmallListIterator representation ->
            BuiltinRepresentation(BuiltinTypeIdentity.SmallListIterator, [ representation ])
        | HirOwnedArray payload -> BuiltinRepresentation(BuiltinTypeIdentity.OwnedArray, [ payload ])
        | HirShared payload -> BuiltinRepresentation(BuiltinTypeIdentity.Shared, [ payload ])
        | HirWeak payload -> BuiltinRepresentation(BuiltinTypeIdentity.Weak, [ payload ])
        | HirAtomic payload -> BuiltinRepresentation(BuiltinTypeIdentity.Atomic, [ payload ])
        | HirRawPointer(pointer, payload) ->
            BuiltinRepresentation(OwnershipObligations.pointerIdentity pointer, [ payload ])

    let private storedMembers (definition: HirTypeDefinition) =
        definition.Fields @ (definition.Cases |> List.collect _.Fields)
        |> List.map _.Type

    let private representation (definition: HirTypeDefinition) =
        ownershipRepresentation definition.Kind definition.InlineOpaque

    /// The Copy, cleanup (MustDrop) and owned-disposition shapes of a HIR definition.
    let copyShape (definition: HirTypeDefinition) =
        representation definition
        |> OwnershipObligations.copyShape definition.MoveOnlyRoot definition.MustDropRoot (storedMembers definition)

    /// The write-authority shape of a HIR definition (OwnershipObligations.carriesWriteAuthority).
    let writeAuthorityShape (definition: HirTypeDefinition) =
        representation definition
        |> OwnershipObligations.writeAuthorityShape definition.Kind.IsHirCallable (storedMembers definition)

    let cleanupShape (definition: HirTypeDefinition) =
        representation definition
        |> OwnershipObligations.cleanupShape definition.MustDropRoot (storedMembers definition)

    let ownedDispositionShape (definition: HirTypeDefinition) =
        representation definition
        |> OwnershipObligations.ownedDispositionShape definition.MustDropRoot (storedMembers definition)

    /// Whether the definition's EmptyCaseUpdateEligible fact is admissible for its roots
    /// (OwnershipObligations.emptyCaseUpdateFactAdmissible; HIR012).
    let emptyCaseUpdateFactAdmissible (definition: HirTypeDefinition) =
        OwnershipObligations.emptyCaseUpdateFactAdmissible
            definition.EmptyCaseUpdateEligible
            (definition.Kind = HirUnion)
            definition.MoveOnlyRoot
            definition.MustDropRoot
            (definition.Cases |> List.exists (fun case -> case.Fields.IsEmpty))

    /// Whether a value's own storage can back a view: an aggregate with fields, cases
    /// or elements. Scalars, enums and handle types lend only what they point to.
    let borrowCapable
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (fixedArrays: Map<TypeId, HirFixedArray>)
        typeId
        =
        fixedArrays.ContainsKey typeId
        || (match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(HirStruct | HirViewStruct | HirUnion | HirFailureSet _ | HirTuple _ | HirOpaque _ | HirSmallList _ | HirSmallListIterator _ | HirAtomic _) ->
                true
            | _ -> false)

    /// Whether a type is a directly held write token (MutView, MutableSpan) that lends
    /// exclusive referent authority by Look (MirParameterPassing.writeToken at MIR).
    let writeToken (typeDefinitions: Map<TypeId, HirTypeDefinition>) typeId =
        match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
        | Some(HirMutView _ | HirMutableSpan _) -> true
        | _ -> false

    let writeTokens typeDefinitions (types: TypeId list) =
        types |> List.map (writeToken typeDefinitions)

    /// HIR's view of a type for the EL1 classifier; SemanticBorrowTypes.describe is the
    /// binder's, over the same kinds.
    let borrowView (definition: HirTypeDefinition) =
        let fields (values: HirFieldDefinition list) =
            values |> List.map (fun field -> field.Name, field.Type)

        let cases () =
            definition.Cases |> List.map (fun case -> case.Name, fields case.Fields)

        match definition.Kind with
        | HirView _
        | HirSpan _ -> BorrowLeaf false
        | HirMutView _
        | HirMutableSpan _ -> BorrowLeaf true
        | HirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer), _) ->
            BorrowLeaf false
        | HirViewStruct -> BorrowComposite(true, false, fields definition.Fields, cases (), [])
        | HirStruct
        | HirUnion
        | HirFailureSet _
        | HirEnum -> BorrowComposite(false, false, fields definition.Fields, cases (), [])
        | HirTuple elements -> BorrowComposite(false, false, fields definition.Fields, cases (), elements)
        | HirOpaque representation ->
            BorrowComposite(false, true, fields definition.Fields, cases (), [ representation ])
        | HirBox payload
        | HirList payload
        | HirSmallList(payload, _, _)
        | HirSmallListIterator payload
        | HirOwnedArray payload
        | HirAtomic payload
        | HirShared payload -> BorrowLender(Some [ payload ])
        | HirCallable _ -> BorrowLender None
        | HirWeak payload -> BorrowPlain(Some [ payload ])
        | HirErasedInterface _ -> BorrowPlain None
        | HirFlagsEnum
        | HirRawPointer _
        | HirCFunctionPointer _ -> BorrowPlain(Some [])

    /// The EL1 classifier over HIR's catalogs. A scalar neither lends nor borrows; a
    /// type parameter of a generic declaration is not known before substitution, so a
    /// reading over it is a missing fact, never independence (GENERIC-CALLABLE-RESULT-001).
    let borrowClassifier
        (stringView: TypeId)
        (typeParameters: Set<TypeId>)
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (fixedArrays: Map<TypeId, HirFixedArray>)
        =
        BorrowClassifier.create
            stringView
            typeParameters.Contains
            (fun typeId ->
                Map.tryFind typeId fixedArrays
                |> Option.map (fun array -> array.ElementTypeId, ConstantExtent.isZero array.Length))
            (fun typeId -> Map.tryFind typeId typeDefinitions |> Option.map borrowView)

/// HIR's callable identities, keyed as the binder interns them: by the completed EL1
/// reading over the one classifier (CALLABLE-IDENTITY-EL1-001). A substituted contract is
/// completed before lookup, so a generic application's callable parameter meets the
/// concrete spelling's identity.
type HirCallableIdentities =
    { ByShape: Map<CallableContract, TypeId>
      Classifier: BorrowClassifierOf<VirtualType> }

[<RequireQualifiedAccess>]
module HirCallableIdentities =
    let tryFind (identities: HirCallableIdentities) contract =
        Map.tryFind (CallableContract.identity identities.Classifier contract) identities.ByShape

type HirFunctionTemplate =
    { Body: HirBody
      Parameters: HirGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list }

type HirFunctionApplication =
    {
        FunctionId: FunctionId
        BodyId: BodyId
        TemplateFunctionId: FunctionId
        ConcurrencyPrimitive: ConcurrencyPrimitive option
        Effects: Set<EffectDomain>
        Blocking: BlockingPolicy
        Arguments: TypeId list
        GenerativeDomain: TypeId option
        LocalIds: (LocalId * LocalId) list
        /// The consumer call that demanded this application, inherited through
        /// imported capsule demands whose bodies have synthetic source ranges.
        InstantiationOrigin: TextRange option
        Concrete: bool
        // The application's one relation contract, set by relation normalization: the
        // template's relations, or the EL1 reading of the substituted signature when the
        // template's result depends on its type arguments (HirRelations.applicationRelations).
        Relations: RelationDescriptor
    }

type HirInterfaceMethod =
    { FunctionId: FunctionId
      // The slot's stable key (FunctionKeys): interface applications instantiate it.
      StableKey: FunctionKey
      Origin: TextRange
      HasReceiver: bool
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      NoPanic: bool
      NoTrap: bool
      Execution: ExecutionKind
      EntersRuntimeHost: bool
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      RelationApplications: AssociatedRelationApplication list
      HasDefault: bool
      DefaultImplementation: FunctionId option }

type HirInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      FailureConversion: bool
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list
      AssociatedTypes: (TypeId * TypeId option) list
      AssociatedConstructors: (HirGenericParameter * TypeId option) list
      AssociatedConsts: (string * TypeId * HirExpression option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: HirInterfaceMethod list }

type HirConformance =
    { ConformanceId: ConformanceId
      ParentConformanceId: ConformanceId option
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: TypeId list
      AssociatedConstructors: TypeId list
      AssociatedConsts: HirExpression list
      AssociatedRelations: (string * AssociatedRelationValue) list
      MethodBindings: ConformanceMemberBinding<FunctionId> list }

type HirOpaqueInterface =
    { TypeId: TypeId
      FunctionId: FunctionId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      ImplementerTypeId: TypeId }

type HirErasedInterface =
    { TypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list }

type HirOpaqueAccess =
    { Construction: Set<TypeId>
      Fields: Set<TypeId * FieldId>
      Operations: Set<TypeId * FieldId * OpaqueReceiverMode * BoundaryAccessKind> }

type HirImportedFunction =
    { FunctionId: FunctionId
      Name: string
      LinkName: string
      Ffi: ImportedFfiBoundary option
      UnsafeCallerObligation: bool
      OwnerTypeId: TypeId option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      IsCleanup: bool
      HasReceiver: bool
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      // The binder's Take retention summaries (C6 B2, TakeRetentions.compute), read by the owner walk.
      TakeRetentions: (int * TakeRetention) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      MayPanic: bool
      MayTrap: bool
      ActualExecution: ExecutionKind
      Execution: ExecutionKind
      EntersRuntimeHost: bool
      AsyncAbiDigest: string option
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      OpaqueAccess: HirOpaqueAccess option
      // Whether the source states the result relations (the projected FunctionContract bit, CO-R96):
      // a stated contract is read exactly (BorrowIssue.accessIssueKind).
      StatedRelations: bool }

type HirPrimitiveAuthority =
    private | HirPrimitiveAuthority of
        primitives: Map<FunctionId, CompilerPrimitive> *
        concurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive> *
        runtimeLinks: Map<FunctionId, RuntimeLinkRole> *
        cExports: Map<FunctionId, string> *
        bodyPresence: Map<FunctionId, bool> *
        runtimeHosts: Map<FunctionId, RuntimeHostSemanticRoles> *
        options: Map<TypeId, OptionSemanticRoles> *
        authenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId> *
        authenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId> *
        importedFunctions: Map<FunctionId, HirImportedFunction> *
        importedFunctionTemplates: Map<FunctionId, HirImportedFunction> *
        interfaceMethods: Map<FunctionId, AccessSummary * (int * TakeFailureDisposition list) list> *
        conformanceBindings: Map<ConformanceId, ConformanceMemberBinding<FunctionId> list> *
        opaqueOwnerRows: Map<FunctionId, TypeId> *
        opaqueAccessRows: Map<FunctionId, HirOpaqueAccess> *
        opaqueOwnedTypes: Set<TypeId> *
        sealedTypes: Set<TypeId> *
        sealedOwnedTypes: Set<TypeId>

// What this module is:
// HirPrimitiveAuthority exposes the authenticated authority facts carried into HIR.
// What it does:
// Constructs the internal authority value and returns its exact stored role maps.
// Why and how:
// Keeping these facts separate from raw program metadata lets verification compare
// claimed roles with supplied authority rather than trusting declarations alone.
[<RequireQualifiedAccess>]
module HirPrimitiveAuthority =
    let internal create
        primitives
        concurrencyPrimitives
        runtimeLinks
        cExports
        bodyPresence
        runtimeHosts
        options
        authenticatedTypes
        authenticatedProtocols
        importedFunctions
        importedFunctionTemplates
        interfaceMethods
        conformanceBindings
        opaqueOwnerRows
        opaqueAccessRows
        opaqueOwnedTypes
        sealedTypes
        sealedOwnedTypes
        =
        HirPrimitiveAuthority(
            primitives,
            concurrencyPrimitives,
            runtimeLinks,
            cExports,
            bodyPresence,
            runtimeHosts,
            options,
            authenticatedTypes,
            authenticatedProtocols,
            importedFunctions,
            importedFunctionTemplates,
            interfaceMethods,
            conformanceBindings,
            opaqueOwnerRows,
            opaqueAccessRows,
            opaqueOwnedTypes,
            sealedTypes,
            sealedOwnedTypes
        )

    let primitives (HirPrimitiveAuthority(primitives, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _)) = primitives

    let concurrencyPrimitives (HirPrimitiveAuthority(_, primitives, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _)) =
        primitives

    let runtimeLinks (HirPrimitiveAuthority(_, _, links, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _)) = links
    let cExports (HirPrimitiveAuthority(_, _, _, cExports, _, _, _, _, _, _, _, _, _, _, _, _, _, _)) = cExports

    let bodyPresence (HirPrimitiveAuthority(_, _, _, _, bodyPresence, _, _, _, _, _, _, _, _, _, _, _, _, _)) =
        bodyPresence

    let runtimeHosts (HirPrimitiveAuthority(_, _, _, _, _, runtimeHosts, _, _, _, _, _, _, _, _, _, _, _, _)) =
        runtimeHosts

    let options (HirPrimitiveAuthority(_, _, _, _, _, _, options, _, _, _, _, _, _, _, _, _, _, _)) = options
    let authenticatedTypes (HirPrimitiveAuthority(_, _, _, _, _, _, _, types, _, _, _, _, _, _, _, _, _, _)) = types

    let authenticatedProtocols (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, protocols, _, _, _, _, _, _, _, _, _)) =
        protocols

    let importedFunctions (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, imports, _, _, _, _, _, _, _, _)) = imports

    let importedFunctionTemplates (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, imports, _, _, _, _, _, _, _)) =
        imports

    let interfaceMethods (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, methods, _, _, _, _, _, _)) = methods

    let conformanceBindings (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, _, bindings, _, _, _, _, _)) =
        bindings

    let opaqueOwnerRows (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, _, _, rows, _, _, _, _)) = rows

    let opaqueAccessRows (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, _, _, _, rows, _, _, _)) = rows

    let opaqueOwnedTypes (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, _, _, _, _, types, _, _)) = types
    let sealedTypes (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, types, _)) = types
    let sealedOwnedTypes (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, types)) = types

    // Authenticated import canonicalization may merge duplicate application IDs.
    // Rewrite the already-sealed choices with that exact alias map; never recapture
    // choices from the mutable candidate while extending its imported bodies.
    let internal remapConformanceBindings
        canonical
        (HirPrimitiveAuthority(primitives,
                               concurrency,
                               links,
                               exports,
                               presence,
                               hosts,
                               options,
                               types,
                               protocols,
                               imports,
                               templates,
                               methods,
                               bindings,
                               opaqueOwnerRows,
                               opaqueAccessRows,
                               opaqueOwnedTypes,
                               sealedTypes,
                               sealedOwnedTypes))
        =
        let bindings =
            bindings
            |> Map.map (fun _ members ->
                members
                |> List.map (fun binding ->
                    { binding with
                        Slot = canonical binding.Slot
                        Target = canonical binding.Target }))

        HirPrimitiveAuthority(
            primitives,
            concurrency,
            links,
            exports,
            presence,
            hosts,
            options,
            types,
            protocols,
            imports,
            templates,
            methods,
            bindings,
            opaqueOwnerRows,
            opaqueAccessRows,
            opaqueOwnedTypes,
            sealedTypes,
            sealedOwnedTypes
        )

type HirProgram =
    { Context: SemanticContext
      // Only known source owners are represented; missing metadata refuses retained replay.
      SourceCoordinates: BodyReuse.SourceCoordinates
      ModuleName: string
      // The package segment of source stable keys (BoundModule.IdentityPackage); native symbols
      // hash it as the package key.
      IdentityPackage: string
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      MainFunctionId: FunctionId option
      EntryFailureReports: Map<FunctionId, EntryFailureReport>
      CExports: (FunctionId * string) list
      Types: HirTypeDefinition list
      StableTypeKeys: Map<TypeId, string>
      // Interface keys (FunctionKeys.programInterfaceKeys): type keys over associated constants
      // read them when MIR keys generic instances.
      StableInterfaceKeys: Map<InterfaceId, string>
      // Complete source/generated/slot/import declaration keys, owned by FunctionKeys.
      StableFunctionKeys: Map<FunctionId, FunctionKey>
      // The declaring module of each named type: a source type's module record (MD1), an imported
      // type's `<package>/<module>` from the key its import resolved. Names are unique per module.
      TypeModules: Map<TypeId, string>
      TypeTemplates: HirTypeTemplate list
      TypeApplications: HirTypeApplication list
      TypeConstructors: SemanticTypeConstructor list
      TypeAliases: SemanticTypeAlias list
      ConstantArguments: SemanticConstantArgument list
      FixedArrays: HirFixedArray list
      FunctionTemplates: HirFunctionTemplate list
      FunctionApplications: HirFunctionApplication list
      ImportedFunctions: HirImportedFunction list
      ImportedFunctionTemplates: HirImportedFunction list
      ImportedFunctionTemplateBodyIds: Set<FunctionId>
      Interfaces: HirInterface list
      Conformances: HirConformance list
      OpaqueInterfaces: HirOpaqueInterface list
      ErasedInterfaces: HirErasedInterface list
      PrimitiveAuthority: HirPrimitiveAuthority
      CanonicalDisjointFunctionId: FunctionId option
      Bodies: HirBody list }

// The declaring-module table of a program's named types (HirProgram.TypeModules).
[<RequireQualifiedAccess>]
module internal HirTypeModules =
    // An imported key `<package>/<module>/<kind>/<name>` names its declaring module; any other key
    // (a structural type) is its own namespace.
    let private ofKey (key: string) =
        match key.Split('/') with
        | [| package; module'; _; _ |] -> $"{package}/{module'}"
        | _ -> key

    let private closureEnvironmentLeaf = "/<closure environment>"

    // A closure environment is named within its closure (decision ID1: keyed
    // `<closure key>/environment`, displayed `closure_<n>_environment`), so its display name is not
    // unique in its module. Its uniqueness is its generated origin, one environment per closure
    // origin, which binding asserts (BND004, a compiler invariant). Its namespace marks it exempt from the per-module
    // name check and carries no semantic ID.
    let private closureEnvironment (bound: BoundModule) typeId =
        (Map.tryFind typeId bound.Modules.Types |> Option.defaultValue "")
        + closureEnvironmentLeaf

    /// Whether a namespace is a module's closure-environment namespace (exempt from HIR011's
    /// per-module name check).
    let isClosureEnvironment (moduleName: string) =
        moduleName.EndsWith(closureEnvironmentLeaf, System.StringComparison.Ordinal)

    /// Source types by their module record (MD1), imported types by the key their import resolved,
    /// closure environments by their closure.
    let ofBound (bound: BoundModule) =
        let modules =
            bound.ImportedKeys.Types
            |> Map.map (fun _ key -> ofKey key)
            |> Map.fold (fun modules typeId module' -> Map.add typeId module' modules) bound.Modules.Types

        bound.Modules.ClosureEnvironments
        |> Map.fold
            (fun modules typeId _ ->
                if Map.containsKey typeId modules then
                    Map.add typeId (closureEnvironment bound typeId) modules
                else
                    modules)
            modules

    /// Adds imported types a completion brought in, by their resolved keys.
    let withImported (keys: ImportedDeclarationKeys) (modules: Map<TypeId, string>) =
        keys.Types
        |> Map.fold
            (fun modules typeId key ->
                if Map.containsKey typeId modules then
                    modules
                else
                    Map.add typeId (ofKey key) modules)
            modules
