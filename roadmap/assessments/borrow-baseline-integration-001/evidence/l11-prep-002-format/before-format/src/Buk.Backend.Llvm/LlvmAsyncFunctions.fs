// What this file is:
// The emission of async completion, child-start, cancellation and initialization paths.
// What it does:
// Publishes results and continuations, initializes child frames, and emits planned cancellation cleanup.
// Why and how:
// Frame transitions consume the runtime plans. Generated cancellation and initializer bodies own their builders; child-start branches use the caller function and placement explicitly.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmAsyncFunctions =
    let completeAsync
        (context: LLVMContextRef)
        (pointerType: LLVMTypeRef)
        (asyncHeaderType: LLVMTypeRef)
        (asyncSchedulerType: LLVMTypeRef)
        runtimeHeaderIndex
        runtimeSchedulerIndex
        (asyncSchedulerPointerType: LLVMTypeRef)
        (asyncEnqueueType: LLVMTypeRef)
        (asyncReleaseType: LLVMTypeRef)
        (asyncEnqueue: LLVMValueRef)
        (asyncRelease: LLVMValueRef)
        (functionValue: LLVMValueRef)
        (asyncCompletion: AsyncCompletionPlan)
        (asyncFrame: (LLVMTypeRef * LLVMValueRef) option)
        (functionState: FunctionState)
        tag
        (value: LLVMValueRef option)
        =
        let builder = functionState.Builder
        let _, frame = asyncFrame |> Option.get

        let header =
            builder.BuildPointerCast(frame, LLVMTypeRef.CreatePointer(asyncHeaderType, 0u), "async_header")

        let headerField role (name: string) =
            builder.BuildStructGEP2(asyncHeaderType, header, runtimeHeaderIndex role, name)

        let scheduler =
            builder.BuildPointerCast(functionValue.GetParam(0u), asyncSchedulerPointerType, "async_scheduler")

        value
        |> Option.iter (fun completed ->
            let destinationRole =
                if tag = asyncCompletion.Success then
                    SuccessDestination
                elif tag = asyncCompletion.Failure then
                    FailureDestination
                else
                    invalidOp "verified async completion value has no destination"

            let destination =
                builder.BuildLoad2(
                    pointerType,
                    headerField destinationRole "async_result_destination",
                    "async_result_destination"
                )

            builder.BuildStore(
                completed,
                builder.BuildPointerCast(
                    destination,
                    LLVMTypeRef.CreatePointer(completed.TypeOf, 0u),
                    "async_typed_destination"
                )
            )
            |> ignore)

        let parent =
            builder.BuildLoad2(pointerType, headerField ParentFrame "async_parent_address", "async_parent")

        let root = context.AppendBasicBlock(functionValue, "async_complete_root")
        let child = context.AppendBasicBlock(functionValue, "async_complete_parent")

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntEQ,
                parent,
                LLVMValueRef.CreateConstNull(pointerType),
                "async_is_root"
            ),
            root,
            child
        )
        |> ignore

        builder.PositionAtEnd child

        let parentHeader =
            builder.BuildPointerCast(parent, LLVMTypeRef.CreatePointer(asyncHeaderType, 0u), "async_parent_header")

        builder.BuildStore(
            LLVMValueRef.CreateConstNull(pointerType),
            builder.BuildStructGEP2(
                asyncHeaderType,
                parentHeader,
                runtimeHeaderIndex ChildFrame,
                "async_parent_active_child_address"
            )
        )
        |> ignore

        let parentNormal =
            context.AppendBasicBlock(functionValue, "async_complete_parent_normal")

        let parentCancelling =
            context.AppendBasicBlock(functionValue, "async_complete_parent_cancel")

        let parentRequested =
            builder.BuildLoad2(
                context.Int8Type,
                builder.BuildStructGEP2(
                    asyncHeaderType,
                    parentHeader,
                    runtimeHeaderIndex CancellationRequested,
                    "async_parent_cancel_requested_address"
                ),
                "async_parent_cancel_requested"
            )

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntEQ,
                parentRequested,
                LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false),
                "async_parent_continues"
            ),
            parentNormal,
            parentCancelling
        )
        |> ignore

        builder.PositionAtEnd parentCancelling

        let parentCancel =
            builder.BuildLoad2(
                pointerType,
                builder.BuildStructGEP2(
                    asyncHeaderType,
                    parentHeader,
                    runtimeHeaderIndex CancelEntry,
                    "async_parent_cancel_address"
                ),
                "async_parent_cancel"
            )

        builder.BuildStore(
            parentCancel,
            builder.BuildStructGEP2(
                asyncHeaderType,
                parentHeader,
                runtimeHeaderIndex ResumeEntry,
                "async_parent_resume_address"
            )
        )
        |> ignore

        builder.BuildCall2(asyncEnqueueType, asyncEnqueue, [| scheduler; parent |], "async_parent_cancel_enqueued")
        |> ignore

        builder.BuildCall2(asyncReleaseType, asyncRelease, [| scheduler; frame |], "")
        |> ignore

        builder.BuildRetVoid() |> ignore
        builder.PositionAtEnd parentNormal

        let stateRole =
            if tag = asyncCompletion.Success then
                ParentSuccessState
            elif tag = asyncCompletion.Failure then
                ParentFailureState
            elif tag = asyncCompletion.Panic then
                ParentPanicState
            else
                invalidOp "verified async completion tag is not in the RuntimePlan"

        let nextState =
            builder.BuildLoad2(
                context.Int32Type,
                headerField stateRole "async_parent_next_state_address",
                "async_parent_next_state"
            )

        builder.BuildStore(
            nextState,
            builder.BuildStructGEP2(
                asyncHeaderType,
                parentHeader,
                runtimeHeaderIndex ResumeState,
                "async_parent_state_address"
            )
        )
        |> ignore

        builder.BuildCall2(asyncEnqueueType, asyncEnqueue, [| scheduler; parent |], "async_parent_enqueued")
        |> ignore

        builder.BuildCall2(asyncReleaseType, asyncRelease, [| scheduler; frame |], "")
        |> ignore

        builder.BuildRetVoid() |> ignore
        builder.PositionAtEnd root

        builder.BuildStore(
            LLVMValueRef.CreateConstInt(context.Int8Type, uint64 tag, false),
            builder.BuildStructGEP2(
                asyncSchedulerType,
                scheduler,
                runtimeSchedulerIndex RootTerminalTag,
                "async_root_tag_address"
            )
        )
        |> ignore

        builder.BuildCall2(asyncReleaseType, asyncRelease, [| scheduler; frame |], "")
        |> ignore

        builder.BuildRetVoid() |> ignore

    let startAsyncChild
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (llvmType: TypeId -> LLVMTypeRef)
        (pointerType: LLVMTypeRef)
        (asyncHeaderType: LLVMTypeRef)
        (asyncSchedulerType: LLVMTypeRef)
        runtimeHeaderIndex
        runtimeSchedulerIndex
        (runtimePolicy: RuntimeSchedulerPolicy)
        (asyncSchedulerPointerType: LLVMTypeRef)
        (asyncAwaitPoints: Dictionary<FunctionId * BlockId, int>)
        asyncState
        (asyncEnqueueType: LLVMTypeRef)
        (asyncAllocateType: LLVMTypeRef)
        (asyncRequestCancelType: LLVMTypeRef)
        (asyncRequestCancel: LLVMValueRef)
        (asyncEnqueue: LLVMValueRef)
        (asyncAllocate: LLVMValueRef)
        (functionValue: LLVMValueRef)
        (asyncFrame: (LLVMTypeRef * LLVMValueRef) option)
        (function': MirFunction)
        (functionState: FunctionState)
        (passArgument: PassArgument)
        (blockId: BlockId)
        (targetInitializer: LLVMValueRef)
        (targetInitializerType: LLVMTypeRef)
        (environment: LLVMValueRef)
        (passing: MirParameterPassing list)
        (arguments: MirValue list)
        (success: BlockId)
        (failure: BlockId option)
        (panic: BlockId option)
        (successDestination: LLVMValueRef)
        (failureDestination: LLVMValueRef option)
        =
        let builder = functionState.Builder
        let _, parentFrame = asyncFrame |> Option.get

        let scheduler =
            builder.BuildPointerCast(functionValue.GetParam(0u), asyncSchedulerPointerType, "async_scheduler")

        let awaitPoint = asyncAwaitPoints[(function'.FunctionId, blockId)]

        let parentHeader =
            builder.BuildPointerCast(parentFrame, LLVMTypeRef.CreatePointer(asyncHeaderType, 0u), "async_parent_header")

        let state block =
            block
            |> Option.map (fun value -> uint64 (uint32 (asyncState function'.FunctionId value)))
            |> Option.defaultValue 0UL

        builder.BuildStore(
            LLVMValueRef.CreateConstInt(
                context.Int32Type,
                unit.Runtime.AsyncFunctions[function'.FunctionId].Cancellation.Transitions
                |> List.find (_.SuspensionPoint >> (=) awaitPoint)
                |> _.RequestedEncoding
                |> uint32
                |> uint64,
                false
            ),
            builder.BuildStructGEP2(
                asyncHeaderType,
                parentHeader,
                runtimeHeaderIndex PendingState,
                "async_cancel_state_address"
            )
        )
        |> ignore

        let orderedArguments =
            arguments
            |> List.map (fun argument ->
                match argument.Kind with
                | MirPass(index, _, _, _, _) -> index, argument
                | _ -> invalidOp "verified invoke argument has no passing mode")
            |> List.sortBy fst

        let queryArguments =
            [| yield scheduler
               yield! [ 1..2 ] |> List.map (fun _ -> LLVMValueRef.CreateConstNull(pointerType))
               yield environment
               yield!
                   [ 1..3 ]
                   |> List.map (fun _ -> LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false))
               yield! [ 1..2 ] |> List.map (fun _ -> LLVMValueRef.CreateConstNull(pointerType))
               yield!
                   orderedArguments
                   |> List.map (fun (index, argument) ->
                       match List.item index passing with
                       | PassByAddress -> pointerType.Undef
                       | PassByValue -> (llvmType argument.Type).Undef) |]

        let requiredBytes =
            builder.BuildCall2(targetInitializerType, targetInitializer, queryArguments, "async_child_required_bytes")

        let configuredBytes =
            builder.BuildLoad2(
                context.Int64Type,
                builder.BuildStructGEP2(
                    asyncSchedulerType,
                    scheduler,
                    runtimeSchedulerIndex FrameStride,
                    "frame_bytes_address"
                ),
                "frame_bytes"
            )

        let allocate = context.AppendBasicBlock(functionValue, "async_child_allocate")
        let initialize = context.AppendBasicBlock(functionValue, "async_child_initialize")
        let exhausted = context.AppendBasicBlock(functionValue, "async_child_exhausted")
        let tooLarge = context.AppendBasicBlock(functionValue, "async_child_too_large")

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntULE, requiredBytes, configuredBytes, "async_child_fits"),
            allocate,
            tooLarge
        )
        |> ignore

        let failCapacity kind =
            builder.BuildStore(
                LLVMValueRef.CreateConstInt(context.Int8Type, kind, false),
                builder.BuildStructGEP2(
                    asyncSchedulerType,
                    scheduler,
                    runtimeSchedulerIndex CapacityKind,
                    "capacity_kind_address"
                )
            )
            |> ignore

            builder.BuildStore(
                LLVMValueRef.CreateConstInt(context.Int8Type, uint64 runtimePolicy.CapacityTerminal, false),
                builder.BuildStructGEP2(
                    asyncSchedulerType,
                    scheduler,
                    runtimeSchedulerIndex CancelRequested,
                    "desired_terminal_address"
                )
            )
            |> ignore

            builder.BuildCall2(
                asyncRequestCancelType,
                asyncRequestCancel,
                [| scheduler
                   builder.BuildPointerCast(parentFrame, pointerType, "async_capacity_parent") |],
                ""
            )
            |> ignore

            builder.BuildRetVoid() |> ignore

        builder.PositionAtEnd tooLarge
        failCapacity (uint64 runtimePolicy.FrameTooLarge)
        builder.PositionAtEnd allocate

        let child =
            builder.BuildCall2(asyncAllocateType, asyncAllocate, [| scheduler |], "async_child")

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntNE,
                child,
                LLVMValueRef.CreateConstNull(pointerType),
                "async_child_allocated"
            ),
            initialize,
            exhausted
        )
        |> ignore

        builder.PositionAtEnd exhausted
        failCapacity (uint64 runtimePolicy.FrameSlotsExhausted)
        builder.PositionAtEnd initialize

        let initializeArguments =
            [| yield scheduler
               yield child
               yield builder.BuildPointerCast(parentFrame, pointerType, "async_parent")
               yield environment
               yield LLVMValueRef.CreateConstInt(context.Int32Type, state (Some success), false)
               yield LLVMValueRef.CreateConstInt(context.Int32Type, state failure, false)
               yield LLVMValueRef.CreateConstInt(context.Int32Type, state panic, false)
               yield builder.BuildPointerCast(successDestination, pointerType, "async_success_destination")
               yield
                   failureDestination
                   |> Option.map (fun value ->
                       builder.BuildPointerCast(value, pointerType, "async_failure_destination"))
                   |> Option.defaultValue (LLVMValueRef.CreateConstNull(pointerType))
               yield!
                   orderedArguments
                   |> List.map (fun (index, argument) -> passArgument functionState (List.item index passing) argument) |]

        builder.BuildCall2(targetInitializerType, targetInitializer, initializeArguments, "async_child_initialized")
        |> ignore

        builder.BuildStore(
            child,
            builder.BuildStructGEP2(
                asyncHeaderType,
                parentHeader,
                runtimeHeaderIndex ChildFrame,
                "async_active_child_address"
            )
        )
        |> ignore

        builder.BuildStore(
            LLVMValueRef.CreateConstInt(
                context.Int32Type,
                unit.Runtime.AsyncFunctions[function'.FunctionId].Cancellation.Transitions
                |> List.find (_.SuspensionPoint >> (=) awaitPoint)
                |> _.DrainingEncoding
                |> uint32
                |> uint64,
                false
            ),
            builder.BuildStructGEP2(
                asyncHeaderType,
                parentHeader,
                runtimeHeaderIndex PendingState,
                "async_cancel_state_address"
            )
        )
        |> ignore

        builder.BuildCall2(asyncEnqueueType, asyncEnqueue, [| scheduler; child |], "async_child_enqueued")
        |> ignore

        builder.BuildRetVoid() |> ignore

    let startAsyncInvoke
        (unit: CodegenUnit)
        (pointerType: LLVMTypeRef)
        (asyncInitializerTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        startAsyncChild
        (blockId: BlockId)
        target
        (arguments: MirValue list)
        (success: BlockId)
        (failure: BlockId option)
        (panic: BlockId option)
        (successDestination: LLVMValueRef)
        (failureDestination: LLVMValueRef option)
        =
        startAsyncChild
            blockId
            asyncInitializers[target]
            asyncInitializerTypes[target]
            (LLVMValueRef.CreateConstNull(pointerType))
            unit.Abi.ParameterPassing[target]
            arguments
            success
            failure
            panic
            successDestination
            failureDestination

    let startAsyncInterfaceInvoke
        (unit: CodegenUnit)
        (pointerType: LLVMTypeRef)
        (interfaces: Map<InterfaceId, MirInterface>)
        (erasedInterfaces: Map<TypeId, MirErasedInterface>)
        (asyncInitializerType: MirParameterPassing list -> TypeId list -> LLVMTypeRef)
        startAsyncChild
        (functionState: FunctionState)
        (emitValue: EmitValue)
        (blockId: BlockId)
        subject
        interfaceId
        slot
        (arguments: MirValue list)
        (success: BlockId)
        (failure: BlockId option)
        (panic: BlockId option)
        =
        let builder = functionState.Builder

        if not (erasedInterfaces.ContainsKey subject) then
            invalidOp "static suspending interface invoke reached LLVM emission"

        let method' =
            interfaces[interfaceId].Methods
            |> List.find (fun method' -> method'.FunctionId = slot)

        if method'.Execution <> Buk.Semantics.Suspending then
            invalidOp "non-suspending erased interface reached async LLVM emission"

        let ordered =
            arguments
            |> List.map (fun argument ->
                match argument.Kind with
                | MirPass(index, _, _, _, _) -> index, argument
                | _ -> invalidOp "verified erased invoke argument has no passing mode")
            |> List.sortBy fst

        let receiver =
            match ordered.Head with
            | 0, { Kind = MirPass(0, Look, _, _, passed) } -> emitValue functionState passed
            | _ -> invalidOp "verified erased receiver has no Look passing mode"

        let data = builder.BuildExtractValue(receiver, 0u, "async_dispatch_data")

        let initializer =
            builder.BuildExtractValue(receiver, 1u, "async_dispatch_initializer")

        let successSlot, failureSlot = functionState.InvokeSlots[blockId]
        // The erased receiver is the data pointer; the slot's tail keeps its own plan.
        let passing = unit.Abi.ParameterPassing[method'.FunctionId].Tail

        startAsyncChild
            blockId
            (builder.BuildPointerCast(initializer, pointerType, "async_dispatch_target"))
            (asyncInitializerType passing method'.ParameterTypes.Tail)
            data
            (PassByValue :: passing)
            (ordered.Tail |> List.map snd)
            success
            failure
            panic
            successSlot
            (failure |> Option.map (fun _ -> failureSlot))

    let emitCancellationFunctions
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mir: UncheckedMir)
        (llvmType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        reclaimOwnedValue
        (asyncHeaderType: LLVMTypeRef)
        (asyncSchedulerType: LLVMTypeRef)
        runtimeHeaderIndex
        runtimeSchedulerIndex
        (asyncSchedulerPointerType: LLVMTypeRef)
        (asyncFrameTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncLocalIndexes: Dictionary<FunctionId * LocalId, uint32>)
        (asyncRetainedLocals: Dictionary<FunctionId, Set<LocalId>>)
        (asyncCancelFunctions: Dictionary<FunctionId, LLVMValueRef>)
        (asyncEnqueueType: LLVMTypeRef)
        (asyncReleaseType: LLVMTypeRef)
        dischargeCallableEnvironment
        (asyncEnqueue: LLVMValueRef)
        (asyncRelease: LLVMValueRef)
        (emitValue: EmitValue)
        =
        for function' in mir.Functions do
            if function'.Execution = Buk.Semantics.Suspending then
                use builder = context.CreateBuilder()
                let cancel = asyncCancelFunctions[function'.FunctionId]
                let frameType = asyncFrameTypes[function'.FunctionId]
                let entry = context.AppendBasicBlock(cancel, "entry")
                let invalid = context.AppendBasicBlock(cancel, "invalid_state")
                builder.PositionAtEnd entry

                let frame =
                    builder.BuildPointerCast(
                        cancel.GetParam(1u),
                        LLVMTypeRef.CreatePointer(frameType, 0u),
                        "cancel_frame"
                    )

                let header =
                    builder.BuildPointerCast(
                        cancel.GetParam(1u),
                        LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                        "cancel_header"
                    )

                let headerField role (name: string) =
                    builder.BuildStructGEP2(asyncHeaderType, header, runtimeHeaderIndex role, name)

                let locals = Dictionary<LocalId, LLVMValueRef>()

                let functionState: FunctionState =
                    { Builder = builder
                      FunctionId = None
                      Locals = locals
                      Blocks = Dictionary<BlockId, LLVMBasicBlockRef>()
                      InvokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                      ScratchSlots = Dictionary<LocalId, LLVMValueRef * LLVMValueRef * uint64>()
                      ScratchPanicFlag = None
                      ClosureEnvironments = noClosureEnvironmentSlots ()
                      CheckedRefCountPanic = None }

                List.zip function'.Parameters unit.Abi.ParameterPassing[function'.FunctionId]
                |> List.iter (fun (parameter, passing) ->
                    let field =
                        builder.BuildStructGEP2(
                            frameType,
                            frame,
                            asyncLocalIndexes[(function'.FunctionId, parameter.LocalId)],
                            $"cancel_local_{LocalId.value parameter.LocalId}"
                        )

                    locals.Add(
                        parameter.LocalId,
                        match passing with
                        | PassByAddress -> builder.BuildLoad2(pointerType, field, "cancel_address_parameter")
                        | PassByValue -> field
                    ))

                function'.Blocks
                |> List.collect _.Instructions
                |> List.iter (function
                    | MirDeclareLocal(local, _, _) when
                        asyncRetainedLocals[function'.FunctionId].Contains local
                        && not (locals.ContainsKey local)
                        ->
                        locals.Add(
                            local,
                            builder.BuildStructGEP2(
                                frameType,
                                frame,
                                asyncLocalIndexes[(function'.FunctionId, local)],
                                $"cancel_local_{LocalId.value local}"
                            )
                        )
                    | _ -> ())

                let points =
                    let transitions =
                        unit.Runtime.AsyncFunctions[function'.FunctionId].Cancellation.Transitions
                        |> List.map (fun transition -> transition.SuspensionPoint, transition)
                        |> Map.ofList

                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.collect (function
                        | MirSuspendPoint(point, _, _, _, cancellation, Some invokeCancellation) ->
                            let transition = transitions[point]

                            [ int transition.RequestedEncoding, cancellation
                              int transition.DrainingEncoding, invokeCancellation ]
                        | MirSuspendPoint _ -> invalidOp "verified suspend point has no invoke cancellation plan"
                        | _ -> [])
                    |> List.distinctBy fst

                let cancelState =
                    builder.BuildLoad2(
                        context.Int32Type,
                        headerField PendingState "cancel_state_address",
                        "cancel_state"
                    )

                let mutable test = entry

                let cases =
                    points
                    |> List.map (fun (point, plan) -> point, plan, context.AppendBasicBlock(cancel, $"cancel_{point}"))

                for index, (point, _, target) in cases |> List.indexed do
                    builder.PositionAtEnd test

                    let next =
                        if index + 1 = cases.Length then
                            invalid
                        else
                            context.AppendBasicBlock(cancel, "cancel_dispatch_next")

                    builder.BuildCondBr(
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntEQ,
                            cancelState,
                            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 point, false),
                            "cancel_state_matches"
                        ),
                        target,
                        next
                    )
                    |> ignore

                    test <- next

                if cases.IsEmpty then
                    builder.PositionAtEnd entry
                    builder.BuildBr(invalid) |> ignore

                let loadLocal (local: LocalId) (typeId: TypeId) (name: string) =
                    builder.BuildLoad2(llvmType typeId, locals[local], name)

                let placeValue place =
                    let rootType =
                        place.FieldPath
                        |> List.tryHead
                        |> Option.map fst
                        |> Option.defaultValue place.Type

                    place.FieldPath
                    |> List.mapi (fun index (_, field) ->
                        let typeId =
                            place.FieldPath
                            |> List.tryItem (index + 1)
                            |> Option.map fst
                            |> Option.defaultValue place.Type

                        field, typeId)
                    |> List.fold
                        (fun value (field, typeId) ->
                            { Kind = MirField(value, field)
                              Type = typeId })
                        { Kind = MirLoadLocal place.Root
                          Type = rootType }

                let emitAction =
                    function
                    | MirDeferredThunk(target, captures) ->
                        let targetValue, targetType = functions[target]

                        let arguments =
                            List.zip captures unit.Abi.ParameterPassing[target]
                            |> List.map (fun ((local, _, typeId, _), passing) ->
                                match passing with
                                | PassByAddress -> locals[local]
                                | PassByValue -> loadLocal local typeId "cancel_capture")

                        builder.BuildCall2(targetType, targetValue, arguments |> List.toArray, "")
                        |> ignore
                    | MirStaticCleanup(owner, ownerType, target) ->
                        let targetValue, targetType = functions[target]

                        builder.BuildCall2(targetType, targetValue, [| loadLocal owner ownerType "cancel_owner" |], "")
                        |> ignore
                    | MirIntrinsicCleanup(owner, ownerType, operation) ->
                        emitValue
                            functionState
                            { Kind =
                                MirUnary(
                                    operation,
                                    { Kind =
                                        MirTransfer(
                                            true,
                                            None,
                                            { Kind = MirLoadLocal owner
                                              Type = ownerType }
                                        )
                                      Type = ownerType }
                                )
                              Type = unit.Builtins.Unit }
                        |> ignore
                    | MirCallableCleanup(owner, ownerType) ->
                        (dischargeCallableEnvironment builder)
                            (loadLocal owner ownerType "cancel_callable_owner")
                            "cancel_callable_discharge"
                    | MirStaticPlaceCleanup(place, target) ->
                        let targetValue, targetType = functions[target]

                        builder.BuildCall2(
                            targetType,
                            targetValue,
                            [| emitValue functionState (placeValue place) |],
                            ""
                        )
                        |> ignore
                    | MirIntrinsicPlaceCleanup(place, operation) ->
                        emitValue
                            functionState
                            { Kind =
                                MirUnary(
                                    operation,
                                    { Kind = MirTransfer(true, None, placeValue place)
                                      Type = place.Type }
                                )
                              Type = unit.Builtins.Unit }
                        |> ignore
                    | MirCallablePlaceCleanup place ->
                        (dischargeCallableEnvironment builder)
                            (emitValue functionState (placeValue place))
                            "cancel_callable_place_discharge"

                let completeCancellation () =
                    let cancelScheduler =
                        builder.BuildPointerCast(cancel.GetParam(0u), asyncSchedulerPointerType, "cancel_scheduler")

                    let parent =
                        builder.BuildLoad2(
                            pointerType,
                            headerField ParentFrame "cancel_parent_address",
                            "cancel_parent"
                        )

                    let root = context.AppendBasicBlock(cancel, "cancel_complete_root")
                    let child = context.AppendBasicBlock(cancel, "cancel_complete_parent")

                    builder.BuildCondBr(
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntEQ,
                            parent,
                            LLVMValueRef.CreateConstNull(pointerType),
                            "cancel_is_root"
                        ),
                        root,
                        child
                    )
                    |> ignore

                    builder.PositionAtEnd child

                    let parentHeader =
                        builder.BuildPointerCast(
                            parent,
                            LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                            "cancel_parent_header"
                        )

                    builder.BuildStore(
                        LLVMValueRef.CreateConstNull(pointerType),
                        builder.BuildStructGEP2(
                            asyncHeaderType,
                            parentHeader,
                            runtimeHeaderIndex ChildFrame,
                            "cancel_parent_active_child"
                        )
                    )
                    |> ignore

                    let parentCancel =
                        builder.BuildLoad2(
                            pointerType,
                            builder.BuildStructGEP2(
                                asyncHeaderType,
                                parentHeader,
                                runtimeHeaderIndex CancelEntry,
                                "cancel_parent_function_address"
                            ),
                            "cancel_parent_function"
                        )

                    builder.BuildStore(
                        parentCancel,
                        builder.BuildStructGEP2(
                            asyncHeaderType,
                            parentHeader,
                            runtimeHeaderIndex ResumeEntry,
                            "cancel_parent_resume_address"
                        )
                    )
                    |> ignore

                    builder.BuildCall2(asyncReleaseType, asyncRelease, [| cancelScheduler; cancel.GetParam(1u) |], "")
                    |> ignore

                    builder.BuildCall2(
                        asyncEnqueueType,
                        asyncEnqueue,
                        [| cancel.GetParam(0u); parent |],
                        "cancel_parent_enqueued"
                    )
                    |> ignore

                    builder.BuildRetVoid() |> ignore
                    builder.PositionAtEnd root

                    let terminal =
                        builder.BuildLoad2(
                            context.Int8Type,
                            builder.BuildStructGEP2(
                                asyncSchedulerType,
                                cancelScheduler,
                                runtimeSchedulerIndex CancelRequested,
                                "cancel_terminal_address"
                            ),
                            "cancel_terminal"
                        )

                    builder.BuildStore(
                        terminal,
                        builder.BuildStructGEP2(
                            asyncSchedulerType,
                            cancelScheduler,
                            runtimeSchedulerIndex RootTerminalTag,
                            "cancel_root_tag_address"
                        )
                    )
                    |> ignore

                    builder.BuildCall2(asyncReleaseType, asyncRelease, [| cancelScheduler; cancel.GetParam(1u) |], "")
                    |> ignore

                    builder.BuildRetVoid() |> ignore

                for _, plan, target in cases do
                    builder.PositionAtEnd target
                    plan.Actions |> List.iter emitAction

                    plan.Reclaims
                    |> List.iter (fun place ->
                        (reclaimOwnedValue builder) place.Type (emitValue functionState (placeValue place)))

                    completeCancellation ()

                builder.PositionAtEnd invalid
                builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                builder.BuildUnreachable() |> ignore


    /// Emits frame initialization and parameter placement from each initializer plan.
    let emitInitializers
        (context: LLVMContextRef)
        (mir: UncheckedMir)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (pointerType: LLVMTypeRef)
        (asyncHeaderType: LLVMTypeRef)
        runtimeHeaderIndex
        (asyncFrameTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncLocalIndexes: Dictionary<FunctionId * LocalId, uint32>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        (asyncCancelFunctions: Dictionary<FunctionId, LLVMValueRef>)
        (asyncFrameSizes: Dictionary<FunctionId, uint64>)
        asyncState
        asyncInitialState
        =
        use builder = context.CreateBuilder()

        for function' in mir.Functions do
            if function'.Execution = Buk.Semantics.Suspending then
                let initializer = asyncInitializers[function'.FunctionId]
                let entry = context.AppendBasicBlock(initializer, "entry")
                let query = context.AppendBasicBlock(initializer, "query")
                let initialize = context.AppendBasicBlock(initializer, "initialize")
                builder.PositionAtEnd entry

                builder.BuildCondBr(
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        initializer.GetParam(1u),
                        LLVMValueRef.CreateConstNull(pointerType),
                        "async_is_query"
                    ),
                    query,
                    initialize
                )
                |> ignore

                builder.PositionAtEnd query

                builder.BuildRet(
                    LLVMValueRef.CreateConstInt(context.Int64Type, asyncFrameSizes[function'.FunctionId], false)
                )
                |> ignore

                builder.PositionAtEnd initialize
                let frameType = asyncFrameTypes[function'.FunctionId]

                let frame =
                    builder.BuildPointerCast(
                        initializer.GetParam(1u),
                        LLVMTypeRef.CreatePointer(frameType, 0u),
                        "async_initialized_frame"
                    )

                let header =
                    builder.BuildPointerCast(
                        initializer.GetParam(1u),
                        LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                        "async_initialized_header"
                    )

                let headerField role (name: string) =
                    builder.BuildStructGEP2(asyncHeaderType, header, runtimeHeaderIndex role, name)

                builder.BuildStore(
                    LLVMValueRef.CreateConstInt(
                        context.Int32Type,
                        (if function'.CompilerPrimitive = Some Buk.Semantics.SuspendExecution then
                             uint64 (uint32 (asyncInitialState function'.FunctionId))
                         else
                             uint64 (uint32 (asyncState function'.FunctionId function'.Blocks.Head.Id))),
                        false
                    ),
                    headerField ResumeState "async_initial_state"
                )
                |> ignore

                builder.BuildStore(
                    builder.BuildPointerCast(fst functions[function'.FunctionId], pointerType, "async_resume"),
                    headerField ResumeEntry "async_resume_address"
                )
                |> ignore

                builder.BuildStore(
                    builder.BuildPointerCast(asyncCancelFunctions[function'.FunctionId], pointerType, "async_cancel"),
                    headerField CancelEntry "async_cancel_address"
                )
                |> ignore

                builder.BuildStore(initializer.GetParam(2u), headerField ParentFrame "async_parent_address")
                |> ignore

                for index, role in [ ParentSuccessState; ParentFailureState; ParentPanicState ] |> List.indexed do
                    builder.BuildStore(
                        initializer.GetParam(4u + uint32 index),
                        headerField role "async_continuation_state"
                    )
                    |> ignore

                builder.BuildStore(initializer.GetParam(7u), headerField SuccessDestination "async_success_destination")
                |> ignore

                builder.BuildStore(initializer.GetParam(8u), headerField FailureDestination "async_failure_destination")
                |> ignore

                builder.BuildStore(
                    LLVMValueRef.CreateConstNull(pointerType),
                    headerField ChildFrame "async_active_child"
                )
                |> ignore

                builder.BuildStore(
                    LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                    headerField PendingState "async_cancel_state"
                )
                |> ignore

                builder.BuildStore(
                    LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false),
                    headerField CancellationRequested "async_cancel_requested"
                )
                |> ignore

                builder.BuildStore(
                    LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false),
                    headerField QueueMembership "async_queued"
                )
                |> ignore

                function'.Parameters
                |> List.iteri (fun index parameter ->
                    builder.BuildStore(
                        initializer.GetParam(uint32 (9 + index)),
                        builder.BuildStructGEP2(
                            frameType,
                            frame,
                            asyncLocalIndexes[(function'.FunctionId, parameter.LocalId)],
                            "async_parameter"
                        )
                    )
                    |> ignore)

                builder.BuildRet(
                    LLVMValueRef.CreateConstInt(context.Int64Type, asyncFrameSizes[function'.FunctionId], false)
                )
                |> ignore

        ()
