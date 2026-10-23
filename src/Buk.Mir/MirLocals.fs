// What this file is:
// MirIdentityRename, the total typed identity walk of a MIR function, and MirFunctionLocals,
// the allocation of a function's new locals.
// What it does:
// Rewrites every semantic, function-local and block identity, including nested cleanup and
// constant facts and unsafe source ranges, and derives a function's first free local.
// Why and how:
// MIR locals are numbered per function, so lowering renames each complete function into its own
// space and any later pass that adds a local takes it from that function's space, never from the
// binder's package-wide frontier (`Context.NextLocal`). The renaming is one exhaustive walk over
// the MIR forms; allocation reads the function through it. Semantic leaf shapes use
// BoundRewrite's existing walker. A caller translating retained products supplies total
// mappings; this walker never falls back to the source identity when a mapping refuses it.
// An explicit work stack preserves ordinary depth-first mapping calls. Only the retained
// whole-function entry prepares reference-identity state; it preserves that owner's aliases
// and rejects cycles, without certifying aliases that cross function owners.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics
open System.Collections.Generic

// Lowering and retained-product translation share this exhaustive typed walk. Local-only
// renaming uses BoundRewrite.identity with its local/cleanup callbacks replaced; a complete
// translation supplies every semantic callback and the function-local block mapping.
[<RequireQualifiedAccess>]
module MirIdentityRename =
    let private path (mapping: IdentityMapping) values =
        values
        |> List.map (fun (owner, field) -> mapping.Type owner, mapping.Field field)

    let private place (mapping: IdentityMapping) (place: MirRollbackPlace) =
        { Root = mapping.Local place.Root
          FieldPath = path mapping place.FieldPath
          Type = mapping.Type place.Type }

    let private unary (mapping: IdentityMapping) operation =
        match operation with
        | MirViewFromRaw evidence -> MirViewFromRaw(BoundRewrite.evidence mapping evidence)
        | MirMutViewFromRaw evidence -> MirMutViewFromRaw(BoundRewrite.evidence mapping evidence)
        | MirRetainedCallbackFinish target -> MirRetainedCallbackFinish(mapping.Function target)
        | MirProcessArgumentCount target -> MirProcessArgumentCount(mapping.Function target)
        | MirProcessArgument target -> MirProcessArgument(mapping.Function target)
        | MirFailureSetTest members -> MirFailureSetTest(List.map mapping.Type members)
        | MirNegate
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
        | MirRangeIsEmpty
        | MirRangeTryLength
        | MirRangeIter
        | MirRangeIterNext
        | MirRangeIterRev
        | MirFailureSetCast -> operation

    let private binary (mapping: IdentityMapping) operation =
        match operation with
        | MirSpanFromRaw evidence -> MirSpanFromRaw(BoundRewrite.evidence mapping evidence)
        | MirMutableSpanFromRaw evidence -> MirMutableSpanFromRaw(BoundRewrite.evidence mapping evidence)
        | MirRetainedCallbackStart target -> MirRetainedCallbackStart(mapping.Function target)
        | MirScopeSpawn target -> MirScopeSpawn(mapping.Function target)
        | MirStructuredChildStart target -> MirStructuredChildStart(mapping.Function target)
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
        | MirRangeContains
        | MirRangeIterStepBy
        | MirSpanSlice
        | MirMutableSpanSlice -> operation

    let private origin (mapping: IdentityMapping) =
        function
        | MirRegisteredCleanup id -> MirRegisteredCleanup(mapping.Cleanup id)
        | MirCanonicalLocalCleanup(root, typeId) -> MirCanonicalLocalCleanup(mapping.Local root, mapping.Type typeId)
        | MirCanonicalFieldCleanup(field, typeId) -> MirCanonicalFieldCleanup(mapping.Field field, mapping.Type typeId)
        | MirCanonicalPlaceCleanup rollback -> MirCanonicalPlaceCleanup(place mapping rollback)

    let private action (mapping: IdentityMapping) =
        function
        | MirDeferredThunk(target, captures) ->
            MirDeferredThunk(
                mapping.Function target,
                captures
                |> List.map (fun (captured, mode, typeId, owner) ->
                    mapping.Local captured, mode, mapping.Type typeId, Option.map mapping.Cleanup owner)
            )
        | MirStaticCleanup(root, typeId, target) ->
            MirStaticCleanup(mapping.Local root, mapping.Type typeId, mapping.Function target)
        | MirIntrinsicCleanup(root, typeId, operation) ->
            MirIntrinsicCleanup(mapping.Local root, mapping.Type typeId, unary mapping operation)
        | MirCallableCleanup(root, typeId) -> MirCallableCleanup(mapping.Local root, mapping.Type typeId)
        | MirStaticPlaceCleanup(rollback, target) ->
            MirStaticPlaceCleanup(place mapping rollback, mapping.Function target)
        | MirIntrinsicPlaceCleanup(rollback, operation) ->
            MirIntrinsicPlaceCleanup(place mapping rollback, unary mapping operation)
        | MirCallablePlaceCleanup rollback -> MirCallablePlaceCleanup(place mapping rollback)

    let private closureAction (mapping: IdentityMapping) =
        function
        | MirClosureDeferredThunk(target, captures) ->
            MirClosureDeferredThunk(
                mapping.Function target,
                captures
                |> List.map (fun (field, mode, typeId) -> mapping.Field field, mode, mapping.Type typeId)
            )
        | MirClosureStaticCleanup(field, typeId, target) ->
            MirClosureStaticCleanup(mapping.Field field, mapping.Type typeId, mapping.Function target)
        | MirClosureIntrinsicCleanup(field, typeId, operation) ->
            MirClosureIntrinsicCleanup(mapping.Field field, mapping.Type typeId, unary mapping operation)
        | MirClosureCallableCleanup(field, typeId) ->
            MirClosureCallableCleanup(mapping.Field field, mapping.Type typeId)

    let private closurePlan mapping (plan: MirClosureCleanupPlan) =
        { Origins =
            plan.Origins
            |> List.map (fun (from, todo) -> origin mapping from, closureAction mapping todo)
          Actions = plan.Actions |> List.map (closureAction mapping)
          Reclaims =
            plan.Reclaims
            |> List.map (fun (field, typeId) -> mapping.Field field, mapping.Type typeId) }

    let private cancellation mapping (plan: MirCancellationPlan) =
        { Origins =
            plan.Origins
            |> List.map (fun (from, todo) -> origin mapping from, action mapping todo)
          Actions = plan.Actions |> List.map (action mapping)
          ReclaimOrigins = plan.ReclaimOrigins |> List.map (place mapping)
          Reclaims = plan.Reclaims |> List.map (place mapping) }

    // A staged result is read only after its action completes. Staging mappings as well as
    // children keeps the original depth-first callback order without a CLR frame per value.
    let private step (steps: ResizeArray<unit -> unit>) compute =
        let mutable result = None
        steps.Add(fun () -> result <- Some(compute ()))
        fun () -> Option.get result

    type private ValueTranslation =
        { Values: Dictionary<MirValue, MirValue>
          Active: HashSet<MirValue> }

    let private valueWith
        (sharing: ValueTranslation option)
        (mapping: IdentityMapping)
        block
        (root: MirValue)
        : MirValue =
        let pending = Stack<unit -> unit>()

        let rec schedule (value': MirValue) accept =
            let construct () =
                let steps = ResizeArray<unit -> unit>()

                let recurse nested =
                    let mutable result = None
                    steps.Add(fun () -> schedule nested (fun rewritten -> result <- Some rewritten))
                    fun () -> Option.get result

                let many values =
                    let results = List.map recurse values
                    fun () -> results |> List.map (fun result -> result ())

                let mapped transform input = step steps (fun () -> transform input)

                let kind =
                    match value'.Kind with
                    | MirFloatConstant _
                    | MirInt32Constant _
                    | MirInt64Constant _
                    | MirUnsignedConstant _
                    | MirStringConstant _
                    | MirBooleanConstant _
                    | MirUnitConstant -> fun () -> value'.Kind
                    | MirConstantParameter typeId ->
                        let typeId = mapped mapping.Type typeId
                        fun () -> MirConstantParameter(typeId ())
                    | MirScalarConstantRecipe term ->
                        let term = mapped (BoundRewrite.scalarTerm mapping) term
                        fun () -> MirScalarConstantRecipe(term ())
                    | MirFunctionAddress target ->
                        let target = mapped mapping.Function target
                        fun () -> MirFunctionAddress(target ())
                    | MirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                        let subject = mapped mapping.Type subject
                        let interfaceId = mapped mapping.Interface interfaceId
                        let target = mapped mapping.Function target
                        let arguments = mapped (List.map mapping.Type) arguments
                        fun () -> MirInterfaceMethodAddress(subject (), interfaceId (), target (), arguments ())
                    | MirInvokeSuccess source ->
                        let source = mapped block source
                        fun () -> MirInvokeSuccess(source ())
                    | MirInvokeFailure source ->
                        let source = mapped block source
                        fun () -> MirInvokeFailure(source ())
                    | MirLoadLocal root ->
                        let root = mapped mapping.Local root
                        fun () -> MirLoadLocal(root ())
                    | MirScratchAllocator(root, extent) ->
                        let root = mapped mapping.Local root
                        let extent = mapped (BoundRewrite.extent mapping) extent
                        fun () -> MirScratchAllocator(root (), extent ())
                    | MirTransfer(retires, owner, nested) ->
                        let owner = mapped (Option.map mapping.Cleanup) owner
                        let nested = recurse nested
                        fun () -> MirTransfer(retires, owner (), nested ())
                    | MirPass(index, mode, retires, owner, nested) ->
                        let owner = mapped (Option.map mapping.Cleanup) owner
                        let nested = recurse nested
                        fun () -> MirPass(index, mode, retires, owner (), nested ())
                    | MirCall(target, values) ->
                        let target = mapped mapping.Function target
                        let values = many values
                        fun () -> MirCall(target (), values ())
                    | MirCallableCall(callable, values) ->
                        let callable = recurse callable
                        let values = many values
                        fun () -> MirCallableCall(callable (), values ())
                    | MirClosedThunk(target, captures, result, failure, plan) ->
                        let target = mapped mapping.Function target

                        let captures =
                            captures
                            |> List.map (fun (field, captured) -> mapped mapping.Field field, recurse captured)

                        let result = mapped mapping.Type result
                        let failure = mapped (Option.map mapping.Type) failure
                        let plan = mapped (closurePlan mapping) plan

                        fun () ->
                            MirClosedThunk(
                                target (),
                                captures |> List.map (fun (field, captured) -> field (), captured ()),
                                result (),
                                failure (),
                                plan ()
                            )
                    | MirInterfaceCall(subject, interfaceId, target, values, arguments) ->
                        let subject = mapped mapping.Type subject
                        let interfaceId = mapped mapping.Interface interfaceId
                        let target = mapped mapping.Function target
                        let values = many values
                        let arguments = mapped (List.map mapping.Type) arguments
                        fun () -> MirInterfaceCall(subject (), interfaceId (), target (), values (), arguments ())
                    | MirOpaquePack(typeId, nested) ->
                        let typeId = mapped mapping.Type typeId
                        let nested = recurse nested
                        fun () -> MirOpaquePack(typeId (), nested ())
                    | MirErasedPack(typeId, interfaceId, nested) ->
                        let typeId = mapped mapping.Type typeId
                        let interfaceId = mapped mapping.Interface interfaceId
                        let nested = recurse nested
                        fun () -> MirErasedPack(typeId (), interfaceId (), nested ())
                    | MirUnary(operation, nested) ->
                        let operation = mapped (unary mapping) operation
                        let nested = recurse nested
                        fun () -> MirUnary(operation (), nested ())
                    | MirBinary(left, operation, right) ->
                        let left = recurse left
                        let operation = mapped (binary mapping) operation
                        let right = recurse right
                        fun () -> MirBinary(left (), operation (), right ())
                    | MirAtomicOperation(operation, plan, values) ->
                        let plan = mapped (BoundRewrite.atomicPlan mapping) plan
                        let values = many values
                        fun () -> MirAtomicOperation(operation, plan (), values ())
                    | MirFloatOperation(operation, values) ->
                        let values = many values
                        fun () -> MirFloatOperation(operation, values ())
                    | MirIntegerNamed(operation, values) ->
                        let values = many values
                        fun () -> MirIntegerNamed(operation, values ())
                    | MirStructuredCallbackScope(target, values) ->
                        let target = mapped mapping.Function target
                        let values = many values
                        fun () -> MirStructuredCallbackScope(target (), values ())
                    | MirProduct(typeId, fields) ->
                        let typeId = mapped mapping.Type typeId

                        let fields =
                            fields
                            |> List.map (fun (field, item) -> mapped mapping.Field field, recurse item)

                        fun () -> MirProduct(typeId (), fields |> List.map (fun (field, item) -> field (), item ()))
                    | MirFixedArrayValue values ->
                        let values = many values
                        fun () -> MirFixedArrayValue(values ())
                    | MirFixedArrayRepeat(item, extent) ->
                        let item = recurse item
                        let extent = mapped (BoundRewrite.extent mapping) extent
                        fun () -> MirFixedArrayRepeat(item (), extent ())
                    | MirField(receiver, field) ->
                        let receiver = recurse receiver
                        let field = mapped mapping.Field field
                        fun () -> MirField(receiver (), field ())
                    | MirSumCase(typeId, caseId, values) ->
                        let typeId = mapped mapping.Type typeId
                        let caseId = mapped mapping.Case caseId
                        let values = many values
                        fun () -> MirSumCase(typeId (), caseId (), values ())
                    | MirCaseTest(subject, caseId) ->
                        let subject = recurse subject
                        let caseId = mapped mapping.Case caseId
                        fun () -> MirCaseTest(subject (), caseId ())
                    | MirCasePayload(subject, caseId, field, moved) ->
                        let subject = recurse subject
                        let caseId = mapped mapping.Case caseId
                        let field = mapped mapping.Field field
                        fun () -> MirCasePayload(subject (), caseId (), field (), moved)
                    | MirAwait nested ->
                        let nested = recurse nested
                        fun () -> MirAwait(nested ())

                pending.Push(fun () ->
                    let rewritten =
                        { Kind = kind ()
                          Type = mapping.Type value'.Type }

                    sharing
                    |> Option.iter (fun context ->
                        context.Values.Add(value', rewritten)
                        context.Active.Remove value' |> ignore)

                    accept rewritten)

                for index = steps.Count - 1 downto 0 do
                    pending.Push steps[index]

            match sharing with
            | Some context ->
                match context.Values.TryGetValue value' with
                | true, rewritten -> accept rewritten
                | false, _ ->
                    if not (context.Active.Add value') then
                        invalidOp "cyclic MIR value in retained identity translation"

                    construct ()
            | None -> construct ()

        let mutable result = None
        schedule root (fun rewritten -> result <- Some rewritten)

        while pending.Count > 0 do
            pending.Pop () ()

        Option.get result

    let value mapping block root = valueWith None mapping block root

    let private instructionWith (mapping: IdentityMapping) block value instruction' =
        match instruction' with
        | MirDeclareLocal(root, mutable', typeId) -> MirDeclareLocal(mapping.Local root, mutable', mapping.Type typeId)
        | MirInitializeLocal(root, item) -> MirInitializeLocal(mapping.Local root, value item)
        | MirStoreLocal(root, item) -> MirStoreLocal(mapping.Local root, value item)
        | MirSnapshotLocal(root, item) -> MirSnapshotLocal(mapping.Local root, value item)
        | MirStoreField(root, fields, item) -> MirStoreField(mapping.Local root, path mapping fields, value item)
        | MirEvaluate item -> MirEvaluate(value item)
        | MirRegisterCleanup(id, todo) -> MirRegisterCleanup(mapping.Cleanup id, action mapping todo)
        | MirRunCleanups ids -> MirRunCleanups(List.map mapping.Cleanup ids)
        | MirRetireLocal(root, typeId) -> MirRetireLocal(mapping.Local root, mapping.Type typeId)
        | MirStorageDead root -> MirStorageDead(mapping.Local root)
        | MirReserveArgument(window, item) -> MirReserveArgument(window, value item)
        | MirReleaseArgument _ -> instruction'
        | MirStorageReclaim rollback -> MirStorageReclaim(place mapping rollback)
        | MirCancellationSnapshot(kind, origins, actions, reclaimOrigins, reclaims) ->
            MirCancellationSnapshot(
                kind,
                origins
                |> List.map (fun (from, todo) -> origin mapping from, action mapping todo),
                actions |> List.map (action mapping),
                reclaimOrigins |> List.map (place mapping),
                reclaims |> List.map (place mapping)
            )
        | MirSuspendPoint(index, resume, live, pending, plan, invoke) ->
            MirSuspendPoint(
                index,
                Option.map block resume,
                List.map mapping.Local live,
                List.map mapping.Local pending,
                cancellation mapping plan,
                Option.map (cancellation mapping) invoke
            )

    let instruction mapping block instruction' =
        instructionWith mapping block (value mapping block) instruction'

    let private initialization (mapping: IdentityMapping) block (plan: MirInitializationPlan) =
        { Initializer = mapping.Function plan.Initializer
          Panic = Option.map block plan.Panic }

    let private terminatorWith (mapping: IdentityMapping) block value terminator' =
        let many = List.map value

        match terminator' with
        | MirReturn item -> MirReturn(value item)
        | MirFail item -> MirFail(value item)
        | MirInvoke(target, values, success, failure) ->
            MirInvoke(mapping.Function target, many values, block success, block failure)
        | MirInvokeNoPanic(target, values, success) ->
            MirInvokeNoPanic(mapping.Function target, many values, block success)
        | MirInvokePanic(target, values, success, panic) ->
            MirInvokePanic(mapping.Function target, many values, block success, block panic)
        | MirInvokeFailurePanic(target, values, success, failure, panic) ->
            MirInvokeFailurePanic(mapping.Function target, many values, block success, block failure, block panic)
        | MirCallableInvoke(callable, values, success, failure, panic) ->
            MirCallableInvoke(
                value callable,
                many values,
                block success,
                Option.map block failure,
                Option.map block panic
            )
        | MirInterfaceInvokeNoPanic(subject, interfaceId, target, values, success, arguments) ->
            MirInterfaceInvokeNoPanic(
                mapping.Type subject,
                mapping.Interface interfaceId,
                mapping.Function target,
                many values,
                block success,
                List.map mapping.Type arguments
            )
        | MirInterfaceInvoke(subject, interfaceId, target, values, success, failure, arguments) ->
            MirInterfaceInvoke(
                mapping.Type subject,
                mapping.Interface interfaceId,
                mapping.Function target,
                many values,
                block success,
                block failure,
                List.map mapping.Type arguments
            )
        | MirInterfaceInvokePanic(subject, interfaceId, target, values, success, panic, arguments) ->
            MirInterfaceInvokePanic(
                mapping.Type subject,
                mapping.Interface interfaceId,
                mapping.Function target,
                many values,
                block success,
                block panic,
                List.map mapping.Type arguments
            )
        | MirInterfaceInvokeFailurePanic(subject, interfaceId, target, values, success, failure, panic, arguments) ->
            MirInterfaceInvokeFailurePanic(
                mapping.Type subject,
                mapping.Interface interfaceId,
                mapping.Function target,
                many values,
                block success,
                block failure,
                block panic,
                List.map mapping.Type arguments
            )
        | MirBoxCreate(payload, owner, values, success, failure, plan) ->
            MirBoxCreate(
                mapping.Type payload,
                mapping.Type owner,
                many values,
                block success,
                block failure,
                Option.map (initialization mapping block) plan
            )
        | MirSystemBoxAllocate(payload, owner, values, success, failure, plan) ->
            MirSystemBoxAllocate(
                mapping.Type payload,
                mapping.Type owner,
                many values,
                block success,
                block failure,
                Option.map (initialization mapping block) plan
            )
        | MirListReserve(receiver, capacity, success, failure) ->
            MirListReserve(value receiver, value capacity, block success, block failure)
        | MirSystemListReserve(receiver, capacity, success, failure) ->
            MirSystemListReserve(value receiver, value capacity, block success, block failure)
        | MirSmallListAdd(receiver, item, success, failure) ->
            MirSmallListAdd(value receiver, value item, block success, block failure)
        | MirSmallListSet(receiver, index, item, success, failure) ->
            MirSmallListSet(value receiver, value index, value item, block success, block failure)
        | MirCheckedBinary(left, operation, right, typeId, success, failure) ->
            MirCheckedBinary(
                value left,
                binary mapping operation,
                value right,
                mapping.Type typeId,
                block success,
                block failure
            )
        | MirCheckedBinaryFailure(left,
                                  operation,
                                  right,
                                  typeId,
                                  failureType,
                                  okCase,
                                  errorCase,
                                  success,
                                  failure,
                                  okValue,
                                  errorValue) ->
            MirCheckedBinaryFailure(
                value left,
                binary mapping operation,
                value right,
                mapping.Type typeId,
                mapping.Type failureType,
                mapping.Case okCase,
                mapping.Case errorCase,
                block success,
                block failure,
                Option.map value okValue,
                Option.map value errorValue
            )
        | MirCheckedRefCount(operation, item, typeId, success, failure) ->
            MirCheckedRefCount(operation, value item, mapping.Type typeId, block success, block failure)
        | MirTryResult(item, okCase, success, errorCase, failure) ->
            MirTryResult(value item, mapping.Case okCase, block success, mapping.Case errorCase, block failure)
        | MirBranch(condition, success, failure) -> MirBranch(value condition, block success, block failure)
        | MirGoto target -> MirGoto(block target)
        | MirPanic
        | MirTrap
        | MirUnreachable -> terminator'

    let terminator mapping block terminator' =
        terminatorWith mapping block (value mapping block) terminator'

    let runtimeHost (mapping: IdentityMapping) (roles: RuntimeHostSemanticRoles) =
        { ConfigType = mapping.Type roles.ConfigType
          ConfigRepresentationType = mapping.Type roles.ConfigRepresentationType
          ConfigRepresentationField = mapping.Field roles.ConfigRepresentationField
          WorkerCountField = mapping.Field roles.WorkerCountField
          QueueCapacityField = mapping.Field roles.QueueCapacityField
          FrameCapacityField = mapping.Field roles.FrameCapacityField
          FrameBytesField = mapping.Field roles.FrameBytesField
          RunErrorType = mapping.Type roles.RunErrorType
          StartErrorCase = mapping.Case roles.StartErrorCase
          StartErrorField = mapping.Field roles.StartErrorField
          BodyErrorCase = mapping.Case roles.BodyErrorCase
          BodyErrorField = mapping.Field roles.BodyErrorField
          CapacityErrorCase = mapping.Case roles.CapacityErrorCase
          CapacityErrorField = mapping.Field roles.CapacityErrorField
          PanicErrorCase = mapping.Case roles.PanicErrorCase
          PanicErrorField = mapping.Field roles.PanicErrorField
          CapacityErrorType = mapping.Type roles.CapacityErrorType
          FrameSlotsExhaustedCase = mapping.Case roles.FrameSlotsExhaustedCase
          FrameTooLargeCase = mapping.Case roles.FrameTooLargeCase }

    let private awaitPoint (mapping: IdentityMapping) block (point: MirAwaitPoint) =
        { point with
            BlockId = block point.BlockId
            InvokeBlockId = Option.map block point.InvokeBlockId
            LiveLocals = List.map mapping.Local point.LiveLocals
            PendingLiveLocals = List.map mapping.Local point.PendingLiveLocals
            FrameClosureSites =
                point.FrameClosureSites
                |> List.map (fun site -> { site with Block = block site.Block })
            Cancellation = cancellation mapping point.Cancellation
            InvokeCancellation = Option.map (cancellation mapping) point.InvokeCancellation }

    /// A complete function, including headers and nested semantic metadata. Mapping failures
    /// propagate; retained-product owners handle them as refusal before publishing any product.
    let private functionWith sharing (mapping: IdentityMapping) block (function': MirFunction) =
        let translate = valueWith sharing mapping block

        { function' with
            FunctionId = mapping.Function function'.FunctionId
            BodyId = mapping.Body function'.BodyId
            OwnerTypeId = Option.map mapping.Type function'.OwnerTypeId
            RuntimeHostRoles = Option.map (runtimeHost mapping) function'.RuntimeHostRoles
            AwaitPlan = List.map (awaitPoint mapping block) function'.AwaitPlan
            Parameters =
                function'.Parameters
                |> List.map (fun parameter ->
                    { parameter with
                        LocalId = mapping.Local parameter.LocalId
                        Type = mapping.Type parameter.Type })
            TakeFailureDispositions = BoundRewrite.takeFailures mapping function'.TakeFailureDispositions
            ResultType = mapping.Type function'.ResultType
            FailureType = Option.map mapping.Type function'.FailureType
            ExitSpills = List.map mapping.Local function'.ExitSpills
            Blocks =
                function'.Blocks
                |> List.map (fun current ->
                    { Id = block current.Id
                      Instructions = List.map (instructionWith mapping block translate) current.Instructions
                      Terminator = Option.map (terminatorWith mapping block translate) current.Terminator }) }

    let function' mapping block function' =
        functionWith None mapping block function'

    /// One explicit function owner and one mapping scope. This context preserves aliases
    /// across its actual roots; it cannot certify aliases crossing other function owners.
    let functionWithSharing mapping block function' =
        let sharing =
            { Values = Dictionary<MirValue, MirValue>(HashIdentity.Reference)
              Active = HashSet<MirValue>(HashIdentity.Reference) }

        functionWith (Some sharing) mapping block function'

    let sourcePoint (mapping: IdentityMapping) block (point: MirSourcePoint) =
        { FunctionId = mapping.Function point.FunctionId
          BlockId = block point.BlockId
          Index = point.Index
          Origin = mapping.Range point.Origin }

// MirFunctionLocals owns allocation of new locals in a function. MIR locals are numbered per
// function (PERF-IDENTITY-001 T4.5): a pass that adds a local to a function takes it from that
// function's own space, never from the binder's package-wide frontier (`Context.NextLocal`).
[<RequireQualifiedAccess>]
module MirFunctionLocals =
    /// The first local number above every local the function's parameters, instructions and
    /// terminators name.
    let next (function': MirFunction) =
        let mutable highest = 0

        let observe local =
            highest <- max highest (LocalId.value local)
            local

        let mapping =
            { BoundRewrite.identity with
                Local = observe }

        for parameter in function'.Parameters do
            observe parameter.LocalId |> ignore

        for block in function'.Blocks do
            for instruction in block.Instructions do
                MirIdentityRename.instruction mapping id instruction |> ignore

            block.Terminator
            |> Option.iter (MirIdentityRename.terminator mapping id >> ignore)

        LocalId.create (highest + 1)
