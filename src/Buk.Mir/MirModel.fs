// What this file is:
// The single raw MIR schema and its five phase markers.
// What it does:
// Defines types, values, CFG, source proof and finite authority records shared by raw workers.
// Why and how:
// This schema contains no accepted wrapper. MirAdmission owns those opaque values
// after all raw producers and independent verifiers have compiled.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

type MirPhase =
    | SemanticGeneric
    | Instantiated
    | Specialized
    | Primitive
    | CodegenReady

type SemanticGenericState = class end
type InstantiatedState = class end
type SpecializedState = class end
type PrimitiveState = class end
type CodegenReadyState = class end
type BlockId = private BlockId of int

[<RequireQualifiedAccess>]
module BlockId =
    let create value = BlockId value
    let value (BlockId value) = value

type MirUnaryOperator =
    | MirNegate
    | MirNot
    | MirBitNot
    | MirIntegerConvert of IntegerConversionMode
    | MirNullPointer
    | MirPointerNullable
    | MirPointerIsNotNull
    | MirViewRead
    | MirPointerRead
    | MirPointerTake
    | MirOwnedArrayAsPointer
    | MirPointerReinterpret
    | MirViewFromRaw of UnsafeReconstructionEvidence
    | MirMutViewFromRaw of UnsafeReconstructionEvidence
    | MirAssumeNonNull
    | MirOutTake
    | MirAssumeInit
    | MirUninitCreate
    | MirStringByteCount
    | MirStringAsBytes
    | MirBoxGet
    | MirBoxGetMut
    | MirSharedGet
    | MirSharedRetain
    | MirSharedDowngrade
    | MirSharedRelease
    | MirWeakUpgrade
    | MirWeakRelease
    | MirCallableDischarge
    | MirSpanCount
    | MirMutableSpanCount
    | MirMutableSpanAsSpan
    | MirSpanAsPointer
    | MirMutableSpanAsPointer
    | MirSpanUtf8View
    | MirSpanIter
    | MirMutableSpanIter
    | MirMutableSpanMut
    | MirSpanNext
    | MirMutableSpanNext
    | MirFixedArrayCount
    | MirFixedArrayAsSpan
    | MirFixedArrayAsMutableSpan
    | MirListCount
    | MirListCapacity
    | MirListIsEmpty
    | MirListAsSpan
    | MirListAsMutableSpan
    | MirListIntoIter
    | MirListNext
    | MirListDischargeRemaining
    | MirOwnedArrayFromList
    | MirSmallListCreate
    | MirSmallListDischargeRemaining
    | MirSmallListCount
    | MirSmallListCapacity
    | MirSmallListClear
    | MirSmallListIntoIter
    | MirSmallListAsSpan
    | MirSmallListAsMutableSpan
    | MirRetainedCallbackFinish of FunctionId
    | MirProcessArgumentCount of FunctionId
    | MirProcessArgument of FunctionId
    | MirRangeIsEmpty
    | MirRangeTryLength
    | MirRangeIter
    | MirRangeIterNext
    | MirRangeIterRev

type MirBinaryOperator =
    | MirAdd
    | MirSubtract
    | MirMultiply
    | MirDivide
    | MirRemainder
    | MirBitAnd
    | MirBitOr
    | MirBitXor
    | MirShiftLeft
    | MirShiftRight
    | MirEqual
    | MirNotEqual
    | MirLess
    | MirLessEqual
    | MirGreater
    | MirGreaterEqual
    | MirAnd
    | MirPointerWrite
    | MirPointerOffset
    | MirStringGetByteChecked
    | MirSpanPrefix
    | MirSpanSuffix
    | MirMutableSpanSplitAt
    | MirMutableSpanGetDisjointMut
    | MirSpanFromRaw of UnsafeReconstructionEvidence
    | MirMutableSpanFromRaw of UnsafeReconstructionEvidence
    | MirSpanGetChecked
    | MirMutableSpanGetChecked
    | MirMutableSpanGetMutChecked
    | MirFixedArrayGetChecked
    | MirFixedArrayGetMutChecked
    | MirFixedArrayIndex
    | MirFixedArrayIntoIter
    | MirListGetChecked
    | MirListAddReserved
    | MirSmallListRemove
    | MirSmallListDrain
    | MirRetainedCallbackStart of FunctionId
    | MirScopeSpawn of FunctionId
    | MirStructuredChildStart of FunctionId
    | MirRangeContains
    | MirRangeIterStepBy
    | MirSpanSlice
    | MirMutableSpanSlice

type MirClosureCleanupAction =
    | MirClosureDeferredThunk of FunctionId * (FieldId * PassingMode * TypeId) list
    | MirClosureStaticCleanup of FieldId * TypeId * FunctionId
    | MirClosureIntrinsicCleanup of FieldId * TypeId * MirUnaryOperator
    | MirClosureCallableCleanup of FieldId * TypeId

type MirCleanupOrigin =
    | MirRegisteredCleanup of CleanupId
    | MirCanonicalLocalCleanup of LocalId * TypeId
    | MirCanonicalFieldCleanup of FieldId * TypeId
    | MirCanonicalPlaceCleanup of MirRollbackPlace

and MirRollbackPlace =
    { Root: LocalId
      FieldPath: (TypeId * FieldId) list
      Type: TypeId }

type MirClosureCleanupPlan =
    { Origins: (MirCleanupOrigin * MirClosureCleanupAction) list
      Actions: MirClosureCleanupAction list
      Reclaims: (FieldId * TypeId) list }

