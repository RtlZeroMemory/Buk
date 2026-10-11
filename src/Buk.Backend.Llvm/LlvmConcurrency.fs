// What this file is:
// The lowering of structured scope and native-thread value operations.
// What it does:
// Emits scope, child, work and outcome operations using Codegen's structured mappings and physical slot layouts.
// Why and how:
// Exact invocation identities select the plans. Acceptance, rejection and discharge branches preserve work ownership; native type checks verify the supplied layout rather than rediscovering captures.
// Native callback wrappers are module-private; the thread-start boundary receives
// their addresses, never their package-local helper names.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmConcurrency =
    let structuredScopePlan (unit: CodegenUnit) resultType bodyType =
        unit.Abi.NativeThread.Value.StructuredScopes[(resultType, bodyType)]

    let structuredChildPlan (unit: CodegenUnit) spawnType workType startErrorType =
        unit.Abi.NativeThread.Value.StructuredChildren[(spawnType, workType, startErrorType)]

    let structuredScopePlanFor (unit: CodegenUnit) scopeType =
        unit.Abi.NativeThread.Value.StructuredScopeOwners[scopeType]

    let nativeThreadPlan (unit: CodegenUnit) () =
        unit.Abi.NativeThread
        |> Option.defaultWith (fun () -> invalidOp "verified native Thread lowering lacks its runtime plan")

    let nativeThreadHandlePlan (nativeThreadPlan: unit -> NativeThreadRuntimePlan) typeId =
        (nativeThreadPlan ()).Handles
        |> Map.tryFind typeId
        |> Option.defaultWith (fun () -> invalidOp "verified native Thread handle lacks its ABI plan")

    let nativeThreadSpawnPlan (nativeThreadPlan: unit -> NativeThreadRuntimePlan) typeId =
        (nativeThreadPlan ()).Spawns
        |> Map.tryFind typeId
        |> Option.defaultWith (fun () -> invalidOp "verified native Thread spawn lacks its ABI plan")

    let nativeThreadSumCase
        (context: LLVMContextRef)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (caseTags: Dictionary<CaseId, int64>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (builder: LLVMBuilderRef)
        typeId
        caseId
        fields
        payload
        name
        =
        let tagged =
            builder.BuildInsertValue(
                (llvmType typeId).Undef,
                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
                tagIndexes[typeId],
                name + "_tag"
            )

        List.zip fields payload
        |> List.fold
            (fun aggregate (field, item) ->
                builder.BuildInsertValue(aggregate, item, fieldIndexes[field], name + "_payload"))
            tagged

    let startNativeThread
        (context: LLVMContextRef)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (caseTags: Dictionary<CaseId, int64>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (nativeThreadPlan: unit -> NativeThreadRuntimePlan)
        (builder: LLVMBuilderRef)
        callback
        environment
        name
        =
        let plan = nativeThreadPlan ()
        let functionValue, functionType = functions[plan.StartFunctionId]

        let result =
            builder.BuildCall2(functionType, functionValue, [| callback; environment |], name)

        let tag =
            builder.BuildExtractValue(result, tagIndexes[plan.StartResultType], name + "_tag")

        let started =
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntEQ,
                tag,
                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[plan.StartedCase], false),
                name + "_succeeded"
            )

        let handle =
            builder.BuildExtractValue(result, fieldIndexes[plan.StartedHandleField], name + "_handle")

        let error =
            builder.BuildExtractValue(result, fieldIndexes[plan.FailedErrorField], name + "_error")

        started, handle, error

    let joinNativeThread
        (context: LLVMContextRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (nativeThreadPlan: unit -> NativeThreadRuntimePlan)
        (builder: LLVMBuilderRef)
        handle
        name
        =
        let plan = nativeThreadPlan ()
        let functionValue, functionType = functions[plan.JoinFunctionId]

        let joined =
            context.AppendBasicBlock(builder.InsertBlock.Parent, name + "_succeeded")

        let failed = context.AppendBasicBlock(builder.InsertBlock.Parent, name + "_failed")

        builder.BuildCondBr(builder.BuildCall2(functionType, functionValue, [| handle |], name), joined, failed)
        |> ignore

        builder.PositionAtEnd failed
        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
        builder.BuildUnreachable() |> ignore
        builder.PositionAtEnd joined

    let structuredSlotTypes
        (unit: CodegenUnit)
        (runtimePhysicalType: RuntimePhysicalType -> LLVMTypeRef)
        scopeType
        outcomeType
        =
        let plan = unit.Runtime.StructuredSlots[scopeType]

        if plan.OutcomeType <> outcomeType then
            invalidOp "admitted structured outcome identity mismatch"

        let slot = runtimePhysicalType plan.Slot
        let header = runtimePhysicalType plan.Header
        let environment = runtimePhysicalType plan.Environment

        let targetData =
            LLVMTargetDataRef.FromStringRepresentation(unit.Layout.Target.DataLayout)

        try
            let eventType = runtimePhysicalType (RuntimeValue plan.EventType)

            if
                targetData.ABISizeOfType eventType <> uint64 plan.EventSize
                || targetData.ABIAlignmentOfType eventType <> uint32 plan.EventAlignment
            then
                invalidOp "admitted structured event layout disagrees with LLVM TargetData"

            for field in plan.SlotFields do
                if targetData.OffsetOfElement(slot, field.Index) <> uint64 field.Offset then
                    invalidOp "admitted structured slot offset disagrees with LLVM TargetData"

            for field in plan.HeaderFields do
                if targetData.OffsetOfElement(header, field.Index) <> uint64 field.Offset then
                    invalidOp "admitted structured header offset disagrees with LLVM TargetData"

            if
                targetData.ABISizeOfType slot <> uint64 plan.SlotSize
                || targetData.ABIAlignmentOfType slot <> uint32 plan.SlotAlignment
                || targetData.ABISizeOfType header <> uint64 plan.HeaderSize
                || targetData.ABIAlignmentOfType header <> uint32 plan.HeaderAlignment
            then
                invalidOp "admitted structured physical layout disagrees with LLVM TargetData"
        finally
            LLVM.DisposeTargetData targetData

        slot, header, environment, plan.WorkType

    let emit
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (dischargeTypes: Set<TypeId>)
        (unitType: LLVMTypeRef)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (tagValue: PlannedFunctionExit -> byte -> LLVMValueRef)
        (pointerType: LLVMTypeRef)
        (zero32: LLVMValueRef)
        (zero64: LLVMValueRef)
        allocatorAllocate
        allocatorReclaim
        dischargeOwnedValue
        unsignedChecked
        (callableExitTypes: Dictionary<TypeId, LLVMTypeRef>)
        (structuredScopePlan: TypeId -> TypeId -> StructuredScopePlan)
        (structuredChildPlan: TypeId -> TypeId -> TypeId -> StructuredChildPlan)
        (structuredScopePlanFor: TypeId -> StructuredScopePlan)
        (nativeThreadPlan: unit -> NativeThreadRuntimePlan)
        (nativeThreadHandlePlan: TypeId -> NativeThreadHandlePlan)
        (nativeThreadSpawnPlan: TypeId -> NativeThreadSpawnPlan)
        nativeThreadSumCase
        startNativeThread
        joinNativeThread
        (structuredSlotTypes: TypeId -> TypeId -> LLVMTypeRef * LLVMTypeRef * LLVMTypeRef * TypeId option)
        (caches: HelperCaches)
        (structuredEventDischarges: Dictionary<TypeId, LLVMValueRef>)
        (addressOf: AddressOf)
        (emitValue: EmitValue)
        (passArgument: PassArgument)
        (functionState: FunctionState)
        (value: MirValue)
        =
        let builder = functionState.Builder

        match value.Kind with
        | MirStructuredCallbackScope(_, [ capacityValue; bodyValue; dischargeValue; storageValue ]) ->
            let shape = structuredScopePlan value.Type bodyValue.Type
            let capacity = emitValue functionState capacityValue
            let bodyCallable = emitValue functionState bodyValue

            let dischargeFunction, dischargeType =
                match dischargeValue.Kind with
                | MirFunctionAddress target -> functions[target]
                | _ -> invalidOp "verified structured scope lacks its selected Discharge target"

            let allocator = emitValue functionState storageValue

            let provider =
                builder.BuildExtractValue(
                    allocator,
                    unit.Layout.CapturedCapabilities.Head.ProviderWordIndex,
                    "structured_allocator_provider"
                )

            let contextWord =
                builder.BuildExtractValue(
                    allocator,
                    unit.Layout.CapturedCapabilities.Head.ContextWordIndex,
                    "structured_allocator_context"
                )

            let slotType, headerType, _, _ =
                structuredSlotTypes shape.ScopeType shape.Outcome.OutcomeType

            let slotPlan = unit.Runtime.StructuredSlots[shape.ScopeType]
            let eventSize = uint64 slotPlan.EventSize
            let slotSize = uint64 slotPlan.SlotSize
            let headerSize = uint64 slotPlan.HeaderSize
            let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

            let eventCount, eventCountOverflow =
                (unsignedChecked builder) "llvm.uadd.with.overflow.i64" capacity one "structured_event_count"

            let eventBytes, eventBytesOverflow =
                (unsignedChecked builder)
                    "llvm.umul.with.overflow.i64"
                    eventCount
                    (LLVMValueRef.CreateConstInt(context.Int64Type, eventSize, false))
                    "structured_event_bytes"

            let childBytes, childBytesOverflow =
                (unsignedChecked builder)
                    "llvm.umul.with.overflow.i64"
                    capacity
                    (LLVMValueRef.CreateConstInt(context.Int64Type, slotSize, false))
                    "structured_child_bytes"

            let scopeBytes, scopeBytesOverflow =
                (unsignedChecked builder)
                    "llvm.uadd.with.overflow.i64"
                    childBytes
                    (LLVMValueRef.CreateConstInt(context.Int64Type, headerSize, false))
                    "structured_scope_bytes"

            let invalidSize =
                builder.BuildOr(
                    builder.BuildOr(eventCountOverflow, eventBytesOverflow, "structured_event_overflow"),
                    builder.BuildOr(childBytesOverflow, scopeBytesOverflow, "structured_scope_overflow"),
                    "structured_size_overflow"
                )

            let allocationFailure =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_allocation_failure")

            let allocateEvents =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_allocate_events")

            builder.BuildCondBr(invalidSize, allocationFailure, allocateEvents) |> ignore
            builder.PositionAtEnd allocateEvents

            let eventBacking =
                (allocatorAllocate builder)
                    provider
                    contextWord
                    eventBytes
                    (LLVMValueRef.CreateConstInt(context.Int64Type, uint64 slotPlan.EventAlignment, false))
                    "structured_events"

            let allocateScope =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_allocate_scope")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    eventBacking,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "structured_events_allocated"
                ),
                allocateScope,
                allocationFailure
            )
            |> ignore

            builder.PositionAtEnd allocateScope

            let scopeBacking =
                (allocatorAllocate builder)
                    provider
                    contextWord
                    scopeBytes
                    (LLVMValueRef.CreateConstInt(
                        context.Int64Type,
                        uint64 (max slotPlan.HeaderAlignment slotPlan.SlotAlignment),
                        false
                    ))
                    "structured_scope"

            let invokeBody =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_invoke_body")

            let reclaimEvents =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_reclaim_events")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    scopeBacking,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "structured_scope_allocated"
                ),
                invokeBody,
                reclaimEvents
            )
            |> ignore

            builder.PositionAtEnd reclaimEvents
            (allocatorReclaim builder) provider contextWord eventBacking "structured_events_rejected"
            builder.BuildBr allocationFailure |> ignore

            builder.PositionAtEnd allocationFailure

            builder.BuildCall2(dischargeType, dischargeFunction, [| bodyCallable |], "")
            |> ignore

            let enclosing =
                functionState.FunctionId
                |> Option.defaultWith (fun () -> invalidOp "structured scope has no enclosing function")

            let enclosingExit = exits[enclosing]

            if enclosingExit.FailureType <> Some unit.Builtins.AllocError then
                invalidOp "verified structured scope allocation failure has no AllocError exit"

            let failure =
                builder.BuildInsertValue(
                    builder.BuildInsertValue(
                        exitTypes[enclosing].Undef,
                        tagValue enclosingExit (enclosingExit.FailureTag |> Option.get),
                        0u,
                        "structured_failure_tag"
                    ),
                    LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false),
                    2u,
                    "structured_allocation_error"
                )

            builder.BuildRet failure |> ignore
            builder.PositionAtEnd invokeBody

            let header =
                builder.BuildPointerCast(scopeBacking, LLVMTypeRef.CreatePointer(headerType, 0u), "structured_header")

            builder.BuildStore(
                eventBacking,
                builder.BuildStructGEP2(headerType, header, slotPlan.HeaderEventsIndex, "structured_events_address")
            )
            |> ignore

            let mutable scope = (llvmType shape.ScopeType).Undef

            scope <-
                builder.BuildInsertValue(
                    scope,
                    capacity,
                    fieldIndexes[shape.ScopeCapacityField],
                    "structured_scope_capacity"
                )

            scope <-
                builder.BuildInsertValue(
                    scope,
                    zero64,
                    fieldIndexes[shape.ScopeAcceptedField],
                    "structured_scope_accepted"
                )

            scope <-
                builder.BuildInsertValue(
                    scope,
                    scopeBacking,
                    fieldIndexes[shape.ScopeStateField],
                    "structured_scope_state"
                )

            let scopeAddress =
                builder.BuildAlloca(llvmType shape.ScopeType, "structured_scope_value")

            builder.BuildStore(scope, scopeAddress) |> ignore

            let bodyContract =
                (nativeThreadPlan ()).StructuredBodies[(value.Type, bodyValue.Type)]

            let bodyFunction =
                builder.BuildExtractValue(bodyCallable, 0u, "structured_body_function")

            let bodyEnvironment =
                builder.BuildExtractValue(bodyCallable, 1u, "structured_body_environment")

            let bodyPhysicalType =
                LLVMTypeRef.CreateFunction(callableExitTypes[bodyValue.Type], [| pointerType; pointerType |], false)

            let called =
                builder.BuildCall2(
                    bodyPhysicalType,
                    builder.BuildPointerCast(bodyFunction, pointerType, "structured_body_target"),
                    [| bodyEnvironment; scopeAddress |],
                    "structured_body"
                )

            let bodyTag = builder.BuildExtractValue(called, 0u, "structured_body_tag")
            let bodySuccess = builder.BuildExtractValue(called, 1u, "structured_body_success")

            let bodyFailure =
                if bodyContract.FailureType.IsSome then
                    Some(builder.BuildExtractValue(called, 2u, "structured_body_failure"))
                else
                    None

            let mutable bodyOutcome =
                (nativeThreadSumCase builder)
                    shape.Outcome.OutcomeType
                    shape.Outcome.CompletedCase
                    [ shape.Outcome.CompletedValueField ]
                    [ bodySuccess ]
                    "structured_body_completed"

            bodyFailure
            |> Option.iter (fun failed ->
                bodyOutcome <-
                    builder.BuildSelect(
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntEQ,
                            bodyTag,
                            LLVMValueRef.CreateConstInt(context.Int8Type, 1UL, false),
                            "structured_body_failed"
                        ),
                        (nativeThreadSumCase builder)
                            shape.Outcome.OutcomeType
                            shape.Outcome.FailedCase
                            [ shape.Outcome.FailedErrorField ]
                            [ failed ]
                            "structured_body_failure",
                        bodyOutcome,
                        "structured_body_terminal_failure"
                    ))

            if not bodyContract.NoPanic then
                let panicTag = if bodyContract.FailureType.IsSome then 2UL else 1UL

                bodyOutcome <-
                    builder.BuildSelect(
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntEQ,
                            bodyTag,
                            LLVMValueRef.CreateConstInt(context.Int8Type, panicTag, false),
                            "structured_body_panicked"
                        ),
                        (nativeThreadSumCase builder)
                            shape.Outcome.OutcomeType
                            shape.Outcome.PanickedCase
                            [ shape.Outcome.PanickedReportField ]
                            [ LLVMValueRef.CreateConstNull(llvmType shape.Outcome.PanickedReportType) ]
                            "structured_body_panic",
                        bodyOutcome,
                        "structured_body_terminal_panic"
                    )

            let bodyEvent =
                (nativeThreadSumCase builder)
                    shape.EventType
                    shape.BodyEventCase
                    [ shape.BodyEventField ]
                    [ bodyOutcome ]
                    "structured_body_event"

            let eventPointer =
                builder.BuildPointerCast(
                    eventBacking,
                    LLVMTypeRef.CreatePointer(llvmType shape.EventType, 0u),
                    "structured_events_typed"
                )

            builder.BuildStore(
                bodyEvent,
                builder.BuildGEP2(llvmType shape.EventType, eventPointer, [| zero64 |], "structured_body_event_address")
            )
            |> ignore

            let scopeAfterBody =
                builder.BuildLoad2(llvmType shape.ScopeType, scopeAddress, "structured_scope_after_body")

            let accepted =
                builder.BuildExtractValue(
                    scopeAfterBody,
                    fieldIndexes[shape.ScopeAcceptedField],
                    "structured_scope_final_count"
                )

            let slots =
                builder.BuildPointerCast(
                    builder.BuildStructGEP2(headerType, header, slotPlan.HeaderSlotsIndex, "structured_slots"),
                    LLVMTypeRef.CreatePointer(slotType, 0u),
                    "structured_slots_typed"
                )

            let loopEntry = builder.InsertBlock

            let joinCondition =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_join_condition")

            let joinSlot =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_join_slot")

            let skipSlot =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_join_skip")

            let joinNext =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_join_next")

            let joinedAll =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_joined_all")

            builder.BuildBr joinCondition |> ignore
            builder.PositionAtEnd joinCondition
            let index = builder.BuildPhi(context.Int64Type, "structured_join_index")
            index.AddIncoming([| zero64 |], [| loopEntry |], 1u)

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, accepted, "structured_join_more"),
                joinSlot,
                joinedAll
            )
            |> ignore

            builder.PositionAtEnd joinSlot
            let slot = builder.BuildGEP2(slotType, slots, [| index |], "structured_join_slot")

            let lifecycle =
                builder.BuildLoad2(
                    context.Int32Type,
                    builder.BuildStructGEP2(slotType, slot, slotPlan.StateIndex, "structured_lifecycle_address"),
                    "structured_lifecycle"
                )

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    lifecycle,
                    LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false),
                    "structured_child_started"
                ),
                skipSlot,
                joinNext
            )
            |> ignore

            builder.PositionAtEnd skipSlot

            let native =
                builder.BuildLoad2(
                    llvmType (nativeThreadPlan ()).NativeHandleType,
                    builder.BuildStructGEP2(slotType, slot, slotPlan.NativeIndex, "structured_native_address"),
                    "structured_native"
                )

            (joinNativeThread builder) native "structured_join"

            let environment =
                builder.BuildStructGEP2(slotType, slot, slotPlan.EnvironmentIndex, "structured_join_environment")

            let outcome =
                builder.BuildLoad2(
                    llvmType shape.Outcome.OutcomeType,
                    builder.BuildPointerCast(
                        environment,
                        LLVMTypeRef.CreatePointer(llvmType shape.Outcome.OutcomeType, 0u),
                        "structured_outcome_address"
                    ),
                    "structured_child_outcome"
                )

            let childRecord =
                builder.BuildInsertValue(
                    builder.BuildInsertValue(
                        (llvmType shape.ChildRecordType).Undef,
                        index,
                        fieldIndexes[shape.ChildIndexField],
                        "structured_child_index"
                    ),
                    outcome,
                    fieldIndexes[shape.ChildOutcomeField],
                    "structured_child_outcome"
                )

            let childEvent =
                (nativeThreadSumCase builder)
                    shape.EventType
                    shape.ChildEventCase
                    [ shape.ChildEventField ]
                    [ childRecord ]
                    "structured_child_event"

            let childEventIndex = builder.BuildAdd(index, one, "structured_child_event_index")

            builder.BuildStore(
                childEvent,
                builder.BuildGEP2(
                    llvmType shape.EventType,
                    eventPointer,
                    [| childEventIndex |],
                    "structured_child_event_address"
                )
            )
            |> ignore

            builder.BuildBr joinNext |> ignore

            builder.PositionAtEnd joinNext
            let next = builder.BuildAdd(index, one, "structured_join_next_index")
            let loopTail = builder.InsertBlock
            builder.BuildBr joinCondition |> ignore
            index.AddIncoming([| next |], [| loopTail |], 1u)
            builder.PositionAtEnd joinedAll
            (allocatorReclaim builder) provider contextWord scopeBacking "structured_scope_complete"

            // The events List's captured policy: the event type's structural discharge. A
            // MustDrop event type always gets one, even when it has nothing to discharge,
            // because a collection's policy word is never zero for a MustDrop payload (K46 (B):
            // LlvmCleanup.requirePolicyWord traps on a zero word).
            let eventDischargeWord =
                if
                    dischargeTypes.Contains shape.EventType
                    || unit.Layout.Cleanup.MustDropTypes.Contains shape.EventType
                then
                    let discharge =
                        match structuredEventDischarges.TryGetValue shape.EventType with
                        | true, discharge -> discharge
                        | false, _ ->
                            let functionType =
                                LLVMTypeRef.CreateFunction(unitType, [| llvmType shape.EventType |], false)

                            let mutable function' =
                                addUniqueFunction
                                    llvmModule
                                    (keyedHelperName
                                        caches.Naming
                                        "structured-event-discharge"
                                        [ Buk.Semantics.StableKey.value (caches.Naming.TypeKey shape.EventType) ])
                                    functionType

                            function'.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                            use builder = context.CreateBuilder()

                            builder.PositionAtEnd(context.AppendBasicBlock(function', "entry"))
                            (dischargeOwnedValue builder) shape.EventType (function'.GetParam(0u))

                            builder.BuildRet(LLVMValueRef.CreateConstNamedStruct(unitType, [||])) |> ignore

                            structuredEventDischarges.Add(shape.EventType, function')
                            function'

                    builder.BuildPtrToInt(discharge, context.Int64Type, "structured_event_discharge")
                else
                    zero64

            let ownerLayout =
                unit.Layout.StorageOwners
                |> List.find (fun owner -> owner.TypeId = shape.RepresentationType)

            let finalCount = builder.BuildAdd(accepted, one, "structured_event_final_count")
            let mutable events = (llvmType shape.RepresentationType).Undef

            events <-
                builder.BuildInsertValue(
                    events,
                    eventBacking,
                    ownerLayout.BackingPointerIndex,
                    "structured_events_backing"
                )

            events <-
                builder.BuildInsertValue(events, finalCount, ownerLayout.CountIndex.Value, "structured_events_count")

            events <-
                builder.BuildInsertValue(
                    events,
                    eventCount,
                    ownerLayout.CapacityIndex.Value,
                    "structured_events_capacity"
                )

            events <-
                builder.BuildInsertValue(events, provider, ownerLayout.ProviderWordIndex, "structured_events_provider")

            events <-
                builder.BuildInsertValue(events, contextWord, ownerLayout.ContextWordIndex, "structured_events_context")

            events <-
                builder.BuildInsertValue(
                    events,
                    eventDischargeWord,
                    ownerLayout.DischargeWordIndex.Value,
                    "structured_events_discharge"
                )

            events <-
                builder.BuildInsertValue(events, zero64, ownerLayout.CursorIndex.Value, "structured_events_cursor")

            builder.BuildInsertValue(
                (llvmType value.Type).Undef,
                events,
                fieldIndexes[shape.RepresentationField],
                "structured_scope_outcome"
            )
        | MirStructuredCallbackScope _ -> invalidOp "verified structured callback scope has malformed operands"
        | MirBinary(storageAllocator,
                    MirRetainedCallbackStart _,
                    ({ Kind = MirClosedThunk(target, captures, _, _, _) } as work)) ->
            let spawn = nativeThreadSpawnPlan value.Type
            let handle = nativeThreadHandlePlan spawn.HandleType
            let outcome = handle.Outcome
            let handleType = handle.HandleType
            let storageType = handle.StorageType
            let startFailureType = spawn.FailureType

            // The thread outlives the spawning frame, so its environment owns every capture
            // as a value and the callback passes that value. A capture the work takes by
            // address would name the spawning frame: admission (SEM227) rejects it, and
            // this lowering refuses it instead of passing a value where the work reads an
            // address.
            let captureArgument passing (_, capture: MirValue) =
                match passing, capture.Kind with
                | PassByValue, MirPass(_, _, _, _, passed) -> emitValue functionState passed
                | PassByAddress, MirPass _ -> invalidOp "verified Thread.Spawn work takes a capture by address"
                | _ -> invalidOp "verified Thread.Spawn capture has no passing mode"

            let arguments =
                List.map2 captureArgument (unit.Abi.ParameterPassing[target] |> List.take captures.Length) captures

            let targetValue, targetType = functions[target]
            let allocator = emitValue functionState storageAllocator

            let provider =
                builder.BuildExtractValue(
                    allocator,
                    unit.Layout.CapturedCapabilities.Head.ProviderWordIndex,
                    "thread_allocator_provider"
                )

            let contextWord =
                builder.BuildExtractValue(
                    allocator,
                    unit.Layout.CapturedCapabilities.Head.ContextWordIndex,
                    "thread_allocator_context"
                )

            let environmentType =
                context.GetStructType(
                    [| yield llvmType outcome.OutcomeType
                       yield context.Int64Type
                       yield context.Int64Type
                       yield! arguments |> List.map _.TypeOf |],
                    false
                )

            let environment =
                (allocatorAllocate builder)
                    provider
                    contextWord
                    environmentType.SizeOf
                    (LLVMValueRef.CreateConstInt(context.Int64Type, 8UL, false))
                    "thread_environment"

            let resultAddress = builder.BuildAlloca(llvmType value.Type, "thread_spawn_result")

            let allocationReady =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_allocated")

            let notAllocated =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_not_allocated")

            let continuation =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_spawn_continue")

            let allocationError =
                (nativeThreadSumCase builder)
                    spawn.StartErrorType
                    spawn.AllocationErrorCase
                    [ spawn.AllocationErrorField ]
                    [ LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false) ]
                    "thread_allocation_error"

            let platformError error =
                (nativeThreadSumCase builder)
                    spawn.StartErrorType
                    spawn.PlatformErrorCase
                    [ spawn.PlatformErrorField ]
                    [ error ]
                    "thread_platform_error"

            let notStarted error =
                let failure =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue(
                            (llvmType startFailureType).Undef,
                            emitValue functionState work,
                            fieldIndexes[spawn.FailureWorkField],
                            "thread_start_failure_work"
                        ),
                        error,
                        fieldIndexes[spawn.FailureErrorField],
                        "thread_start_failure_error"
                    )

                (nativeThreadSumCase builder)
                    value.Type
                    spawn.NotStartedCase
                    [ spawn.NotStartedFailureField ]
                    [ failure ]
                    "thread_not_started"

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    environment,
                    LLVMValueRef.CreateConstNull(pointerType),
                    "thread_environment_allocated"
                ),
                allocationReady,
                notAllocated
            )
            |> ignore

            builder.PositionAtEnd notAllocated
            builder.BuildStore(notStarted allocationError, resultAddress) |> ignore
            builder.BuildBr continuation |> ignore
            builder.PositionAtEnd allocationReady

            builder.BuildStore(provider, builder.BuildStructGEP2(environmentType, environment, 1u, "thread_provider"))
            |> ignore

            builder.BuildStore(contextWord, builder.BuildStructGEP2(environmentType, environment, 2u, "thread_context"))
            |> ignore

            arguments
            |> List.iteri (fun index argument ->
                builder.BuildStore(
                    argument,
                    builder.BuildStructGEP2(environmentType, environment, uint32 (index + 3), "thread_capture")
                )
                |> ignore)

            let callbackType =
                LLVMTypeRef.CreateFunction(
                    (if (nativeThreadPlan ()).CallbackReturnsI32 then
                         context.Int32Type
                     else
                         pointerType),
                    [| pointerType |],
                    false
                )

            let mutable callback =
                addUniqueFunction llvmModule (siteHelperName caches.Naming builder "thread") callbackType

            callback.Linkage <- LLVMLinkage.LLVMPrivateLinkage

            let callerBuilder = builder
            use builder = context.CreateBuilder()

            let callbackEntry = context.AppendBasicBlock(callback, "entry")
            builder.PositionAtEnd callbackEntry

            let callbackArguments =
                arguments
                |> List.mapi (fun index argument ->
                    builder.BuildLoad2(
                        argument.TypeOf,
                        builder.BuildStructGEP2(
                            environmentType,
                            callback.GetParam(0u),
                            uint32 (index + 3),
                            "thread_capture_address"
                        ),
                        "thread_capture_value"
                    ))
                |> List.toArray

            let called =
                builder.BuildCall2(targetType, targetValue, callbackArguments, "thread_work")

            let targetExit = exits[target]

            let completedValue, failureValue, panicked =
                if targetExit.FailureTag.IsNone && not targetExit.MayPanic then
                    called, None, None
                else
                    let tag = builder.BuildExtractValue(called, 0u, "thread_work_tag")
                    let completed = builder.BuildExtractValue(called, 1u, "thread_work_result")

                    let failure =
                        targetExit.FailureTag
                        |> Option.map (fun failureTag ->
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                tag,
                                tagValue targetExit failureTag,
                                "thread_work_failed"
                            ),
                            builder.BuildExtractValue(called, 2u, "thread_work_failure"))

                    let panic =
                        targetExit.PanicTag
                        |> Option.map (fun panicTag ->
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                tag,
                                tagValue targetExit panicTag,
                                "thread_work_panicked"
                            ))

                    completed, failure, panic

            let mutable threadOutcome =
                (nativeThreadSumCase builder)
                    outcome.OutcomeType
                    outcome.CompletedCase
                    [ outcome.CompletedValueField ]
                    [ completedValue ]
                    "thread_completed"

            match failureValue with
            | Some(condition, failed) ->
                threadOutcome <-
                    builder.BuildSelect(
                        condition,
                        (nativeThreadSumCase builder)
                            outcome.OutcomeType
                            outcome.FailedCase
                            [ outcome.FailedErrorField ]
                            [ failed ]
                            "thread_failed",
                        threadOutcome,
                        "thread_terminal_failure"
                    )
            | None -> ()

            match panicked with
            | Some condition ->
                threadOutcome <-
                    builder.BuildSelect(
                        condition,
                        (nativeThreadSumCase builder)
                            outcome.OutcomeType
                            outcome.PanickedCase
                            [ outcome.PanickedReportField ]
                            [ LLVMValueRef.CreateConstNull(llvmType outcome.PanickedReportType) ]
                            "thread_panicked",
                        threadOutcome,
                        "thread_terminal_panic"
                    )
            | None -> ()

            builder.BuildStore(
                threadOutcome,
                builder.BuildStructGEP2(environmentType, callback.GetParam(0u), 0u, "thread_outcome_address")
            )
            |> ignore

            if (nativeThreadPlan ()).CallbackReturnsI32 then
                builder.BuildRet(zero32) |> ignore
            else
                builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore

            let builder = callerBuilder

            let didStart, native, startError =
                (startNativeThread builder) callback environment "thread_start"

            let started = context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_started")

            let startFailed =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_start_failed")

            builder.BuildCondBr(didStart, started, startFailed) |> ignore

            builder.PositionAtEnd startFailed
            (allocatorReclaim builder) provider contextWord environment "thread_start_failure"

            builder.BuildStore(notStarted (platformError startError), resultAddress)
            |> ignore

            builder.BuildBr continuation |> ignore
            builder.PositionAtEnd started

            let storage =
                builder.BuildInsertValue(
                    builder.BuildInsertValue(
                        (llvmType storageType).Undef,
                        native,
                        fieldIndexes[handle.NativeField],
                        "thread_storage_native"
                    ),
                    environment,
                    fieldIndexes[handle.StateField],
                    "thread_storage_state"
                )

            let threadHandle =
                builder.BuildInsertValue(
                    (llvmType handleType).Undef,
                    storage,
                    fieldIndexes[handle.HandleStorageField],
                    "thread_handle"
                )

            builder.BuildStore(
                (nativeThreadSumCase builder)
                    value.Type
                    spawn.StartedCase
                    [ spawn.StartedHandleField ]
                    [ threadHandle ]
                    "thread_started",
                resultAddress
            )
            |> ignore

            builder.BuildBr continuation |> ignore
            builder.PositionAtEnd continuation
            builder.BuildLoad2(llvmType value.Type, resultAddress, "thread_spawn")
        | MirBinary(_, MirRetainedCallbackStart _, _) -> invalidOp "verified retained callback start lacks closed work"
        | MirUnary(MirRetainedCallbackFinish _, operand) ->
            let handle = nativeThreadHandlePlan operand.Type
            let outcomeType = handle.Outcome.OutcomeType
            let valueHandle = emitValue functionState operand

            let storage =
                builder.BuildExtractValue(valueHandle, fieldIndexes[handle.HandleStorageField], "thread_storage")

            let native =
                builder.BuildExtractValue(storage, fieldIndexes[handle.NativeField], "thread_native")

            let state =
                builder.BuildExtractValue(storage, fieldIndexes[handle.StateField], "thread_state")

            (joinNativeThread builder) native "thread_join"

            let outcome = builder.BuildLoad2(llvmType outcomeType, state, "thread_outcome")

            let controlHeaderType =
                context.GetStructType([| llvmType outcomeType; context.Int64Type; context.Int64Type |], false)

            let provider =
                builder.BuildLoad2(
                    context.Int64Type,
                    builder.BuildStructGEP2(controlHeaderType, state, 1u, "thread_provider"),
                    "thread_allocator_provider"
                )

            let contextWord =
                builder.BuildLoad2(
                    context.Int64Type,
                    builder.BuildStructGEP2(controlHeaderType, state, 2u, "thread_context"),
                    "thread_allocator_context"
                )

            (allocatorReclaim builder) provider contextWord state "thread_join"

            if value.Type = unit.Builtins.Unit then
                (dischargeOwnedValue builder) outcomeType outcome
                (llvmType value.Type).Undef
            else
                outcome
        | MirBinary(scope, MirStructuredChildStart _, work) ->
            let scopeShape = structuredScopePlanFor scope.Type
            let slotPlan = unit.Runtime.StructuredSlots[scope.Type]

            let slotType, headerType, environmentType, workType =
                structuredSlotTypes scope.Type scopeShape.Outcome.OutcomeType

            let workType =
                workType
                |> Option.defaultWith (fun () -> invalidOp "verified structured child has no callable contract")

            let _, workContract = (nativeThreadPlan ()).StructuredWork[scope.Type]

            // Closed work's environment is written into the slot's capture storage, which
            // the plan sized from the starts it found; a start the plan missed would
            // write past its slot.
            match work.Kind with
            | MirClosedThunk(_, captures, _, _, _) when
                not (List.contains (RuntimePlan.structuredCaptureEnvironment captures) slotPlan.CaptureEnvironments)
                ->
                invalidOp "admitted structured slot has no storage for this child's capture environment"
            | _ -> ()

            let child = structuredChildPlan value.Type workType scopeShape.StartErrorType
            let scopeAddress = addressOf functionState scope

            let scopeValue =
                builder.BuildLoad2(llvmType scope.Type, scopeAddress, "structured_scope")

            let capacity =
                builder.BuildExtractValue(
                    scopeValue,
                    fieldIndexes[scopeShape.ScopeCapacityField],
                    "structured_scope_capacity"
                )

            let accepted =
                builder.BuildExtractValue(
                    scopeValue,
                    fieldIndexes[scopeShape.ScopeAcceptedField],
                    "structured_scope_accepted"
                )

            let state =
                builder.BuildExtractValue(
                    scopeValue,
                    fieldIndexes[scopeShape.ScopeStateField],
                    "structured_scope_state"
                )

            let resultAddress =
                builder.BuildAlloca(llvmType value.Type, "structured_child_result")

            let reserved =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_child_reserved")

            let exhausted =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_child_capacity")

            let continuation =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_child_continue")

            // A structured child's environment lives in its scope slot when one is given;
            // otherwise the work closure uses its planned slot.
            let returnedWork environment =
                match environment with
                | Some slot ->
                    let slots =
                        Dictionary<MirValue, LLVMValueRef>(
                            functionState.ClosureEnvironments.Slots,
                            HashIdentity.Reference
                        )

                    slots[work] <- slot

                    emitValue
                        { functionState with
                            ClosureEnvironments =
                                { functionState.ClosureEnvironments with
                                    Slots = slots } }
                        work
                | None -> emitValue functionState work

            let capacityResult () =
                let payload =
                    builder.BuildInsertValue(
                        (llvmType child.CapacityType).Undef,
                        returnedWork None,
                        fieldIndexes[child.CapacityWorkField],
                        "structured_capacity_work"
                    )

                (nativeThreadSumCase builder)
                    value.Type
                    child.CapacityCase
                    [ child.CapacityField ]
                    [ payload ]
                    "structured_capacity"

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, accepted, capacity, "structured_child_has_capacity"),
                reserved,
                exhausted
            )
            |> ignore

            builder.PositionAtEnd exhausted
            builder.BuildStore(capacityResult (), resultAddress) |> ignore
            builder.BuildBr continuation |> ignore
            builder.PositionAtEnd reserved

            let nextAccepted =
                builder.BuildAdd(
                    accepted,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                    "structured_child_next"
                )

            builder.BuildStore(
                builder.BuildInsertValue(
                    scopeValue,
                    nextAccepted,
                    fieldIndexes[scopeShape.ScopeAcceptedField],
                    "structured_scope_updated"
                ),
                scopeAddress
            )
            |> ignore

            let header =
                builder.BuildPointerCast(state, LLVMTypeRef.CreatePointer(headerType, 0u), "structured_header")

            let slots =
                builder.BuildPointerCast(
                    builder.BuildStructGEP2(headerType, header, slotPlan.HeaderSlotsIndex, "structured_slots"),
                    LLVMTypeRef.CreatePointer(slotType, 0u),
                    "structured_slots_typed"
                )

            let slot = builder.BuildGEP2(slotType, slots, [| accepted |], "structured_slot")

            builder.BuildStore(
                LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                builder.BuildStructGEP2(slotType, slot, slotPlan.StateIndex, "structured_lifecycle_initial")
            )
            |> ignore

            let environmentStorage =
                builder.BuildStructGEP2(slotType, slot, slotPlan.EnvironmentIndex, "structured_environment")

            let environment =
                builder.BuildPointerCast(
                    environmentStorage,
                    LLVMTypeRef.CreatePointer(environmentType, 0u),
                    "structured_environment_typed"
                )

            let storedWork =
                returnedWork (
                    Some(
                        builder.BuildStructGEP2(slotType, slot, slotPlan.CaptureIndex, "structured_capture_environment")
                    )
                )

            builder.BuildStore(
                storedWork,
                builder.BuildStructGEP2(environmentType, environment, slotPlan.WorkIndex, "structured_work_address")
            )
            |> ignore

            let callbackType =
                LLVMTypeRef.CreateFunction(
                    (if (nativeThreadPlan ()).CallbackReturnsI32 then
                         context.Int32Type
                     else
                         pointerType),
                    [| pointerType |],
                    false
                )

            let mutable callback =
                addUniqueFunction llvmModule (siteHelperName caches.Naming builder "structured-child") callbackType

            callback.Linkage <- LLVMLinkage.LLVMPrivateLinkage

            let callerBuilder = builder
            use builder = context.CreateBuilder()

            builder.PositionAtEnd(context.AppendBasicBlock(callback, "entry"))

            let callbackEnvironment =
                builder.BuildPointerCast(
                    callback.GetParam(0u),
                    LLVMTypeRef.CreatePointer(environmentType, 0u),
                    "structured_callback_environment"
                )

            let callbackWork =
                builder.BuildLoad2(
                    llvmType workType,
                    builder.BuildStructGEP2(
                        environmentType,
                        callbackEnvironment,
                        slotPlan.WorkIndex,
                        "structured_callback_work_address"
                    ),
                    "structured_callback_work"
                )

            let workFunction =
                builder.BuildExtractValue(callbackWork, 0u, "structured_work_function")

            let workEnvironment =
                builder.BuildExtractValue(callbackWork, 1u, "structured_work_environment")

            let workPhysicalType =
                LLVMTypeRef.CreateFunction(callableExitTypes[workType], [| pointerType |], false)

            let called =
                builder.BuildCall2(
                    workPhysicalType,
                    builder.BuildPointerCast(workFunction, pointerType, "structured_work_target"),
                    [| workEnvironment |],
                    "structured_work"
                )

            let tag = builder.BuildExtractValue(called, 0u, "structured_work_tag")
            let completedValue = builder.BuildExtractValue(called, 1u, "structured_work_result")
            let failureValue = builder.BuildExtractValue(called, 2u, "structured_work_failure")

            let mutable terminal =
                (nativeThreadSumCase builder)
                    scopeShape.Outcome.OutcomeType
                    scopeShape.Outcome.CompletedCase
                    [ scopeShape.Outcome.CompletedValueField ]
                    [ completedValue ]
                    "structured_child_completed"

            terminal <-
                builder.BuildSelect(
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        tag,
                        LLVMValueRef.CreateConstInt(context.Int8Type, 1UL, false),
                        "structured_work_failed"
                    ),
                    (nativeThreadSumCase builder)
                        scopeShape.Outcome.OutcomeType
                        scopeShape.Outcome.FailedCase
                        [ scopeShape.Outcome.FailedErrorField ]
                        [ failureValue ]
                        "structured_child_failed",
                    terminal,
                    "structured_child_terminal_failure"
                )

            if not workContract.NoPanic then
                terminal <-
                    builder.BuildSelect(
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntEQ,
                            tag,
                            LLVMValueRef.CreateConstInt(context.Int8Type, 2UL, false),
                            "structured_work_panicked"
                        ),
                        (nativeThreadSumCase builder)
                            scopeShape.Outcome.OutcomeType
                            scopeShape.Outcome.PanickedCase
                            [ scopeShape.Outcome.PanickedReportField ]
                            [ LLVMValueRef.CreateConstNull(llvmType scopeShape.Outcome.PanickedReportType) ]
                            "structured_child_panicked",
                        terminal,
                        "structured_child_terminal_panic"
                    )

            builder.BuildStore(
                terminal,
                builder.BuildStructGEP2(
                    environmentType,
                    callbackEnvironment,
                    slotPlan.OutcomeIndex,
                    "structured_child_outcome"
                )
            )
            |> ignore

            if (nativeThreadPlan ()).CallbackReturnsI32 then
                builder.BuildRet(zero32) |> ignore
            else
                builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore

            let builder = callerBuilder

            let didStart, native, startError =
                (startNativeThread builder) callback environment "structured_child_start"

            let started =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_child_started")

            let rejected =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_child_rejected")

            builder.BuildCondBr(didStart, started, rejected) |> ignore

            builder.PositionAtEnd rejected

            let platformError =
                (nativeThreadSumCase builder)
                    scopeShape.StartErrorType
                    scopeShape.PlatformErrorCase
                    [ scopeShape.PlatformErrorField ]
                    [ startError ]
                    "structured_platform_error"

            let rejectedRecord =
                builder.BuildInsertValue(
                    builder.BuildInsertValue(
                        (llvmType scopeShape.RejectedRecordType).Undef,
                        accepted,
                        fieldIndexes[scopeShape.RejectedIndexField],
                        "structured_rejected_index"
                    ),
                    platformError,
                    fieldIndexes[scopeShape.RejectedErrorField],
                    "structured_rejected_error"
                )

            let rejectedEvent =
                (nativeThreadSumCase builder)
                    scopeShape.EventType
                    scopeShape.RejectedEventCase
                    [ scopeShape.RejectedEventField ]
                    [ rejectedRecord ]
                    "structured_rejected_event"

            let events =
                builder.BuildLoad2(
                    pointerType,
                    builder.BuildStructGEP2(headerType, header, slotPlan.HeaderEventsIndex, "structured_events_address"),
                    "structured_events"
                )

            let eventIndex =
                builder.BuildAdd(
                    accepted,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                    "structured_event_index"
                )

            builder.BuildStore(
                rejectedEvent,
                builder.BuildGEP2(
                    llvmType scopeShape.EventType,
                    builder.BuildPointerCast(
                        events,
                        LLVMTypeRef.CreatePointer(llvmType scopeShape.EventType, 0u),
                        "structured_events_typed"
                    ),
                    [| eventIndex |],
                    "structured_rejected_event_address"
                )
            )
            |> ignore

            let failure =
                builder.BuildInsertValue(
                    builder.BuildInsertValue(
                        (llvmType child.NotStartedType).Undef,
                        storedWork,
                        fieldIndexes[child.NotStartedWorkField],
                        "structured_rejected_work"
                    ),
                    platformError,
                    fieldIndexes[child.NotStartedErrorField],
                    "structured_rejected_platform"
                )

            builder.BuildStore(
                (nativeThreadSumCase builder)
                    value.Type
                    child.NotStartedCase
                    [ child.NotStartedField ]
                    [ failure ]
                    "structured_not_started",
                resultAddress
            )
            |> ignore

            builder.BuildBr continuation |> ignore

            builder.PositionAtEnd started

            builder.BuildStore(
                native,
                builder.BuildStructGEP2(slotType, slot, slotPlan.NativeIndex, "structured_native")
            )
            |> ignore

            builder.BuildStore(
                LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false),
                builder.BuildStructGEP2(slotType, slot, slotPlan.StateIndex, "structured_lifecycle")
            )
            |> ignore

            builder.BuildStore(
                (nativeThreadSumCase builder) value.Type child.StartedCase [] [] "structured_started",
                resultAddress
            )
            |> ignore

            builder.BuildBr continuation |> ignore

            builder.PositionAtEnd continuation
            builder.BuildLoad2(llvmType value.Type, resultAddress, "structured_child_result")
        | MirBinary(scope, MirScopeSpawn primitive, ({ Kind = MirClosedThunk(target, captures, _, _, _) } as work)) ->
            let plan = unit.Runtime.RuntimeScopes[(scope.Type, value.Type, primitive)]

            let sumCase typeId caseId fieldId payload label =
                (nativeThreadSumCase builder) typeId caseId [ fieldId ] payload ("scope_" + label)

            let scopeAddress = addressOf functionState scope

            let scopeValue =
                builder.BuildLoad2(llvmType scope.Type, scopeAddress, "scope_owner")

            let capacity =
                builder.BuildExtractValue(scopeValue, fieldIndexes[plan.CapacityField], "scope_capacity")

            let accepted =
                builder.BuildExtractValue(scopeValue, fieldIndexes[plan.AcceptedField], "scope_accepted")

            let acceptedBlock =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "scope_spawn_accepted")

            let capacityBlock =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "scope_spawn_capacity")

            let continuation =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "scope_spawn_continue")

            let resultAddress = builder.BuildAlloca(llvmType value.Type, "scope_spawn_result")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, accepted, capacity, "scope_has_capacity"),
                acceptedBlock,
                capacityBlock
            )
            |> ignore

            builder.PositionAtEnd capacityBlock

            builder.BuildStore(
                sumCase value.Type plan.CapacityCase plan.CapacityWorkField [ emitValue functionState work ] "capacity",
                resultAddress
            )
            |> ignore

            builder.BuildBr continuation |> ignore

            builder.PositionAtEnd acceptedBlock

            builder.BuildStore(
                builder.BuildInsertValue(
                    scopeValue,
                    builder.BuildAdd(
                        accepted,
                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                        "scope_next_accepted"
                    ),
                    fieldIndexes[plan.AcceptedField],
                    "scope_accepted_owner"
                ),
                scopeAddress
            )
            |> ignore

            let targetValue, targetType = functions[target]

            let captureArgument passing (_, capture: MirValue) =
                match capture.Kind with
                | MirPass _ -> passArgument functionState passing capture
                | _ -> emitValue functionState capture

            let called =
                builder.BuildCall2(
                    targetType,
                    targetValue,
                    List.map2 captureArgument unit.Abi.ParameterPassing[target] captures
                    |> List.toArray,
                    "scope_work"
                )

            let targetExit = exits[target]

            let completedValue, failureValue, panicked =
                if targetExit.FailureTag.IsNone && not targetExit.MayPanic then
                    called, None, None
                else
                    let tag = builder.BuildExtractValue(called, 0u, "scope_work_tag")
                    let completed = builder.BuildExtractValue(called, 1u, "scope_work_result")

                    let failure =
                        targetExit.FailureTag
                        |> Option.map (fun failureTag ->
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                tag,
                                tagValue targetExit failureTag,
                                "scope_work_failed"
                            ),
                            builder.BuildExtractValue(called, 2u, "scope_work_failure"))

                    let panic =
                        targetExit.PanicTag
                        |> Option.map (fun panicTag ->
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                tag,
                                tagValue targetExit panicTag,
                                "scope_work_panicked"
                            ))

                    completed, failure, panic

            let childType = plan.ChildType
            let outcomeType = plan.OutcomeType

            let mutable outcome =
                sumCase outcomeType plan.CompletedCase plan.CompletedField [ completedValue ] "completed"

            match failureValue with
            | Some(condition, failed) ->
                outcome <-
                    builder.BuildSelect(
                        condition,
                        sumCase outcomeType plan.FailedCase plan.FailedField [ failed ] "failed",
                        outcome,
                        "scope_terminal_failure"
                    )
            | None -> ()

            match panicked with
            | Some condition ->
                outcome <-
                    builder.BuildSelect(
                        condition,
                        sumCase
                            outcomeType
                            plan.PanickedCase
                            plan.PanickedField
                            [ LLVMValueRef.CreateConstNull(llvmType plan.PanicReportType) ]
                            "panicked",
                        outcome,
                        "scope_terminal_panic"
                    )
            | None -> ()

            let child =
                builder.BuildInsertValue(
                    (llvmType childType).Undef,
                    outcome,
                    fieldIndexes[plan.ChildOutcomeField],
                    "scope_child"
                )

            builder.BuildStore(sumCase value.Type plan.StartedCase plan.StartedField [ child ] "started", resultAddress)
            |> ignore

            builder.BuildBr continuation |> ignore
            builder.PositionAtEnd continuation
            builder.BuildLoad2(llvmType value.Type, resultAddress, "scope_spawn")
        | _ -> invalidOp "verified MIR value reached the wrong LLVM emission family"
