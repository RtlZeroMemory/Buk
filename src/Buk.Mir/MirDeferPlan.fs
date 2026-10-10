// What this file is:
// MirDeferPlan owns the cleanup-exit plan of one MIR body (PERF-VERIFY-001 T3.2): which
// registered cleanup runs at which site, in which order, and the cleanup stack the
// cancellation snapshots and closure cleanup plans read.
// What it does:
// Walks a body that still registers cleanups (`MirRegisterCleanup`, `MirRunCleanups`)
// once: it threads the active cleanup stack through every block, value and terminator in
// evaluation order (disarming the cleanups that passes and transfers carry), records every
// execution at a `MirRunCleanups` instruction and at a fail or panic unwind, the stack
// before each await-bearing value, at each closure and around each terminator, and the
// first MIR049/MIR052/MIR019 problem.
// Why and how:
// One producer serves both readers (ruling R10, R29): the SemanticGeneric borrow solve
// models each planned execution in its Primitive call form at its site
// (BorrowAccesses), and MirTransforms.expandDefers rewrites the Specialized body from
// the plan instead of deriving the stack again. The plan is a pure function of the body;
// it is recomputed where it is consumed.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirDeferPlan =
    /// The registered cleanups active at a point, innermost first.
    type CleanupStack = (CleanupId * MirCleanupAction) list

    /// Where planned executions run: at the `MirRunCleanups` instruction of that index, or
    /// before a fail or panic terminator that unwinds the whole active stack.
    [<RequireQualifiedAccess>]
    type DeferSite =
        | RunAt of int
        | Unwind

    /// One planned execution: the registered cleanup, its action (a deferred thunk with its
    /// captures, or a static, intrinsic or callable cleanup) and its order at its site.
    type DeferExecution =
        { Cleanup: CleanupId
          Action: MirCleanupAction
          Order: int }

    /// The stacks around one block's terminator: before its values are evaluated, after
    /// them, and the stack a small-list failure edge receives.
    type TerminatorStacks =
        { Before: CleanupStack
          After: CleanupStack }

    type DeferPlan =
        {
            Executions: Map<BlockId * DeferSite, DeferExecution list>
            /// The stack before each instruction (index) or terminator (index = instruction
            /// count) whose values await outside an invoke-linked block.
            AwaitSites: Map<BlockId * int, CleanupStack>
            /// The stack at each closure, by block, position and closure ordinal in the
            /// position's evaluation order.
            Closures: Map<BlockId * int * int, CleanupStack>
            Terminators: Map<BlockId, TerminatorStacks>
            /// The positions whose values carry a transfer, a cleanup-bearing pass or a closure:
            /// the only values defer expansion rewrites.
            Rewrites: Set<BlockId * int>
            Problem: string option
        }

    /// Whether a body registers a cleanup at all; a body that does not has an empty plan
    /// apart from disarm problems, which defer expansion reports.
    let registersCleanups (function': MirFunction) =
        function'.Blocks
        |> List.exists (fun block ->
            block.Instructions
            |> List.exists (fun instruction -> instruction.IsMirRegisterCleanup))

    /// The value Primitive MIR evaluates for one execution (MirTransforms.expandDefers): a
    /// deferred thunk called with its captures, a static cleanup called with its owner, an
    /// intrinsic cleanup (a storage owner stays live for its reclaim, WC-18) and a callable
    /// discharge. A field-qualified registered cleanup has none (MIR052).
    let callForm (unitType: TypeId) (storageOwner: TypeId -> bool) (action: MirCleanupAction) =
        let load local typeId =
            { Kind = MirLoadLocal local
              Type = typeId }

        match action with
        | MirDeferredThunk(target, captures) ->
            let arguments =
                captures
                |> List.mapi (fun index (local, mode, typeId, _) ->
                    { Kind = MirPass(index, mode, (mode = Take), None, load local typeId)
                      Type = typeId })

            Some
                { Kind = MirCall(target, arguments)
                  Type = unitType }
        | MirStaticCleanup(owner, ownerType, target) ->
            Some
                { Kind =
                    MirCall(
                        target,
                        [ { Kind = MirPass(0, Take, true, None, load owner ownerType)
                            Type = ownerType } ]
                    )
                  Type = unitType }
        | MirIntrinsicCleanup(owner, ownerType, operation) ->
            let operand =
                if storageOwner ownerType then
                    load owner ownerType
                else
                    { Kind = MirTransfer(true, None, load owner ownerType)
                      Type = ownerType }

            Some
                { Kind = MirUnary(operation, operand)
                  Type = unitType }
        | MirCallableCleanup(owner, ownerType) ->
            Some
                { Kind =
                    MirUnary(
                        MirCallableDischarge,
                        { Kind = MirTransfer(true, None, load owner ownerType)
                          Type = ownerType }
                    )
                  Type = unitType }
        | MirStaticPlaceCleanup _
        | MirIntrinsicPlaceCleanup _
        | MirCallablePlaceCleanup _ -> None

    // An aggregate element's transfer is its own move, which no enclosing passing form records:
    // it stays visible so storage reclaim retires the moved owner exactly once (the aggregate
    // reclaims it field by field).
    let private rewriteElements (rewrite: bool -> MirValue -> MirValue) (values: MirValue list) =
        values |> List.map (rewrite true)

    // The plan disarmed every cleanup the arguments carry; the rewrite drops the ids (the plan
    // reports an argument without a passing form, MIR019).
    let private rewritePasses (rewrite: bool -> MirValue -> MirValue) (arguments: MirValue list) =
        arguments
        |> List.map (fun (argument: MirValue) ->
            match argument.Kind with
            | MirPass(index, mode, retires, _, passed) ->
                { argument with
                    Kind = MirPass(index, mode, retires, None, rewrite false passed) }
            | _ -> argument)

    /// One value node as defer expansion rewrites it (MirTransforms.expandDefers), the one owner
    /// of which transfers Primitive MIR keeps: cleanup ids are dropped, and a transfer is kept
    /// only where `preserve` holds (a stored, returned or element value, or the operand of an
    /// operation that consumes it); `rewrite` rewrites each child with the context this node
    /// gives it. A closure keeps its captures' transfers; its cleanup plan is the caller's.
    let rewriteNode (rewrite: bool -> MirValue -> MirValue) (preserve: bool) (value: MirValue) : MirValue =
        let rewriteElements = rewriteElements rewrite
        let rewriteArguments = rewritePasses rewrite

        match value.Kind with
        | MirCall(target, arguments) ->
            { value with
                Kind = MirCall(target, rewriteArguments arguments) }
        | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
            { value with
                Kind = MirInterfaceCall(subject, interfaceId, target, rewriteArguments arguments, interfaceArguments) }
        | MirCallableCall(callable, arguments) ->
            let callable = rewriteArguments [ callable ]

            { value with
                Kind = MirCallableCall(callable.Head, rewriteArguments arguments) }
        | MirTransfer(retires, _, nested) ->
            let nested = rewrite preserve nested

            if preserve then
                { value with
                    Kind = MirTransfer(retires, None, nested) }
            else
                nested
        | MirPass(index, mode, retires, _, nested) ->
            { value with
                Kind = MirPass(index, mode, retires, None, rewrite preserve nested) }
        | MirAwait nested ->
            { value with
                Kind = MirAwait(rewrite preserve nested) }
        | MirUnary((MirListIntoIter | MirSmallListIntoIter | MirBoxIntoInner | MirFailureSetCast | MirSharedRelease | MirWeakRelease as operation),
                   nested) ->
            { value with
                Kind = MirUnary(operation, rewrite true nested) }
        | MirUnary(operation, nested) ->
            { value with
                Kind = MirUnary(operation, rewrite preserve nested) }
        | MirField(nested, field) ->
            { value with
                Kind = MirField(rewrite preserve nested, field) }
        | MirCaseTest(nested, caseId) ->
            { value with
                Kind = MirCaseTest(rewrite preserve nested, caseId) }
        | MirCasePayload(nested, caseId, fieldId, consuming) ->
            { value with
                Kind = MirCasePayload(rewrite preserve nested, caseId, fieldId, consuming) }
        | MirSumCase(typeId, caseId, values) ->
            { value with
                Kind = MirSumCase(typeId, caseId, rewriteElements values) }
        | MirBinary(left, MirFixedArrayIntoIter, right) ->
            let left = rewrite true left

            { value with
                Kind = MirBinary(left, MirFixedArrayIntoIter, rewrite false right) }
        | MirBinary(left, operation, right) ->
            let left = rewrite preserve left

            { value with
                Kind = MirBinary(left, operation, rewrite preserve right) }
        | MirProduct(typeId, fields) ->
            { value with
                Kind = MirProduct(typeId, fields |> List.map (fun (field, value) -> field, rewrite true value)) }
        | MirFixedArrayValue values ->
            { value with
                Kind = MirFixedArrayValue(rewriteElements values) }
        | MirFixedArrayRepeat(item, length) ->
            { value with
                Kind = MirFixedArrayRepeat(rewrite true item, length) }
        | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
            { value with
                Kind =
                    MirClosedThunk(
                        target,
                        captures |> List.map (fun (field, capture) -> field, rewrite true capture),
                        resultType,
                        failureType,
                        cleanup
                    ) }
        | _ -> value

    /// Whether defer expansion keeps the transfers of an evaluated value: only a bare transfer
    /// of a local, which retires it.
    let evaluationKeepsTransfer (value: MirValue) =
        match value.Kind with
        | MirTransfer(true, None, { Kind = MirLoadLocal _ }) -> true
        | _ -> false

    let private rewriteArguments functionId unitType rewrite (arguments: MirValue list) =
        rewrite
            false
            { Kind = MirCall(functionId, arguments)
              Type = unitType }
        |> fun (value: MirValue) ->
            match value.Kind with
            | MirCall(_, arguments) -> arguments
            | _ -> arguments

    let private rewriteStorageArguments functionId unitType rewrite (arguments: MirValue list) =
        match arguments with
        | [ count; allocator; discharge; ({ Kind = MirCall _ } as initialize) ] ->
            let arguments =
                rewriteArguments functionId unitType rewrite [ count; allocator; discharge ]

            arguments @ [ rewrite false initialize ]
        | _ -> rewriteArguments functionId unitType rewrite arguments

    /// A terminator as defer expansion rewrites it: every operand through `rewrite`, with
    /// whether its transfers are kept (an exit value and an added list element keep them).
    let rewriteTerminator functionId unitType (rewrite: bool -> MirValue -> MirValue) =
        let rewriteArguments = rewriteArguments functionId unitType rewrite
        let rewriteStorageArguments = rewriteStorageArguments functionId unitType rewrite

        function
        | Some(MirReturn value) -> Some(MirReturn(rewrite true value))
        | Some(MirFail value) -> Some(MirFail(rewrite true value))
        | Some(MirInvoke(target, arguments, success, failure)) ->
            Some(MirInvoke(target, rewriteArguments arguments, success, failure))
        | Some(MirInvokeNoPanic(target, arguments, success)) ->
            Some(MirInvokeNoPanic(target, rewriteArguments arguments, success))
        | Some(MirInvokePanic(target, arguments, success, panic)) ->
            Some(MirInvokePanic(target, rewriteArguments arguments, success, panic))
        | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) ->
            Some(MirInvokeFailurePanic(target, rewriteArguments arguments, success, failure, panic))
        | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) ->
            let callable = rewrite false callable
            Some(MirCallableInvoke(callable, rewriteArguments arguments, success, failure, panic))
        | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, success, failure, interfaceArguments)) ->
            Some(
                MirInterfaceInvoke(
                    subject,
                    interfaceId,
                    target,
                    rewriteArguments arguments,
                    success,
                    failure,
                    interfaceArguments
                )
            )
        | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, success, interfaceArguments)) ->
            Some(
                MirInterfaceInvokeNoPanic(
                    subject,
                    interfaceId,
                    target,
                    rewriteArguments arguments,
                    success,
                    interfaceArguments
                )
            )
        | Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, success, panic, interfaceArguments)) ->
            Some(
                MirInterfaceInvokePanic(
                    subject,
                    interfaceId,
                    target,
                    rewriteArguments arguments,
                    success,
                    panic,
                    interfaceArguments
                )
            )
        | Some(MirInterfaceInvokeFailurePanic(subject,
                                              interfaceId,
                                              target,
                                              arguments,
                                              success,
                                              failure,
                                              panic,
                                              interfaceArguments)) ->
            Some(
                MirInterfaceInvokeFailurePanic(
                    subject,
                    interfaceId,
                    target,
                    rewriteArguments arguments,
                    success,
                    failure,
                    panic,
                    interfaceArguments
                )
            )
        | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure, initialization)) ->
            Some(
                MirBoxCreate(payloadType, boxType, rewriteStorageArguments arguments, success, failure, initialization)
            )
        | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure, initialization)) ->
            Some(
                MirSystemBoxAllocate(
                    payloadType,
                    boxType,
                    rewriteStorageArguments arguments,
                    success,
                    failure,
                    initialization
                )
            )
        | Some(MirListReserve(receiver, additional, success, failure)) ->
            let receiver = rewrite false receiver
            Some(MirListReserve(receiver, rewrite false additional, success, failure))
        | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
            let receiver = rewrite false receiver
            Some(MirSystemListReserve(receiver, rewrite false additional, success, failure))
        | Some(MirSmallListAdd(receiver, value, success, failure)) ->
            let receiver = rewrite false receiver
            Some(MirSmallListAdd(receiver, rewrite true value, success, failure))
        | Some(MirSmallListSet(receiver, index, value, success, failure)) ->
            let receiver = rewrite false receiver
            let index = rewrite false index
            Some(MirSmallListSet(receiver, index, rewrite true value, success, failure))
        | Some(MirCheckedBinary(left, operation, right, resultType, success, panic)) ->
            let left = rewrite false left

            Some(
                MirCheckedBinary(
                    left,
                    operation,
                    rewrite (operation = MirListAddReserved) right,
                    resultType,
                    success,
                    panic
                )
            )
        | Some(MirCheckedBinaryFailure(left,
                                       operation,
                                       right,
                                       resultType,
                                       failureType,
                                       outOfBounds,
                                       duplicate,
                                       success,
                                       failure,
                                       bounds,
                                       distinct)) ->
            let left = rewrite false left
            let right = rewrite false right
            let bounds = bounds |> Option.map (rewrite false)
            let distinct = distinct |> Option.map (rewrite false)

            Some(
                MirCheckedBinaryFailure(
                    left,
                    operation,
                    right,
                    resultType,
                    failureType,
                    outOfBounds,
                    duplicate,
                    success,
                    failure,
                    bounds,
                    distinct
                )
            )
        | Some(MirCheckedRefCount(operation, operand, resultType, success, panic)) ->
            Some(MirCheckedRefCount(operation, rewrite false operand, resultType, success, panic))
        | Some(MirTryResult(value, okCase, success, errorCase, failure)) ->
            Some(MirTryResult(rewrite false value, okCase, success, errorCase, failure))
        | Some(MirBranch(condition, yes, no)) -> Some(MirBranch(rewrite false condition, yes, no))
        | terminator -> terminator

    /// The body with every position the plan rewrites (`Rewrites`) holding the values Primitive
    /// MIR evaluates there: transfers dropped where expansion drops them, cleanup ids dropped.
    /// Registrations and runs stay, so every position keeps its index; a closure keeps its
    /// cleanup plan. Storage reclaim plans a body before expansion over these values.
    let expandedValues (checkWork: unit -> unit) unitType (plan: DeferPlan) (function': MirFunction) =
        let rec expanded preserve value =
            checkWork ()
            rewriteNode expanded preserve value

        let rewriteTerminator = rewriteTerminator function'.FunctionId unitType

        { function' with
            Blocks =
                function'.Blocks
                |> List.map (fun block ->
                    let rewrites index =
                        plan.Rewrites.Contains((block.Id, index))

                    { block with
                        Instructions =
                            block.Instructions
                            |> List.mapi (fun index instruction ->
                                if rewrites index then
                                    match instruction with
                                    | MirSnapshotLocal(local, value) -> MirSnapshotLocal(local, expanded true value)
                                    | MirInitializeLocal(local, value) ->
                                        MirInitializeLocal(local, expanded true value)
                                    | MirStoreLocal(local, value) -> MirStoreLocal(local, expanded true value)
                                    | MirStoreField(local, path, value) ->
                                        MirStoreField(local, path, expanded true value)
                                    | MirEvaluate value -> MirEvaluate(expanded (evaluationKeepsTransfer value) value)
                                    | MirDeclareLocal _
                                    | MirRegisterCleanup _
                                    | MirRunCleanups _
                                    | MirRetireLocal _
                                    | MirStorageDead _
                                    | MirReserveArgument _
                                    | MirReleaseArgument _
                                    | MirStorageReclaim _
                                    | MirCancellationSnapshot _
                                    | MirSuspendPoint _ -> instruction
                                else
                                    instruction)
                        Terminator =
                            if rewrites block.Instructions.Length then
                                rewriteTerminator expanded block.Terminator
                            else
                                block.Terminator }) }

    /// The values of each site's planned executions as Primitive MIR evaluates them, by site
    /// position: a `MirRunCleanups` instruction's index, or the instruction count for an
    /// unwinding exit. A field-qualified registered cleanup has none (its problem is the plan's).
    let executionValues
        (checkWork: unit -> unit)
        unitType
        (storageOwner: TypeId -> bool)
        (plan: DeferPlan)
        (function': MirFunction)
        =
        let lengths =
            function'.Blocks
            |> List.map (fun block -> block.Id, block.Instructions.Length)
            |> Map.ofList

        plan.Executions
        |> Map.toList
        |> List.map (fun ((blockId, site), executions) ->
            let index =
                match site with
                | DeferSite.RunAt index -> index
                | DeferSite.Unwind -> lengths[blockId]

            (blockId, index),
            executions
            |> List.choose (fun execution ->
                checkWork ()
                callForm unitType storageOwner execution.Action))
        |> Map.ofList

    let private successors terminator =
        match terminator with
        | Some(MirInvoke(_, _, success, failure))
        | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _)) -> [ success; failure ]
        | Some(MirBoxCreate(_, _, _, success, failure, initialization))
        | Some(MirSystemBoxAllocate(_, _, _, success, failure, initialization)) ->
            MirInitializationPlan.successors success failure initialization
        | Some(MirListReserve(_, _, success, failure))
        | Some(MirSystemListReserve(_, _, success, failure))
        | Some(MirSmallListAdd(_, _, success, failure))
        | Some(MirSmallListSet(_, _, _, success, failure))
        | Some(MirCheckedBinary(_, _, _, _, success, failure))
        | Some(MirCheckedBinaryFailure(_, _, _, _, _, _, _, success, failure, _, _))
        | Some(MirCheckedRefCount(_, _, _, success, failure))
        | Some(MirTryResult(_, _, success, _, failure))
        | Some(MirBranch(_, success, failure)) -> [ success; failure ]
        | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
        | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, _)) -> [ success ]
        | Some(MirInvokePanic(_, _, success, panic))
        | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, _)) -> [ success; panic ]
        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
        | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, _)) -> [ success; failure; panic ]
        | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
            success :: (failure |> Option.toList) @ (panic |> Option.toList)
        | Some(MirGoto target) -> [ target ]
        | _ -> []

    let private awaits (value: MirValue) =
        MirAsync.containsAwait value && (MirAsync.invokeBlock value).IsNone

    // The walk's products and its first problem; one per plan.
    type private PlanState =
        { CheckWork: unit -> unit
          Blocks: Map<BlockId, MirBlock>
          Incoming: Dictionary<BlockId, CleanupStack>
          Queue: Queue<BlockId>
          Executions: Dictionary<BlockId * DeferSite, ResizeArray<DeferExecution>>
          AwaitSites: Dictionary<BlockId * int, CleanupStack>
          Closures: Dictionary<BlockId * int * int, CleanupStack>
          Terminators: Dictionary<BlockId, TerminatorStacks>
          Rewrites: HashSet<BlockId * int>
          // The closure ordinal of each position, in evaluation order across its values.
          Ordinals: Dictionary<BlockId * int, int>
          mutable Problem: string option }

    // One position's walk: its closure ordinal and whether defer expansion rewrites it.
    type private PositionWalk =
        { Block: BlockId
          Position: int
          mutable Ordinal: int
          mutable Rewritten: bool }

    // One block's walk: the active stack and the cleanups a thunk's captures disarmed.
    type private BlockWalk =
        { Current: MirBlock
          mutable Stack: CleanupStack
          mutable Disarmed: Set<CleanupId> }

    let private merge (state: PlanState) target stack =
        match state.Incoming.TryGetValue target with
        | true, known when known <> stack -> state.Problem <- Some "MIR049 defer stack mismatch"
        | true, _ -> ()
        | _ ->
            state.Incoming[target] <- stack
            state.Queue.Enqueue target

    let private disarm (state: PlanState) (stack: CleanupStack) cleanupId =
        if stack |> List.exists (fun (id, _) -> id = cleanupId) then
            stack |> List.filter (fun (id, _) -> id <> cleanupId)
        else
            state.Problem <- Some "MIR052 invalid cleanup disarm"
            stack

    // The stack effect of one value in defer expansion's evaluation order
    // (MirTransforms.expandDefers rewrites the same nodes in the same order).
    let rec private walkValue (state: PlanState) (walk: PositionWalk) (stack: CleanupStack) (value: MirValue) =
        state.CheckWork()

        match value.Kind with
        | MirCall(_, arguments)
        | MirInterfaceCall(_, _, _, arguments, _) -> List.fold (passArgument state walk) stack arguments
        | MirCallableCall(callable, arguments) ->
            List.fold (passArgument state walk) (passArgument state walk stack callable) arguments
        | MirTransfer(_, cleanup, nested) ->
            walk.Rewritten <- true
            let stack = walkValue state walk stack nested
            cleanup |> Option.map (disarm state stack) |> Option.defaultValue stack
        | MirPass _ -> passArgument state walk stack value
        | MirAwait nested
        | MirUnary(_, nested)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _, _) -> walkValue state walk stack nested
        | MirSumCase(_, _, values)
        | MirFixedArrayValue values -> List.fold (walkValue state walk) stack values
        | MirClosedThunk(_, captures, _, _, _) ->
            walk.Rewritten <- true
            state.Closures[(walk.Block, walk.Position, walk.Ordinal)] <- stack
            walk.Ordinal <- walk.Ordinal + 1

            captures
            |> List.fold (fun stack (_, capture) -> walkValue state walk stack capture) stack
        | MirBinary(left, _, right) -> walkValue state walk (walkValue state walk stack left) right
        | MirProduct(_, fields) ->
            fields
            |> List.fold (fun stack (_, field) -> walkValue state walk stack field) stack
        | MirFixedArrayRepeat(item, _) -> walkValue state walk stack item
        | _ -> stack

    // A call argument needs a passing form; its cleanup is disarmed after the passed value,
    // unless the passed transfer disarms the same cleanup itself.
    and private passArgument (state: PlanState) (walk: PositionWalk) stack (argument: MirValue) =
        match argument.Kind with
        | MirPass(_, _, _, cleanup, passed) ->
            let nestedCleanup =
                match passed.Kind with
                | MirTransfer(true, nested, _) -> nested
                | _ -> None

            if cleanup.IsSome then
                walk.Rewritten <- true

            let stack = walkValue state walk stack passed

            cleanup
            |> Option.filter (fun cleanupId -> nestedCleanup <> Some cleanupId)
            |> Option.map (disarm state stack)
            |> Option.defaultValue stack
        | _ ->
            state.Problem <- Some "MIR019 defer-expansion call argument has no passing form"
            stack

    // The stack effect of one position's roots. A root is a value, or a call argument list,
    // every argument of which needs a passing form.
    let private walkRoots
        (state: PlanState)
        blockId
        position
        (roots: Choice<MirValue, MirValue list> list)
        (stack: CleanupStack)
        =
        let walk =
            { Block = blockId
              Position = position
              Ordinal =
                match state.Ordinals.TryGetValue((blockId, position)) with
                | true, ordinal -> ordinal
                | _ -> 0
              Rewritten = false }

        let stack =
            roots
            |> List.fold
                (fun stack root ->
                    match root with
                    | Choice1Of2 value -> walkValue state walk stack value
                    | Choice2Of2 arguments ->
                        state.CheckWork()

                        arguments
                        |> List.fold
                            (fun stack (argument: MirValue) ->
                                match argument.Kind with
                                | MirPass _ -> walkValue state walk stack argument
                                | _ ->
                                    state.Problem <- Some "MIR019 defer-expansion call argument has no passing form"
                                    stack)
                            stack)
                stack

        state.Ordinals[(blockId, position)] <- walk.Ordinal

        if walk.Rewritten then
            state.Rewrites.Add((blockId, position)) |> ignore

        stack

    let private walkPosition state blockId position (value: MirValue) stack =
        walkRoots state blockId position [ Choice1Of2 value ] stack

    let private walkTerminator state blockId position stack terminator =
        let value (value': MirValue) stack =
            walkRoots state blockId position [ Choice1Of2 value' ] stack

        let arguments stack (arguments: MirValue list) =
            walkRoots state blockId position [ Choice2Of2 arguments ] stack

        match terminator with
        | Some(MirReturn value')
        | Some(MirFail value') -> value value' stack
        | Some(MirInvoke(_, args, _, _))
        | Some(MirInvokeNoPanic(_, args, _))
        | Some(MirInvokePanic(_, args, _, _))
        | Some(MirInvokeFailurePanic(_, args, _, _, _))
        | Some(MirInterfaceInvoke(_, _, _, args, _, _, _))
        | Some(MirInterfaceInvokeNoPanic(_, _, _, args, _, _))
        | Some(MirInterfaceInvokePanic(_, _, _, args, _, _, _))
        | Some(MirInterfaceInvokeFailurePanic(_, _, _, args, _, _, _, _)) -> arguments stack args
        | Some(MirCallableInvoke(callable, args, _, _, _)) -> arguments (value callable stack) args
        | Some(MirBoxCreate(_, _, args, _, _, _))
        | Some(MirSystemBoxAllocate(_, _, args, _, _, _)) ->
            match args with
            | [ count; allocator; discharge; ({ Kind = MirCall _ } as initialize) ] ->
                value initialize (arguments stack [ count; allocator; discharge ])
            | _ -> arguments stack args
        | Some(MirListReserve(receiver, additional, _, _))
        | Some(MirSystemListReserve(receiver, additional, _, _))
        | Some(MirCheckedBinary(receiver, _, additional, _, _, _)) -> value additional (value receiver stack)
        | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
            let stack = value right (value left stack)

            let stack =
                bounds
                |> Option.map (fun bounds -> value bounds stack)
                |> Option.defaultValue stack

            distinct
            |> Option.map (fun distinct -> value distinct stack)
            |> Option.defaultValue stack
        | Some(MirCheckedRefCount(_, operand, _, _, _)) -> value operand stack
        | Some(MirTryResult(value', _, _, _, _))
        | Some(MirBranch(value', _, _)) -> value value' stack
        | _ -> stack

    // One planned execution at its site; a thunk's captures disarm the cleanups they carry.
    let private execute (state: PlanState) (block: BlockWalk) site cleanupId action =
        match action with
        | MirDeferredThunk(_, captures) ->
            for _, _, _, cleanup in captures do
                cleanup
                |> Option.iter (fun cleanupId ->
                    block.Disarmed <- Set.add cleanupId block.Disarmed
                    block.Stack <- disarm state block.Stack cleanupId)
        | MirStaticCleanup _
        | MirIntrinsicCleanup _
        | MirCallableCleanup _ -> ()
        | MirStaticPlaceCleanup _
        | MirIntrinsicPlaceCleanup _
        | MirCallablePlaceCleanup _ -> state.Problem <- Some "MIR052 registered cleanup has a field-qualified owner"

        let key = block.Current.Id, site

        let planned =
            match state.Executions.TryGetValue key with
            | true, planned -> planned
            | _ ->
                let planned = ResizeArray()
                state.Executions[key] <- planned
                planned

        planned.Add
            { Cleanup = cleanupId
              Action = action
              Order = planned.Count }

    // A run executes the named cleanups in exact LIFO order, skipping those a thunk disarmed.
    let private runCleanups (state: PlanState) (block: BlockWalk) index (cleanupIds: CleanupId list) =
        if cleanupIds.Length <= block.Stack.Length then
            for cleanupId in cleanupIds do
                state.CheckWork()

                if block.Disarmed.Contains cleanupId then
                    block.Disarmed <- Set.remove cleanupId block.Disarmed
                else
                    match block.Stack with
                    | (registered, action) :: rest when registered = cleanupId ->
                        block.Stack <- rest
                        execute state block (DeferSite.RunAt index) cleanupId action
                    | _ -> state.Problem <- Some "MIR049 defer run is not exact LIFO"
        else
            state.Problem <-
                Some(
                    $"MIR049 cleanup run exceeds active stack in bb{BlockId.value block.Current.Id}: requested {cleanupIds}, active {block.Stack}, terminator {block.Current.Terminator}"
                )

    let private walkInstruction (state: PlanState) (block: BlockWalk) index instruction =
        state.CheckWork()

        match instruction with
        | MirRegisterCleanup(cleanupId, action) -> block.Stack <- (cleanupId, action) :: block.Stack
        | MirRunCleanups cleanupIds -> runCleanups state block index cleanupIds
        | MirSnapshotLocal(_, value)
        | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
        | MirStoreField(_, _, value)
        | MirEvaluate value ->
            let precommit = block.Stack
            block.Stack <- walkPosition state block.Current.Id index value block.Stack

            if awaits value then
                state.AwaitSites[(block.Current.Id, index)] <- precommit
        // Declarations, retirement, storage ends and reclaims, argument windows, snapshots and
        // suspension points evaluate no value and change no cleanup stack.
        | MirDeclareLocal _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> ()

    // The terminator's values, its await site and stacks, the unwinding of a fail or panic
    // exit, and the stacks its successors receive (a small-list failure edge the prefix's).
    let private walkBlockTerminator (state: PlanState) (block: BlockWalk) =
        let current = block.Current
        let precommit = block.Stack
        let position = current.Instructions.Length

        let next, rejection =
            match current.Terminator with
            | Some(MirSmallListAdd(receiver, value, _, failure)) ->
                let prefix = walkPosition state current.Id position receiver block.Stack
                walkPosition state current.Id position value prefix, Some(failure, prefix)
            | Some(MirSmallListSet(receiver, index, value, _, failure)) ->
                let prefix = walkPosition state current.Id position receiver block.Stack
                let prefix = walkPosition state current.Id position index prefix
                walkPosition state current.Id position value prefix, Some(failure, prefix)
            | terminator -> walkTerminator state current.Id position block.Stack terminator, None

        block.Stack <- next

        if
            current.Terminator
            |> Option.map MirTerminator.values
            |> Option.defaultValue []
            |> List.exists awaits
        then
            state.AwaitSites[(current.Id, position)] <- precommit

        state.Terminators[current.Id] <-
            { Before = precommit
              After = block.Stack }

        match current.Terminator with
        | Some(MirReturn _) when not block.Stack.IsEmpty -> state.Problem <- Some "MIR049 return bypasses active defer"
        | Some(MirFail _)
        | Some MirPanic ->
            while not block.Stack.IsEmpty do
                state.CheckWork()
                let cleanupId, action = block.Stack.Head
                block.Stack <- block.Stack.Tail
                execute state block DeferSite.Unwind cleanupId action
        | _ -> ()

        for target in successors current.Terminator do
            match rejection with
            | Some(failure, prefix) when target = failure -> merge state target prefix
            | _ -> merge state target block.Stack

    let private processSeed (state: PlanState) seed =
        if not (state.Incoming.ContainsKey seed) then
            state.Incoming[seed] <- []
            state.Queue.Enqueue seed

        while state.Queue.Count > 0 && state.Problem.IsNone do
            state.CheckWork()
            let current = state.Blocks[state.Queue.Dequeue()]

            let block =
                { Current = current
                  Stack = state.Incoming[current.Id]
                  Disarmed = Set.empty }

            current.Instructions
            |> List.iteri (fun index instruction -> walkInstruction state block index instruction)

            walkBlockTerminator state block

    /// The plan of one body. Blocks are visited from the entry, then every block in body
    /// order as its own seed; a stack reaching a block twice must be equal (MIR049). The walk
    /// stops at the end of the first block that sets a problem.
    let plan (checkWork: unit -> unit) (function': MirFunction) : DeferPlan =
        let state =
            { CheckWork = checkWork
              Blocks = function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
              Incoming = Dictionary()
              Queue = Queue()
              Executions = Dictionary()
              AwaitSites = Dictionary()
              Closures = Dictionary()
              Terminators = Dictionary()
              Rewrites = HashSet()
              Ordinals = Dictionary()
              Problem = None }

        match function'.Blocks with
        | [] -> ()
        | head :: _ ->
            processSeed state head.Id

            for block in function'.Blocks do
                checkWork ()
                processSeed state block.Id

        { Executions =
            state.Executions
            |> Seq.map (fun entry -> entry.Key, List.ofSeq entry.Value)
            |> Map.ofSeq
          AwaitSites = state.AwaitSites |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          Closures = state.Closures |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          Terminators = state.Terminators |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          Rewrites = Set.ofSeq state.Rewrites
          Problem = state.Problem }
