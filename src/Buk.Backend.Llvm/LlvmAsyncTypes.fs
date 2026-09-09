// What this file is:
// The physical async frame and runtime-header type owner.
// What it does:
// Builds named frame types from planned field roles and verifies their size, alignment and offsets.
// Why and how:
// Frame field indices come from Codegen, including retained locals and closure environments; LLVM checks their representation without repeating liveness analysis.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmAsyncTypes =
    let execution
        (localFunctions: Map<FunctionId, MirFunction>)
        (importedFunctions: Map<FunctionId, MirImportedFunction>)
        target
        =
        Map.tryFind target localFunctions
        |> Option.map _.Execution
        |> Option.orElseWith (fun () -> Map.tryFind target importedFunctions |> Option.map _.Execution)
        |> Option.defaultWith (fun () ->
            invalidOp $"missing execution contract for function #{FunctionId.value target}")

    let runtimeHeaderIndex (unit: CodegenUnit) role =
        unit.Runtime.Header |> List.find (_.Role >> (=) role) |> _.Field.Index

    let runtimeSchedulerIndex (unit: CodegenUnit) role =
        unit.Runtime.Scheduler |> List.find (_.Role >> (=) role) |> _.Field.Index

    let asyncState (unit: CodegenUnit) functionId blockId =
        unit.Runtime.AsyncFunctions[functionId].States
        |> List.find (fun state -> state.Role = LogicalState blockId)
        |> _.Encoding

    let asyncInitialState (unit: CodegenUnit) functionId =
        unit.Runtime.AsyncFunctions[functionId].States
        |> List.find (_.Role >> (=) PrimitiveInitialState)
        |> _.Encoding


    /// Fills async frame types in the field-index order prescribed by their plans.
    let declareFrames
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mir: UncheckedMir)
        (runtimePhysicalType: RuntimePhysicalType -> LLVMTypeRef)
        =
        let asyncHeaderTypes =
            unit.Runtime.Header
            |> List.sortBy _.Field.Index
            |> List.map (_.Field.Type >> runtimePhysicalType)
            |> List.toArray

        let asyncHeaderType = context.CreateNamedStruct("buk_async_frame_header")
        asyncHeaderType.StructSetBody(asyncHeaderTypes, false)

        let asyncSchedulerType = context.CreateNamedStruct("buk_async_scheduler")

        asyncSchedulerType.StructSetBody(
            unit.Runtime.Scheduler
            |> List.sortBy _.Field.Index
            |> List.map (_.Field.Type >> runtimePhysicalType)
            |> List.toArray,
            false
        )

        let runtimeHeaderIndex = runtimeHeaderIndex unit

        let runtimeSchedulerIndex = runtimeSchedulerIndex unit

        let runtimePolicy = unit.Runtime.Policy

        match runtimePolicy.Workers, runtimePolicy.FramePool, runtimePolicy.ReadyQueue with
        | SingleWorkerNonReentrant, IntrusiveFreeList, BoundedFifo -> ()

        let asyncSchedulerPointerType = LLVMTypeRef.CreatePointer(asyncSchedulerType, 0u)

        let asyncFrameTypes = Dictionary<FunctionId, LLVMTypeRef>()
        let asyncLocalIndexes = Dictionary<FunctionId * LocalId, uint32>()
        let asyncRetainedLocals = Dictionary<FunctionId, Set<LocalId>>()
        let asyncClosureIndexes = Dictionary<FunctionId * BlockId * int, uint32>()
        let asyncInvokeIndexes = Dictionary<FunctionId * BlockId, uint32 * uint32>()
        let asyncAwaitPoints = Dictionary<FunctionId * BlockId, int>()
        let asyncInitializerTypes = Dictionary<FunctionId, LLVMTypeRef>()
        let asyncInitializers = Dictionary<FunctionId, LLVMValueRef>()
        let asyncCancelFunctions = Dictionary<FunctionId, LLVMValueRef>()
        let asyncFrameSizes = Dictionary<FunctionId, uint64>()

        let asyncState = asyncState unit

        let asyncInitialState = asyncInitialState unit

        for function' in mir.Functions do
            if function'.Execution = Buk.Semantics.Suspending then
                let plan = unit.Runtime.AsyncFunctions[function'.FunctionId]

                let frameType =
                    context.CreateNamedStruct($"buk_async_frame_{FunctionId.value function'.FunctionId}")

                let fields = ResizeArray<LLVMTypeRef>(asyncHeaderTypes)

                let retained =
                    plan.Fields
                    |> List.choose (fun field ->
                        match field.Role with
                        | RetainedLocal local -> Some local
                        | _ -> None)
                    |> Set.ofList

                asyncRetainedLocals.Add(function'.FunctionId, retained)

                for field in plan.Fields |> List.sortBy _.Field.Index do
                    if field.Field.Index <> uint32 fields.Count then
                        invalidOp "verified RuntimePlan frame fields are not contiguous"

                    match field.Role with
                    | RetainedLocal local -> asyncLocalIndexes.Add((function'.FunctionId, local), field.Field.Index)
                    | ClosureEnvironment(block, instructionIndex) ->
                        asyncClosureIndexes.Add((function'.FunctionId, block, instructionIndex), field.Field.Index)
                    | ResultArea -> ()

                    fields.Add(runtimePhysicalType field.Field.Type)

                plan.SuspensionEdges
                |> List.iter (fun edge ->
                    asyncAwaitPoints[(function'.FunctionId, edge.InvokeBlock)] <- edge.SuspensionPoint)

                plan.ResultSlots
                |> List.iter (fun slot ->
                    asyncInvokeIndexes.Add((function'.FunctionId, slot.Block), (slot.FieldIndex, slot.FieldIndex)))

                frameType.StructSetBody(fields.ToArray(), false)
                asyncFrameTypes.Add(function'.FunctionId, frameType)

        asyncHeaderType,
        asyncSchedulerType,
        runtimeHeaderIndex,
        runtimeSchedulerIndex,
        runtimePolicy,
        asyncSchedulerPointerType,
        asyncFrameTypes,
        asyncLocalIndexes,
        asyncRetainedLocals,
        asyncClosureIndexes,
        asyncInvokeIndexes,
        asyncAwaitPoints,
        asyncInitializerTypes,
        asyncInitializers,
        asyncCancelFunctions,
        asyncFrameSizes,
        asyncState,
        asyncInitialState

    /// Checks LLVM size, alignment and field offsets against the admitted frame plans.
    let verifyFrames
        (unit: CodegenUnit)
        (mir: UncheckedMir)
        (asyncFrameTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncFrameSizes: Dictionary<FunctionId, uint64>)
        =
        let asyncTargetData =
            LLVMTargetDataRef.FromStringRepresentation(unit.Layout.Target.DataLayout)

        try
            for function' in mir.Functions do
                if function'.Execution = Buk.Semantics.Suspending then
                    let frameType = asyncFrameTypes[function'.FunctionId]
                    let alignment = asyncTargetData.ABIAlignmentOfType frameType
                    let planned = unit.Runtime.AsyncFunctions[function'.FunctionId]

                    let actualSize = asyncTargetData.ABISizeOfType frameType

                    let differingField =
                        planned.Fields
                        |> List.tryFind (fun field ->
                            asyncTargetData.OffsetOfElement(frameType, field.Field.Index)
                            <> uint64 field.Field.Offset)

                    if
                        alignment <> uint32 planned.FrameAlignment
                        || actualSize <> uint64 planned.FrameSize
                    then
                        let offsets =
                            planned.Fields
                            |> List.map (fun field ->
                                $"{field.Field.Index}:{field.Field.Offset}/{asyncTargetData.OffsetOfElement(frameType, field.Field.Index)}:{field.Field.Size}:{field.Role}")
                            |> String.concat ","

                        invalidOp
                            $"verified RuntimePlan frame differs from target data: planned={planned.FrameSize}/{planned.FrameAlignment} actual={actualSize}/{alignment} fields={offsets}"
                    elif differingField.IsSome then
                        let field = differingField.Value
                        let actual = asyncTargetData.OffsetOfElement(frameType, field.Field.Index)

                        invalidOp
                            $"verified RuntimePlan field {field.Field.Index} differs: planned={field.Field.Offset} actual={actual}"

                    asyncFrameSizes.Add(function'.FunctionId, asyncTargetData.ABISizeOfType frameType)
        finally
            LLVM.DisposeTargetData asyncTargetData

        ()