type MirValueKind =
    | MirConstantParameter of TypeId
    | MirScalarConstantRecipe of ScalarConstantTerm
    | MirInt32Constant of int32
    | MirInt64Constant of int64
    | MirUnsignedConstant of uint64
    | MirStringConstant of byte array
    | MirBooleanConstant of bool
    | MirUnitConstant
    | MirLoadLocal of LocalId
    | MirFunctionAddress of FunctionId
    | MirInterfaceMethodAddress of TypeId * InterfaceId * FunctionId * TypeId list
    | MirTransfer of bool * CleanupId option * MirValue
    | MirPass of int * PassingMode * bool * CleanupId option * MirValue
    | MirCall of FunctionId * MirValue list
    | MirCallableCall of MirValue * MirValue list
    | MirClosedThunk of FunctionId * (FieldId * MirValue) list * TypeId * TypeId option * MirClosureCleanupPlan
    | MirInterfaceCall of TypeId * InterfaceId * FunctionId * MirValue list * TypeId list
    | MirOpaquePack of TypeId * MirValue
    | MirErasedPack of TypeId * InterfaceId * MirValue
    | MirUnary of MirUnaryOperator * MirValue
    | MirBinary of MirValue * MirBinaryOperator * MirValue
    | MirAtomicOperation of AtomicOperation * AtomicSemanticPlan * MirValue list
    | MirIntegerNamed of IntegerNamedOperation * MirValue list
    | MirStructuredCallbackScope of FunctionId * MirValue list
    | MirProduct of TypeId * (FieldId * MirValue) list
    | MirFixedArrayValue of MirValue list
    | MirFixedArrayRepeat of MirValue * ConstantExtent
    | MirField of MirValue * FieldId
    | MirSumCase of TypeId * CaseId * MirValue list
    | MirCaseTest of MirValue * CaseId
    | MirCasePayload of MirValue * CaseId * FieldId * bool
    | MirInvokeSuccess of BlockId
    | MirInvokeFailure of BlockId
    | MirAwait of MirValue
    | MirScratchAllocator of LocalId * ConstantExtent

and MirValue = { Kind: MirValueKind; Type: TypeId }

