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
    | MirBorrowPlace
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
    | MirBoxIntoInner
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
    /// Moves a failure-set value between flattened sets whose member lists nest
    /// (ERROR-COMPOSE-001/IT1): widening into a superset, or narrowing into a
    /// subset where a dominating MirFailureSetTest selected it. A single member
    /// type stands for its one-member set. The result type is the target.
    | MirFailureSetCast
    /// True when the operand's active member is one of the listed members.
    | MirFailureSetTest of members: TypeId list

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
    | MirViewReplace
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
    | MirFloatConstant of uint64
    | MirInt64Constant of int64
    | MirUnsignedConstant of uint64
    | MirStringConstant of ImmutableBytes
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
    | MirFloatOperation of FloatOperation * MirValue list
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

[<RequireQualifiedAccess>]
module internal MirValue =
    /// A read through a typed view already denotes its payload's address. Capture
    /// preserves that address rather than materializing a copy of the payload.
    let isViewRead (value: MirValue) =
        match value.Kind with
        | MirUnary(MirViewRead, _) -> true
        | MirUnary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirFloatConstant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirBinary _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirFloatOperation _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> false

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
        | MirFloatOperation(_, values)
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
        | MirFloatConstant _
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

    /// Whether a value's own literal payload is present: a string constant built without its
    /// bytes (Unchecked.defaultof, forged MIR) is not, and no producer builds one. Exhaustive
    /// over MirValueKind (BA3): a new value form with a reference payload must state it.
    let payloadPresent (value: MirValue) =
        match value.Kind with
        | MirStringConstant bytes -> ImmutableBytes.isValid bytes
        | MirTransfer _
        | MirPass _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirFixedArrayRepeat _
        | MirField _
        | MirCaseTest _
        | MirCasePayload _
        | MirAwait _
        | MirCall _
        | MirInterfaceCall _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirFixedArrayValue _
        | MirSumCase _
        | MirCallableCall _
        | MirClosedThunk _
        | MirProduct _
        | MirBinary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> true

    /// The closure a value creates at its root (a closed thunk's target), exhaustive over
    /// MirValueKind (BA3) so a new value form must state whether it creates one.
    let closedThunkTarget (value: MirValue) =
        match value.Kind with
        | MirClosedThunk(target, _, _, _, _) -> Some target
        | MirTransfer _
        | MirPass _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirFixedArrayRepeat _
        | MirField _
        | MirCaseTest _
        | MirCasePayload _
        | MirAwait _
        | MirCall _
        | MirInterfaceCall _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirFixedArrayValue _
        | MirSumCase _
        | MirCallableCall _
        | MirProduct _
        | MirBinary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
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
        | MirScratchAllocator _ -> None

    /// Whether evaluating a value loads `local` anywhere (through the canonical traversal).
    let rec readsLocal local (value: MirValue) =
        value.Kind = MirLoadLocal local
        || (children value |> List.exists (readsLocal local))

    /// A value with static storage: a string constant or a code address. It needs
    /// no caller-owned place to back a borrow of it.
    let isStaticConstant (value: MirValue) =
        match value.Kind with
        | MirStringConstant _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _ -> true
        | _ -> false

    /// A value an expression produces in place: a call result or an aggregate formed
    /// there (also the array an intrinsic forms from a List it takes). Stored in a hidden
    /// local, it is a statement temporary (MirLowering.materializeOwnedTemporary).
    let isProducedInPlace (value: MirValue) =
        match value.Kind with
        | MirInvokeSuccess _
        | MirCall _
        | MirCallableCall _
        | MirInterfaceCall _
        | MirProduct _
        | MirSumCase _
        | MirFixedArrayValue _
        | MirUnary(MirOwnedArrayFromList, _)
        // A failure-set cast moves its payload into a fresh owner of the target set.
        | MirUnary(MirFailureSetCast, _)
        // Box.IntoInner yields its payload as a fresh owner.
        | MirUnary(MirBoxIntoInner, _) -> true
        // Every other form reads, projects, wraps or names a value it does not produce (BA3).
        | MirUnary _
        | MirTransfer _
        | MirPass _
        | MirOpaquePack _
        | MirErasedPack _
        | MirFixedArrayRepeat _
        | MirField _
        | MirCaseTest _
        | MirCasePayload _
        | MirAwait _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirClosedThunk _
        | MirBinary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> false

    /// The frame local at the root of the place an evaluated operand still names (a
    /// local, or a field, case payload or fixed-array element of one, possibly passed or
    /// packed): the place an argument window reserves. Any other value names no place.
    let rec argumentWindowRoot (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirPass(_, _, _, _, nested)
        | MirErasedPack(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _)
        | MirBinary(nested, MirFixedArrayIndex, _) -> argumentWindowRoot nested
        // A computed value names no place: lowering reserves the source of a view it
        // forms at the consumer instead (its operand), and never any other value.
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _
        | MirCaseTest _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    /// A `change` argument's root (FALLIBLE-JOIN-DISPOSITION-001, BP-R58): `Some root` for a
    /// Change pass, whose root is the frame local its place names (argumentWindowRoot), and
    /// None for every other value. A taken owner beside a Change argument the caller does not
    /// reach through a parameter may stay in that local storage (BA8 retention).
    let changePassRoot (value: MirValue) =
        match value.Kind with
        | MirPass(_, Change, _, _, nested) -> Some(argumentWindowRoot nested)
        | MirPass _
        | MirLoadLocal _
        | MirErasedPack _
        | MirOpaquePack _
        | MirField _
        | MirCasePayload _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _
        | MirCaseTest _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    /// Where a callable value comes from, through passing and transfer wrappers: the body
    /// function of the closure literal it is (Choice1Of2), or the local it reads
    /// (Choice2Of2). Any other value is no closure literal's.
    let rec closureSource (value: MirValue) =
        match value.Kind with
        | MirClosedThunk(target, _, _, _, _) -> Some(Choice1Of2 target)
        | MirLoadLocal local -> Some(Choice2Of2 local)
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested) -> closureSource nested
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirOpaquePack _
        | MirErasedPack _
        | MirField _
        | MirCasePayload _
        | MirCall _
        | MirCallableCall _
        | MirInterfaceCall _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _
        | MirCaseTest _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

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
    /// Begins a declared local's fresh storage with its first value. Admission
    /// independently rejects this fact for an already initialized local.
    | MirInitializeLocal of LocalId * MirValue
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
    /// An argument window opens (BR-60): the place the value names, which a call argument
    /// evaluated just before this point passes, stays reserved until every release of the
    /// same window id, after the call's later sequenced arguments. The borrow solve holds it
    /// shared over that window (two-phase: later arguments may read it, FR-08). It
    /// evaluates nothing and emits no code.
    | MirReserveArgument of int * MirValue
    /// The argument window of this id closes: the call's later sequenced arguments are
    /// evaluated. It emits no code.
    | MirReleaseArgument of int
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
        | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
        | MirStoreField(_, _, value)
        | MirEvaluate value -> [ value ]
        // Declarations, cleanup registration and runs, retirement, storage ends and reclaims,
        // cancellation snapshots and suspension points name locals and plans, not values. An
        // argument window names the place its argument already evaluated; it evaluates nothing.
        | MirDeclareLocal _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> []

    // The total instruction selectors (BA3): each names every instruction form once, so a new
    // form must say whether it declares, defines or writes a local, ends storage or suspends.
    // Producers select through them instead of repeating `| _ -> None` over MirInstruction.

    /// A classified store instruction, including whether its value is a snapshot.
    let store =
        function
        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
            Some(MirInstructionStore.WholeLocal(local, value))
        | MirSnapshotLocal(local, value) -> Some(MirInstructionStore.SnapshotLocal(local, value))
        | MirStoreField(local, path, value) -> Some(MirInstructionStore.Field(local, path, value))
        | MirDeclareLocal _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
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
        | (MirInitializeLocal _ | MirStoreLocal _)
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> None

    /// The decomposed aggregate shell whose ownership the instruction retires.
    let retiredLocal =
        function
        | MirRetireLocal(local, _) -> Some local
        // CodegenReady lowers the marker to this standalone transfer. Admission
        // still authenticates its phase, placement and complete decomposition.
        | MirEvaluate { Kind = MirTransfer(true, None, { Kind = MirLoadLocal local }) } -> Some local
        | MirDeclareLocal _
        | (MirInitializeLocal _ | MirStoreLocal _)
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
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
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirDeclareLocal _
        | (MirInitializeLocal _ | MirStoreLocal _)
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
        | (MirInitializeLocal _ | MirStoreLocal _)
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirStorageReclaim _ -> None

    /// A MutView Set: the payload store through the view held by the local (the verifier
    /// admits an empty field path only for it). Replace is the value MirViewReplace
    /// (MirOperation.payloadWrites).
    let viewPayloadStore =
        function
        | MirStoreField(local, [], value) -> Some(local, value)
        | MirStoreField _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirDeclareLocal _
        | (MirInitializeLocal _ | MirStoreLocal _)
        | MirSnapshotLocal _
        | MirEvaluate _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> None

    /// An argument window event: its id, and the reserved place's value when it opens.
    let argumentWindow =
        function
        | MirReserveArgument(window, value) -> Some(window, Some value)
        | MirReleaseArgument window -> Some(window, None)
        // Only the two window markers open or close an argument window.
        | MirDeclareLocal _
        | (MirInitializeLocal _ | MirStoreLocal _)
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

    /// The function and arguments of a terminator's direct invoke; any other terminator
    /// invokes no named function directly.
    let directInvoke =
        function
        | MirInvoke(target, arguments, _, _)
        | MirInvokeNoPanic(target, arguments, _)
        | MirInvokePanic(target, arguments, _, _)
        | MirInvokeFailurePanic(target, arguments, _, _, _) -> Some(target, arguments)
        | MirReturn _
        | MirFail _
        | MirBranch _
        | MirTryResult _
        | MirInterfaceInvoke _
        | MirInterfaceInvokeNoPanic _
        | MirInterfaceInvokePanic _
        | MirInterfaceInvokeFailurePanic _
        | MirBoxCreate _
        | MirSystemBoxAllocate _
        | MirCallableInvoke _
        | MirListReserve _
        | MirSystemListReserve _
        | MirSmallListAdd _
        | MirSmallListSet _
        | MirCheckedBinary _
        | MirCheckedBinaryFailure _
        | MirCheckedRefCount _
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> None


    /// The operands and operator of a terminator's checked binary operation (whose success
    /// value travels as MirInvokeSuccess); any other terminator computes no checked binary.
    let checkedBinary =
        function
        | MirCheckedBinary(left, operation, right, _, _, _)
        | MirCheckedBinaryFailure(left, operation, right, _, _, _, _, _, _, _, _) -> Some(left, operation, right)
        | MirReturn _
        | MirFail _
        | MirBranch _
        | MirTryResult _
        | MirInvoke _
        | MirInvokeNoPanic _
        | MirInvokePanic _
        | MirInvokeFailurePanic _
        | MirInterfaceInvoke _
        | MirInterfaceInvokeNoPanic _
        | MirInterfaceInvokePanic _
        | MirInterfaceInvokeFailurePanic _
        | MirBoxCreate _
        | MirSystemBoxAllocate _
        | MirCallableInvoke _
        | MirListReserve _
        | MirSystemListReserve _
        | MirSmallListAdd _
        | MirSmallListSet _
        | MirCheckedRefCount _
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> None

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

