// What this file is:
// The local identities of one MIR function: the one local-renaming owner (MirIdentityRename) and
// the allocation of a function's new locals (MirFunctionLocals) (PERF-IDENTITY-001 T4.5).
// What it does:
// Renames every local and cleanup identity an instruction or terminator names, exhaustively, and
// derives the first free local of a function from what it names.
// Why and how:
// MIR locals are numbered per function, so lowering renames each complete function into its own
// space and any later pass that adds a local takes it from that function's space, never from the
// binder's package-wide frontier (`Context.NextLocal`). The renaming is one exhaustive walk over
// the MIR forms; allocation reads the function through it.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

// Renames the local and cleanup identities of MIR, exhaustively over every form that names
// one: the one local-renaming owner. Lowering uses it to give a guard copy (one per binding
// variant of an alternative) fresh identities for what the guard declares, and to put each
// complete function into its own local numbering (T4.5); MirFunctionLocals reads a function's
// locals through it.
module internal MirIdentityRename =
    let private place local (place: MirRollbackPlace) = { place with Root = local place.Root }

    let private origin local cleanup =
        function
        | MirRegisteredCleanup id -> MirRegisteredCleanup(cleanup id)
        | MirCanonicalLocalCleanup(root, typeId) -> MirCanonicalLocalCleanup(local root, typeId)
        | MirCanonicalFieldCleanup(field, typeId) -> MirCanonicalFieldCleanup(field, typeId)
        | MirCanonicalPlaceCleanup rollback -> MirCanonicalPlaceCleanup(place local rollback)

    let private action local cleanup =
        function
        | MirDeferredThunk(target, captures) ->
            MirDeferredThunk(
                target,
                captures
                |> List.map (fun (captured, mode, typeId, owner) ->
                    local captured, mode, typeId, Option.map cleanup owner)
            )
        | MirStaticCleanup(root, typeId, target) -> MirStaticCleanup(local root, typeId, target)
        | MirIntrinsicCleanup(root, typeId, operation) -> MirIntrinsicCleanup(local root, typeId, operation)
        | MirCallableCleanup(root, typeId) -> MirCallableCleanup(local root, typeId)
        | MirStaticPlaceCleanup(rollback, target) -> MirStaticPlaceCleanup(place local rollback, target)
        | MirIntrinsicPlaceCleanup(rollback, operation) -> MirIntrinsicPlaceCleanup(place local rollback, operation)
        | MirCallablePlaceCleanup rollback -> MirCallablePlaceCleanup(place local rollback)

    let private cancellation local cleanup (plan: MirCancellationPlan) =
        { Origins =
            plan.Origins
            |> List.map (fun (from, todo) -> origin local cleanup from, action local cleanup todo)
          Actions = plan.Actions |> List.map (action local cleanup)
          ReclaimOrigins = plan.ReclaimOrigins |> List.map (place local)
          Reclaims = plan.Reclaims |> List.map (place local) }

    let rec value local cleanup (value': MirValue) : MirValue =
        let recurse = value local cleanup
        let many = List.map recurse

        let kind =
            match value'.Kind with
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
            | MirInvokeSuccess _
            | MirInvokeFailure _ -> value'.Kind
            | MirLoadLocal root -> MirLoadLocal(local root)
            | MirScratchAllocator(root, extent) -> MirScratchAllocator(local root, extent)
            | MirTransfer(retires, owner, nested) -> MirTransfer(retires, Option.map cleanup owner, recurse nested)
            | MirPass(index, mode, retires, owner, nested) ->
                MirPass(index, mode, retires, Option.map cleanup owner, recurse nested)
            | MirCall(target, values) -> MirCall(target, many values)
            | MirCallableCall(callable, values) -> MirCallableCall(recurse callable, many values)
            | MirClosedThunk(target, captures, result, failure, plan) ->
                MirClosedThunk(
                    target,
                    captures |> List.map (fun (field, captured) -> field, recurse captured),
                    result,
                    failure,
                    { plan with
                        Origins = plan.Origins |> List.map (fun (from, todo) -> origin local cleanup from, todo) }
                )
            | MirInterfaceCall(subject, interfaceId, target, values, arguments) ->
                MirInterfaceCall(subject, interfaceId, target, many values, arguments)
            | MirOpaquePack(typeId, nested) -> MirOpaquePack(typeId, recurse nested)
            | MirErasedPack(typeId, interfaceId, nested) -> MirErasedPack(typeId, interfaceId, recurse nested)
            | MirUnary(operation, nested) -> MirUnary(operation, recurse nested)
            | MirBinary(left, operation, right) -> MirBinary(recurse left, operation, recurse right)
            | MirAtomicOperation(operation, plan, values) -> MirAtomicOperation(operation, plan, many values)
            | MirFloatOperation(operation, values) -> MirFloatOperation(operation, many values)
            | MirIntegerNamed(operation, values) -> MirIntegerNamed(operation, many values)
            | MirStructuredCallbackScope(target, values) -> MirStructuredCallbackScope(target, many values)
            | MirProduct(typeId, fields) ->
                MirProduct(typeId, fields |> List.map (fun (field, item) -> field, recurse item))
            | MirFixedArrayValue values -> MirFixedArrayValue(many values)
            | MirFixedArrayRepeat(item, extent) -> MirFixedArrayRepeat(recurse item, extent)
            | MirField(receiver, field) -> MirField(recurse receiver, field)
            | MirSumCase(typeId, caseId, values) -> MirSumCase(typeId, caseId, many values)
            | MirCaseTest(subject, caseId) -> MirCaseTest(recurse subject, caseId)
            | MirCasePayload(subject, caseId, field, moved) -> MirCasePayload(recurse subject, caseId, field, moved)
            | MirAwait nested -> MirAwait(recurse nested)

        { value' with Kind = kind }

    let instruction local cleanup instruction' =
        let value = value local cleanup

        match instruction' with
        | MirDeclareLocal(root, mutable', typeId) -> MirDeclareLocal(local root, mutable', typeId)
        | MirInitializeLocal(root, item) -> MirInitializeLocal(local root, value item)
        | MirStoreLocal(root, item) -> MirStoreLocal(local root, value item)
        | MirSnapshotLocal(root, item) -> MirSnapshotLocal(local root, value item)
        | MirStoreField(root, path, item) -> MirStoreField(local root, path, value item)
        | MirEvaluate item -> MirEvaluate(value item)
        | MirRegisterCleanup(id, todo) -> MirRegisterCleanup(cleanup id, action local cleanup todo)
        | MirRunCleanups ids -> MirRunCleanups(List.map cleanup ids)
        | MirRetireLocal(root, typeId) -> MirRetireLocal(local root, typeId)
        | MirStorageDead root -> MirStorageDead(local root)
        | MirReserveArgument(window, item) -> MirReserveArgument(window, value item)
        | MirReleaseArgument _ -> instruction'
        | MirStorageReclaim rollback -> MirStorageReclaim(place local rollback)
        | MirCancellationSnapshot(kind, origins, actions, reclaimOrigins, reclaims) ->
            MirCancellationSnapshot(
                kind,
                origins
                |> List.map (fun (from, todo) -> origin local cleanup from, action local cleanup todo),
                actions |> List.map (action local cleanup),
                reclaimOrigins |> List.map (place local),
                reclaims |> List.map (place local)
            )
        | MirSuspendPoint(index, resume, live, pending, plan, invoke) ->
            MirSuspendPoint(
                index,
                resume,
                List.map local live,
                List.map local pending,
                cancellation local cleanup plan,
                Option.map (cancellation local cleanup) invoke
            )

    let terminator local cleanup terminator' =
        let value = value local cleanup
        let many = List.map value

        match terminator' with
        | MirReturn item -> MirReturn(value item)
        | MirFail item -> MirFail(value item)
        | MirInvoke(target, values, success, failure) -> MirInvoke(target, many values, success, failure)
        | MirInvokeNoPanic(target, values, success) -> MirInvokeNoPanic(target, many values, success)
        | MirInvokePanic(target, values, success, panic) -> MirInvokePanic(target, many values, success, panic)
        | MirInvokeFailurePanic(target, values, success, failure, panic) ->
            MirInvokeFailurePanic(target, many values, success, failure, panic)
        | MirCallableInvoke(callable, values, success, failure, panic) ->
            MirCallableInvoke(value callable, many values, success, failure, panic)
        | MirInterfaceInvokeNoPanic(subject, interfaceId, target, values, success, arguments) ->
            MirInterfaceInvokeNoPanic(subject, interfaceId, target, many values, success, arguments)
        | MirInterfaceInvoke(subject, interfaceId, target, values, success, failure, arguments) ->
            MirInterfaceInvoke(subject, interfaceId, target, many values, success, failure, arguments)
        | MirInterfaceInvokePanic(subject, interfaceId, target, values, success, panic, arguments) ->
            MirInterfaceInvokePanic(subject, interfaceId, target, many values, success, panic, arguments)
        | MirInterfaceInvokeFailurePanic(subject, interfaceId, target, values, success, failure, panic, arguments) ->
            MirInterfaceInvokeFailurePanic(
                subject,
                interfaceId,
                target,
                many values,
                success,
                failure,
                panic,
                arguments
            )
        | MirBoxCreate(payload, owner, values, success, failure, plan) ->
            MirBoxCreate(payload, owner, many values, success, failure, plan)
        | MirSystemBoxAllocate(payload, owner, values, success, failure, plan) ->
            MirSystemBoxAllocate(payload, owner, many values, success, failure, plan)
        | MirListReserve(receiver, capacity, success, failure) ->
            MirListReserve(value receiver, value capacity, success, failure)
        | MirSystemListReserve(receiver, capacity, success, failure) ->
            MirSystemListReserve(value receiver, value capacity, success, failure)
        | MirSmallListAdd(receiver, item, success, failure) ->
            MirSmallListAdd(value receiver, value item, success, failure)
        | MirSmallListSet(receiver, index, item, success, failure) ->
            MirSmallListSet(value receiver, value index, value item, success, failure)
        | MirCheckedBinary(left, operation, right, typeId, success, failure) ->
            MirCheckedBinary(value left, operation, value right, typeId, success, failure)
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
                operation,
                value right,
                typeId,
                failureType,
                okCase,
                errorCase,
                success,
                failure,
                Option.map value okValue,
                Option.map value errorValue
            )
        | MirCheckedRefCount(operation, item, typeId, success, failure) ->
            MirCheckedRefCount(operation, value item, typeId, success, failure)
        | MirTryResult(item, okCase, success, errorCase, failure) ->
            MirTryResult(value item, okCase, success, errorCase, failure)
        | MirBranch(condition, success, failure) -> MirBranch(value condition, success, failure)
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> terminator'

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

        for parameter in function'.Parameters do
            observe parameter.LocalId |> ignore

        for block in function'.Blocks do
            for instruction in block.Instructions do
                MirIdentityRename.instruction observe id instruction |> ignore

            block.Terminator
            |> Option.iter (MirIdentityRename.terminator observe id >> ignore)

        LocalId.create (highest + 1)