// MIR's operator adapter onto the canonical PrimitiveEffect table (BA4); OwnershipAgreementTests
// checks that it agrees with BoundOperation and HirOperation on every operator.
[<RequireQualifiedAccess>]
module MirOperation =
    let unaryEffect =
        function
        | MirNegate -> PrimitiveEffect.CheckedArithmetic
        | MirNot
        | MirBitNot
        | MirIntegerConvert _
        | MirNullPointer
        | MirPointerNullable
        | MirPointerIsNotNull
        | MirViewRead
        | MirPointerRead
        | MirPointerTake
        | MirOwnedArrayAsPointer
        | MirPointerReinterpret
        | MirViewFromRaw _
        | MirMutViewFromRaw _
        | MirAssumeNonNull
        | MirOutTake
        | MirAssumeInit
        | MirUninitCreate
        | MirStringByteCount
        | MirStringAsBytes
        | MirBoxGet
        | MirBoxGetMut
        | MirSharedGet
        | MirSharedRelease
        | MirWeakRelease
        | MirCallableDischarge
        | MirSpanCount
        | MirMutableSpanCount
        | MirMutableSpanAsSpan
        | MirSpanAsPointer
        | MirMutableSpanAsPointer
        | MirSpanUtf8View
        | MirSpanIter
        | MirMutableSpanIter
        | MirMutableSpanMut
        | MirSpanNext
        | MirMutableSpanNext
        | MirFixedArrayCount
        | MirFixedArrayAsSpan
        | MirFixedArrayAsMutableSpan
        | MirListCount
        | MirListCapacity
        | MirListIsEmpty
        | MirListAsSpan
        | MirListAsMutableSpan
        | MirListIntoIter
        | MirListNext
        | MirListDischargeRemaining
        | MirOwnedArrayFromList
        | MirSmallListCreate
        | MirSmallListDischargeRemaining
        | MirSmallListCount
        | MirSmallListCapacity
        | MirSmallListClear
        | MirSmallListIntoIter
        | MirSmallListAsSpan
        | MirSmallListAsMutableSpan
        | MirRetainedCallbackFinish _
        | MirProcessArgumentCount _
        | MirRangeIsEmpty
        | MirRangeTryLength
        | MirRangeIter
        | MirRangeIterNext
        | MirRangeIterRev -> PrimitiveEffect.Total
        | MirSharedRetain
        | MirSharedDowngrade
        | MirWeakUpgrade -> PrimitiveEffect.ClaimCount
        | MirProcessArgument _ -> PrimitiveEffect.ProcessArgument

    let binaryEffect =
        function
        | MirAdd
        | MirSubtract
        | MirMultiply
        | MirDivide
        | MirRemainder
        | MirShiftLeft
        | MirShiftRight -> PrimitiveEffect.CheckedArithmetic
        | MirBitAnd
        | MirBitOr
        | MirBitXor
        | MirEqual
        | MirNotEqual
        | MirLess
        | MirLessEqual
        | MirGreater
        | MirGreaterEqual
        | MirAnd
        | MirPointerWrite
        | MirPointerOffset
        | MirStringGetByteChecked
        | MirSpanFromRaw _
        | MirMutableSpanFromRaw _
        | MirSpanGetChecked
        | MirMutableSpanGetChecked
        | MirMutableSpanGetMutChecked
        | MirFixedArrayGetChecked
        | MirFixedArrayGetMutChecked
        | MirFixedArrayIntoIter
        | MirListGetChecked
        | MirSmallListRemove
        | MirSmallListDrain
        | MirRetainedCallbackStart _
        | MirScopeSpawn _
        | MirStructuredChildStart _
        | MirRangeContains -> PrimitiveEffect.Total
        | MirSpanPrefix
        | MirSpanSuffix
        | MirMutableSpanSplitAt
        | MirMutableSpanGetDisjointMut
        | MirFixedArrayIndex
        | MirSpanSlice
        | MirMutableSpanSlice -> PrimitiveEffect.CheckedIndex
        | MirListAddReserved -> PrimitiveEffect.CheckedCapacity
        | MirRangeIterStepBy -> PrimitiveEffect.CheckedStep

    /// Whether a unary operator changes its receiver (the operand): it mutates it or
    /// creates an exclusive borrow of it. Exhaustive (BA3), the same classification as the
    /// binder's (BoundOperation.unaryChangesReceiver); access inference (P5) reads it.
    let unaryChangesReceiver =
        function
        | MirFixedArrayAsMutableSpan
        | MirListAsMutableSpan
        | MirSmallListAsMutableSpan
        | MirBoxGetMut
        | MirMutableSpanMut
        | MirSpanNext
        | MirMutableSpanNext
        | MirListNext
        | MirRangeIterNext
        | MirSmallListClear
        | MirMutableSpanAsPointer
        | MirOwnedArrayAsPointer
        | MirMutViewFromRaw _ -> true
        | MirNegate
        | MirNot
        | MirBitNot
        | MirIntegerConvert _
        | MirNullPointer
        | MirPointerNullable
        | MirPointerIsNotNull
        | MirViewRead
        | MirPointerRead
        | MirPointerTake
        | MirPointerReinterpret
        | MirViewFromRaw _
        | MirAssumeNonNull
        | MirOutTake
        | MirAssumeInit
        | MirUninitCreate
        | MirStringByteCount
        | MirStringAsBytes
        | MirBoxGet
        | MirSharedGet
        | MirSharedRetain
        | MirSharedDowngrade
        | MirSharedRelease
        | MirWeakUpgrade
        | MirWeakRelease
        | MirCallableDischarge
        | MirSpanCount
        | MirMutableSpanCount
        | MirMutableSpanAsSpan
        | MirSpanAsPointer
        | MirSpanUtf8View
        | MirSpanIter
        | MirMutableSpanIter
        | MirFixedArrayCount
        | MirFixedArrayAsSpan
        | MirListCount
        | MirListCapacity
        | MirListIsEmpty
        | MirListAsSpan
        | MirListIntoIter
        | MirListDischargeRemaining
        | MirOwnedArrayFromList
        | MirSmallListCreate
        | MirSmallListDischargeRemaining
        | MirSmallListCount
        | MirSmallListCapacity
        | MirSmallListIntoIter
        | MirSmallListAsSpan
        | MirRetainedCallbackFinish _
        | MirProcessArgumentCount _
        | MirProcessArgument _
        | MirRangeIsEmpty
        | MirRangeTryLength
        | MirRangeIter
        | MirRangeIterRev -> false

    /// How a binary operator changes its receiver (the left operand): it mutates it or
    /// creates an exclusive borrow of it, or, for a span narrowing, only when the result
    /// is a mutable span. Exhaustive (BA3), the binder's classification
    /// (BoundOperation.binaryReceiverChange).
    let binaryReceiverChange =
        function
        | MirFixedArrayGetMutChecked
        | MirMutableSpanGetMutChecked
        | MirMutableSpanGetDisjointMut
        | MirMutableSpanSplitAt
        | MirMutableSpanSlice
        | MirMutableSpanFromRaw _
        | MirSmallListRemove
        | MirSmallListDrain
        | MirListAddReserved
        | MirScopeSpawn _
        | MirStructuredChildStart _ -> ReceiverChange.Changed
        | MirSpanPrefix
        | MirSpanSuffix
        | MirSpanSlice -> ReceiverChange.ChangedWhenExclusive
        | MirAnd
        | MirBitAnd
        | MirBitOr
        | MirBitXor
        | MirEqual
        | MirNotEqual
        | MirLess
        | MirLessEqual
        | MirGreater
        | MirGreaterEqual
        | MirPointerWrite
        | MirPointerOffset
        | MirStringGetByteChecked
        | MirSpanFromRaw _
        | MirSpanGetChecked
        | MirMutableSpanGetChecked
        | MirFixedArrayGetChecked
        | MirFixedArrayIntoIter
        | MirListGetChecked
        | MirRetainedCallbackStart _
        | MirRangeContains
        | MirAdd
        | MirSubtract
        | MirMultiply
        | MirDivide
        | MirRemainder
        | MirShiftLeft
        | MirShiftRight
        | MirFixedArrayIndex
        | MirRangeIterStepBy -> ReceiverChange.Unchanged

    /// The primitive effect of a value's own operation, or None for a form that is not a
    /// primitive operation (calls and callable calls have their own contracts).
    let valueEffect (kind: MirValueKind) =
        match kind with
        | MirUnary(operation, _) -> Some(unaryEffect operation)
        | MirBinary(_, operation, _) -> Some(binaryEffect operation)
        | MirScratchAllocator _ -> Some PrimitiveEffect.ScratchExhaustion
        | _ -> None

[<RequireQualifiedAccess>]
module internal MirValue =
    // The canonical child traversal: a value's immediate nested values, exhaustive over
    // MirValueKind (BA3). Producers that must see every nested value walk through it.
    let children (value: MirValue) =
        match value.Kind with
        | MirTransfer(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirUnary(_, nested)
        | MirFixedArrayRepeat(nested, _)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _, _)
        | MirAwait nested -> [ nested ]
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values, _)
        | MirAtomicOperation(_, _, values)
        | MirIntegerNamed(_, values)
        | MirStructuredCallbackScope(_, values)
        | MirFixedArrayValue values
        | MirSumCase(_, _, values) -> values
        | MirCallableCall(callable, values) -> callable :: values
        | MirClosedThunk(_, captures, _, _, _)
        | MirProduct(_, captures) -> captures |> List.map snd
        | MirBinary(left, _, right) -> [ left; right ]
        // Leaves, listed so that a new value form must state its children (BA3).
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> []

    /// A value with static storage: a string constant or a code address. It needs
    /// no caller-owned place to back a borrow of it.
    let isStaticConstant (value: MirValue) =
        match value.Kind with
        | MirStringConstant _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _ -> true
        | _ -> false

    // Type IDs carried by a value besides nested values and value.Type. Instantiated
    // liveness must keep Discharge address subject/payload or MIR078 drops them.
    let typeOperands (value: MirValue) =
        match value.Kind with
        | MirInterfaceMethodAddress(subject, _, _, arguments) -> subject :: arguments
        | MirInterfaceCall(subject, _, _, _, interfaceArguments) -> subject :: interfaceArguments
        | MirOpaquePack(implementer, _)
        | MirErasedPack(implementer, _, _) -> [ implementer ]
        | MirSumCase(owner, _, _)
        | MirProduct(owner, _) -> [ owner ]
        | _ -> []

