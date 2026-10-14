// What this file is:
// The LLVM translator for admitted executable runtime programs.
// What it does:
// Maps program blocks, values, operations and terminators to scheduler and frame helper bodies.
// Why and how:
// Program-local identity tables preserve the planned graph and operation order. Runtime-program verification owns def-use and control-flow validity; this owner emits the supplied program.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmRuntimePrograms =
    let runtimeValueId (RuntimeProgramValueId value) = value
    let runtimeBlockId (RuntimeProgramBlockId value) = value

    let emitRuntimeProgram
        emitBodies
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (cases: Dictionary<CaseId, PlannedCase>)
        (caseTags: Dictionary<CaseId, int64>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (tagValue: PlannedFunctionExit -> byte -> LLVMValueRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        allocatorAllocate
        allocatorReclaim
        unsignedChecked
        (runtimePhysicalType: RuntimePhysicalType -> LLVMTypeRef)
        (asyncHeaderType: LLVMTypeRef)
        (asyncSchedulerType: LLVMTypeRef)
        runtimeHeaderIndex
        runtimeSchedulerIndex
        (runtimeProgramFunctions: Dictionary<RuntimeProgramRole, LLVMTypeRef * LLVMValueRef>)
        (builder: LLVMBuilderRef)
        (name: string)
        (program: RuntimeProgram)
        =
        let functionType =
            LLVMTypeRef.CreateFunction(
                runtimePhysicalType program.Result,
                program.Inputs |> List.map (snd >> runtimePhysicalType) |> List.toArray,
                false
            )

        let mutable functionValue: LLVMValueRef = llvmModule.AddFunction(name, functionType)
        functionValue.Linkage <- LLVMLinkage.LLVMExternalLinkage

        if emitBodies then
            let blocks =
                program.ProgramBlocks
                |> List.map (fun block ->
                    block.Id, context.AppendBasicBlock(functionValue, $"block_{runtimeBlockId block.Id}"))
                |> Map.ofList

            // IDs are local to this emitted program; admission has already checked their definitions and uses.
            let values = Dictionary<RuntimeProgramValueId, LLVMValueRef>()
            let scratch = Dictionary<int, LLVMValueRef>()

            let layoutsByType =
                unit.Layout.Types
                |> List.map (fun layout -> layout.TypeId, layout)
                |> Map.ofList

            let runtimeHostPlan =
                match program.Role with
                | HostRunProgram functionId -> Some unit.Runtime.RuntimeHosts[functionId]
                | _ -> None

            let value id =
                match values.TryGetValue id with
                | true, value -> value
                | _ -> invalidOp $"runtime program uses undefined value {runtimeValueId id}"

            let define id produced =
                if values.TryAdd(id, produced) then
                    ()
                else
                    invalidOp $"runtime program redefines value {runtimeValueId id}"

            let locationAddress (location: RuntimeProgramLocation) =
                match location.LocationKind with
                | SchedulerFieldLocation(scheduler, role) ->
                    builder.BuildStructGEP2(
                        asyncSchedulerType,
                        value scheduler,
                        runtimeSchedulerIndex role,
                        "runtime_program_scheduler_field"
                    )
                | HeaderFieldLocation(frame, role) ->
                    builder.BuildStructGEP2(
                        asyncHeaderType,
                        builder.BuildPointerCast(
                            value frame,
                            LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                            "runtime_program_header"
                        ),
                        runtimeHeaderIndex role,
                        "runtime_program_header_field"
                    )
                | FreeLinkLocation frame ->
                    builder.BuildPointerCast(
                        builder.BuildInBoundsGEP2(
                            context.Int8Type,
                            value frame,
                            [| LLVMValueRef.CreateConstInt(
                                   context.Int64Type,
                                   uint64 unit.Runtime.FreeLink.Offset,
                                   false
                               ) |],
                            "runtime_program_free_link"
                        ),
                        LLVMTypeRef.CreatePointer(context.Int64Type, 0u),
                        "runtime_program_free_link_address"
                    )
                | QueueElementLocation(queue, index) ->
                    builder.BuildInBoundsGEP2(
                        context.Int64Type,
                        builder.BuildPointerCast(
                            value queue,
                            LLVMTypeRef.CreatePointer(context.Int64Type, 0u),
                            "runtime_program_queue"
                        ),
                        [| value index |],
                        "runtime_program_queue_element"
                    )
                | FrameSlotLocation(pool, index, stride) ->
                    builder.BuildInBoundsGEP2(
                        context.Int8Type,
                        value pool,
                        [| builder.BuildMul(value index, value stride, "runtime_program_frame_offset") |],
                        "runtime_program_frame_slot"
                    )
                | ScratchLocation index ->
                    match scratch.TryGetValue index with
                    | true, address -> address
                    | _ ->
                        let address =
                            builder.BuildAlloca(
                                runtimePhysicalType location.PhysicalType,
                                $"runtime_program_scratch_{index}"
                            )

                        scratch.Add(index, address)
                        address
                | ConfigFieldLocation _ -> invalidOp "config fields are aggregate values, not addresses"

            for block in program.ProgramBlocks do
                builder.PositionAtEnd(Map.find block.Id blocks)

                for operation in block.Operations do
                    match operation with
                    | ProgramInput(result, role, physicalType) ->
                        let index =
                            program.Inputs
                            |> List.findIndex (fun candidate -> candidate = (role, physicalType))

                        define result (functionValue.GetParam(uint32 index))
                    | ConstantBool(result, constant) ->
                        define
                            result
                            (LLVMValueRef.CreateConstInt(context.Int1Type, (if constant then 1UL else 0UL), false))
                    | ConstantI32(result, constant) ->
                        define result (LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 constant), false))
                    | ConstantSemanticI32(result, typeId, constant) ->
                        let value =
                            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 constant), false)

                        match Map.tryFind typeId mirTypes with
                        | Some { Kind = MirOpaque representation } when representation = unit.Builtins.I32 ->
                            builder.BuildInsertValue((llvmType typeId).Undef, value, 0u, "runtime_program_semantic_i32")
                            |> define result
                        | _ -> define result value
                    | ConstantU64(result, constant) ->
                        define result (LLVMValueRef.CreateConstInt(context.Int64Type, constant, false))
                    | ConstantByte(result, constant) ->
                        define result (LLVMValueRef.CreateConstInt(context.Int8Type, uint64 constant, false))
                    | NullPointer result -> define result (LLVMValueRef.CreateConstNull(pointerType))
                    | ZeroValue(result, physicalType) ->
                        define result (LLVMValueRef.CreateConstNull(runtimePhysicalType physicalType))
                    | Load(result, { LocationKind = ConfigFieldLocation(config, role) }) ->
                        let hostPlan =
                            runtimeHostPlan
                            |> Option.defaultWith (fun () -> invalidOp "config field outside host program")

                        let representation =
                            builder.BuildExtractValue(
                                value config,
                                fieldIndexes[hostPlan.ConfigRepresentationField],
                                "runtime_program_config"
                            )

                        let field = hostPlan.ConfigFields |> List.find (fun field -> field.Role = role)

                        define
                            result
                            (builder.BuildExtractValue(
                                representation,
                                fieldIndexes[field.FieldId],
                                "runtime_program_config_field"
                            ))
                    | Load(result, location) ->
                        define
                            result
                            (builder.BuildLoad2(
                                runtimePhysicalType location.PhysicalType,
                                locationAddress location,
                                "runtime_program_load"
                            ))
                    | LoadIndirect(result, pointer, physicalType) ->
                        let loadedType = runtimePhysicalType physicalType

                        define
                            result
                            (builder.BuildLoad2(
                                loadedType,
                                builder.BuildPointerCast(
                                    value pointer,
                                    LLVMTypeRef.CreatePointer(loadedType, 0u),
                                    "runtime_program_indirect_address"
                                ),
                                "runtime_program_indirect_load"
                            ))
                    | Store(location, stored) -> builder.BuildStore(value stored, locationAddress location) |> ignore
                    | CheckedAddU64(result, overflow, left, right) ->
                        let produced, overflowed =
                            (unsignedChecked builder)
                                "llvm.uadd.with.overflow.i64"
                                (value left)
                                (value right)
                                "runtime_program_add"

                        define result produced
                        define overflow overflowed
                    | CheckedMultiplyU64(result, overflow, left, right) ->
                        let produced, overflowed =
                            (unsignedChecked builder)
                                "llvm.umul.with.overflow.i64"
                                (value left)
                                (value right)
                                "runtime_program_multiply"

                        define result produced
                        define overflow overflowed
                    | AddU64(result, left, right) ->
                        define result (builder.BuildAdd(value left, value right, "runtime_program_add"))
                    | MultiplyU64(result, left, right) ->
                        define result (builder.BuildMul(value left, value right, "runtime_program_multiply"))
                    | SubtractU64(result, left, right) ->
                        define result (builder.BuildSub(value left, value right, "runtime_program_subtract"))
                    | DivideU64(result, left, right) ->
                        define result (builder.BuildUDiv(value left, value right, "runtime_program_divide"))
                    | RemainderU64(result, left, right) ->
                        define result (builder.BuildURem(value left, value right, "runtime_program_remainder"))
                    | Equal(result, left, right) ->
                        define
                            result
                            (builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                value left,
                                value right,
                                "runtime_program_equal"
                            ))
                    | NotEqual(result, left, right) ->
                        define
                            result
                            (builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                value left,
                                value right,
                                "runtime_program_not_equal"
                            ))
                    | UnsignedLessThan(result, left, right) ->
                        define
                            result
                            (builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntULT,
                                value left,
                                value right,
                                "runtime_program_less"
                            ))
                    | UnsignedLessOrEqual(result, left, right) ->
                        define
                            result
                            (builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntULE,
                                value left,
                                value right,
                                "runtime_program_less_equal"
                            ))
                    | BooleanAnd(result, left, right) ->
                        define result (builder.BuildAnd(value left, value right, "runtime_program_and"))
                    | BooleanOr(result, left, right) ->
                        define result (builder.BuildOr(value left, value right, "runtime_program_or"))
                    | PointerToU64(result, pointer) ->
                        define
                            result
                            (builder.BuildPtrToInt(value pointer, context.Int64Type, "runtime_program_pointer_word"))
                    | U64ToPointer(result, word) ->
                        define result (builder.BuildIntToPtr(value word, pointerType, "runtime_program_pointer"))
                    | PointerOffset(result, pointer, offset) ->
                        define
                            result
                            (builder.BuildInBoundsGEP2(
                                context.Int8Type,
                                value pointer,
                                [| value offset |],
                                "runtime_program_pointer_offset"
                            ))
                    | AddressOf(result, location) -> define result (locationAddress location)
                    | AllocateScheduler result ->
                        define result (builder.BuildAlloca(asyncSchedulerType, "runtime_program_scheduler"))
                    | AlignPointer(result, pointer, alignment) ->
                        let word =
                            builder.BuildPtrToInt(value pointer, context.Int64Type, "runtime_program_align_word")

                        let aligned =
                            builder.BuildAnd(
                                builder.BuildAdd(
                                    word,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, uint64 (alignment - 1), false),
                                    "runtime_program_align_sum"
                                ),
                                LLVMValueRef.CreateConstInt(context.Int64Type, ~~~(uint64 (alignment - 1)), false),
                                "runtime_program_aligned_word"
                            )

                        define result (builder.BuildIntToPtr(aligned, pointerType, "runtime_program_aligned_pointer"))
                    | AllocateStorage(result, allocator, bytes) ->
                        let provider =
                            builder.BuildExtractValue(
                                value allocator,
                                unit.Layout.CapturedCapabilities.Head.ProviderWordIndex,
                                "runtime_program_allocator_provider"
                            )

                        let contextWord =
                            builder.BuildExtractValue(
                                value allocator,
                                unit.Layout.CapturedCapabilities.Head.ContextWordIndex,
                                "runtime_program_allocator_context"
                            )

                        define
                            result
                            ((allocatorAllocate builder)
                                provider
                                contextWord
                                (value bytes)
                                (LLVMValueRef.CreateConstInt(context.Int64Type, 8UL, false))
                                "runtime_program")
                    | ReclaimStorage(allocator, backing) ->
                        let provider =
                            builder.BuildExtractValue(
                                value allocator,
                                unit.Layout.CapturedCapabilities.Head.ProviderWordIndex,
                                "runtime_program_reclaim_provider"
                            )

                        let contextWord =
                            builder.BuildExtractValue(
                                value allocator,
                                unit.Layout.CapturedCapabilities.Head.ContextWordIndex,
                                "runtime_program_reclaim_context"
                            )

                        (allocatorReclaim builder) provider contextWord (value backing) "runtime_program"
                    | CallRuntimeProgram(result, role, arguments) ->
                        let targetType, target = runtimeProgramFunctions[role]

                        let outcome =
                            builder.BuildCall2(
                                targetType,
                                target,
                                arguments |> List.map value |> List.toArray,
                                "runtime_program_call"
                            )

                        result |> Option.iter (fun id -> define id outcome)
                    | ContinuationQuery(result, initializer, arguments)
                    | ContinuationInitialize(result, initializer, arguments) ->
                        let hostPlan =
                            runtimeHostPlan
                            |> Option.defaultWith (fun () -> invalidOp "continuation start outside host program")

                        let initializerType =
                            List.zip hostPlan.BodyParameterPassing hostPlan.BodyParameterTypes
                            |> List.map (fun (passing, typeId) ->
                                match passing with
                                | PassByAddress -> RuntimePointer
                                | PassByValue -> RuntimeValue typeId)
                            |> RuntimePlan.entryAbi
                            |> fun entryAbi ->
                                LLVMTypeRef.CreateFunction(
                                    runtimePhysicalType entryAbi.InitializerResult,
                                    entryAbi.InitializerParameters |> List.map runtimePhysicalType |> List.toArray,
                                    false
                                )

                        define
                            result
                            (builder.BuildCall2(
                                initializerType,
                                builder.BuildPointerCast(value initializer, pointerType, "runtime_program_initializer"),
                                arguments |> List.map value |> List.toArray,
                                "runtime_program_initialized"
                            ))
                    | ContinuationResume(scheduler, frame) ->
                        let resumePointer =
                            builder.BuildLoad2(
                                pointerType,
                                locationAddress
                                    { LocationKind = HeaderFieldLocation(frame, ResumeEntry)
                                      PhysicalType = RuntimePointer },
                                "runtime_program_resume_pointer"
                            )

                        let entryAbi = RuntimePlan.entryAbi []

                        let resumeType =
                            LLVMTypeRef.CreateFunction(
                                runtimePhysicalType entryAbi.ResumeResult,
                                entryAbi.ResumeParameters |> List.map runtimePhysicalType |> List.toArray,
                                false
                            )

                        builder.BuildCall2(
                            resumeType,
                            builder.BuildPointerCast(resumePointer, pointerType, "runtime_program_resume"),
                            [| builder.BuildPointerCast(
                                   value scheduler,
                                   pointerType,
                                   "runtime_program_scheduler_argument"
                               )
                               value frame |],
                            ""
                        )
                        |> ignore
                    | ConstructCase(result, typeId, caseId, payloads) ->
                        match Map.tryFind typeId layoutsByType with
                        | Some { Representation = PlannedInteger integerType } ->
                            LLVMValueRef.CreateConstInt(llvmType integerType, uint64 caseTags[caseId], false)
                            |> define result
                        | _ ->
                            let tagged =
                                builder.BuildInsertValue(
                                    (llvmType typeId).Undef,
                                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
                                    tagIndexes[typeId],
                                    "runtime_program_case_tag"
                                )

                            List.zip cases[caseId].Fields payloads
                            |> List.fold
                                (fun aggregate (field, payload) ->
                                    builder.BuildInsertValue(
                                        aggregate,
                                        value payload,
                                        field.ElementIndex,
                                        "runtime_program_case_payload"
                                    ))
                                tagged
                            |> define result
                    | ConstructFunctionExit(result, functionId, role, payload) ->
                        let exit = exits[functionId]

                        let tag, index =
                            match role with
                            | RuntimeProgramSuccess -> exit.SuccessTag, 1u
                            | RuntimeProgramFailure -> exit.FailureTag |> Option.get, 2u

                        let tagged =
                            builder.BuildInsertValue(
                                exitTypes[functionId].Undef,
                                tagValue exit tag,
                                0u,
                                "runtime_program_exit_tag"
                            )

                        define
                            result
                            (builder.BuildInsertValue(tagged, value payload, index, "runtime_program_exit_payload"))
                    | InvokeBodyDischarge(discharge, body) ->
                        let hostPlan =
                            runtimeHostPlan
                            |> Option.defaultWith (fun () -> invalidOp "body discharge outside host program")

                        let dischargeType =
                            LLVMTypeRef.CreateFunction(
                                llvmType unit.Builtins.Unit,
                                [| llvmType hostPlan.BodyCallableType |],
                                false
                            )

                        builder.BuildCall2(
                            dischargeType,
                            builder.BuildIntToPtr(value discharge, pointerType, "runtime_program_discharge"),
                            [| value body |],
                            ""
                        )
                        |> ignore

                match block.Terminator with
                | Jump target -> builder.BuildBr(Map.find target blocks) |> ignore
                | Branch(condition, yes, no) ->
                    builder.BuildCondBr(value condition, Map.find yes blocks, Map.find no blocks)
                    |> ignore
                | Switch(discriminant, cases, fallback) ->
                    let switch =
                        builder.BuildSwitch(value discriminant, Map.find fallback blocks, uint32 cases.Length)

                    cases
                    |> List.iter (fun (caseValue, target) ->
                        switch.AddCase(
                            LLVMValueRef.CreateConstInt((value discriminant).TypeOf, caseValue, false),
                            Map.find target blocks
                        ))
                | Return ReturnVoid -> builder.BuildRetVoid() |> ignore
                | Return(ReturnValue result) -> builder.BuildRet(value result) |> ignore
                | Trap ->
                    builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                    builder.BuildUnreachable() |> ignore

        functionType, functionValue

    let cancelRequestHeaderField
        (asyncHeaderType: LLVMTypeRef)
        runtimeHeaderIndex
        cancelRequestHeader
        (builder: LLVMBuilderRef)
        role
        (name: string)
        =
        builder.BuildStructGEP2(asyncHeaderType, cancelRequestHeader, runtimeHeaderIndex role, name)


    /// Emits the planned runtime helper programs using their previously declared dependencies.
    let emitPrograms
        emitBodies
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (cases: Dictionary<CaseId, PlannedCase>)
        (caseTags: Dictionary<CaseId, int64>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (tagValue: PlannedFunctionExit -> byte -> LLVMValueRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        allocatorAllocate
        allocatorReclaim
        unsignedChecked
        (runtimePhysicalType: RuntimePhysicalType -> LLVMTypeRef)
        (asyncHeaderType: LLVMTypeRef)
        (asyncSchedulerType: LLVMTypeRef)
        runtimeHeaderIndex
        runtimeSchedulerIndex
        (asyncSchedulerPointerType: LLVMTypeRef)
        (naming: HelperNaming)
        =
        use builder = context.CreateBuilder()

        let runtimeProgramFunctions =
            Dictionary<RuntimeProgramRole, LLVMTypeRef * LLVMValueRef>()

        let emitRuntimeProgram =
            emitRuntimeProgram
                emitBodies
                context
                llvmModule
                unit
                mirTypes
                fieldIndexes
                cases
                caseTags
                tagIndexes
                llvmType
                exitTypes
                exits
                tagValue
                trapType
                trapFunction
                pointerType
                allocatorAllocate
                allocatorReclaim
                unsignedChecked
                runtimePhysicalType
                asyncHeaderType
                asyncSchedulerType
                runtimeHeaderIndex
                runtimeSchedulerIndex
                runtimeProgramFunctions

        let plannedEnqueueType, plannedEnqueue =
            (emitRuntimeProgram builder)
                (keyedHelperName naming "buk_runtime_program_enqueue" [])
                unit.Runtime.EnqueueProgram

        runtimeProgramFunctions.Add(EnqueueProgram, (plannedEnqueueType, plannedEnqueue))

        let plannedAllocateType, plannedAllocate =
            (emitRuntimeProgram builder)
                (keyedHelperName naming "buk_runtime_program_allocate_frame" [])
                unit.Runtime.AllocateFrameProgram

        runtimeProgramFunctions.Add(AllocateFrameProgram, (plannedAllocateType, plannedAllocate))

        let plannedReleaseType, plannedRelease =
            (emitRuntimeProgram builder)
                (keyedHelperName naming "buk_runtime_program_release_frame" [])
                unit.Runtime.ReleaseFrameProgram

        runtimeProgramFunctions.Add(ReleaseFrameProgram, (plannedReleaseType, plannedRelease))

        let plannedHosts =
            unit.Runtime.RuntimeHosts
            |> Map.map (fun functionId host ->
                let functionType, functionValue =
                    (emitRuntimeProgram builder)
                        (keyedHelperName naming "runtime-host" [ naming.FunctionIdentity functionId ])
                        host.Program

                runtimeProgramFunctions.Add(host.Program.Role, (functionType, functionValue))
                functionType, functionValue)

        let asyncEnqueueType, asyncEnqueue = plannedEnqueueType, plannedEnqueue
        let asyncAllocateType, asyncAllocate = plannedAllocateType, plannedAllocate
        let asyncReleaseType, asyncRelease = plannedReleaseType, plannedRelease

        let asyncRequestCancelType =
            LLVMTypeRef.CreateFunction(context.VoidType, [| asyncSchedulerPointerType; pointerType |], false)

        let mutable asyncRequestCancel =
            llvmModule.AddFunction((keyedHelperName naming "buk_async_request_cancel" []), asyncRequestCancelType)

        asyncRequestCancel.Linkage <- LLVMLinkage.LLVMExternalLinkage

        if emitBodies then
            let cancelRequestEntry = context.AppendBasicBlock(asyncRequestCancel, "entry")
            let cancelRequestLoop = context.AppendBasicBlock(asyncRequestCancel, "walk")
            let cancelRequestMark = context.AppendBasicBlock(asyncRequestCancel, "mark")
            let cancelRequestDescend = context.AppendBasicBlock(asyncRequestCancel, "descend")
            let cancelRequestLeaf = context.AppendBasicBlock(asyncRequestCancel, "leaf")
            let cancelRequestDone = context.AppendBasicBlock(asyncRequestCancel, "done")
            builder.PositionAtEnd cancelRequestEntry
            builder.BuildBr(cancelRequestLoop) |> ignore
            builder.PositionAtEnd cancelRequestLoop
            let cancelRequestFrame = builder.BuildPhi(pointerType, "cancel_frame")
            cancelRequestFrame.AddIncoming([| asyncRequestCancel.GetParam(1u) |], [| cancelRequestEntry |], 1u)

            let cancelRequestHeader =
                builder.BuildPointerCast(
                    cancelRequestFrame,
                    LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                    "cancel_header"
                )

            let cancelRequestHeaderField =
                cancelRequestHeaderField asyncHeaderType runtimeHeaderIndex cancelRequestHeader

            let alreadyRequested =
                builder.BuildLoad2(
                    context.Int8Type,
                    (cancelRequestHeaderField builder) CancellationRequested "cancel_requested_address",
                    "cancel_requested"
                )

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    alreadyRequested,
                    LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false),
                    "cancel_already_requested"
                ),
                cancelRequestDone,
                cancelRequestMark
            )
            |> ignore

            builder.PositionAtEnd cancelRequestMark

            builder.BuildStore(
                LLVMValueRef.CreateConstInt(context.Int8Type, 1UL, false),
                (cancelRequestHeaderField builder) CancellationRequested "cancel_requested_address"
            )
            |> ignore

            let activeChild =
                builder.BuildLoad2(
                    pointerType,
                    (cancelRequestHeaderField builder) ChildFrame "cancel_active_child_address",
                    "cancel_active_child"
                )

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    activeChild,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "cancel_at_leaf"
                ),
                cancelRequestLeaf,
                cancelRequestDescend
            )
            |> ignore

            builder.PositionAtEnd cancelRequestDescend
            let cancelRequestDescendTail = builder.InsertBlock
            builder.BuildBr(cancelRequestLoop) |> ignore
            cancelRequestFrame.AddIncoming([| activeChild |], [| cancelRequestDescendTail |], 1u)
            builder.PositionAtEnd cancelRequestLeaf

            let cancelResume =
                builder.BuildLoad2(
                    pointerType,
                    (cancelRequestHeaderField builder) CancelEntry "cancel_function_address",
                    "cancel_function"
                )

            builder.BuildStore(cancelResume, (cancelRequestHeaderField builder) ResumeEntry "cancel_resume_address")
            |> ignore

            builder.BuildCall2(
                asyncEnqueueType,
                asyncEnqueue,
                [| asyncRequestCancel.GetParam(0u); cancelRequestFrame |],
                "cancel_enqueued"
            )
            |> ignore

            builder.BuildBr(cancelRequestDone) |> ignore
            builder.PositionAtEnd cancelRequestDone
            builder.BuildRetVoid() |> ignore

        plannedHosts,
        asyncEnqueueType,
        asyncEnqueue,
        asyncAllocateType,
        asyncAllocate,
        asyncReleaseType,
        asyncRelease,
        asyncRequestCancelType,
        asyncRequestCancel
