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
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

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

    let rec value (mapping: IdentityMapping) block (value': MirValue) : MirValue =
        let recurse = value mapping block
        let many = List.map recurse

        let kind =
            match value'.Kind with
            | MirFloatConstant _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant -> value'.Kind
            | MirConstantParameter typeId -> MirConstantParameter(mapping.Type typeId)
            | MirScalarConstantRecipe term -> MirScalarConstantRecipe(BoundRewrite.scalarTerm mapping term)
            | MirFunctionAddress target -> MirFunctionAddress(mapping.Function target)
            | MirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                MirInterfaceMethodAddress(
                    mapping.Type subject,
                    mapping.Interface interfaceId,
                    mapping.Function target,
                    List.map mapping.Type arguments
                )
            | MirInvokeSuccess source -> MirInvokeSuccess(block source)
            | MirInvokeFailure source -> MirInvokeFailure(block source)
            | MirLoadLocal root -> MirLoadLocal(mapping.Local root)
            | MirScratchAllocator(root, extent) ->
                MirScratchAllocator(mapping.Local root, BoundRewrite.extent mapping extent)
            | MirTransfer(retires, owner, nested) ->
                MirTransfer(retires, Option.map mapping.Cleanup owner, recurse nested)
            | MirPass(index, mode, retires, owner, nested) ->
                MirPass(index, mode, retires, Option.map mapping.Cleanup owner, recurse nested)
            | MirCall(target, values) -> MirCall(mapping.Function target, many values)
            | MirCallableCall(callable, values) -> MirCallableCall(recurse callable, many values)
            | MirClosedThunk(target, captures, result, failure, plan) ->
                MirClosedThunk(
                    mapping.Function target,
                    captures
                    |> List.map (fun (field, captured) -> mapping.Field field, recurse captured),
                    mapping.Type result,
                    Option.map mapping.Type failure,
                    closurePlan mapping plan
                )
            | MirInterfaceCall(subject, interfaceId, target, values, arguments) ->
                MirInterfaceCall(
                    mapping.Type subject,
                    mapping.Interface interfaceId,
                    mapping.Function target,
                    many values,
                    List.map mapping.Type arguments
                )
            | MirOpaquePack(typeId, nested) -> MirOpaquePack(mapping.Type typeId, recurse nested)
            | MirErasedPack(typeId, interfaceId, nested) ->
                MirErasedPack(mapping.Type typeId, mapping.Interface interfaceId, recurse nested)
            | MirUnary(operation, nested) -> MirUnary(unary mapping operation, recurse nested)
            | MirBinary(left, operation, right) -> MirBinary(recurse left, binary mapping operation, recurse right)
            | MirAtomicOperation(operation, plan, values) ->
                MirAtomicOperation(operation, BoundRewrite.atomicPlan mapping plan, many values)
            | MirFloatOperation(operation, values) -> MirFloatOperation(operation, many values)
            | MirIntegerNamed(operation, values) -> MirIntegerNamed(operation, many values)
            | MirStructuredCallbackScope(target, values) ->
                MirStructuredCallbackScope(mapping.Function target, many values)
            | MirProduct(typeId, fields) ->
                MirProduct(
                    mapping.Type typeId,
                    fields |> List.map (fun (field, item) -> mapping.Field field, recurse item)
                )
            | MirFixedArrayValue values -> MirFixedArrayValue(many values)
            | MirFixedArrayRepeat(item, extent) -> MirFixedArrayRepeat(recurse item, BoundRewrite.extent mapping extent)
            | MirField(receiver, field) -> MirField(recurse receiver, mapping.Field field)
            | MirSumCase(typeId, caseId, values) -> MirSumCase(mapping.Type typeId, mapping.Case caseId, many values)
            | MirCaseTest(subject, caseId) -> MirCaseTest(recurse subject, mapping.Case caseId)
            | MirCasePayload(subject, caseId, field, moved) ->
                MirCasePayload(recurse subject, mapping.Case caseId, mapping.Field field, moved)
            | MirAwait nested -> MirAwait(recurse nested)

        { Kind = kind
          Type = mapping.Type value'.Type }

    let instruction (mapping: IdentityMapping) block instruction' =
        let value = value mapping block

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

    let private initialization (mapping: IdentityMapping) block (plan: MirInitializationPlan) =
        { Initializer = mapping.Function plan.Initializer
          Panic = Option.map block plan.Panic }

    let terminator (mapping: IdentityMapping) block terminator' =
        let value = value mapping block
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

    let private runtimeHost (mapping: IdentityMapping) (roles: RuntimeHostSemanticRoles) =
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
    let function' (mapping: IdentityMapping) block (function': MirFunction) =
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
            Blocks =
                function'.Blocks
                |> List.map (fun current ->
                    { Id = block current.Id
                      Instructions = List.map (instruction mapping block) current.Instructions
                      Terminator = Option.map (terminator mapping block) current.Terminator }) }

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