type MirCleanupAction =
    | MirDeferredThunk of FunctionId * (LocalId * PassingMode * TypeId * CleanupId option) list
    | MirStaticCleanup of LocalId * TypeId * FunctionId
    | MirIntrinsicCleanup of LocalId * TypeId * MirUnaryOperator
    | MirCallableCleanup of LocalId * TypeId
    | MirStaticPlaceCleanup of MirRollbackPlace * FunctionId
    | MirIntrinsicPlaceCleanup of MirRollbackPlace * MirUnaryOperator
    | MirCallablePlaceCleanup of MirRollbackPlace

type MirCancellationSnapshotKind =
    | AwaitCancellation
    | InvokeCancellation

type MirCancellationPlan =
    { Origins: (MirCleanupOrigin * MirCleanupAction) list
      Actions: MirCleanupAction list
      ReclaimOrigins: MirRollbackPlace list
      Reclaims: MirRollbackPlace list }

type internal MirCleanupAuthorityEntry =
    { Closures: MirClosureCleanupPlan list
      Cancellations: (int * MirCancellationPlan * MirCancellationPlan option) list }

type MirInstruction =
    | MirDeclareLocal of LocalId * bool * TypeId
    | MirStoreLocal of LocalId * MirValue
    | MirSnapshotLocal of LocalId * MirValue
    | MirStoreField of LocalId * (TypeId * FieldId) list * MirValue
    | MirEvaluate of MirValue
    | MirRegisterCleanup of CleanupId * MirCleanupAction
    | MirRunCleanups of CleanupId list
    | MirRetireLocal of LocalId * TypeId
    /// The local's scope ends: its storage is dead until a later declaration of it,
    /// so no borrow of it may stay live past this point. It emits no code.
    | MirStorageDead of LocalId
    | MirStorageReclaim of MirRollbackPlace
    | MirCancellationSnapshot of
        MirCancellationSnapshotKind *
        (MirCleanupOrigin * MirCleanupAction) list *
        MirCleanupAction list *
        MirRollbackPlace list *
        MirRollbackPlace list
    | MirSuspendPoint of
        int *
        BlockId option *
        LocalId list *
        LocalId list *
        MirCancellationPlan *
        MirCancellationPlan option

/// Commits one logical element after each successful initializer return/store.
/// Panic discharges exactly the committed prefix in reverse, reclaims backing,
/// then enters the ordinary cleanup continuation. Zero-size elements still count.
type MirInitializationPlan =
    { Initializer: FunctionId
      Panic: BlockId option }

module MirInitializationPlan =
    let panic plan = plan |> Option.bind _.Panic

    let successors success failure plan =
        [ success; failure ] @ (panic plan |> Option.toList)

type MirTerminator =
    | MirReturn of MirValue
    | MirFail of MirValue
    | MirInvoke of FunctionId * MirValue list * BlockId * BlockId
    | MirInvokeNoPanic of FunctionId * MirValue list * BlockId
    | MirInvokePanic of FunctionId * MirValue list * BlockId * BlockId
    | MirInvokeFailurePanic of FunctionId * MirValue list * BlockId * BlockId * BlockId
    | MirCallableInvoke of MirValue * MirValue list * BlockId * BlockId option * BlockId option
    | MirInterfaceInvokeNoPanic of TypeId * InterfaceId * FunctionId * MirValue list * BlockId * TypeId list
    | MirInterfaceInvoke of TypeId * InterfaceId * FunctionId * MirValue list * BlockId * BlockId * TypeId list
    | MirInterfaceInvokePanic of TypeId * InterfaceId * FunctionId * MirValue list * BlockId * BlockId * TypeId list
    | MirInterfaceInvokeFailurePanic of
        TypeId *
        InterfaceId *
        FunctionId *
        MirValue list *
        BlockId *
        BlockId *
        BlockId *
        TypeId list
    | MirBoxCreate of TypeId * TypeId * MirValue list * BlockId * BlockId * MirInitializationPlan option
    | MirSystemBoxAllocate of TypeId * TypeId * MirValue list * BlockId * BlockId * MirInitializationPlan option
    | MirListReserve of MirValue * MirValue * BlockId * BlockId
    | MirSystemListReserve of MirValue * MirValue * BlockId * BlockId
    | MirSmallListAdd of MirValue * MirValue * BlockId * BlockId
    | MirSmallListSet of MirValue * MirValue * MirValue * BlockId * BlockId
    | MirCheckedBinary of MirValue * MirBinaryOperator * MirValue * TypeId * BlockId * BlockId
    // Typed checked operations use the same invoke-value transport as calls;
    // the failure type is explicit so every consumer allocates and verifies the
    // correct result slot instead of treating a typed error as a panic payload.
    | MirCheckedBinaryFailure of
        MirValue *
        MirBinaryOperator *
        MirValue *
        TypeId *
        TypeId *
        CaseId *
        CaseId *
        BlockId *
        BlockId *
        MirValue option *
        MirValue option
    | MirCheckedRefCount of MirUnaryOperator * MirValue * TypeId * BlockId * BlockId
    | MirTryResult of MirValue * CaseId * BlockId * CaseId * BlockId
    | MirPanic
    | MirTrap
    | MirGoto of BlockId
    | MirBranch of MirValue * BlockId * BlockId
    | MirUnreachable

[<RequireQualifiedAccess>]
type MirInstructionStore =
    | WholeLocal of LocalId * MirValue
    | SnapshotLocal of LocalId * MirValue
    | Field of LocalId * (TypeId * FieldId) list * MirValue

