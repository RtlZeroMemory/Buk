// What this file is:
// The driver for emitting each MIR function body into its declared LLVM function.
// What it does:
// Sets up parameters, locals and async dispatch, then emits each block's instructions and
// terminator. Oracle Scratch contexts start inactive and actual StorageDead retires them.
// Why and how:
// Invoke storage is prepared at a dominating insertion point. The current block and owning LLVM function are passed to terminal helpers after instruction emission.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open LLVMSharp.Interop

open LlvmState

module internal LlvmFunctions =
    let emitFunctions
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (mir: UncheckedMir)
        (foreignAbi: Map<FunctionId, PlannedForeignFunction>)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (layoutsByType: Map<TypeId, PlannedTypeLayout>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (sharedControlPlan: TypeId -> SharedControlBlockPlan)
        (sharedControlType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (overflowIntrinsics: Dictionary<string, LLVMValueRef * LLVMTypeRef>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (tagValue: PlannedFunctionExit -> byte -> LLVMValueRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        (zero64: LLVMValueRef)
        (scratchContextType: LLVMTypeRef)
        scratchProvider
        allocatorAllocate
        allocatorResize
        allocatorReclaim
        reclaimValue
        dischargeOwnedValue
        reclaimOwnedValue
        (sizeOf: TypeId -> uint64)
        (callableExitTypes: Dictionary<TypeId, LLVMTypeRef>)
        (interfaces: Map<InterfaceId, MirInterface>)
        (erasedInterfaces: Map<TypeId, MirErasedInterface>)
        (execution: FunctionId -> Buk.Semantics.ExecutionKind)
        (asyncHeaderType: LLVMTypeRef)
        (asyncSchedulerType: LLVMTypeRef)
        runtimeHeaderIndex
        runtimeSchedulerIndex
        runtimePolicy
        (asyncSchedulerPointerType: LLVMTypeRef)
        (asyncFrameTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncLocalIndexes: Dictionary<FunctionId * LocalId, uint32>)
        (asyncRetainedLocals: Dictionary<FunctionId, Set<LocalId>>)
        (asyncClosureIndexes: Dictionary<FunctionId * MirClosureSite, uint32>)
        (asyncInvokeIndexes: Dictionary<FunctionId * BlockId, uint32 * uint32>)
        (asyncAwaitPoints: Dictionary<FunctionId * BlockId, int>)
        (asyncInitializerTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        asyncState
        plannedHosts
        (asyncEnqueueType: LLVMTypeRef)
        (asyncAllocateType: LLVMTypeRef)
        (asyncReleaseType: LLVMTypeRef)
        (asyncRequestCancelType: LLVMTypeRef)
        (asyncRequestCancel: LLVMValueRef)
        (foreignType: TypeId -> Buk.Semantics.CAbiClassification -> LLVMTypeRef)
        (asyncInitializerType: MirParameterPassing list -> TypeId list -> LLVMTypeRef)
        (asyncEnqueue: LLVMValueRef)
        (asyncAllocate: LLVMValueRef)
        (asyncRelease: LLVMValueRef)
        (addressOf: AddressOf)
        (emitValue: EmitValue)
        (storeValue: StoreValue)
        (passArgument: PassArgument)
        (passChildArgument: PassArgument)
        =
        let closureTypes = MirClosureEnvironments.types mir.Types mir.FixedArrays

        for function' in mir.Functions do
            use builder = context.CreateBuilder()
            let functionValue, _ = functions[function'.FunctionId]
            let suspending = function'.Execution = Buk.Semantics.Suspending

            let asyncCompletion =
                if suspending then
                    unit.Runtime.AsyncFunctions[function'.FunctionId].Completion
                else
                    unit.Runtime.Completion

            let blocks = Dictionary<BlockId, LLVMBasicBlockRef>()
            let locals = Dictionary<LocalId, LLVMValueRef>()

            let localTypeIds =
                (function'.Parameters
                 |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
                @ (function'.Blocks
                   |> List.collect (fun block ->
                       block.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                           | _ -> None)))
                |> Map.ofList

            let asyncDispatch =
                if suspending then
                    Some(context.AppendBasicBlock(functionValue, "async_dispatch"))
                else
                    None

            let fieldAddress local path =
                path
                |> List.fold
                    (fun address (owner, field) ->
                        match mirTypes[owner].Kind with
                        | MirMutView payload ->
                            let backing = builder.BuildLoad2(pointerType, address, "mut_view")

                            builder.BuildStructGEP2(
                                llvmType payload,
                                backing,
                                fieldIndexes[field],
                                "mut_view_field_address"
                            )
                        | _ -> builder.BuildStructGEP2(llvmType owner, address, fieldIndexes[field], "field_address"))
                    locals[local]

            for block in function'.Blocks do
                blocks.Add(block.Id, context.AppendBasicBlock(functionValue, $"bb{BlockId.value block.Id}"))

            let functionState: FunctionState =
                { Builder = builder
                  FunctionId = Some function'.FunctionId
                  Locals = locals
                  Blocks = blocks
                  InvokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                  ScratchSlots = Dictionary<LocalId, LLVMValueRef * LLVMValueRef * uint64>()
                  ScratchPanicFlag = None
                  ClosureEnvironments = noClosureEnvironmentSlots ()
                  CheckedRefCountPanic = None }

            let asyncFrame =
                if suspending then
                    let dispatch = asyncDispatch |> Option.get
                    builder.PositionAtEnd dispatch
                    let frameType = asyncFrameTypes[function'.FunctionId]

                    let frame =
                        builder.BuildPointerCast(
                            functionValue.GetParam(1u),
                            LLVMTypeRef.CreatePointer(frameType, 0u),
                            "async_frame"
                        )

                    List.zip function'.Parameters unit.Abi.ParameterPassing[function'.FunctionId]
                    |> List.iter (fun (parameter, passing) ->
                        let field =
                            builder.BuildStructGEP2(
                                frameType,
                                frame,
                                asyncLocalIndexes[(function'.FunctionId, parameter.LocalId)],
                                $"local_{LocalId.value parameter.LocalId}"
                            )

                        locals.Add(
                            parameter.LocalId,
                            match passing with
                            | PassByAddress -> builder.BuildLoad2(pointerType, field, "address_parameter")
                            | PassByValue -> field
                        ))

                    for block in function'.Blocks do
                        for instruction in block.Instructions do
                            match instruction with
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
                                        $"local_{LocalId.value local}"
                                    )
                                )
                            | _ -> ()

                        match asyncInvokeIndexes.TryGetValue((function'.FunctionId, block.Id)) with
                        | true, (success, failure) ->
                            functionState.InvokeSlots.Add(
                                block.Id,
                                (builder.BuildStructGEP2(frameType, frame, success, "async_invoke_success"),
                                 builder.BuildStructGEP2(frameType, frame, failure, "async_invoke_failure"))
                            )
                        | _ -> ()

                    let state =
                        builder.BuildLoad2(
                            context.Int32Type,
                            builder.BuildStructGEP2(
                                frameType,
                                frame,
                                runtimeHeaderIndex ResumeState,
                                "async_state_address"
                            ),
                            "async_state"
                        )

                    let mutable test = dispatch
                    let invalidState = context.AppendBasicBlock(functionValue, "async_invalid_state")
                    builder.PositionAtEnd invalidState
                    builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                    builder.BuildUnreachable() |> ignore
                    builder.PositionAtEnd dispatch

                    if function'.CompilerPrimitive = Some Buk.Semantics.SuspendExecution then
                        let yieldOnce = context.AppendBasicBlock(functionValue, "async_suspend_once")
                        let normalDispatch = context.AppendBasicBlock(functionValue, "async_after_suspend")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                state,
                                LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                                "async_first_resume"
                            ),
                            yieldOnce,
                            normalDispatch
                        )
                        |> ignore

                        builder.PositionAtEnd yieldOnce

                        builder.BuildStore(
                            LLVMValueRef.CreateConstInt(
                                context.Int32Type,
                                uint64 (uint32 (asyncState function'.FunctionId function'.Blocks.Head.Id)),
                                false
                            ),
                            builder.BuildStructGEP2(
                                frameType,
                                frame,
                                runtimeHeaderIndex ResumeState,
                                "async_resume_state_address"
                            )
                        )
                        |> ignore

                        builder.BuildCall2(
                            asyncEnqueueType,
                            asyncEnqueue,
                            [| builder.BuildPointerCast(
                                   functionValue.GetParam(0u),
                                   asyncSchedulerPointerType,
                                   "async_scheduler"
                               )
                               functionValue.GetParam(1u) |],
                            "async_self_enqueued"
                        )
                        |> ignore

                        builder.BuildRetVoid() |> ignore
                        test <- normalDispatch

                    for index, block in function'.Blocks |> List.indexed do
                        builder.PositionAtEnd test

                        let expected =
                            LLVMValueRef.CreateConstInt(
                                context.Int32Type,
                                uint64 (uint32 (asyncState function'.FunctionId block.Id)),
                                false
                            )

                        if index = function'.Blocks.Length - 1 then
                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, state, expected, "async_state_matches"),
                                blocks[block.Id],
                                invalidState
                            )
                            |> ignore
                        else
                            let next = context.AppendBasicBlock(functionValue, "async_dispatch_next")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, state, expected, "async_state_matches"),
                                blocks[block.Id],
                                next
                            )
                            |> ignore

                            test <- next

                    Some(frameType, frame)
                else
                    builder.PositionAtEnd blocks[function'.Blocks.Head.Id]
                    None

            if suspending then
                builder.PositionBefore((asyncDispatch |> Option.get).Terminator)

            let functionState =
                if
                    function'.Blocks
                    |> List.exists (fun block ->
                        block.Instructions
                        |> List.exists (function
                            | (MirInitializeLocal(_, { Kind = MirScratchAllocator _ }) | MirStoreLocal(_,
                                                                                                       { Kind = MirScratchAllocator _ })) ->
                                true
                            | _ -> false))
                then
                    let scratchPanicFlag = builder.BuildAlloca(context.Int1Type, "scratch_panic_flag")

                    builder.BuildStore(LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false), scratchPanicFlag)
                    |> ignore

                    { functionState with
                        ScratchPanicFlag = Some scratchPanicFlag }
                else
                    functionState

            // Every closure expression's environment slot by occurrence: a frame field for a
            // site whose environment stays live across a suspension, one slot here (the entry,
            // or the async dispatch block of each resume) for a single-instance site; a
            // repeated site allocates where it is evaluated (MirClosureEnvironments).
            let frameClosureThunks, functionState =
                let sites = MirClosureEnvironments.siteIndex function'

                let frameSites =
                    function'.AwaitPlan |> List.collect _.FrameClosureSites |> Set.ofList

                let placements =
                    if sites.Count = 0 then
                        Map.empty
                    else
                        MirClosureEnvironments.placements closureTypes function'

                let environmentType (thunk: MirValue) =
                    match thunk.Kind with
                    | MirClosedThunk(_, captures, _, _, _) ->
                        context.GetStructType(
                            captures
                            |> List.map (fun (_, capture) ->
                                match capture.Kind with
                                | MirPass(_, (Look | Change), _, _, _) -> pointerType
                                | MirPass(_, _, _, _, passed) -> llvmType passed.Type
                                | _ -> invalidOp "verified callable capture has no passing mode")
                            |> List.toArray,
                            false
                        )
                    | _ -> invalidOp "closure site names no closure"

                let slots = noClosureEnvironmentSlots ()
                let frameThunks = ResizeArray<MirValue>()

                for entry in
                    sites
                    |> Seq.sortBy (fun entry ->
                        BlockId.value entry.Value.Block, entry.Value.Position, entry.Value.Ordinal) do
                    match asyncFrame with
                    | Some(frameType, frame) when frameSites.Contains entry.Value ->
                        slots.Slots[entry.Key] <-
                            builder.BuildStructGEP2(
                                frameType,
                                frame,
                                asyncClosureIndexes[(function'.FunctionId, entry.Value)],
                                "async_callable_environment"
                            )

                        frameThunks.Add entry.Key
                    | _ when Map.tryFind entry.Value placements = Some SingleEnvironment ->
                        slots.Slots[entry.Key] <-
                            builder.BuildAlloca(environmentType entry.Key, "callable_environment_slot")
                    | _ -> ()

                List.ofSeq frameThunks,
                { functionState with
                    ClosureEnvironments = slots }

            for block in function'.Blocks do
                for instruction in block.Instructions do
                    match instruction with
                    | (MirInitializeLocal(_, { Kind = MirScratchAllocator(local, KnownExtent capacity) }) | MirStoreLocal(_,
                                                                                                                          { Kind = MirScratchAllocator(local,
                                                                                                                                                       KnownExtent capacity) })) when
                        not (functionState.ScratchSlots.ContainsKey local)
                        ->
                        let backingType = LLVMTypeRef.CreateArray2(context.Int8Type, max 1UL capacity)

                        let backing =
                            if LlvmStorage.oracleEnabled unit then
                                LLVMValueRef.CreateConstNull(pointerType)
                            else
                                builder.BuildAlloca(backingType, $"scratch_{LocalId.value local}_backing")

                        let scratchContext =
                            builder.BuildAlloca(scratchContextType, $"scratch_{LocalId.value local}_context")

                        if LlvmStorage.oracleEnabled unit then
                            builder.BuildStore(
                                LLVMValueRef.CreateConstNull(pointerType),
                                builder.BuildStructGEP2(scratchContextType, scratchContext, 0u, "scratch_inactive")
                            )
                            |> ignore

                        functionState.ScratchSlots.Add(local, (scratchContext, backing, capacity))
                    | (MirInitializeLocal(_, { Kind = MirScratchAllocator(_, DependentExtent _) }) | MirStoreLocal(_,
                                                                                                                   { Kind = MirScratchAllocator(_,
                                                                                                                                                DependentExtent _) })) ->
                        invalidOp "materialized scratch capacity remained dependent"
                    | _ -> ()

            let completeAsync =
                LlvmAsyncFunctions.completeAsync
                    context
                    pointerType
                    asyncHeaderType
                    asyncSchedulerType
                    runtimeHeaderIndex
                    runtimeSchedulerIndex
                    asyncSchedulerPointerType
                    asyncEnqueueType
                    asyncReleaseType
                    asyncEnqueue
                    asyncRelease
                    functionValue
                    asyncCompletion
                    asyncFrame
                    functionState

            let exportedPlan =
                Map.tryFind function'.FunctionId foreignAbi
                |> Option.filter (fun value -> value.NativeDependency.IsNone)

            let parameterOffset =
                if
                    exportedPlan
                    |> Option.exists (fun value ->
                        match value.Return.Passing with
                        | Buk.Semantics.CAbiIndirect _ -> true
                        | _ -> false)
                then
                    1
                else
                    0

            List.zip function'.Parameters unit.Abi.ParameterPassing[function'.FunctionId]
            |> List.iteri (fun index (parameter, passing) ->
                if suspending then
                    ()
                else
                    let physical = functionValue.GetParam(uint32 (index + parameterOffset))

                    if passing = PassByAddress then
                        locals.Add(parameter.LocalId, physical)
                    else
                        locals.Add(
                            parameter.LocalId,
                            builder.BuildAlloca(llvmType parameter.Type, $"local_{LocalId.value parameter.LocalId}")
                        )

                        let logical =
                            match exportedPlan with
                            | Some plan ->
                                let classification = plan.Parameters[index]

                                match classification.Passing with
                                | Buk.Semantics.CAbiIndirect _ ->
                                    builder.BuildLoad2(llvmType parameter.Type, physical, "ffi_export_argument")
                                | Buk.Semantics.CAbiDirect _ when
                                    foreignType parameter.Type classification <> llvmType parameter.Type
                                    ->
                                    let storage =
                                        builder.BuildAlloca(llvmType parameter.Type, "ffi_export_argument_bits")

                                    builder.BuildStore(physical, storage) |> ignore

                                    builder.BuildLoad2(llvmType parameter.Type, storage, "ffi_export_argument")
                                | _ -> physical
                            | None -> physical

                        builder.BuildStore(logical, locals[parameter.LocalId]) |> ignore)

            for block in function'.Blocks do
                for instruction in block.Instructions do
                    match instruction with
                    | MirDeclareLocal(local, _, type') when not (locals.ContainsKey local) ->
                        if suspending && asyncRetainedLocals[function'.FunctionId].Contains local then
                            let frameType, frame = asyncFrame |> Option.get

                            locals.Add(
                                local,
                                builder.BuildStructGEP2(
                                    frameType,
                                    frame,
                                    asyncLocalIndexes[(function'.FunctionId, local)],
                                    $"local_{LocalId.value local}"
                                )
                            )
                        else
                            locals.Add(local, builder.BuildAlloca(llvmType type', $"local_{LocalId.value local}"))
                    | _ -> ()

            if suspending then
                // Resume-local operation outcomes are stack temporaries, but their
                // addresses must dominate every state target and must precede the
                // dispatch terminator. The state-chain builder intentionally leaves
                // its insertion point at the final, already-terminated test block.
                builder.PositionBefore((asyncDispatch |> Option.get).Terminator)

            LlvmTerminators.prepareInvokeSlots
                unit
                mirTypes
                unitType
                llvmType
                exits
                interfaces
                erasedInterfaces
                execution
                suspending
                function'
                functionState

            for block in function'.Blocks do
                builder.PositionAtEnd blocks[block.Id]

                for instruction in block.Instructions do
                    match instruction with
                    | MirDeclareLocal _ -> ()
                    | MirSnapshotLocal(local, value)
                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                        storeValue functionState value (fun () -> locals[local])
                    | MirStoreField(local, path, value) ->
                        // An empty path is verified as the payload of a MutView.
                        // Other paths walk the same local/field addresses, including
                        // nested view boundaries, without copying the root aggregate.
                        storeValue functionState value (fun () ->
                            if path.IsEmpty then
                                builder.BuildLoad2(pointerType, locals[local], "mut_view_payload")
                            else
                                fieldAddress local path)
                    | MirEvaluate value -> emitValue functionState value |> ignore
                    | MirRegisterCleanup _
                    | MirRunCleanups _
                    | MirCancellationSnapshot _
                    | MirRetireLocal _ -> invalidOp "semantic ownership instruction reached LLVM emission"
                    | MirSuspendPoint _ -> ()
                    | MirStorageDead local ->
                        if LlvmStorage.oracleEnabled unit then
                            LlvmStorage.endOracleScratch context scratchContextType functionState local
                    | MirReserveArgument _
                    | MirReleaseArgument _ -> invalidOp "argument window reached LLVM emission"
                    | MirStorageReclaim place ->
                        let destination =
                            match Map.tryFind place.Root localTypeIds with
                            | Some typeId when place.FieldPath.IsEmpty && typeId <> place.Type ->
                                match mirTypes[typeId].Kind with
                                | MirMutView payload when payload = place.Type ->
                                    builder.BuildLoad2(pointerType, locals[place.Root], "reclaim_view_payload")
                                | _ -> invalidOp "verified reclaim has no mutable-view payload"
                            | _ -> fieldAddress place.Root place.FieldPath

                        let owner = builder.BuildLoad2(llvmType place.Type, destination, "reclaim_owner")

                        (reclaimOwnedValue builder) place.Type owner

                // These partial applications bind the current block without emitting IR.
                // Invoke-slot preparation above still dominates every block and state target.
                let startAsyncChild =
                    LlvmAsyncFunctions.startAsyncChild
                        context
                        unit
                        llvmType
                        pointerType
                        asyncHeaderType
                        asyncSchedulerType
                        runtimeHeaderIndex
                        runtimeSchedulerIndex
                        runtimePolicy
                        asyncSchedulerPointerType
                        asyncAwaitPoints
                        asyncState
                        asyncEnqueueType
                        asyncAllocateType
                        asyncRequestCancelType
                        asyncRequestCancel
                        asyncEnqueue
                        asyncAllocate
                        functionValue
                        asyncFrame
                        function'
                        functionState
                        passChildArgument

                let startAsyncInvoke =
                    LlvmAsyncFunctions.startAsyncInvoke
                        unit
                        pointerType
                        asyncInitializerTypes
                        asyncInitializers
                        startAsyncChild

                let startAsyncInterfaceInvoke =
                    LlvmAsyncFunctions.startAsyncInterfaceInvoke
                        unit
                        pointerType
                        interfaces
                        erasedInterfaces
                        asyncInitializerType
                        startAsyncChild
                        functionState
                        emitValue

                LlvmTerminators.emit
                    context
                    llvmModule
                    unit
                    mirTypes
                    unitType
                    layoutsByType
                    llvmType
                    sharedControlPlan
                    sharedControlType
                    functions
                    exitTypes
                    overflowIntrinsics
                    exits
                    tagValue
                    trapType
                    trapFunction
                    pointerType
                    zero64
                    scratchProvider
                    allocatorAllocate
                    allocatorResize
                    allocatorReclaim
                    reclaimValue
                    dischargeOwnedValue
                    sizeOf
                    callableExitTypes
                    execution
                    plannedHosts
                    foreignType
                    asyncInitializerType
                    suspending
                    asyncCompletion
                    exportedPlan
                    completeAsync
                    startAsyncChild
                    startAsyncInvoke
                    startAsyncInterfaceInvoke
                    functionValue
                    function'
                    block
                    functionState
                    addressOf
                    emitValue
                    passArgument

            // Every frame site's closure was emitted into its frame field (none lost its
            // occurrence identity on the way to emission).
            if
                frameClosureThunks
                |> List.exists (functionState.ClosureEnvironments.Used.Contains >> not)
            then
                invalidOp "a frame closure environment site was not emitted into its frame slot"
