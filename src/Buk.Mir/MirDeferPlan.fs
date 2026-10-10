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
            |> List.exists (function
                | MirRegisterCleanup _ -> true
                | _ -> false))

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

    /// The plan of one body. Blocks are visited from the entry, then every block in body
    /// order as its own seed; a stack reaching a block twice must be equal (MIR049). The walk
    /// stops at the end of the first block that sets a problem.
    let plan (checkWork: unit -> unit) (function': MirFunction) : DeferPlan =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let incoming = Dictionary<BlockId, CleanupStack>()
        let queue = Queue<BlockId>()
        let executions = Dictionary<BlockId * DeferSite, ResizeArray<DeferExecution>>()
        let awaitSites = Dictionary<BlockId * int, CleanupStack>()
        let closures = Dictionary<BlockId * int * int, CleanupStack>()
        let terminators = Dictionary<BlockId, TerminatorStacks>()
        let rewrites = HashSet<BlockId * int>()
        let mutable problem = None

        let merge target stack =
            match incoming.TryGetValue target with
            | true, known when known <> stack -> problem <- Some "MIR049 defer stack mismatch"
            | true, _ -> ()
            | _ ->
                incoming[target] <- stack
                queue.Enqueue target

        let disarm (stack: CleanupStack) cleanupId =
            if stack |> List.exists (fun (id, _) -> id = cleanupId) then
                stack |> List.filter (fun (id, _) -> id <> cleanupId)
            else
                problem <- Some "MIR052 invalid cleanup disarm"
                stack

        // The closure ordinal of each position, in evaluation order across its values.
        let ordinals = Dictionary<BlockId * int, int>()

        // The stack effect of one position's values in defer expansion's evaluation order
        // (MirTransforms.expandDefers rewrites the same nodes in the same order). A root is a
        // value, or a call argument list, every argument of which needs a passing form.
        let walkRoots blockId position (roots: Choice<MirValue, MirValue list> list) (stack: CleanupStack) =
            let ordinal =
                ref (
                    match ordinals.TryGetValue((blockId, position)) with
                    | true, ordinal -> ordinal
                    | _ -> 0
                )

            let rewritten = ref false

            let rec walk (stack: CleanupStack) (value: MirValue) =
                checkWork ()

                let passArgument stack (argument: MirValue) =
                    match argument.Kind with
                    | MirPass(_, _, _, cleanup, passed) ->
                        let nestedCleanup =
                            match passed.Kind with
                            | MirTransfer(true, nested, _) -> nested
                            | _ -> None

                        if cleanup.IsSome then
                            rewritten.Value <- true

                        let stack = walk stack passed

                        cleanup
                        |> Option.filter (fun cleanupId -> nestedCleanup <> Some cleanupId)
                        |> Option.map (disarm stack)
                        |> Option.defaultValue stack
                    | _ ->
                        problem <- Some "MIR019 defer-expansion call argument has no passing form"
                        stack

                match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments, _) -> List.fold passArgument stack arguments
                | MirCallableCall(callable, arguments) -> List.fold passArgument (passArgument stack callable) arguments
                | MirTransfer(_, cleanup, nested) ->
                    rewritten.Value <- true
                    let stack = walk stack nested
                    cleanup |> Option.map (disarm stack) |> Option.defaultValue stack
                | MirPass _ -> passArgument stack value
                | MirAwait nested
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _, _) -> walk stack nested
                | MirSumCase(_, _, values)
                | MirFixedArrayValue values -> List.fold walk stack values
                | MirClosedThunk(_, captures, _, _, _) ->
                    rewritten.Value <- true
                    closures[(blockId, position, ordinal.Value)] <- stack
                    ordinal.Value <- ordinal.Value + 1
                    captures |> List.fold (fun stack (_, capture) -> walk stack capture) stack
                | MirBinary(left, _, right) -> walk (walk stack left) right
                | MirProduct(_, fields) -> fields |> List.fold (fun stack (_, field) -> walk stack field) stack
                | MirFixedArrayRepeat(item, _) -> walk stack item
                | _ -> stack

            let stack =
                roots
                |> List.fold
                    (fun stack root ->
                        match root with
                        | Choice1Of2 value -> walk stack value
                        | Choice2Of2 arguments ->
                            checkWork ()

                            arguments
                            |> List.fold
                                (fun stack (argument: MirValue) ->
                                    match argument.Kind with
                                    | MirPass _ -> walk stack argument
                                    | _ ->
                                        problem <- Some "MIR019 defer-expansion call argument has no passing form"
                                        stack)
                                stack)
                    stack

            ordinals[(blockId, position)] <- ordinal.Value

            if rewritten.Value then
                rewrites.Add((blockId, position)) |> ignore

            stack

        let walkPosition blockId position (value: MirValue) stack =
            walkRoots blockId position [ Choice1Of2 value ] stack

        let walkTerminator blockId position stack terminator =
            let value (value': MirValue) stack =
                walkRoots blockId position [ Choice1Of2 value' ] stack

            let arguments stack (arguments: MirValue list) =
                walkRoots blockId position [ Choice2Of2 arguments ] stack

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

        let processSeed seed =
            if not (incoming.ContainsKey seed) then
                incoming[seed] <- []
                queue.Enqueue seed

            while queue.Count > 0 && problem.IsNone do
                checkWork ()
                let block = blocks[queue.Dequeue()]
                let mutable stack = incoming[block.Id]
                let mutable disarmed = Set.empty<CleanupId>

                let execute site cleanupId action =
                    match action with
                    | MirDeferredThunk(_, captures) ->
                        for _, _, _, cleanup in captures do
                            cleanup
                            |> Option.iter (fun cleanupId ->
                                disarmed <- Set.add cleanupId disarmed
                                stack <- disarm stack cleanupId)
                    | MirStaticCleanup _
                    | MirIntrinsicCleanup _
                    | MirCallableCleanup _ -> ()
                    | MirStaticPlaceCleanup _
                    | MirIntrinsicPlaceCleanup _
                    | MirCallablePlaceCleanup _ ->
                        problem <- Some "MIR052 registered cleanup has a field-qualified owner"

                    let key = block.Id, site

                    let planned =
                        match executions.TryGetValue key with
                        | true, planned -> planned
                        | _ ->
                            let planned = ResizeArray()
                            executions[key] <- planned
                            planned

                    planned.Add
                        { Cleanup = cleanupId
                          Action = action
                          Order = planned.Count }

                block.Instructions
                |> List.iteri (fun index instruction ->
                    checkWork ()

                    match instruction with
                    | MirRegisterCleanup(cleanupId, action) -> stack <- (cleanupId, action) :: stack
                    | MirRunCleanups cleanupIds when cleanupIds.Length <= stack.Length ->
                        for cleanupId in cleanupIds do
                            checkWork ()

                            if disarmed.Contains cleanupId then
                                disarmed <- Set.remove cleanupId disarmed
                            else
                                match stack with
                                | (registered, action) :: rest when registered = cleanupId ->
                                    stack <- rest
                                    execute (DeferSite.RunAt index) cleanupId action
                                | _ -> problem <- Some "MIR049 defer run is not exact LIFO"
                    | MirRunCleanups cleanupIds ->
                        problem <-
                            Some(
                                $"MIR049 cleanup run exceeds active stack in bb{BlockId.value block.Id}: requested {cleanupIds}, active {stack}, terminator {block.Terminator}"
                            )
                    | MirSnapshotLocal(_, value)
                    | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                    | MirStoreField(_, _, value)
                    | MirEvaluate value ->
                        let precommit = stack
                        stack <- walkPosition block.Id index value stack

                        if awaits value then
                            awaitSites[(block.Id, index)] <- precommit
                    | _ -> ())

                let precommit = stack
                let terminatorPosition = block.Instructions.Length

                let next, rejection =
                    match block.Terminator with
                    | Some(MirSmallListAdd(receiver, value, _, failure)) ->
                        let prefix = walkPosition block.Id terminatorPosition receiver stack
                        walkPosition block.Id terminatorPosition value prefix, Some(failure, prefix)
                    | Some(MirSmallListSet(receiver, index, value, _, failure)) ->
                        let prefix = walkPosition block.Id terminatorPosition receiver stack
                        let prefix = walkPosition block.Id terminatorPosition index prefix
                        walkPosition block.Id terminatorPosition value prefix, Some(failure, prefix)
                    | terminator -> walkTerminator block.Id terminatorPosition stack terminator, None

                stack <- next

                if
                    block.Terminator
                    |> Option.map MirTerminator.values
                    |> Option.defaultValue []
                    |> List.exists awaits
                then
                    awaitSites[(block.Id, terminatorPosition)] <- precommit

                terminators[block.Id] <- { Before = precommit; After = stack }

                match block.Terminator with
                | Some(MirReturn _) when not stack.IsEmpty -> problem <- Some "MIR049 return bypasses active defer"
                | Some(MirFail _)
                | Some MirPanic ->
                    while not stack.IsEmpty do
                        checkWork ()
                        let cleanupId, action = stack.Head
                        stack <- stack.Tail
                        execute DeferSite.Unwind cleanupId action
                | _ -> ()

                for target in successors block.Terminator do
                    match rejection with
                    | Some(failure, prefix) when target = failure -> merge target prefix
                    | _ -> merge target stack

        match function'.Blocks with
        | [] -> ()
        | head :: _ ->
            processSeed head.Id

            for block in function'.Blocks do
                checkWork ()
                processSeed block.Id

        { Executions =
            executions
            |> Seq.map (fun entry -> entry.Key, List.ofSeq entry.Value)
            |> Map.ofSeq
          AwaitSites = awaitSites |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          Closures = closures |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          Terminators = terminators |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          Rewrites = Set.ofSeq rewrites
          Problem = problem }