[<RequireQualifiedAccess>]
module MirInstruction =
    // The canonical value traversal of an instruction, exhaustive over MirInstruction (BA3):
    // the values it evaluates, in evaluation order.
    let values =
        function
        | MirSnapshotLocal(_, value)
        | MirStoreLocal(_, value)
        | MirStoreField(_, _, value)
        | MirEvaluate value -> [ value ]
        // Declarations, cleanup registration and runs, retirement, storage ends and reclaims,
        // cancellation snapshots and suspension points name locals and plans, not values.
        | MirDeclareLocal _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> []

    // The total instruction selectors (BA3): each names every instruction form once, so a new
    // form must say whether it declares, defines or writes a local, ends storage or suspends.
    // Producers select through them instead of repeating `| _ -> None` over MirInstruction.

    /// A classified store instruction, including whether its value is a snapshot.
    let store =
        function
        | MirStoreLocal(local, value) -> Some(MirInstructionStore.WholeLocal(local, value))
        | MirSnapshotLocal(local, value) -> Some(MirInstructionStore.SnapshotLocal(local, value))
        | MirStoreField(local, path, value) -> Some(MirInstructionStore.Field(local, path, value))
        | MirDeclareLocal _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> None

    /// A whole-local definition: the local and the value stored or snapshotted into it.
    let wholeDefinition =
        fun instruction ->
            match store instruction with
            | Some(MirInstructionStore.WholeLocal(local, value))
            | Some(MirInstructionStore.SnapshotLocal(local, value)) -> Some(local, value)
            | Some(MirInstructionStore.Field _)
            | None -> None

    /// A field store: the local, its field path and the stored value.
    let fieldStore =
        fun instruction ->
            match store instruction with
            | Some(MirInstructionStore.Field(local, path, value)) -> Some(local, path, value)
            | Some(MirInstructionStore.WholeLocal _)
            | Some(MirInstructionStore.SnapshotLocal _)
            | None -> None

    /// The local an instruction writes by a store (whole or field), if any.
    let writtenLocal instruction =
        match wholeDefinition instruction, fieldStore instruction with
        | Some(local, _), _
        | None, Some(local, _, _) -> Some local
        | None, None -> None

    /// A local declaration: the local, whether it is mutable, and its type.
    let declaration =
        function
        | MirDeclareLocal(local, mutable', typeId) -> Some(local, mutable', typeId)
        // Only a declaration introduces a local.
        | MirStoreLocal _
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> None

    /// The local whose storage the instruction ends.
    let storageEnd =
        function
        | MirStorageDead local -> Some local
        // Retirement ends ownership, a reclaim frees backing, not the local's scope; the
        // others end no storage.
        | MirRetireLocal _
        | MirStorageReclaim _
        | MirDeclareLocal _
        | MirStoreLocal _
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> None

    /// A suspension point's live and pending-live locals.
    let suspension =
        function
        | MirSuspendPoint(_, _, liveLocals, pendingLiveLocals, _, _) -> Some(liveLocals, pendingLiveLocals)
        // Only a suspension point suspends; a cancellation snapshot records plans for one.
        | MirCancellationSnapshot _
        | MirDeclareLocal _
        | MirStoreLocal _
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirStorageReclaim _ -> None

[<RequireQualifiedAccess>]
module MirTerminator =
    // The canonical value traversal of a terminator, exhaustive over MirTerminator (BA3): the
    // values it evaluates (operands, call arguments, a callable before its arguments).
    let values =
        function
        | MirReturn value
        | MirFail value
        | MirBranch(value, _, _)
        | MirTryResult(value, _, _, _, _) -> [ value ]
        | MirInvoke(_, values, _, _)
        | MirInvokeNoPanic(_, values, _)
        | MirInvokePanic(_, values, _, _)
        | MirInvokeFailurePanic(_, values, _, _, _)
        | MirInterfaceInvoke(_, _, _, values, _, _, _)
        | MirInterfaceInvokeNoPanic(_, _, _, values, _, _)
        | MirInterfaceInvokePanic(_, _, _, values, _, _, _)
        | MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _)
        | MirBoxCreate(_, _, values, _, _, _)
        | MirSystemBoxAllocate(_, _, values, _, _, _) -> values
        | MirCallableInvoke(callable, values, _, _, _) -> callable :: values
        | MirListReserve(receiver, additional, _, _)
        | MirSystemListReserve(receiver, additional, _, _)
        | MirSmallListAdd(receiver, additional, _, _) -> [ receiver; additional ]
        | MirSmallListSet(receiver, index, value, _, _) -> [ receiver; index; value ]
        | MirCheckedBinary(left, _, right, _, _, _) -> [ left; right ]
        | MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct) ->
            [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
        | MirCheckedRefCount(_, operand, _, _, _) -> [ operand ]
        // Control transfers without operands.
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> []

    // The canonical control-flow successors of a terminator, exhaustive over MirTerminator (BA3).
    let successors =
        function
        | MirInvoke(_, _, success, failure)
        | MirInterfaceInvoke(_, _, _, _, success, failure, _)
        | MirListReserve(_, _, success, failure)
        | MirSystemListReserve(_, _, success, failure)
        | MirSmallListAdd(_, _, success, failure)
        | MirSmallListSet(_, _, _, success, failure)
        | MirCheckedBinary(_, _, _, _, success, failure)
        | MirCheckedBinaryFailure(_, _, _, _, _, _, _, success, failure, _, _)
        | MirCheckedRefCount(_, _, _, success, failure)
        | MirTryResult(_, _, success, _, failure)
        | MirBranch(_, success, failure) -> [ success; failure ]
        | MirBoxCreate(_, _, _, success, failure, initialization)
        | MirSystemBoxAllocate(_, _, _, success, failure, initialization) ->
            MirInitializationPlan.successors success failure initialization
        | MirInvokeNoPanic(_, _, success)
        | MirInterfaceInvokeNoPanic(_, _, _, _, success, _)
        | MirGoto success -> [ success ]
        | MirInvokePanic(_, _, success, panic)
        | MirInterfaceInvokePanic(_, _, _, _, success, panic, _) -> [ success; panic ]
        | MirInvokeFailurePanic(_, _, success, failure, panic)
        | MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, _) -> [ success; failure; panic ]
        | MirCallableInvoke(_, _, success, failure, panic) ->
            success :: (failure |> Option.toList) @ (panic |> Option.toList)
        // Function exits and unreachable ends.
        | MirReturn _
        | MirFail _
        | MirPanic
        | MirTrap
        | MirUnreachable -> []

    /// The values of a block's terminator; a block without one evaluates none.
    let blockValues (terminator: MirTerminator option) =
        terminator |> Option.map values |> Option.defaultValue []

    /// The successors of a block's terminator; a block without one has none.
    let blockSuccessors (terminator: MirTerminator option) =
        terminator |> Option.map successors |> Option.defaultValue []