/// One closure environment site: the `Ordinal`-th MirClosedThunk, in preorder over the
/// canonical value traversal, of the values at `Position` of `Block` (an instruction index,
/// or the instruction count for the terminator). MirClosureEnvironments owns the numbering.
type MirClosureSite =
    { Block: BlockId
      Position: int
      Ordinal: int }

/// The type facts closure environment placement reads (MirClosureEnvironments): the types
/// whose values can hold a closure, and the receivers through which a write reaches storage
/// that other values also reach.
type ClosureEnvironmentTypes =
    { HoldsClosure: TypeId -> bool
      WritesThrough: TypeId -> bool }

/// One await site of a body that may suspend, as MirAsync.plan derives it from that body:
/// its canonical ordinal, position, the invoke whose completion it awaits, the locals live
/// across it (resumed and pending), the closure sites the frame keeps, and the cancellation
/// plans the snapshots at it record (empty before Primitive inserts them).
type MirAwaitPoint =
    { Point: int
      BlockId: BlockId
      InstructionIndex: int
      InvokeBlockId: BlockId option
      LiveLocals: LocalId list
      PendingLiveLocals: LocalId list
      FrameClosureSites: MirClosureSite list
      Cancellation: MirCancellationPlan
      InvokeCancellation: MirCancellationPlan option }