type MirBlock =
    { Id: BlockId
      Instructions: MirInstruction list
      Terminator: MirTerminator option }

type MirParameter =
    { LocalId: LocalId
      Role: ParameterRole
      Mode: PassingMode
      Type: TypeId }

type MirAwaitPoint =
    { Point: int
      BlockId: BlockId
      InstructionIndex: int
      InvokeBlockId: BlockId option
      LiveLocals: LocalId list
      PendingLiveLocals: LocalId list
      FrameClosureStores: (BlockId * int) list
      Cancellation: MirCancellationPlan
      InvokeCancellation: MirCancellationPlan option }

type MirFramePlan = { AwaitPoints: MirAwaitPoint list }

type MirFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      UnsafeCallerObligation: bool
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      CompilerPrimitive: CompilerPrimitive option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeHostRoles: RuntimeHostSemanticRoles option
      RuntimeLinkRole: RuntimeLinkRole option
      Execution: ExecutionKind
      PublishedExecution: ExecutionKind
      Frame: MirFramePlan option
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      Parameters: MirParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Blocks: MirBlock list }

type MirFieldDefinition =
    { FieldId: FieldId
      Name: string
      Type: TypeId }

type MirTypeKind =
    | MirStruct
    | MirViewStruct
    | MirEnum
    | MirFlagsEnum
    | MirUnion
    | MirTuple of TypeId list
    | MirOpaque of TypeId
    | MirErasedInterface of InterfaceId
    | MirBox of TypeId
    | MirView of TypeId
    | MirMutView of TypeId
    | MirSpan of TypeId
    | MirMutableSpan of TypeId
    | MirList of TypeId
    | MirSmallList of TypeId * TypeId * ConstantExtent
    | MirSmallListIterator of TypeId
    | MirOwnedArray of TypeId
    | MirShared of TypeId
    | MirWeak of TypeId
    | MirAtomic of TypeId
    | MirRawPointer of CPointerKind * TypeId
    | MirCFunctionPointer of CCallingConvention * TypeId list * TypeId
    | MirCallable of CallableContract

type MirCaseDefinition =
    { CaseId: CaseId
      Name: string
      Fields: MirFieldDefinition list
      DiscriminantBits: uint64 option
      FlagsRole: FiniteScalarCaseRole }

type MirTypeDefinition =
    { TypeId: TypeId
      Name: string
      Kind: MirTypeKind
      Representation: CRepresentation option
      Sealed: bool
      InlineOpaque: bool
      ModuleOwned: bool
      MoveOnlyRoot: bool
      MustDropRoot: bool
      NoSendRoot: bool
      NoSuspendRoot: bool
      Fields: MirFieldDefinition list
      Cases: MirCaseDefinition list
      FiniteScalar: FiniteScalarFacts option }

type MirGenericParameter =
    { TypeId: TypeId
      Kind: SemanticGenericKind }

type MirConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

type MirTypeTemplate =
    { Definition: MirTypeDefinition
      Parameters: MirGenericParameter list
      Constraints: MirConstraint list }

type MirTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type MirTypeConstructor =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId option list }

type MirFixedArray =
    { TypeId: TypeId
      ElementTypeId: TypeId
      Length: ConstantExtent }

type MirFunctionTemplate =
    { Function: MirFunction
      Parameters: MirGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list }

type MirFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      Arguments: TypeId list
      GenerativeDomain: TypeId option
      LocalIds: (LocalId * LocalId) list
      Concrete: bool
      // The application's one relation contract (HIR's applicationRelations): the call
      // sites' passing, the materialized function's ABI and its callers' loans read it.
      Relations: RelationDescriptor }

type MirInterfaceMethod =
    { FunctionId: FunctionId
      HasReceiver: bool
      Parameters: MirGenericParameter list
      Constraints: MirConstraint list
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
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      RelationApplications: AssociatedRelationApplication list
      HasDefault: bool
      DefaultImplementation: FunctionId option }

type MirInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      FailureConversion: bool
      Parameters: MirGenericParameter list
      Constraints: MirConstraint list
      AssociatedTypes: (TypeId * TypeId option) list
      AssociatedConstructors: (MirGenericParameter * TypeId option) list
      AssociatedConsts: (string * TypeId * MirValue option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: MirInterfaceMethod list }

type MirConformance =
    { ConformanceId: ConformanceId
      ParentConformanceId: ConformanceId option
      Parameters: MirGenericParameter list
      Constraints: MirConstraint list
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: TypeId list
      AssociatedConsts: MirValue list
      AssociatedRelations: (string * AssociatedRelationValue) list
      MethodBindings: ConformanceMemberBinding<FunctionId> list }

type MirSpecializationSelection =
    { SubjectTypeId: TypeId
      InterfaceId: InterfaceId
      SlotFunctionId: FunctionId
      ConformanceId: ConformanceId
      ParentConformanceId: ConformanceId option
      BoundFunctionId: FunctionId }

type MirOpaqueInterface =
    { TypeId: TypeId
      FunctionId: FunctionId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      ImplementerTypeId: TypeId }

type MirErasedInterface =
    { TypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list }

type MirOpaqueAccess =
    { Construction: Set<TypeId>
      Fields: Set<TypeId * FieldId>
      Operations: Set<TypeId * FieldId * OpaqueReceiverMode * BoundaryAccessKind> }

type MirImportedFunction =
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
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      MayPanic: bool
      MayTrap: bool
      Execution: ExecutionKind
      AsyncAbiDigest: string option
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      OpaqueAccess: MirOpaqueAccess option }

type MirSourcePoint =
    { FunctionId: FunctionId
      BlockId: BlockId
      Index: int
      Origin: TextRange }

type MirFunctionOrigin =
    { FunctionId: FunctionId
      Origin: TextRange }

type MirLocalOrigin =
    { FunctionId: FunctionId
      LocalId: LocalId
      Origin: TextRange }

type BorrowConflict =
    { FunctionId: FunctionId
      Error: RelationError
      Source: Place
      SourceParameterIndex: int option
      Backings: (Place * int option) list
      Item: Place
      LoanKind: LoanKind
      IssuedAt: PointId
      IssuedLocation: BlockId * int
      WitnessUse: PointId option
      WitnessUseLocation: (BlockId * int) option
      ConflictAt: PointId
      ConflictLocation: BlockId * int }

type BorrowConflictOrigins =
    { FunctionOrigin: TextRange option
      SourceOrigin: TextRange option
      BackingOrigins: TextRange option list
      ItemOrigin: TextRange option
      IssuedOrigin: TextRange option
      WitnessUseOrigin: TextRange option
      ConflictOrigin: TextRange option }

type SuspensionConflict =
    { FunctionId: FunctionId
      Place: Place
      Location: BlockId * int
      Requirement: SuspensionRequirement }

/// A borrow conflict with the source ranges of its borrow, use, places and activation.
type SourcedBorrowConflict =
    { Borrow: BorrowConflict
      BorrowOrigins: BorrowConflictOrigins }

/// A value that cannot stay live across a suspension, with the source ranges of the value's
/// declaration, the suspension and the enclosing function.
type SourcedSuspensionConflict =
    { Suspension: SuspensionConflict
      ValueOrigin: TextRange option
      SuspensionOrigin: TextRange option
      EnclosingFunctionOrigin: TextRange option }

/// A user-caused MIR rule that its producer reports without a borrow or suspension witness
/// pair. compiler/diagnostics.md lists each family and its user diagnostic.
type MirSourceRule =
    /// The relation solver found a conflicting loan, access or invalidated backing but no
    /// witness pair for it.
    | UnwitnessedBorrowConflict
    /// A value crosses a thread or task boundary without proof of the required crossing fact.
    | UnprovenCrossingRequirement
    /// A borrowed value escapes into storage, a result or a failure without an authenticated
    /// relation to what it borrows from.
    | BorrowedResultEscape
    /// A borrowed call result would outlive an argument that has no caller-owned place.
    | BorrowedTemporaryResult
    /// An owner taken by a fallible call is still live on the failure edge.
    | FallibleTakeOwnerEscape
    /// A call invalidates a parameter of the enclosing function, whose contract does not
    /// declare that invalidation. Body-bearing contracts are inferred (language/borrowing.md),
    /// but invalidation events are not inferred yet, so this is an unsupported shape the
    /// user can pin rather than a broken language rule.
    | UninferredBoundaryEvent
    /// Conflicting call authority (SEM125): two facts of one call's arguments over
    /// overlapping places conflict under the one argument rule (ArgumentAuthority).
    | ArgumentBorrowConflict
    /// A use that needs write authority (a Look pass or capture, an exclusive split,
    /// subslice, GetMutChecked or iteration, a store through a MutView) of a write token
    /// the function reached through shared access: a shared downgrade, which cannot
    /// regain write authority (OD2b, BorrowTokenReach).
    | SharedTokenWrite of SharedTokenSource
    /// A return of a body whose stated result relation does not cover what it returns
    /// (P6 of decision BA6, formerly HIR's pinned-relation check).
    | ReturnOutsideStatedRelation
    /// A conformance member, or an interface's default body, whose relation or access
    /// contract does not refine its interface method's (P6 of decision BA6, formerly HIR's
    /// check).
    | ConformanceRelationNotRefined
    /// A function or closure coerced to a callable type whose relations or accesses its
    /// contract does not refine (P6 of decision BA6, formerly HIR's check).
    | CallableRelationNotRefined
    /// An access of a body outside its stated access summary (P6 of decision BA6,
    /// formerly the binder's check).
    | AccessOutsideStatedSummary

/// One user-caused rule violation: the function, and the MIR point when the producer knows it.
type MirRuleViolation =
    { Rule: MirSourceRule
      FunctionId: FunctionId
      Location: (BlockId * int) option
      SourceLocal: LocalId option }

/// A rule violation with the source range of its point and of the enclosing function.
type SourcedRuleViolation =
    { Violation: MirRuleViolation
      PointOrigin: TextRange option
      SourceOrigin: TextRange option
      EnclosingFunctionOrigin: TextRange option }

/// A rejection the source program causes, with the producer's witnesses in MIR terms.
/// `VerifierProblem` keeps the verifier's text for dumps.
type MirSourceViolation =
    { VerifierProblem: string
      Borrows: BorrowConflict list
      Suspensions: SuspensionConflict list
      Rules: MirRuleViolation list }

/// A source violation whose witnesses are located against the SemanticGeneric source map,
/// which alone keeps every application's template and local mapping.
type LocatedSourceViolation =
    { LocatedBorrows: SourcedBorrowConflict list
      LocatedSuspensions: SourcedSuspensionConflict list
      LocatedRules: SourcedRuleViolation list }

/// Why MIR admission rejected a body. The producer classifies the rejection by the rule it
/// checks (the table in compiler/diagnostics.md); consumers never classify by message text.
type MirRejection =
    | SourceViolation of MirSourceViolation
    | InvariantViolation of string

[<RequireQualifiedAccess>]
module MirRejection =
    /// The verifier's text for dumps and verifier-probe tests.
    let message =
        function
        | SourceViolation violation -> violation.VerifierProblem
        | InvariantViolation problem -> problem