type MirFunction =
    { FunctionId: FunctionId
      // The function's stable key (FunctionKeys): its declaration key, or for an instance its
      // template's key and argument type keys. Native private symbols hash it.
      StableKey: FunctionKey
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
      // The panic exit a library publishes for this function (its projected MayPanic, from the
      // HIR exit facts). Consumers call that exit, so every panic analysis treats the function
      // as panicking and its ABI keeps the Panic tag even when the body cannot panic (A27).
      // False in an executable and for a generic instantiation, which no consumer calls by
      // symbol.
      PublishedPanic: bool
      // The await points of a Suspending body, planned from the body at lowering and
      // re-planned by each transform that changes it (PERF-VERIFY-001 T3.4, plan §10.4); empty
      // for a Direct body and, before specialization resolves it, a Selectable one (R63). The
      // frame layout stays in specialization.
      AwaitPlan: MirAwaitPoint list
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      Parameters: MirParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      // The binder's Take retention summaries (C6 B2), read by MirCallContracts.
      TakeRetentions: (int * TakeRetention) list
      ResultType: TypeId
      FailureType: TypeId option
      // The locals reclaim insertion introduced after the borrow solve to evaluate an exit's
      // value before that exit's reclaims (MirReclaimPlan.spillExit); empty before Primitive.
      // The borrow solve reads each such exit in its unspilled form (MirReclaimPlan.unspilled),
      // the form the SemanticGeneric solve checked, so every verification mode agrees (VC1).
      ExitSpills: LocalId list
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
    | MirFailureSet of TypeId list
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

[<RequireQualifiedAccess>]
module MirTypeKind =
    let isUnion =
        function
        | MirUnion
        | MirFailureSet _ -> true
        | _ -> false

    /// A callable invoked by Take: its `use` cleanup discharges the environment
    /// (MirCallableDischarge) on every exit, a Panic edge included (A33).
    let takeCallable =
        function
        | MirCallable contract -> contract.Invocation = Take
        | MirStruct
        | MirViewStruct
        | MirEnum
        | MirFlagsEnum
        | MirUnion
        | MirFailureSet _
        | MirTuple _
        | MirOpaque _
        | MirErasedInterface _
        | MirBox _
        | MirView _
        | MirMutView _
        | MirSpan _
        | MirMutableSpan _
        | MirList _
        | MirSmallList _
        | MirSmallListIterator _
        | MirOwnedArray _
        | MirShared _
        | MirWeak _
        | MirAtomic _
        | MirRawPointer _
        | MirCFunctionPointer _ -> false

type MirCaseDefinition =
    { CaseId: CaseId
      Name: string
      Fields: MirFieldDefinition list
      DiscriminantBits: uint64 option
      FlagsRole: FiniteScalarCaseRole }

type MirTypeDefinition =
    {
        TypeId: TypeId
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
        /// HIR's empty-case update exception fact (R2-5), copied at lowering. It was decided on the
        /// declared roots; MoveOnlyRoot here is verified HIR's closure over members, so the MIR
        /// flow verifier reads this fact instead (MirContracts.invalidTypeShape checks that it is
        /// admissible for those roots).
        EmptyCaseUpdateEligible: bool
        Fields: MirFieldDefinition list
        Cases: MirCaseDefinition list
        FiniteScalar: FiniteScalarFacts option
    }

type MirOperationLoanAuthority =
    | SharedOperationLoan
    | ExclusiveOperationLoan

type MirOperationLoanPath =
    | DirectOperationResult
    | OptionPayloadOperationResult

type MirOperationLoan =
    { Authority: MirOperationLoanAuthority
      HasBacking: bool
      ResultPath: MirOperationLoanPath }

type MirOperationBacking =
    { ResultPath: MirOperationLoanPath
      PreservePayloadDependencies: bool }

type MirExclusiveUse =
    | NoExclusiveUse
    | ExclusiveLoanUse
    | ExclusivePartitionUse
    /// The operator mutates its receiver in place without lending it.
    | ReceiverMutationUse

type MirOperationClassification =
    {
        Loan: MirOperationLoan option
        ExclusiveUse: MirExclusiveUse
        Backing: MirOperationBacking option
        ReceiverChange: ReceiverChange
        /// Backing preservation need not preserve place identity (OwnedArray.FromList).
        PreservesPlace: bool
    }

/// How a compiler-known operation moves a collection's elements (C1, F-3): the one statement
/// of element flow, read by the backing recovery and by contract inference alike.
type MirOperationElements =
    /// The result holds the operand's storage and its elements (a consuming IntoIter).
    | HoldsElements
    /// The result, at this path, is one element moved out of the operand (an iterator step,
    /// a SmallList Remove).
    | MovesElementOut of MirOperationLoanPath
    /// The operation moves the operand's elements into this callback call's trailing Take
    /// parameter (Drain).
    | MovesElementsToCallback of MirValue

type MirOperationValueClassification =
    { Operand: MirValue
      Classification: MirOperationClassification }

// What this module is:
// The owner of MIR operator effects and borrow-use classification.
// What it does:
// Defines each operator's effect, compiler-known loan result, exclusive operand use and
// receiver change in the same exhaustive classification.
// Why and how:
// Borrow creation, access inference and TokenReach share this exhaustive classification,
// while partition result identities remain issued by BorrowIssue.
[<RequireQualifiedAccess>]
module MirOperation =
    let private loan authority hasBacking resultPath =
        Some
            { Authority = authority
              HasBacking = hasBacking
              ResultPath = resultPath }

    let private noLoan = None
    let private direct = DirectOperationResult
    let private payload = OptionPayloadOperationResult

    let private withReceiverChange receiverChange classification =
        { classification with
            ReceiverChange = receiverChange }

    let private preservesPlace classification =
        { classification with
            PreservesPlace = true }

    let private classifyLoan result =
        let exclusive =
            result |> Option.exists (fun loan -> loan.Authority = ExclusiveOperationLoan)

        { Loan = result
          ExclusiveUse = if exclusive then ExclusiveLoanUse else NoExclusiveUse
          Backing = None
          PreservesPlace = false
          ReceiverChange =
            if exclusive then
                ReceiverChange.Changed
            else
                ReceiverChange.Unchanged }

    let private classifyMutation =
        { Loan = noLoan
          ExclusiveUse = ReceiverMutationUse
          Backing = None
          PreservesPlace = false
          ReceiverChange = ReceiverChange.Changed }

    // A scope's spawn and a structured child's start change the scope; their
    // accesses are the structured-child reservations, not an operand write.
    let private classifyScopeStart =
        classifyLoan noLoan |> withReceiverChange ReceiverChange.Changed

    let private classifyPartition =
        { Loan = noLoan
          ExclusiveUse = ExclusivePartitionUse
          Backing = None
          PreservesPlace = false
          ReceiverChange = ReceiverChange.Changed }

    // The one compiler-known loan table. SplitAt and GetDisjointMut keep their
    // authenticated partition issuance in BorrowIssue; classifying their use here
    // must not mint a second, overlapping exclusive loan.
    let private classifyUnary =
        function
        | MirBorrowPlace -> classifyLoan (loan SharedOperationLoan true direct) |> preservesPlace
        | MirBoxGet -> classifyLoan (loan SharedOperationLoan false direct)
        | MirBoxGetMut -> classifyLoan (loan ExclusiveOperationLoan true direct)
        | MirSharedGet -> classifyLoan (loan SharedOperationLoan true direct)
        | MirMutableSpanAsSpan
        | MirSpanAsPointer
        | MirViewFromRaw _
        | MirStringAsBytes
        | MirSpanUtf8View
        | MirFixedArrayAsSpan
        | MirListAsSpan
        | MirSmallListAsSpan
        | MirSpanIter
        | MirMutableSpanIter -> classifyLoan (loan SharedOperationLoan true direct) |> preservesPlace
        | MirMutableSpanAsPointer
        | MirOwnedArrayAsPointer
        | MirMutViewFromRaw _
        | MirFixedArrayAsMutableSpan
        | MirListAsMutableSpan
        | MirSmallListAsMutableSpan
        | MirMutableSpanMut -> classifyLoan (loan ExclusiveOperationLoan true direct) |> preservesPlace
        | MirSpanNext ->
            classifyLoan (loan SharedOperationLoan true payload)
            |> withReceiverChange ReceiverChange.Changed
        | MirMutableSpanNext -> classifyLoan (loan ExclusiveOperationLoan true payload)
        | MirSharedRetain ->
            { classifyLoan noLoan with
                Backing =
                    Some
                        { ResultPath = direct
                          PreservePayloadDependencies = true } }
        | MirSharedDowngrade ->
            { classifyLoan noLoan with
                Backing =
                    Some
                        { ResultPath = direct
                          PreservePayloadDependencies = false } }
        | MirWeakUpgrade ->
            { classifyLoan noLoan with
                Backing =
                    Some
                        { ResultPath = payload
                          PreservePayloadDependencies = false } }
        | MirNegate
        | MirNot
        | MirBitNot
        | MirIntegerConvert _
        | MirNullPointer
        | MirPointerNullable
        | MirPointerIsNotNull
        | MirPointerRead
        | MirPointerTake
        | MirAssumeNonNull
        | MirOutTake
        | MirAssumeInit
        | MirUninitCreate
        | MirStringByteCount
        | MirSharedRelease
        | MirWeakRelease
        | MirCallableDischarge
        | MirSpanCount
        | MirMutableSpanCount
        | MirFixedArrayCount
        | MirListCount
        | MirListCapacity
        | MirListIsEmpty
        | MirListDischargeRemaining
        | MirSmallListCreate
        | MirSmallListDischargeRemaining
        | MirSmallListCount
        | MirSmallListCapacity
        | MirRetainedCallbackFinish _
        | MirProcessArgumentCount _
        | MirProcessArgument _
        | MirRangeIsEmpty
        | MirRangeTryLength
        | MirRangeIter
        | MirRangeIterRev
        | MirFailureSetTest _ -> classifyLoan noLoan
        | MirViewRead
        | MirPointerReinterpret
        | MirListIntoIter
        | MirSmallListIntoIter -> classifyLoan noLoan |> preservesPlace
        // The array takes over the list's storage: it keeps the list's allocation
        // backing and everything its elements carry. Box.IntoInner's payload keeps
        // everything the Box carried (BA1); the freed backing only over-approximates.
        | MirOwnedArrayFromList
        | MirFailureSetCast
        | MirBoxIntoInner ->
            { classifyLoan noLoan with
                Backing =
                    Some
                        { ResultPath = direct
                          PreservePayloadDependencies = true } }
        | MirListNext
        | MirRangeIterNext
        | MirSmallListClear -> classifyMutation

    // Output type chooses the shared or exclusive result of span narrowing. A
    // fixed-array index borrows only when MIR carries a view result at all.
    let binaryClassification (typeDefinitions: Map<TypeId, MirTypeDefinition>) resultType =
        let resultKind = Map.tryFind resultType typeDefinitions |> Option.map _.Kind

        function
        | MirSpanPrefix
        | MirSpanSuffix
        | MirSpanSlice
        | MirMutableSpanSlice ->
            let authority =
                match resultKind with
                | Some(MirMutableSpan _) -> ExclusiveOperationLoan
                | _ -> SharedOperationLoan

            let classification = classifyLoan (loan authority true direct)

            if authority = ExclusiveOperationLoan then
                classification
            else
                classification |> withReceiverChange ReceiverChange.ChangedWhenExclusive
        | MirSpanFromRaw _ -> classifyLoan (loan SharedOperationLoan true direct)
        | MirMutableSpanFromRaw _ -> classifyLoan (loan ExclusiveOperationLoan true direct)
        | MirSpanGetChecked
        | MirMutableSpanGetChecked
        | MirFixedArrayGetChecked
        | MirListGetChecked -> classifyLoan (loan SharedOperationLoan true payload)
        | MirMutableSpanGetMutChecked
        | MirFixedArrayGetMutChecked -> classifyLoan (loan ExclusiveOperationLoan true payload)
        | MirFixedArrayIndex ->
            match resultKind with
            | Some(MirView _) -> classifyLoan (loan SharedOperationLoan true direct)
            | Some(MirMutView _) -> classifyLoan (loan ExclusiveOperationLoan true direct)
            | _ -> classifyLoan noLoan
        // Partition results are issued by BorrowIssue with their authenticated child
        // identities and disjointness. Their operand authority is still classified as
        // an exclusive call-argument use, but it must not mint a second loan here.
        | MirMutableSpanSplitAt
        | MirMutableSpanGetDisjointMut -> classifyPartition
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
        | MirFixedArrayIntoIter
        | MirRetainedCallbackStart _
        | MirRangeContains
        | MirRangeIterStepBy -> classifyLoan noLoan
        | MirViewReplace -> classifyMutation
        | MirListAddReserved
        | MirSmallListRemove
        | MirSmallListDrain -> classifyMutation
        | MirScopeSpawn _
        | MirStructuredChildStart _ -> classifyScopeStart

    /// Payload writes performed by values, in operand evaluation order. The returned
    /// old payload and the incoming stored payload are separate dependency flows.
    let rec payloadWrites (value: MirValue) =
        let nested = MirValue.children value |> List.collect payloadWrites

        match value.Kind with
        | MirBinary(receiver, MirViewReplace, incoming) -> nested @ [ receiver, incoming ]
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirFloatConstant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirFloatOperation _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> nested

    // One exhaustive operand view for every consumer of operator effects.
    // Non-operator MIR values carry no operator operand authority.
    let valueClassification (typeDefinitions: Map<TypeId, MirTypeDefinition>) (value: MirValue) =
        match value.Kind with
        | MirUnary(operation, operand) ->
            Some
                { Operand = operand
                  Classification = classifyUnary operation }
        | MirBinary(operand, operation, _) ->
            Some
                { Operand = operand
                  Classification = binaryClassification typeDefinitions value.Type operation }
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    /// The element flow of a terminator's success value: a SmallList or OwnedArray Set
    /// returns the element it replaced (C1 N-1).
    let terminatorElements (terminator: MirTerminator option) =
        match terminator with
        | Some(MirSmallListSet(receiver, _, _, _, _)) -> Some(receiver, MovesElementOut DirectOperationResult)
        | Some(MirReturn _)
        | Some(MirFail _)
        | Some(MirInvoke _)
        | Some(MirInvokeNoPanic _)
        | Some(MirInvokePanic _)
        | Some(MirInvokeFailurePanic _)
        | Some(MirCallableInvoke _)
        | Some(MirInterfaceInvokeNoPanic _)
        | Some(MirInterfaceInvoke _)
        | Some(MirInterfaceInvokePanic _)
        | Some(MirInterfaceInvokeFailurePanic _)
        | Some(MirBoxCreate _)
        | Some(MirSystemBoxAllocate _)
        | Some(MirListReserve _)
        | Some(MirSystemListReserve _)
        | Some(MirSmallListAdd _)
        | Some(MirCheckedBinary _)
        | Some(MirCheckedBinaryFailure _)
        | Some(MirCheckedRefCount _)
        | Some(MirTryResult _)
        | Some(MirPanic)
        | Some(MirTrap)
        | Some(MirGoto _)
        | Some(MirBranch _)
        | Some(MirUnreachable)
        | None -> None

    /// The element flow of a compiler-known operation and its operand (MirOperationElements):
    /// every primitive that moves an element out of a collection, or takes a collection's
    /// elements over, is listed here and nowhere else. An invoke's success value reads its
    /// predecessor's terminator (terminatorElements).
    let kindElements (terminatorOf: BlockId -> MirTerminator option) (kind: MirValueKind) =
        match kind with
        | MirUnary((MirListIntoIter | MirSmallListIntoIter), operand)
        | MirBinary(operand, MirFixedArrayIntoIter, _) -> Some(operand, HoldsElements)
        | MirUnary(MirListNext, operand)
        | MirBinary(operand, MirSmallListRemove, _) -> Some(operand, MovesElementOut payload)
        | MirBinary(operand, MirSmallListDrain, callback) -> Some(operand, MovesElementsToCallback callback)
        | MirInvokeSuccess predecessor -> terminatorElements (terminatorOf predecessor)
        | MirUnary _
        | MirBinary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirFloatConstant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirFloatOperation _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    /// The element flow of a value operation (kindElements without a terminator reading).
    let elements (kind: MirValueKind) = kindElements (fun _ -> None) kind

    /// The callback calls under `value` that receive an operand's elements
    /// (MovesElementsToCallback), each with that operand. The call passes only the
    /// callback's captures; its trailing Take parameter receives one element of the operand
    /// (C1 F-1b).
    let rec elementCallbacks (value: MirValue) =
        let nested = MirValue.children value |> List.collect elementCallbacks

        match elements value.Kind with
        | Some(operand, MovesElementsToCallback callback) -> (callback, operand) :: nested
        | Some(_, (HoldsElements | MovesElementOut _))
        | None -> nested

    /// A call's arguments as its callee's parameters receive them: a callback that receives
    /// an operand's elements (elementCallbacks) takes, as its trailing argument, the operand,
    /// which stands for every element it may receive (an upper bound of the element's backing).
    let callbackArguments (callbacks: (MirValue * MirValue) list) (call: MirValue) (arguments: MirValue list) =
        match
            callbacks
            |> List.tryFind (fun (callback, _) -> LanguagePrimitives.PhysicalEquality callback call)
        with
        | Some(_, operand) -> arguments @ [ operand ]
        | None -> arguments

    let unaryClassification = classifyUnary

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
        | MirBorrowPlace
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
        | MirBoxIntoInner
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
        | MirRangeIterRev
        | MirFailureSetCast
        | MirFailureSetTest _ -> PrimitiveEffect.Total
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
        | MirViewReplace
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

    /// Unary receiver changes are part of the same exhaustive classification as loans.
    /// SpanNext mutates its iterator while the result carries a shared loan.
    let unaryChangesReceiver operation =
        (classifyUnary operation).ReceiverChange = ReceiverChange.Changed

    /// How a binary operator changes its receiver (the left operand): it mutates it or
    /// creates an exclusive borrow, or for span narrowing changes it only when the
    /// result is a mutable span. The result-sensitive loan classification is shared with
    /// borrow creation, token reach and access inference.
    let binaryReceiverChange typeDefinitions resultType operation =
        (binaryClassification typeDefinitions resultType operation).ReceiverChange

    /// Whether a unary operator's result is a view of its operand's storage, so write authority
    /// in the result reaches the operand's referent (CO-R125; the loan rows above, without the
    /// raw reconstructions and pointer escapes; BoundOperation's table). Exhaustive (BA3).
    let unaryDerivesFromOperand =
        function
        | (MirBorrowPlace | MirBoxGet | MirBoxGetMut | MirSharedGet)
        | (MirStringAsBytes | MirMutableSpanAsSpan | MirSpanUtf8View | MirSpanIter)
        | (MirMutableSpanIter | MirMutableSpanMut | MirSpanNext | MirMutableSpanNext)
        | (MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan)
        | (MirSmallListAsSpan | MirSmallListAsMutableSpan) -> true
        | (MirNegate | MirNot | MirBitNot | MirIntegerConvert _)
        | (MirNullPointer | MirPointerNullable | MirPointerIsNotNull | MirViewRead)
        | (MirPointerRead | MirPointerTake | MirOwnedArrayAsPointer | MirPointerReinterpret)
        | (MirViewFromRaw _ | MirMutViewFromRaw _ | MirAssumeNonNull | MirOutTake)
        | (MirAssumeInit | MirUninitCreate | MirStringByteCount | MirBoxIntoInner)
        | (MirSharedRelease | MirWeakRelease | MirCallableDischarge | MirSpanCount)
        | (MirMutableSpanCount | MirSpanAsPointer | MirMutableSpanAsPointer | MirFixedArrayCount)
        | (MirListCount | MirListCapacity | MirListIsEmpty | MirListIntoIter)
        | (MirListNext | MirListDischargeRemaining | MirOwnedArrayFromList | MirSmallListCreate)
        | (MirSmallListDischargeRemaining | MirSmallListCount | MirSmallListCapacity | MirSmallListClear)
        | (MirSmallListIntoIter | MirRetainedCallbackFinish _ | MirProcessArgumentCount _ | MirRangeIsEmpty)
        | (MirRangeTryLength | MirRangeIter | MirRangeIterNext | MirRangeIterRev)
        | (MirSharedRetain | MirSharedDowngrade | MirFailureSetCast | MirFailureSetTest _)
        | (MirWeakUpgrade | MirProcessArgument _) -> false

    /// Whether a binary operator's result is a view of its receiver's storage, so write
    /// authority in the result reaches the receiver's referent (CO-R125; the loan and
    /// partition rows above, without the raw reconstructions; BoundOperation's table;
    /// element reads are not derivations, rev-c6-3 R1-5). Exhaustive (BA3).
    let binaryDerivesFromReceiver =
        function
        | MirMutableSpanGetMutChecked
        | MirFixedArrayGetMutChecked
        | MirSpanPrefix
        | MirSpanSuffix
        | MirMutableSpanSplitAt
        | MirMutableSpanGetDisjointMut
        | MirFixedArrayIndex
        | MirSpanSlice
        | MirMutableSpanSlice -> true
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
        | MirViewReplace
        | MirPointerWrite
        | MirPointerOffset
        | MirStringGetByteChecked
        | MirSpanFromRaw _
        | MirMutableSpanFromRaw _
        | MirFixedArrayIntoIter
        | MirSmallListRemove
        | MirSmallListDrain
        | MirRetainedCallbackStart _
        | MirScopeSpawn _
        | MirStructuredChildStart _
        | MirSpanGetChecked
        | MirMutableSpanGetChecked
        | MirFixedArrayGetChecked
        | MirListGetChecked
        | MirRangeContains
        | MirAdd
        | MirSubtract
        | MirMultiply
        | MirDivide
        | MirRemainder
        | MirShiftLeft
        | MirShiftRight
        | MirListAddReserved
        | MirRangeIterStepBy -> false

    /// The operands a primitive view derivation reads its referent from (CO-R125): Some [source]
    /// for a derivation, Some [] for any other primitive operation, and None for a form that is
    /// not a primitive operation.
    let derivationSources (value: MirValue) =
        match value.Kind with
        | MirUnary(operation, operand) ->
            Some(
                if unaryDerivesFromOperand operation then
                    [ operand ]
                else
                    []
            )
        | MirBinary(receiver, operation, _) ->
            Some(
                if binaryDerivesFromReceiver operation then
                    [ receiver ]
                else
                    []
            )
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    /// The primitive effect of a value's own operation, or None for a form that is not a
    /// primitive operation (calls and callable calls have their own contracts).
    let valueEffect (arrayLength: TypeId -> uint64 option) (kind: MirValueKind) =
        match kind with
        | MirFloatOperation _ -> Some PrimitiveEffect.Total
        | MirUnary(operation, _) -> Some(unaryEffect operation)
        | MirBinary(left, MirFixedArrayIndex, { Kind = MirUnsignedConstant index }) ->
            Some(PrimitiveEffect.checkedIndex (arrayLength left.Type) (Some index))
        | MirBinary(_, operation, _) -> Some(binaryEffect operation)
        | MirScratchAllocator _ -> Some PrimitiveEffect.ScratchExhaustion
        | _ -> None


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
    {
        FunctionId: FunctionId
        // The instance's stable key: its template's key and its argument type keys in order.
        StableKey: FunctionKey
        BodyId: BodyId
        TemplateFunctionId: FunctionId
        ConcurrencyPrimitive: ConcurrencyPrimitive option
        Effects: Set<EffectDomain>
        Blocking: BlockingPolicy
        Arguments: TypeId list
        GenerativeDomain: TypeId option
        LocalIds: (LocalId * LocalId) list
        /// Authentic consumer call identity carried from HIR application demand.
        InstantiationOrigin: TextRange option
        Concrete: bool
        // The application's one relation contract (HIR's applicationRelations): the call
        // sites' passing, the materialized function's ABI and its callers' loans read it.
        Relations: RelationDescriptor
    }

/// One application's template-to-copy local mapping (decision APPFACTS1). Lowering records it
/// for every function application, conformance interning for each application it adds, and
/// no later transform changes it: instantiation and specialization drop application rows, but
/// a materialized application keeps its template's source-local facts at every phase
/// (BorrowModel.boundaryLoanProgram reads only this). The authority seals it
/// (EventEffectAuthority.ApplicationLocals).
type MirApplicationLocals =
    { FunctionId: FunctionId
      TemplateFunctionId: FunctionId
      LocalIds: (LocalId * LocalId) list }

[<RequireQualifiedAccess>]
module MirApplicationLocals =
    let ofApplication (application: MirFunctionApplication) : MirApplicationLocals =
        { FunctionId = application.FunctionId
          TemplateFunctionId = application.TemplateFunctionId
          LocalIds = application.LocalIds }

    /// The copy, in application `functionId`, of template local `local` under the application's
    /// template-to-copy map. An unmapped template local is an invariant failure, never its raw
    /// id: a raw id is only a coincidence of numbering, so it would silently name an unrelated
    /// local of the instance (PERF-IDENTITY-001 T4.5).
    let copyOf (functionId: FunctionId) (copies: Map<LocalId, LocalId>) (local: LocalId) =
        match Map.tryFind local copies with
        | Some copy -> copy
        | None ->
            invalidOp $"application #{FunctionId.value functionId} has no copy of template local #{LocalId.value local}"

    /// The copy-to-template map of one application's template-to-copy rows: each copy's
    /// template local is the least template local that maps to it.
    let templates (localIds: (LocalId * LocalId) list) : Map<LocalId, LocalId> =
        localIds
        |> Map.ofList
        |> Map.fold
            (fun templates source copy ->
                if Map.containsKey copy templates then
                    templates
                else
                    Map.add copy source templates)
            Map.empty

    /// The template local of copy `local` in application `functionId` (the inverse of copyOf).
    /// A local without a template local is an invariant failure, as in copyOf.
    let templateOf (functionId: FunctionId) (templates: Map<LocalId, LocalId>) (local: LocalId) =
        match Map.tryFind local templates with
        | Some source -> source
        | None ->
            invalidOp
                $"application #{FunctionId.value functionId} has no template local for copy #{LocalId.value local}"

type MirInterfaceMethod =
    { FunctionId: FunctionId
      Origin: TextRange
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
      // The binder's Take retention summaries (C6 B2), read by MirCallContracts.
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
      Execution: ExecutionKind
      AsyncAbiDigest: string option
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      OpaqueAccess: MirOpaqueAccess option
      // Whether the source states the result relations (the projected FunctionContract bit, CO-R96):
      // a stated contract is read exactly (BorrowIssue.accessIssueKind).
      StatedRelations: bool }

type MirSourcePoint =
    { FunctionId: FunctionId
      BlockId: BlockId
      Index: int
      Origin: TextRange }

/// A value-level call nested in the instruction (or the terminator's values) at `Point.Index`,
/// by its pre-order ordinal among the call forms there (MirOperandOrigins.calls), with the call's
/// own source range in `Point.Origin` (BORROW-CLOSEOUT-002 C9, IO-1). Presentation only: no
/// verifier, fact producer or backend reads it.
type MirOperandOrigin = { Point: MirSourcePoint; Call: int }

type MirFunctionOrigin =
    { FunctionId: FunctionId
      Origin: TextRange }

type MirLocalOrigin =
    { FunctionId: FunctionId
      LocalId: LocalId
      Origin: TextRange }

/// One witnessed borrow conflict (BORROW-WITNESS-001 T3.1): the conflicting loan, the place it
/// borrows with its projections, every carrier that holds it (collection order) and `Item`, the
/// carrier that holds it at the witness use (the first carrier when no use names one). A
/// structured child's reservation has no carriers; its source is the reserved place.
type BorrowConflict =
    {
        FunctionId: FunctionId
        Error: RelationError
        ConflictLoan: LoanId
        Source: Place
        SourceParameterIndex: int option
        Backings: (Place * int option) list
        Carriers: Place list
        Item: Place
        LoanKind: LoanKind
        IssuedAt: PointId
        IssuedLocation: BlockId * int
        /// Where a structured child's Change reservation becomes active (a two-phase borrow);
        /// None for every other loan.
        ActivatedLocation: (BlockId * int) option
        WitnessUse: PointId option
        WitnessUseLocation: (BlockId * int) option
        ConflictAt: PointId
        ConflictLocation: BlockId * int
    }

type BorrowConflictOrigins =
    {
        FunctionOrigin: TextRange option
        InstantiationOrigin: TextRange option
        SourceOrigin: TextRange option
        /// The loan's source is the hidden local of a statement temporary: no parameter,
        /// declaration or pattern binding, holding a value produced in place.
        SourceIsStatementTemporary: bool
        /// Canonical MIR source storage belongs to a lexical scratch allocator.
        SourceIsScratchAllocator: bool
        BackingOrigins: TextRange option list
        ItemOrigin: TextRange option
        IssuedOrigin: TextRange option
        WitnessUseOrigin: TextRange option
        ConflictOrigin: TextRange option
        /// The expression whose value a statement temporary holds (the instruction that stores
        /// it), when the loan's source is one (BORROW-WITNESS-001 T3.3).
        TemporaryOrigin: TextRange option
        /// The temporary's type reaches only builtin storage, views and scalars, so dropping it
        /// later runs no user cleanup code (a bind-the-temporary repair keeps its meaning).
        TemporaryCleanupIsStorageOnly: bool
        /// Where a structured child's Change reservation becomes active (BorrowConflict).
        ActivatedOrigin: TextRange option
        /// The field path of the borrowed place and of the holding carrier below their roots
        /// (`.A.B`, `[0]`), empty when a projection has no single source name (T3.2).
        SourcePath: string
        ItemPath: string
    }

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
    {
        Suspension: SuspensionConflict
        ValueOrigin: TextRange option
        SuspensionOrigin: TextRange option
        /// The nearest later read of the value after the suspension, the use that keeps it live
        /// across it and that a repair must move (BORROW-WITNESS-001 T3.2).
        LaterUseOrigin: TextRange option
        EnclosingFunctionOrigin: TextRange option
    }

/// The fact a raw view or span reconstruction neither derives nor asserts, in the order
/// Provenance checks them (RAW-RECONSTRUCTION-DIAG-001).
type RawReconstructionGap =
    | MissingProvenance
    | MissingBacking
    | MissingInitialization
    | MissingAlignment
    | MissingChangeAccess
    | MissingExtent

/// A user-caused MIR rule that its producer reports without a borrow or suspension witness
/// pair. compiler/diagnostics.md lists each family and its user diagnostic.
type ContractMismatch =
    /// The supplied implementation's result places, then the contract's (joins-gate O5: the
    /// contract's environment is the callable value's, which a named function leaves empty).
    | ResultRelationMismatch of supplied: BoundaryPlace list * contract: BoundaryPlace list
    | RetentionMismatch of BoundaryPlace list
    /// A conformance member backs a result path by an input's allocation that its slot's
    /// contract does not state (decision CONFREF1): the result path, then its sources.
    | BackingMismatch of BoundaryPlace * BoundaryPlace list
    | AccessMismatch of BoundaryAccess
    | UninhabitableCallable of BoundaryPlace list
    | UndeterminedAssociatedRelation

type ContractMismatchWitness =
    { Mismatch: ContractMismatch
      TargetFunction: FunctionId
      CaptureCount: int
      ContractFunction: FunctionId option }

type ArgumentConflictAdvice =
    { HoistTransient: bool
      CopyLookParameter: bool
      WholeRootCapture: bool }

/// Where a value that keeps an allocation's backing is stored or taken (AllocationBackingEscape).
type AllocationBackingEscapeKind =
    /// A body stores a value that keeps one input's allocation backing (a claim retained from
    /// it, an owner moved out of it) into another, Change input outside its stated or inferred
    /// retention (BA8). The violation's SourceLocal is the input whose backing the value keeps.
    /// A store through a write token is never one: its caller retains the inputs it can carry
    /// into the token's referent and checks them there (BorrowIssue.writeTokenRetentions).
    | IntoChangeInput of target: LocalId * sourceMode: PassingMode
    /// A body stores, through a write token, a value that keeps one input's allocation backing
    /// where no retention reaches (rulings BP-R89 to BP-R92): through a token held inside an
    /// aggregate parameter or reached through another token's referent (`tokenPath`, the
    /// token's path below `holder`, such as `V` or `A.B`; `nested` when the store goes through
    /// a token inside that token's referent), or, for a top-level token (empty `tokenPath`), a
    /// value read through a token held inside another parameter. No contract can name a
    /// token's referent (OD2b). SourceLocal is the input whose backing the value keeps.
    | ThroughWriteToken of
        holder: LocalId *
        tokenPath: string *
        nested: bool *
        sourceMode: PassingMode *
        holderMode: PassingMode
    /// A value that keeps a scratch region's allocation backing leaves the body past the
    /// region's end. The violation's SourceLocal is the region's allocator.
    | PastScratchRegion
    /// As PastScratchRegion, where the value reached what leaves through the referent of a
    /// write token passed to a call (BorrowIssue.writeTokenRetentions): the token and the
    /// call's location, named in a related note.
    | RetainedPastScratchRegion of writeToken: LocalId * retainedAt: (BlockId * int)

/// Where a borrowed value escapes to (BorrowedResultEscape, DIAG-003 item 10).
type BorrowEscapeDestination =
    /// A store into the place rooted at this local (a Change input's field, say).
    | EscapesIntoPlace of LocalId
    | EscapesByReturn
    | EscapesByFailure
    /// A producer that does not know the destination (a callback store, a structured child).
    | EscapesUnnamed
    /// Nothing is shown to escape: a reborrow through the value cannot keep the allocation
    /// backing of the place it borrows from (BP-R232), so it is rejected where it is taken.
    | BackingNotKept
    /// A return of a value read out of a view or token local whose own source the recovery
    /// did not trace to the function's inputs (BP-R252's fail-closed element read, BP-R255):
    /// the view local is not what the value outlives.
    | ReturnFromUntracedView

/// What a borrowed-value escape names: the escaping value's local, when known, and its
/// destination.
type BorrowEscapeWitness =
    { Value: LocalId option
      Destination: BorrowEscapeDestination }

[<RequireQualifiedAccess>]
module BorrowEscapeWitness =
    /// A producer that knows neither the value nor the destination.
    let unnamed =
        { Value = None
          Destination = EscapesUnnamed }

type MirSourceRule =
    /// The relation solver found a conflicting loan or access but no
    /// witness pair for it.
    | UnwitnessedBorrowConflict
    /// A value crosses a thread or task boundary without proof of the required crossing fact
    /// (the fact it lacks; the violation's SourceLocal is the crossing value).
    | UnprovenCrossingRequirement of CrossingFact
    /// A borrowed value escapes into storage, a result or a failure without an authenticated
    /// relation to what it borrows from. The violation's SourceLocal, when known, is what it
    /// borrows from (DIAG-003 item 10).
    | BorrowedResultEscape of BorrowEscapeWitness
    /// A value that keeps an allocation's backing (not a borrow: it lends nothing) is stored
    /// or taken where that backing cannot follow (C33, BA8; decision CRS1 retains a Change input's allocation backing only).
    | AllocationBackingEscape of AllocationBackingEscapeKind
    /// A return, failure or Panic exit leaves a scratch block while an owner declared
    /// outside it still holds storage allocated in the region (SEM329 on that exit).
    | ScratchRegionExitHolder
    /// A callable whose captured environment lives in this function's frame escapes into
    /// storage, a result or a failure that outlives the frame (G12).
    | FrameEnvironmentEscape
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
    | ArgumentBorrowConflict of ArgumentConflictAdvice
    /// A use that needs write authority (a Look pass or capture, an exclusive split,
    /// subslice, GetMutChecked or iteration, a store through a MutView) of a write token
    /// the function reached through shared access: a shared downgrade, which cannot
    /// regain write authority (OD2b, BorrowTokenReach).
    | SharedTokenWrite of SharedTokenSource
    /// A return of a body whose stated result relation does not cover what it returns
    /// (P6 of decision BA6, formerly HIR's pinned-relation check). `missingBacking`: every
    /// source the return reaches is listed, but it also depends on the allocation backing of
    /// a listed borrow source that no stated `backed_by` names (review O2).
    | ReturnOutsideStatedRelation of missingBacking: bool
    /// Decision FR1: a fail exit of a body whose stated failure facts do not cover the
    /// payload it fails with, the failure analog of ReturnOutsideStatedRelation.
    /// `ownedCeiling`: the stated failure facts are empty, so the payload must be owned
    /// (the owned-payload ceiling, BP-R245 F4); nothing was listed.
    | FailOutsideStatedRelation of missingBacking: bool * ownedCeiling: bool
    /// Fully resolved shared/exclusive origins cannot reduce on one public result
    /// path. This is unsupported source provenance, not an unavailable summary.
    | IrreducibleResultRelation of InferredRelationFailure
    /// A conformance member, or an interface's default body, whose relation or access
    /// contract does not refine its interface method's (P6 of decision BA6, formerly HIR's
    /// check).
    | ConformanceRelationNotRefined of ContractMismatchWitness
    /// A function or closure coerced to a callable type whose relations or accesses its
    /// contract does not refine (P6 of decision BA6, formerly HIR's check).
    | CallableRelationNotRefined of ContractMismatchWitness
    /// An access of a body outside its stated access summary (P6 of decision BA6,
    /// formerly the binder's check).
    | AccessOutsideStatedSummary
    /// A raw view or span reconstruction whose pointer facts and unsafe assertions do not
    /// prove one required fact (Provenance, RAW-RECONSTRUCTION-DIAG-001).
    | RawReconstructionUnproven of RawReconstructionGap

/// One user-caused rule violation: the function, and the MIR point when the producer knows it.
type MirRuleViolation =
    { Rule: MirSourceRule
      FunctionId: FunctionId
      Location: (BlockId * int) option
      SourceLocal: LocalId option }

/// A rule violation with the source range of its point and of the enclosing function.
type SourcedRuleViolation =
    {
        Violation: MirRuleViolation
        PointOrigin: TextRange option
        SourceOrigin: TextRange option
        /// The violation's source local is a statement temporary (see BorrowConflictOrigins).
        SourceIsStatementTemporary: bool
        /// The Change input an allocation-backing escape stores into (IntoChangeInput), the parameter
        /// holding the write token it stores through (ThroughWriteToken), the write token
        /// a retained scratch escape went through (RetainedPastScratchRegion), or the place a
        /// borrowed value is stored into (BorrowedResultEscape).
        TargetOrigin: TextRange option
        /// The call that retained the value through that write token (RetainedPastScratchRegion).
        RetentionOrigin: TextRange option
        /// The escaping value's declaration (BorrowedResultEscape, DIAG-003 item 10).
        ValueOrigin: TextRange option
        EnclosingFunctionOrigin: TextRange option
        InstantiationOrigin: TextRange option
        TemplateName: string option
        ContractOrigin: TextRange option
        SuppliedContractOrigin: TextRange option
        ContractInputs: (BoundaryRoot * TextRange option) list
    }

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
    { // The binder's semantic context. Its `NextLocal` is the binder's package-wide frontier
      // only: MIR locals are numbered per function (T4.5), and a new MIR local comes from its
      // function's own space (MirFunctionLocals.next).
      Context: SemanticContext
      // Explicit source owners transported from HIR; absent descriptors refuse retained replay.
      SourceCoordinates: BodyReuse.SourceCoordinates
      Phase: MirPhase
      ModuleName: string
      // The package key of native private symbols (HirProgram.IdentityPackage).
      IdentityPackage: string
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      OptionRoles: Map<TypeId, OptionSemanticRoles>
      MainFunctionId: FunctionId option
      EntryFailureReports: Map<FunctionId, EntryFailureReport>
      CExports: (FunctionId * string) list
      RequireExecutableEntry: bool
      Types: MirTypeDefinition list
      StableTypeKeys: Map<TypeId, string>
      // The program's interface keys (HirProgram.StableInterfaceKeys), for instance keys.
      StableInterfaceKeys: Map<InterfaceId, string>
      // Declaration keys transported from HIR; applications use their existing StableKey.
      StableFunctionKeys: Map<FunctionId, FunctionKey>
      TypeTemplates: MirTypeTemplate list
      TypeApplications: MirTypeApplication list
      TypeConstructors: MirTypeConstructor list
      ConstantArguments: SemanticConstantArgument list
      FixedArrays: MirFixedArray list
      FunctionTemplates: MirFunctionTemplate list
      FunctionApplications: MirFunctionApplication list
      ApplicationLocals: MirApplicationLocals list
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
      OperandOrigins: MirOperandOrigin list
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
      // Each body-bearing function's and template's parameter roles as trusted lowering copied
      // them from verified HIR (an `in storage: Allocator` destination is StorageDestination).
      ParameterRoles: Map<FunctionId, ParameterRole list>
      InterfaceDefaults: Map<FunctionId, FunctionId option>
      ConformanceApplications: Map<FunctionId, FunctionId * TypeId list>
      ConformanceBindings: Map<ConformanceId, ConformanceMemberBinding<FunctionId> list>
      FunctionIds: Set<FunctionId>
      TemplateIds: Set<FunctionId>
      ImportedFunctionTemplateIds: Set<FunctionId>
      ImportedOpaqueBodyIds: Set<FunctionId>
      OpaqueAccessRows: Map<FunctionId, MirOpaqueAccess>
      ApplicationIds: Set<FunctionId>
      // Every application's template-to-copy local mapping: captured from the SemanticGeneric
      // rows, extended by instantiation's novel rows, equal to the body's at every phase.
      ApplicationLocals: MirApplicationLocals list
      CanonicalDisjointFunctionIds: Set<FunctionId>
      PrimitiveGenericArities: Map<FunctionId, int>
      InterfaceIds: Set<FunctionId>
      CExports: Map<FunctionId, string>
      // Startup failure reporting is derived and checked once at SemanticGeneric,
      // where the nominal Display selection is observable, and sealed afterwards.
      EntryFailureReports: Map<FunctionId, EntryFailureReport>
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