type SourceMapProof =
    private | SourceMapProof of
        (FunctionId * BlockId * int) list *
        (FunctionId * LocalId) list *
        MirSourcePoint list *
        (FunctionId * BlockId * int * UnsafeReconstructionEvidence) list *
        (FunctionId * HirUnsafeCallSite) list *
        MirFunctionOrigin list *
        MirLocalOrigin list

type UncheckedMir =
    { Context: SemanticContext
      Phase: MirPhase
      ModuleName: string
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      OptionRoles: Map<TypeId, OptionSemanticRoles>
      MainFunctionId: FunctionId option
      CExports: (FunctionId * string) list
      RequireExecutableEntry: bool
      Types: MirTypeDefinition list
      TypeTemplates: MirTypeTemplate list
      TypeApplications: MirTypeApplication list
      TypeConstructors: MirTypeConstructor list
      ConstantArguments: SemanticConstantArgument list
      FixedArrays: MirFixedArray list
      FunctionTemplates: MirFunctionTemplate list
      FunctionApplications: MirFunctionApplication list
      ImportedFunctionTemplateIds: Set<FunctionId>
      OpaqueAccessRows: Map<FunctionId, MirOpaqueAccess>
      ImportedFunctions: MirImportedFunction list
      Interfaces: MirInterface list
      Conformances: MirConformance list
      SpecializationSelections: MirSpecializationSelection list
      OpaqueInterfaces: MirOpaqueInterface list
      ErasedInterfaces: MirErasedInterface list
      CanonicalDisjointFunctionId: FunctionId option
      CanonicalDisjointFunctionIds: Set<FunctionId>
      SourceMapProof: SourceMapProof
      SourceBlocks: (FunctionId * BlockId * int) list
      SourceLocals: (FunctionId * LocalId) list
      SourcePatternLocals: (FunctionId * LocalId) list
      SourcePoints: MirSourcePoint list
      UnsafeEvidence: (FunctionId * BlockId * int * UnsafeReconstructionEvidence) list
      UnsafeCalls: (FunctionId * HirUnsafeCallSite) list
      FunctionOrigins: MirFunctionOrigin list
      LocalOrigins: MirLocalOrigin list
      Functions: MirFunction list }

type internal AssociatedEventAuthority =
    { Relations: (string * AssociatedRelationValue) list
      Applications: (FunctionId * AssociatedRelationApplication list) list }

type NativeThreadTemplateAuthority =
    { SpawnTypeTemplates: Set<TypeId>
      HandleTypeTemplates: Set<TypeId>
      OutcomeTypeTemplates: Set<TypeId> }

type internal MirFfiAuthority =
    { LinkName: string
      Ffi: ImportedFfiBoundary
      UnsafeCallerObligation: bool
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      MayPanic: bool
      MayTrap: bool
      Execution: ExecutionKind }

/// The production states of one body-bearing function's boundary contracts (decision
/// BA6). Admission keeps them beside the body (EventEffectAuthority.ContractStates), never
/// on the function records: only the summary scheduler writes them, and P6 reads them.
type internal MirContractStates =
    { RelationState: ContractState
      AccessState: ContractState }

type internal EventEffectAuthority =
    { I32: TypeId
      USize: TypeId
      U8: TypeId
      U16: TypeId
      Span: TypeId
      Rows: Map<FunctionId, BoundaryRelation list>
      // Exactly one entry per SemanticGeneric body-bearing function and template.
      ContractStates: Map<FunctionId, MirContractStates>
      Primitives: Map<FunctionId, CompilerPrimitive option>
      ConcurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>
      ConcurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
      RuntimeLinks: Map<FunctionId, RuntimeLinkRole option>
      RuntimeHostRoles: Map<FunctionId, RuntimeHostSemanticRoles>
      OptionRoles: Map<TypeId, OptionSemanticRoles>
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      FfiImports: Map<FunctionId, MirFfiAuthority>
      FunctionMetadata: Map<FunctionId, AccessSummary * (int * TakeFailureDisposition list) list>
      InterfaceDefaults: Map<FunctionId, FunctionId option>
      ConformanceApplications: Map<FunctionId, FunctionId * TypeId list>
      ConformanceBindings: Map<ConformanceId, ConformanceMemberBinding<FunctionId> list>
      FunctionIds: Set<FunctionId>
      TemplateIds: Set<FunctionId>
      ImportedFunctionTemplateIds: Set<FunctionId>
      ImportedOpaqueBodyIds: Set<FunctionId>
      OpaqueAccessRows: Map<FunctionId, MirOpaqueAccess>
      ApplicationIds: Set<FunctionId>
      CanonicalDisjointFunctionIds: Set<FunctionId>
      PrimitiveGenericArities: Map<FunctionId, int>
      InterfaceIds: Set<FunctionId>
      CExports: Map<FunctionId, string>
      NativeThreadTemplates: NativeThreadTemplateAuthority
      AssociatedAuthority: Map<InterfaceId, AssociatedEventAuthority>
      CleanupAuthority: Map<FunctionId, MirCleanupAuthorityEntry>
      UnsafeFunctions: Set<FunctionId>
      UnsafeCallableTypes: Set<TypeId>
      UnsafeTargets: Map<FunctionId, Map<HirUnsafeCallTarget, int>>
      SourceBlocks: (FunctionId * BlockId * int) list
      SourceLocals: (FunctionId * LocalId) list
      SourcePatternLocals: (FunctionId * LocalId) list
      SourcePoints: MirSourcePoint list
      FunctionOrigins: MirFunctionOrigin list
      LocalOrigins: MirLocalOrigin list
      ImportedFunctionIds: Set<FunctionId>
      FieldProjectionFunctionIds: Map<FunctionId, Set<TypeId * FieldId>>
      OpaqueOwnerRows: Map<FunctionId, TypeId>
      OpaqueOwnedTypes: Set<TypeId>
      SealedTypes: Set<TypeId>
      SealedOwnedTypes: Set<TypeId> }
