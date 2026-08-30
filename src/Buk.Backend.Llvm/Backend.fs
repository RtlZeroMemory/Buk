namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

module internal LlvmLowering =
    let private initialization =
        lazy
            LLVM.InitializeX86TargetInfo()
            LLVM.InitializeX86Target()
            LLVM.InitializeX86TargetMC()
            LLVM.InitializeX86AsmPrinter()

    let internal withModule functionSymbols emitStartup unit action =
        if not (Abi.verify unit) then
            Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'"
        else
            try
                initialization.Force()
                use context = LLVMContextRef.Create()
                let mutable llvmModule = context.CreateModuleWithName unit.ModuleName

                try
                    use builder = context.CreateBuilder()
                    llvmModule.Target <- unit.Abi.Target.Triple
                    llvmModule.DataLayout <- unit.Abi.Target.DataLayout
                    let mir = Pipeline.value unit.Mir

                    let foreignAbi =
                        unit.Abi.ForeignFunctions
                        |> List.map (fun function' -> function'.FunctionId, function')
                        |> Map.ofList

                    let usesSystemAllocator =
                        mir.Functions
                        |> List.exists (fun function' ->
                            (function'.Parameters
                             |> List.exists (fun parameter -> parameter.Type = unit.Builtins.Allocator))
                            || (function'.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirSystemBoxAllocate _)
                                    | Some(MirSystemListReserve _) -> true
                                    | _ -> false)))

                    let mirTypes =
                        mir.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                    let expectedSharedControls =
                        mir.Types
                        |> List.choose (fun definition ->
                            match definition.Kind with
                            | MirShared payload
                            | MirWeak payload -> Some payload
                            | _ -> None)
                        |> Set.ofList

                    let plannedSharedControls =
                        unit.Layout.SharedControlBlocks |> List.map _.PayloadType

                    if
                        plannedSharedControls.Length
                        <> (plannedSharedControls |> Set.ofList |> Set.count)
                        || (plannedSharedControls |> Set.ofList) <> expectedSharedControls
                    then
                        invalidOp "shared control-block plan does not match MIR ownership types"

                    let fixedArrays =
                        mir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

                    let userTypes = Dictionary<TypeId, LLVMTypeRef>()
                    let allocatorType = context.CreateNamedStruct("buk_captured_allocator")
                    allocatorType.StructSetBody([| context.Int64Type; context.Int64Type |], false)
                    let systemContextType = context.CreateNamedStruct("buk_system_allocator_context")

                    systemContextType.StructSetBody(
                        [| LLVMTypeRef.CreatePointer(context.Int8Type, 0u); context.Int64Type |],
                        false
                    )

                    for definition in unit.Layout.Types do
                        match definition.Representation with
                        | PlannedAddress _ -> ()
                        | _ ->
                            userTypes.Add(
                                definition.TypeId,
                                context.CreateNamedStruct($"buk_type_{TypeId.value definition.TypeId}")
                            )

                    let unitType = context.CreateNamedStruct("buk_unit")
                    unitType.StructSetBody([||], false)
                    let stringViewType = context.CreateNamedStruct("buk_string_view")

                    stringViewType.StructSetBody(
                        [| LLVMTypeRef.CreatePointer(context.Int8Type, 0u); context.Int64Type |],
                        false
                    )

                    let layoutsByType =
                        unit.Layout.Types
                        |> List.map (fun layout -> layout.TypeId, layout)
                        |> Map.ofList

                    let rec llvmType type' =
                        if type' = unit.Builtins.I32 then
                            context.Int32Type
                        elif type' = unit.Builtins.I64 then
                            context.Int64Type
                        elif type' = unit.Builtins.U8 then
                            context.Int8Type
                        elif type' = unit.Builtins.U16 then
                            context.Int16Type
                        elif type' = unit.Builtins.U32 then
                            context.Int32Type
                        elif type' = unit.Builtins.USize then
                            context.Int64Type
                        elif type' = unit.Builtins.Bool then
                            context.Int1Type
                        elif type' = unit.Builtins.Unit then
                            unitType
                        elif type' = unit.Builtins.StringView then
                            stringViewType
                        elif type' = unit.Builtins.Allocator then
                            allocatorType
                        elif
                            Map.tryFind type' mirTypes
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirOpaque representation -> representation = unit.Builtins.Allocator
                                | _ -> false)
                        then
                            allocatorType
                        elif type' = unit.Builtins.AllocError then
                            context.Int32Type
                        elif type' = unit.Builtins.CVoid then
                            context.VoidType
                        elif
                            type' = unit.Builtins.CChar
                            || type' = unit.Builtins.CSChar
                            || type' = unit.Builtins.CUChar
                            || type' = unit.Builtins.CBool
                        then
                            context.Int8Type
                        elif
                            type' = unit.Builtins.CShort
                            || type' = unit.Builtins.CUShort
                            || type' = unit.Builtins.CWChar
                        then
                            context.Int16Type
                        elif
                            type' = unit.Builtins.CInt
                            || type' = unit.Builtins.CUInt
                            || type' = unit.Builtins.CLong
                            || type' = unit.Builtins.CULong
                        then
                            context.Int32Type
                        elif
                            type' = unit.Builtins.CLongLong
                            || type' = unit.Builtins.CULongLong
                            || type' = unit.Builtins.CSize
                            || type' = unit.Builtins.CSSize
                        then
                            context.Int64Type
                        elif type' = unit.Builtins.CFloat then
                            context.FloatType
                        elif type' = unit.Builtins.CDouble then
                            context.DoubleType
                        elif
                            Map.tryFind type' layoutsByType
                            |> Option.exists (fun layout ->
                                match layout.Representation with
                                | PlannedAddress _ -> true
                                | _ -> false)
                        then
                            match layoutsByType[type'].Representation with
                            | PlannedAddress payload -> LLVMTypeRef.CreatePointer(llvmType payload, 0u)
                            | _ -> invalidOp "unreachable planned address representation"
                        elif userTypes.ContainsKey type' then
                            userTypes[type']
                        else
                            invalidOp "verified CodegenReady MIR contains an unsupported type"

                    let fieldIndexes = Dictionary<FieldId, uint32>()
                    let cases = Dictionary<CaseId, PlannedCase>()
                    let caseTags = Dictionary<CaseId, int32>()
                    let tagIndexes = Dictionary<TypeId, uint32>()

                    for definition in unit.Layout.Types do
                        match definition.TagElementIndex with
                        | Some index -> tagIndexes.Add(definition.TypeId, index)
                        | None -> ()

                        for field in definition.Fields do
                            fieldIndexes.Add(field.FieldId, field.ElementIndex)

                        for case in definition.Cases do
                            cases.Add(case.CaseId, case)
                            caseTags.Add(case.CaseId, case.Tag)

                            for field in case.Fields do
                                fieldIndexes.Add(field.FieldId, field.ElementIndex)

                        match definition.Representation with
                        | PlannedBoxOwner ->
                            userTypes[definition.TypeId]
                                .StructSetBody(
                                    [| LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
                                       context.Int64Type
                                       context.Int64Type |],
                                    false
                                )
                        | PlannedListOwner ->
                            userTypes[definition.TypeId]
                                .StructSetBody(
                                    [| LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
                                       context.Int64Type
                                       context.Int64Type
                                       context.Int64Type
                                       context.Int64Type
                                       context.Int64Type
                                       context.Int64Type |],
                                    false
                                )
                        | PlannedErasedInterface ->
                            userTypes[definition.TypeId]
                                .StructSetBody(
                                    [| LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
                                       LLVMTypeRef.CreatePointer(context.Int8Type, 0u) |],
                                    false
                                )
                        | PlannedAddressCount payload ->
                            userTypes[definition.TypeId]
                                .StructSetBody(
                                    [| LLVMTypeRef.CreatePointer(llvmType payload, 0u); context.Int64Type |],
                                    false
                                )
                        | PlannedAddress _ -> ()
                        | PlannedFixedArray(payload, length) ->
                            userTypes[definition.TypeId]
                                .StructSetBody([| LLVMTypeRef.CreateArray2(llvmType payload, length) |], false)
                        | PlannedPackedAggregate ->
                            userTypes[definition.TypeId]
                                .StructSetBody(definition.Elements |> List.map llvmType |> List.toArray, true)
                        | PlannedCUnion(carrier, trailingBytes) ->
                            let fields =
                                if trailingBytes = 0UL then
                                    [| llvmType carrier |]
                                else
                                    [| llvmType carrier
                                       LLVMTypeRef.CreateArray2(context.Int8Type, trailingBytes) |]

                            userTypes[definition.TypeId].StructSetBody(fields, false)
                        | PlannedAggregate ->
                            match mirTypes[definition.TypeId].Kind with
                            | MirAtomic payload when payload = unit.Builtins.Bool ->
                                userTypes[definition.TypeId].StructSetBody([| context.Int8Type |], false)
                            | _ ->
                                userTypes[definition.TypeId]
                                    .StructSetBody(definition.Elements |> List.map llvmType |> List.toArray, false)

                    let sharedControlTypes = Dictionary<TypeId, LLVMTypeRef>()

                    let sharedControlPlan payload =
                        unit.Layout.SharedControlBlocks
                        |> List.find (fun plan -> plan.PayloadType = payload)

                    let sharedControlType payload =
                        match sharedControlTypes.TryGetValue payload with
                        | true, type' -> type'
                        | false, _ ->
                            let plan = sharedControlPlan payload
                            let type' = context.CreateNamedStruct($"buk_shared_control_{TypeId.value payload}")

                            let fields = Array.zeroCreate 5
                            fields[int plan.StrongCountIndex] <- context.Int64Type
                            fields[int plan.WeakCountIndex] <- context.Int64Type
                            fields[int plan.ProviderWordIndex] <- context.Int64Type
                            fields[int plan.ContextWordIndex] <- context.Int64Type
                            fields[int plan.PayloadIndex] <- llvmType payload

                            type'.StructSetBody(fields, false)

                            sharedControlTypes.Add(payload, type')
                            type'

                    let targetData =
                        LLVMTargetDataRef.FromStringRepresentation(unit.Layout.Target.DataLayout)

                    try
                        let allocatorLayout = unit.Layout.CapturedCapabilities |> List.exactlyOne

                        if
                            targetData.ABISizeOfType unitType <> 0UL
                            || targetData.ABIAlignmentOfType unitType <> 1u
                        then
                            invalidOp "LLVM Unit layout differs from the verified builtin layout"

                        if
                            targetData.ABISizeOfType stringViewType <> 16UL
                            || targetData.ABIAlignmentOfType stringViewType <> 8u
                        then
                            invalidOp "LLVM StringView layout differs from the verified builtin layout"

                        if
                            allocatorLayout.TypeId <> unit.Builtins.Allocator
                            || targetData.ABISizeOfType allocatorType <> uint64 allocatorLayout.Size
                            || targetData.ABIAlignmentOfType allocatorType <> uint32 allocatorLayout.Alignment
                            || targetData.OffsetOfElement(allocatorType, allocatorLayout.ProviderWordIndex)
                               <> 0UL
                            || targetData.OffsetOfElement(allocatorType, allocatorLayout.ContextWordIndex)
                               <> 8UL
                        then
                            invalidOp "LLVM captured capability layout differs from the verified LayoutPlan"

                        for definition in unit.Layout.Types do
                            let llvmDefinition = llvmType definition.TypeId

                            if
                                targetData.ABISizeOfType llvmDefinition <> uint64 definition.Size
                                || targetData.ABIAlignmentOfType llvmDefinition <> uint32 definition.Alignment
                            then
                                invalidOp "LLVM physical type layout differs from the verified LayoutPlan"

                            let verifyField field =
                                if
                                    targetData.OffsetOfElement(llvmDefinition, field.ElementIndex)
                                    <> uint64 field.Offset
                                then
                                    invalidOp "LLVM field offset differs from the verified LayoutPlan"

                            definition.Fields |> List.iter verifyField
                            definition.Cases |> List.collect _.Fields |> List.iter verifyField

                            match definition.TagElementIndex, definition.TagOffset with
                            | Some index, Some offset when
                                targetData.OffsetOfElement(llvmDefinition, index) = uint64 offset
                                ->
                                ()
                            | None, None -> ()
                            | _ -> invalidOp "LLVM tag offset differs from the verified LayoutPlan"

                        for owner in unit.Layout.StorageOwners do
                            if owner.FieldPath.IsEmpty then
                                let ownerType = userTypes[owner.TypeId]

                                let optionalOffset index expected =
                                    index
                                    |> Option.forall (fun index ->
                                        targetData.OffsetOfElement(ownerType, index) = expected)

                                let providerOffset = if owner.CountIndex.IsSome then 24UL else 8UL
                                let contextOffset = if owner.CountIndex.IsSome then 32UL else 16UL

                                if
                                    targetData.OffsetOfElement(ownerType, owner.BackingPointerIndex) <> 0UL
                                    || not (optionalOffset owner.CountIndex 8UL)
                                    || not (optionalOffset owner.CapacityIndex 16UL)
                                    || targetData.OffsetOfElement(ownerType, owner.ProviderWordIndex) <> providerOffset
                                    || targetData.OffsetOfElement(ownerType, owner.ContextWordIndex) <> contextOffset
                                    || not (optionalOffset owner.DischargeWordIndex 40UL)
                                    || not (optionalOffset owner.CursorIndex 48UL)
                                then
                                    invalidOp "LLVM storage-owner layout differs from the verified LayoutPlan"

                        for plan in unit.Layout.SharedControlBlocks do
                            let controlType = sharedControlType plan.PayloadType

                            if
                                targetData.ABISizeOfType controlType <> uint64 plan.Size
                                || targetData.ABIAlignmentOfType controlType <> uint32 plan.Alignment
                                || targetData.OffsetOfElement(controlType, plan.StrongCountIndex) <> 0UL
                                || targetData.OffsetOfElement(controlType, plan.WeakCountIndex) <> 8UL
                                || targetData.OffsetOfElement(controlType, plan.ProviderWordIndex) <> 16UL
                                || targetData.OffsetOfElement(controlType, plan.ContextWordIndex) <> 24UL
                                || targetData.OffsetOfElement(controlType, plan.PayloadIndex) < 32UL
                            then
                                invalidOp "LLVM shared control-block layout differs from the verified LayoutPlan"
                    finally
                        LLVM.DisposeTargetData targetData

                    let functions = Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>()
                    let exitTypes = Dictionary<FunctionId, LLVMTypeRef>()

                    let overflowIntrinsics =
                        Dictionary<string, LLVMValueRef * LLVMTypeRef>(StringComparer.Ordinal)

                    let exits =
                        unit.Abi.FunctionExits
                        |> List.map (fun exit -> exit.FunctionId, exit)
                        |> Map.ofList

                    let tagType exit =
                        if exit.TagBits = 8 then
                            context.Int8Type
                        else
                            context.Int1Type

                    let tagValue exit value =
                        LLVMValueRef.CreateConstInt(tagType exit, uint64 value, false)

                    let trapType = LLVMTypeRef.CreateFunction(context.VoidType, Array.empty, false)
                    let trapFunction = llvmModule.AddFunction("llvm.trap", trapType)
                    let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
                    let systemContextPointerType = LLVMTypeRef.CreatePointer(systemContextType, 0u)
                    let system = unit.Layout.SystemAllocator
                    let windowsTarget = unit.Layout.Target.Triple = "x86_64-pc-windows-msvc"

                    let getProcessHeapType = LLVMTypeRef.CreateFunction(pointerType, Array.empty, false)

                    let getProcessHeap =
                        if windowsTarget then
                            llvmModule.AddFunction(system.GetProcessHeapSymbol, getProcessHeapType)
                        else
                            Unchecked.defaultof<LLVMValueRef>

                    let heapAllocateType =
                        LLVMTypeRef.CreateFunction(
                            pointerType,
                            (if windowsTarget then
                                 [| pointerType; context.Int32Type; context.Int64Type |]
                             else
                                 [| context.Int64Type |]),
                            false
                        )

                    let heapAllocate = llvmModule.AddFunction(system.AllocateSymbol, heapAllocateType)

                    let heapResizeType =
                        LLVMTypeRef.CreateFunction(
                            pointerType,
                            (if windowsTarget then
                                 [| pointerType; context.Int32Type; pointerType; context.Int64Type |]
                             else
                                 [| pointerType; context.Int64Type |]),
                            false
                        )

                    let heapResize = llvmModule.AddFunction(system.ResizeSymbol, heapResizeType)

                    let heapFreeType =
                        LLVMTypeRef.CreateFunction(
                            (if windowsTarget then
                                 context.Int32Type
                             else
                                 context.VoidType),
                            (if windowsTarget then
                                 [| pointerType; context.Int32Type; pointerType |]
                             else
                                 [| pointerType |]),
                            false
                        )

                    let heapFree = llvmModule.AddFunction(system.FreeSymbol, heapFreeType)

                    let allocateHeap heap bytes name =
                        let flags = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

                        builder.BuildCall2(
                            heapAllocateType,
                            heapAllocate,
                            (if windowsTarget then
                                 [| heap; flags; bytes |]
                             else
                                 [| bytes |]),
                            name
                        )

                    let resizeHeap heap backing bytes name =
                        let flags = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

                        builder.BuildCall2(
                            heapResizeType,
                            heapResize,
                            (if windowsTarget then
                                 [| heap; flags; backing; bytes |]
                             else
                                 [| backing; bytes |]),
                            name
                        )

                    let freeHeap heap backing =
                        let flags = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

                        builder.BuildCall2(
                            heapFreeType,
                            heapFree,
                            (if windowsTarget then
                                 [| heap; flags; backing |]
                             else
                                 [| backing |]),
                            ""
                        )
                        |> ignore


                    let zero32 = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

                    let rec ownsStorage visiting typeId =
                        if Set.contains typeId visiting then
                            false
                        else
                            match Map.tryFind typeId mirTypes with
                            | Some { Kind = MirBox _ }
                            | Some { Kind = MirList _ }
                            | Some { Kind = MirOwnedArray _ } -> true
                            | Some { Kind = MirSmallList(payload, _, _) } ->
                                ownsStorage (Set.add typeId visiting) payload
                            | Some definition ->
                                (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                |> List.exists (fun field -> ownsStorage (Set.add typeId visiting) field.Type)
                            | None ->
                                fixedArrays
                                |> Map.tryFind typeId
                                |> Option.exists (fun array ->
                                    ownsStorage (Set.add typeId visiting) array.ElementTypeId)

                    let rec reclaimValue typeId (value: LLVMValueRef) =
                        let reclaimOwner payload isList =
                            let backing = builder.BuildExtractValue(value, 0u, "reclaim_backing")

                            let allocated =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_allocated")

                            let complete =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_complete")

                            let hasBacking =
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    backing,
                                    LLVMValueRef.CreateConstNull(pointerType),
                                    "reclaim_has_backing"
                                )

                            builder.BuildCondBr(hasBacking, allocated, complete) |> ignore
                            builder.PositionAtEnd allocated

                            if ownsStorage Set.empty payload then
                                if isList then
                                    let count = builder.BuildExtractValue(value, 1u, "reclaim_element_count")
                                    let indexAddress = builder.BuildAlloca(context.Int64Type, "reclaim_index")
                                    let remainingAddress = builder.BuildAlloca(context.Int64Type, "reclaim_remaining")

                                    let owner =
                                        unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = typeId)

                                    let cursor =
                                        owner.CursorIndex
                                        |> Option.map (fun index ->
                                            builder.BuildExtractValue(value, index, "reclaim_element_cursor"))
                                        |> Option.defaultValue (
                                            LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)
                                        )

                                    builder.BuildStore(cursor, indexAddress) |> ignore

                                    builder.BuildStore(
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                                        remainingAddress
                                    )
                                    |> ignore

                                    let condition =
                                        context.AppendBasicBlock(
                                            builder.InsertBlock.Parent,
                                            "reclaim_element_condition"
                                        )

                                    let body = context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_element")

                                    let exhausted =
                                        context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_elements_done")

                                    builder.BuildBr(condition) |> ignore
                                    builder.PositionAtEnd condition

                                    let index =
                                        builder.BuildLoad2(context.Int64Type, indexAddress, "reclaim_element_index")

                                    let remaining =
                                        builder.BuildLoad2(
                                            context.Int64Type,
                                            remainingAddress,
                                            "reclaim_element_remaining"
                                        )

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntULT,
                                            remaining,
                                            count,
                                            "reclaim_element_available"
                                        ),
                                        body,
                                        exhausted
                                    )
                                    |> ignore

                                    builder.PositionAtEnd body
                                    let payloadPointer = LLVMTypeRef.CreatePointer(llvmType payload, 0u)

                                    let typedBacking =
                                        builder.BuildPointerCast(backing, payloadPointer, "reclaim_elements")

                                    let address =
                                        builder.BuildInBoundsGEP2(
                                            llvmType payload,
                                            typedBacking,
                                            [| index |],
                                            "reclaim_element_address"
                                        )

                                    reclaimValue
                                        payload
                                        (builder.BuildLoad2(llvmType payload, address, "reclaim_element_value"))

                                    builder.BuildStore(
                                        builder.BuildAdd(
                                            index,
                                            LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                            "reclaim_element_next"
                                        ),
                                        indexAddress
                                    )
                                    |> ignore

                                    builder.BuildStore(
                                        builder.BuildAdd(
                                            remaining,
                                            LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                            "reclaim_element_remaining_next"
                                        ),
                                        remainingAddress
                                    )
                                    |> ignore

                                    builder.BuildBr(condition) |> ignore
                                    builder.PositionAtEnd exhausted
                                else
                                    let payloadPointer = LLVMTypeRef.CreatePointer(llvmType payload, 0u)

                                    let typedBacking =
                                        builder.BuildPointerCast(backing, payloadPointer, "reclaim_payload")

                                    reclaimValue
                                        payload
                                        (builder.BuildLoad2(llvmType payload, typedBacking, "reclaim_payload_value"))

                            let providerIndex, contextIndex = if isList then 3u, 4u else 1u, 2u
                            let provider = builder.BuildExtractValue(value, providerIndex, "reclaim_provider")
                            let contextWord = builder.BuildExtractValue(value, contextIndex, "reclaim_context")

                            let allocatorContext =
                                builder.BuildIntToPtr(contextWord, systemContextPointerType, "reclaim_context_pointer")

                            let heapAddress =
                                builder.BuildStructGEP2(systemContextType, allocatorContext, 0u, "reclaim_heap_address")

                            let heap = builder.BuildLoad2(pointerType, heapAddress, "reclaim_heap")

                            freeHeap heap backing

                            let countAddress =
                                builder.BuildStructGEP2(
                                    systemContextType,
                                    allocatorContext,
                                    1u,
                                    "reclaim_count_address"
                                )

                            let count = builder.BuildLoad2(context.Int64Type, countAddress, "reclaim_count")

                            builder.BuildStore(
                                builder.BuildSub(
                                    count,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    "reclaim_count_next"
                                ),
                                countAddress
                            )
                            |> ignore

                            builder.BuildBr(complete) |> ignore
                            builder.PositionAtEnd complete

                        let reclaimInline payload storageType capacity count storage =
                            if capacity > 0UL then
                                let storageAddress =
                                    builder.BuildAlloca(llvmType storageType, "reclaim_inline_storage")

                                builder.BuildStore(storage, storageAddress) |> ignore
                                let start = builder.InsertBlock

                                let loop =
                                    context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_inline_element")

                                let complete =
                                    context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_inline_done")

                                let zero = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)
                                let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

                                builder.BuildCondBr(
                                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero, "reclaim_inline_empty"),
                                    complete,
                                    loop
                                )
                                |> ignore

                                builder.PositionAtEnd loop
                                let index = builder.BuildPhi(context.Int64Type, "reclaim_inline_index")
                                index.AddIncoming([| zero |], [| start |], 1u)
                                let arrayType = LLVMTypeRef.CreateArray2(llvmType payload, capacity)

                                let elements =
                                    builder.BuildStructGEP2(
                                        llvmType storageType,
                                        storageAddress,
                                        0u,
                                        "reclaim_inline_elements"
                                    )

                                let element =
                                    builder.BuildLoad2(
                                        llvmType payload,
                                        builder.BuildGEP2(
                                            arrayType,
                                            elements,
                                            [| zero; index |],
                                            "reclaim_inline_element_address"
                                        ),
                                        "reclaim_inline_element_value"
                                    )

                                reclaimValue payload element
                                let loopTail = builder.InsertBlock
                                let next = builder.BuildAdd(index, one, "reclaim_inline_next")

                                builder.BuildCondBr(
                                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, next, count, "reclaim_inline_more"),
                                    loop,
                                    complete
                                )
                                |> ignore

                                index.AddIncoming([| next |], [| loopTail |], 1u)
                                builder.PositionAtEnd complete

                        match Map.tryFind typeId mirTypes with
                        | Some { Kind = MirBox payload } -> reclaimOwner payload false
                        | Some { Kind = MirList payload }
                        | Some { Kind = MirOwnedArray payload } -> reclaimOwner payload true
                        | Some { Kind = MirSmallList(payload, storageType, capacity) } when
                            ownsStorage Set.empty payload
                            ->
                            reclaimInline
                                payload
                                storageType
                                capacity
                                (builder.BuildExtractValue(value, 1u, "reclaim_inline_count"))
                                (builder.BuildExtractValue(value, 0u, "reclaim_inline_owner_storage"))
                        | Some { Kind = MirStruct; Fields = fields }
                        | Some { Kind = MirOpaque _; Fields = fields } ->
                            fields
                            |> List.iter (fun field ->
                                if ownsStorage Set.empty field.Type then
                                    reclaimValue
                                        field.Type
                                        (builder.BuildExtractValue(value, fieldIndexes[field.FieldId], "reclaim_field")))
                        | Some { Kind = MirUnion; Cases = unionCases } ->
                            let relevant =
                                unionCases
                                |> List.filter (fun case ->
                                    case.Fields |> List.exists (fun field -> ownsStorage Set.empty field.Type))

                            if not relevant.IsEmpty then
                                let continuation =
                                    context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_union_done")

                                let tag = builder.BuildExtractValue(value, tagIndexes[typeId], "reclaim_union_tag")

                                for index, case in relevant |> List.indexed do
                                    let selected =
                                        context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_union_case")

                                    let next =
                                        if index = relevant.Length - 1 then
                                            continuation
                                        else
                                            context.AppendBasicBlock(builder.InsertBlock.Parent, "reclaim_union_next")

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntEQ,
                                            tag,
                                            LLVMValueRef.CreateConstInt(
                                                context.Int32Type,
                                                uint64 (uint32 caseTags[case.CaseId]),
                                                false
                                            ),
                                            "reclaim_union_matches"
                                        ),
                                        selected,
                                        next
                                    )
                                    |> ignore

                                    builder.PositionAtEnd selected

                                    case.Fields
                                    |> List.iter (fun field ->
                                        if ownsStorage Set.empty field.Type then
                                            reclaimValue
                                                field.Type
                                                (builder.BuildExtractValue(
                                                    value,
                                                    fieldIndexes[field.FieldId],
                                                    "reclaim_case_field"
                                                )))

                                    builder.BuildBr(continuation) |> ignore
                                    builder.PositionAtEnd next

                                builder.PositionAtEnd continuation
                        | _ ->
                            match Map.tryFind typeId fixedArrays with
                            | Some array when ownsStorage Set.empty array.ElementTypeId ->
                                reclaimInline
                                    array.ElementTypeId
                                    typeId
                                    array.Length
                                    (LLVMValueRef.CreateConstInt(context.Int64Type, array.Length, false))
                                    value
                            | _ -> ()

                    let zero64 = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

                    let providerWord =
                        LLVMValueRef.CreateConstInt(context.Int64Type, system.ProviderWord, false)

                    let sizeOf typeId =
                        if typeId = unit.Builtins.I32 || typeId = unit.Builtins.AllocError then
                            4UL
                        elif typeId = unit.Builtins.I64 then
                            8UL
                        elif typeId = unit.Builtins.U8 then
                            1UL
                        elif typeId = unit.Builtins.U16 then
                            2UL
                        elif typeId = unit.Builtins.U32 then
                            4UL
                        elif typeId = unit.Builtins.USize then
                            8UL
                        elif typeId = unit.Builtins.Bool then
                            1UL
                        elif typeId = unit.Builtins.Unit then
                            0UL
                        elif typeId = unit.Builtins.Allocator then
                            16UL
                        elif typeId = unit.Builtins.CVoid then
                            0UL
                        elif
                            typeId = unit.Builtins.CChar
                            || typeId = unit.Builtins.CSChar
                            || typeId = unit.Builtins.CUChar
                            || typeId = unit.Builtins.CBool
                        then
                            1UL
                        elif
                            typeId = unit.Builtins.CShort
                            || typeId = unit.Builtins.CUShort
                            || typeId = unit.Builtins.CWChar
                        then
                            2UL
                        elif
                            typeId = unit.Builtins.CInt
                            || typeId = unit.Builtins.CUInt
                            || typeId = unit.Builtins.CLong
                            || typeId = unit.Builtins.CULong
                            || typeId = unit.Builtins.CFloat
                        then
                            4UL
                        elif
                            typeId = unit.Builtins.CLongLong
                            || typeId = unit.Builtins.CULongLong
                            || typeId = unit.Builtins.CSize
                            || typeId = unit.Builtins.CSSize
                            || typeId = unit.Builtins.CDouble
                        then
                            8UL
                        else
                            unit.Layout.Types
                            |> List.find (fun layout -> layout.TypeId = typeId)
                            |> _.Size
                            |> uint64

                    for exit in unit.Abi.FunctionExits do
                        match exit.FailureType, exit.MayPanic with
                        | None, false -> ()
                        | failureType, _ ->
                            let exitType =
                                context.CreateNamedStruct($"buk_exit_{FunctionId.value exit.FunctionId}")

                            exitType.StructSetBody(
                                [| yield tagType exit
                                   yield llvmType exit.SuccessType
                                   match failureType with
                                   | Some failure -> yield llvmType failure
                                   | None -> () |],
                                false
                            )

                            exitTypes.Add(exit.FunctionId, exitType)

                    let callableExitTypes = Dictionary<TypeId, LLVMTypeRef>()

                    for definition in mir.Types do
                        match definition.Kind with
                        | MirCallable contract ->
                            let exitType =
                                context.CreateNamedStruct($"buk_callable_exit_{TypeId.value definition.TypeId}")

                            exitType.StructSetBody(
                                [| yield context.Int8Type
                                   yield llvmType contract.ResultType
                                   match contract.FailureType with
                                   | Some failure -> yield llvmType failure
                                   | None -> () |],
                                false
                            )

                            callableExitTypes.Add(definition.TypeId, exitType)
                        | _ -> ()

                    let nativeSymbols =
                        Dictionary<string, LLVMValueRef * LLVMTypeRef>(StringComparer.Ordinal)

                    let importedByFunction =
                        mir.ImportedFunctions
                        |> List.map (fun value -> value.FunctionId, value)
                        |> Map.ofList

                    let foreignType typeId (classification: Buk.Semantics.CAbiClassification) =
                        let aggregate =
                            match Map.tryFind typeId layoutsByType with
                            | Some layout ->
                                match layout.Representation with
                                | PlannedAggregate
                                | PlannedPackedAggregate
                                | PlannedCUnion _
                                | PlannedFixedArray _ -> true
                                | _ -> false
                            | None -> false

                        match classification.Passing with
                        | Buk.Semantics.CAbiIgnore -> context.VoidType
                        | Buk.Semantics.CAbiIndirect _ -> pointerType
                        | Buk.Semantics.CAbiDirect [ "integer" ] when aggregate ->
                            match classification.Layout.CSize with
                            | 1 -> context.Int8Type
                            | 2 -> context.Int16Type
                            | 4 -> context.Int32Type
                            | 8 -> context.Int64Type
                            | size -> invalidOp $"ABI013 unsupported direct aggregate width {size}"
                        | Buk.Semantics.CAbiDirect _ -> llvmType typeId

                    for function' in mir.Functions do
                        let exportedPlan =
                            Map.tryFind function'.FunctionId foreignAbi
                            |> Option.filter (fun value -> value.NativeDependency.IsNone)

                        let functionType =
                            LLVMTypeRef.CreateFunction(
                                (if
                                     exportedPlan
                                     |> Option.exists (fun value ->
                                         match value.Return.Passing with
                                         | Buk.Semantics.CAbiIndirect _
                                         | Buk.Semantics.CAbiIgnore -> true
                                         | _ -> false)
                                 then
                                     context.VoidType
                                 elif exitTypes.ContainsKey function'.FunctionId then
                                     exitTypes[function'.FunctionId]
                                 else
                                     exportedPlan
                                     |> Option.map (fun value -> foreignType function'.ResultType value.Return)
                                     |> Option.defaultWith (fun () -> llvmType function'.ResultType)),
                                [ if
                                      exportedPlan
                                      |> Option.exists (fun value ->
                                          match value.Return.Passing with
                                          | Buk.Semantics.CAbiIndirect _ -> true
                                          | _ -> false)
                                  then
                                      pointerType
                                  yield!
                                      match exportedPlan with
                                      | Some plan ->
                                          List.zip function'.Parameters plan.Parameters
                                          |> List.map (fun (parameter, classification) ->
                                              if parameter.Mode = Change then
                                                  pointerType
                                              else
                                                  foreignType parameter.Type classification)
                                      | None ->
                                          function'.Parameters
                                          |> List.map (fun parameter ->
                                              let type' = llvmType parameter.Type
                                              if parameter.Mode = Change then pointerType else type') ]
                                |> List.toArray,
                                false
                            )

                        let symbol =
                            Map.tryFind function'.FunctionId functionSymbols
                            |> Option.defaultValue $"buk_fn_{FunctionId.value function'.FunctionId}"

                        let functionValue = llvmModule.AddFunction(symbol, functionType)
                        nativeSymbols.Add(symbol, (functionValue, functionType))
                        functions.Add(function'.FunctionId, (functionValue, functionType))

                    for imported in mir.ImportedFunctions do
                        match imported.Ffi, Map.tryFind imported.FunctionId foreignAbi with
                        | Some ffi, Some planned when
                            ffi.Convention = planned.Convention
                            && Some ffi.NativeDependency = planned.NativeDependency
                            && imported.LinkName = planned.Symbol
                            && imported.ParameterTypes.Length = planned.Parameters.Length
                            ->
                            ()
                        | None, None -> ()
                        | _ -> invalidOp $"ABI012 foreign ABI plan mismatch for '{imported.LinkName}'"

                        let planned = Map.tryFind imported.FunctionId foreignAbi

                        let functionType =
                            LLVMTypeRef.CreateFunction(
                                (if
                                     planned
                                     |> Option.exists (fun value ->
                                         value.Return.Passing
                                         |> function
                                             | Buk.Semantics.CAbiIndirect _ -> true
                                             | _ -> false)
                                 then
                                     context.VoidType
                                 elif exitTypes.ContainsKey imported.FunctionId then
                                     exitTypes[imported.FunctionId]
                                 else
                                     planned
                                     |> Option.map (fun value -> foreignType imported.ResultType value.Return)
                                     |> Option.defaultWith (fun () -> llvmType imported.ResultType)),
                                [ if
                                      planned
                                      |> Option.exists (fun value ->
                                          value.Return.Passing
                                          |> function
                                              | Buk.Semantics.CAbiIndirect _ -> true
                                              | _ -> false)
                                  then
                                      pointerType
                                  yield!
                                      match planned with
                                      | Some plan ->
                                          List.zip3 imported.ParameterModes imported.ParameterTypes plan.Parameters
                                          |> List.map (fun (mode, typeId, classification) ->
                                              if mode = Change then
                                                  pointerType
                                              else
                                                  foreignType typeId classification)
                                      | None ->
                                          List.zip imported.ParameterModes imported.ParameterTypes
                                          |> List.map (fun (mode, typeId) ->
                                              let type' = llvmType typeId
                                              if mode = Change then pointerType else type') ]
                                |> List.toArray,
                                false
                            )

                        match nativeSymbols.TryGetValue imported.LinkName with
                        | true, (functionValue, existingType) ->
                            if existingType <> functionType then
                                invalidOp $"ABI011 conflicting declarations for foreign symbol '{imported.LinkName}'"

                            functions.Add(imported.FunctionId, (functionValue, existingType))
                        | _ ->
                            let existing = llvmModule.GetNamedFunction imported.LinkName

                            let functionValue =
                                if existing.Handle = IntPtr.Zero then
                                    llvmModule.AddFunction(imported.LinkName, functionType)
                                else
                                    existing

                            nativeSymbols.Add(imported.LinkName, (functionValue, functionType))
                            functions.Add(imported.FunctionId, (functionValue, functionType))

                    let interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' -> interface'.InterfaceId, interface')
                        |> Map.ofList

                    let erasedInterfaces =
                        mir.ErasedInterfaces
                        |> List.map (fun erased -> erased.TypeId, erased)
                        |> Map.ofList

                    let erasedThunks = Dictionary<TypeId * InterfaceId, LLVMValueRef>()

                    for erased in mir.ErasedInterfaces do
                        let interface' = interfaces[erased.InterfaceId]
                        let method' = interface'.Methods |> List.exactlyOne

                        for conformance in mir.Conformances do
                            if conformance.InterfaceId = erased.InterfaceId then
                                let target =
                                    conformance.MethodBindings |> List.find (fst >> (=) method'.FunctionId) |> snd

                                if exitTypes.ContainsKey target then
                                    invalidOp "erased interface thunk target has a control exit"

                                let tailTypes =
                                    List.zip method'.ParameterModes.Tail method'.ParameterTypes.Tail
                                    |> List.map (fun (mode, typeId) ->
                                        let type' = llvmType typeId

                                        if mode = Change then
                                            LLVMTypeRef.CreatePointer(type', 0u)
                                        else
                                            type')

                                let thunkType =
                                    LLVMTypeRef.CreateFunction(
                                        llvmType method'.ResultType,
                                        pointerType :: tailTypes |> List.toArray,
                                        false
                                    )

                                let thunk =
                                    llvmModule.AddFunction(
                                        $"buk_erased_{InterfaceId.value erased.InterfaceId}_{TypeId.value conformance.TargetTypeId}",
                                        thunkType
                                    )

                                let entry = context.AppendBasicBlock(thunk, "entry")
                                builder.PositionAtEnd entry

                                let selfPointer =
                                    builder.BuildPointerCast(
                                        thunk.GetParam(0u),
                                        LLVMTypeRef.CreatePointer(llvmType conformance.TargetTypeId, 0u),
                                        "self_pointer"
                                    )

                                let self =
                                    builder.BuildLoad2(llvmType conformance.TargetTypeId, selfPointer, "self")

                                let targetValue, targetType = functions[target]

                                let arguments =
                                    [| yield self
                                       for index in 1 .. tailTypes.Length do
                                           yield thunk.GetParam(uint32 index) |]

                                let result = builder.BuildCall2(targetType, targetValue, arguments, "dispatch")
                                builder.BuildRet result |> ignore
                                erasedThunks.Add((conformance.TargetTypeId, erased.InterfaceId), thunk)

                    let mirFunctions =
                        mir.Functions |> List.map (fun value -> value.FunctionId, value) |> Map.ofList

                    let mutable invokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                    let mutable nativeThreadThunkIndex = 0
                    let callableAdapters = Dictionary<FunctionId * TypeId, LLVMValueRef>()
                    let stringLiterals = Dictionary<string, LLVMValueRef>(StringComparer.Ordinal)

                    let stringLiteral (bytes: byte array) =
                        let pointer = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)

                        let address =
                            if bytes.Length = 0 then
                                LLVMValueRef.CreateConstPointerNull pointer
                            else
                                let key = Convert.ToHexString bytes

                                match stringLiterals.TryGetValue key with
                                | true, globalValue -> globalValue
                                | false, _ ->
                                    let arrayType = LLVMTypeRef.CreateArray2(context.Int8Type, uint64 bytes.Length)

                                    let mutable globalValue =
                                        llvmModule.AddGlobal(arrayType, $"buk_text_{stringLiterals.Count}")

                                    globalValue.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                                    globalValue.IsGlobalConstant <- true

                                    globalValue.Initializer <-
                                        LLVMValueRef.CreateConstArray(
                                            context.Int8Type,
                                            bytes
                                            |> Array.map (fun value ->
                                                LLVMValueRef.CreateConstInt(context.Int8Type, uint64 value, false))
                                        )

                                    let zero = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

                                    let address =
                                        LLVMValueRef.CreateConstInBoundsGEP2(arrayType, globalValue, [| zero; zero |])

                                    stringLiterals.Add(key, address)
                                    address

                        LLVMValueRef.CreateConstNamedStruct(
                            stringViewType,
                            [| address
                               LLVMValueRef.CreateConstInt(context.Int64Type, uint64 bytes.Length, false) |]
                        )

                    let mutable emittingFunction = None
                    let mutable checkedRefCountPanic = None

                    let rec addressOf (locals: Dictionary<LocalId, LLVMValueRef>) (value: MirValue) =
                        match value.Kind with
                        | MirLoadLocal local -> locals[local]
                        | MirTransfer(_, _, nested) -> addressOf locals nested
                        | MirField(receiver, field) ->
                            match layoutsByType[receiver.Type].Representation with
                            | PlannedAddress payload ->
                                builder.BuildStructGEP2(
                                    llvmType payload,
                                    emitValue locals receiver,
                                    fieldIndexes[field],
                                    "view_field_address"
                                )
                            | _ ->
                                builder.BuildStructGEP2(
                                    llvmType receiver.Type,
                                    addressOf locals receiver,
                                    fieldIndexes[field],
                                    "field_address"
                                )
                        | MirClosedThunk _
                        | MirFunctionAddress _ ->
                            let storage = builder.BuildAlloca(llvmType value.Type, "scoped_callable")
                            builder.BuildStore(emitValue locals value, storage) |> ignore
                            storage
                        | _ -> invalidOp "verified Change argument is not an addressable place"

                    and emitValue (locals: Dictionary<LocalId, LLVMValueRef>) (value: MirValue) =
                        let toForeign typeId (classification: Buk.Semantics.CAbiClassification) logical =
                            let physicalType = foreignType typeId classification

                            match classification.Passing with
                            | Buk.Semantics.CAbiIndirect _ ->
                                let storage = builder.BuildAlloca(llvmType typeId, "ffi_indirect_argument")
                                builder.BuildStore(logical, storage) |> ignore
                                storage
                            | Buk.Semantics.CAbiDirect _ when physicalType <> llvmType typeId ->
                                let storage = builder.BuildAlloca(llvmType typeId, "ffi_direct_argument")
                                builder.BuildStore(logical, storage) |> ignore
                                builder.BuildLoad2(physicalType, storage, "ffi_direct_bits")
                            | Buk.Semantics.CAbiDirect _ -> logical
                            | Buk.Semantics.CAbiIgnore -> invalidOp "ABI014 void parameter reached foreign lowering"

                        let fromForeign typeId (classification: Buk.Semantics.CAbiClassification) physical =
                            let physicalType = foreignType typeId classification

                            if physicalType = llvmType typeId then
                                physical
                            else
                                let storage = builder.BuildAlloca(llvmType typeId, "ffi_direct_result")
                                builder.BuildStore(physical, storage) |> ignore
                                builder.BuildLoad2(llvmType typeId, storage, "ffi_result_bits")

                        let dischargeSmallList prefix (operand: MirValue) =
                            let representation, payload, storageType, capacity =
                                match mirTypes[operand.Type].Kind with
                                | MirSmallList(payload, storage, capacity) -> operand.Type, payload, storage, capacity
                                | MirOpaque representation ->
                                    match mirTypes[representation].Kind with
                                    | MirSmallList(payload, storage, capacity) ->
                                        representation, payload, storage, capacity
                                    | _ -> invalidOp "verified SmallList iterator representation is not a SmallList"
                                | _ -> invalidOp "verified SmallList discharge lacks SmallList type"

                            let operandAddress = addressOf locals operand

                            let ownerAddress =
                                if representation = operand.Type then
                                    operandAddress
                                else
                                    builder.BuildStructGEP2(
                                        llvmType operand.Type,
                                        operandAddress,
                                        0u,
                                        $"{prefix}_representation"
                                    )

                            let owner =
                                builder.BuildLoad2(llvmType representation, ownerAddress, $"{prefix}_owner")

                            let count = builder.BuildExtractValue(owner, 1u, $"{prefix}_count")
                            let dispatchWord = builder.BuildExtractValue(owner, 2u, $"{prefix}_dispatch")

                            let dispatchType =
                                LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

                            let dispatch =
                                builder.BuildIntToPtr(dispatchWord, pointerType, $"{prefix}_function")

                            let functionValue = builder.InsertBlock.Parent
                            let startBlock = builder.InsertBlock
                            let loopBlock = context.AppendBasicBlock(functionValue, $"{prefix}_loop")
                            let doneBlock = context.AppendBasicBlock(functionValue, $"{prefix}_done")

                            let empty =
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero64, $"{prefix}_empty")

                            let trivial =
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, $"{prefix}_trivial")

                            builder.BuildCondBr(builder.BuildOr(empty, trivial, $"{prefix}_skip"), doneBlock, loopBlock)
                            |> ignore

                            builder.PositionAtEnd loopBlock
                            let remaining = builder.BuildPhi(context.Int64Type, $"{prefix}_remaining")
                            remaining.AddIncoming([| count |], [| startBlock |], 1u)
                            let one64 = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)
                            let index = builder.BuildSub(remaining, one64, $"{prefix}_index")

                            let storage =
                                builder.BuildStructGEP2(llvmType representation, ownerAddress, 0u, $"{prefix}_storage")

                            let elements =
                                builder.BuildStructGEP2(llvmType storageType, storage, 0u, $"{prefix}_elements")

                            let elementAddress =
                                builder.BuildGEP2(
                                    LLVMTypeRef.CreateArray2(llvmType payload, capacity),
                                    elements,
                                    [| zero64; index |],
                                    $"{prefix}_element_address"
                                )

                            let element =
                                builder.BuildLoad2(llvmType payload, elementAddress, $"{prefix}_element")

                            builder.BuildCall2(dispatchType, dispatch, [| element |], "") |> ignore
                            let loopTail = builder.InsertBlock

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, index, zero64, $"{prefix}_complete"),
                                doneBlock,
                                loopBlock
                            )
                            |> ignore

                            remaining.AddIncoming([| index |], [| loopTail |], 1u)
                            builder.PositionAtEnd doneBlock

                            builder.BuildStore(
                                builder.BuildInsertValue(owner, zero64, 1u, $"{prefix}_cleared"),
                                ownerAddress
                            )
                            |> ignore

                        let dischargeList prefix (operand: MirValue) =
                            let payload =
                                match mirTypes[operand.Type].Kind with
                                | MirList payload
                                | MirOwnedArray payload -> payload
                                | _ -> invalidOp "verified collection discharge lacks an owning collection type"

                            let layout =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            let ownerAddress = addressOf locals operand

                            let owner =
                                builder.BuildLoad2(llvmType operand.Type, ownerAddress, $"{prefix}_owner")

                            let count =
                                builder.BuildExtractValue(owner, layout.CountIndex.Value, $"{prefix}_count")

                            let cursor =
                                builder.BuildExtractValue(owner, layout.CursorIndex.Value, $"{prefix}_cursor")

                            let dispatchWord =
                                builder.BuildExtractValue(owner, layout.DischargeWordIndex.Value, $"{prefix}_dispatch")

                            let dispatchType =
                                LLVMTypeRef.CreateFunction(unitType, [| llvmType payload |], false)

                            let dispatch =
                                builder.BuildIntToPtr(dispatchWord, pointerType, $"{prefix}_function")

                            let functionValue = builder.InsertBlock.Parent
                            let startBlock = builder.InsertBlock
                            let loopBlock = context.AppendBasicBlock(functionValue, $"{prefix}_loop")
                            let doneBlock = context.AppendBasicBlock(functionValue, $"{prefix}_done")

                            let empty =
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero64, $"{prefix}_empty")

                            let trivial =
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, $"{prefix}_trivial")

                            builder.BuildCondBr(builder.BuildOr(empty, trivial, $"{prefix}_skip"), doneBlock, loopBlock)
                            |> ignore

                            builder.PositionAtEnd loopBlock
                            let remaining = builder.BuildPhi(context.Int64Type, $"{prefix}_remaining")
                            remaining.AddIncoming([| count |], [| startBlock |], 1u)
                            let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)
                            let next = builder.BuildSub(remaining, one, $"{prefix}_next")
                            let index = builder.BuildAdd(cursor, next, $"{prefix}_index")

                            let backing =
                                builder.BuildPointerCast(
                                    builder.BuildExtractValue(owner, layout.BackingPointerIndex, $"{prefix}_backing"),
                                    LLVMTypeRef.CreatePointer(llvmType payload, 0u),
                                    $"{prefix}_elements"
                                )

                            let element =
                                builder.BuildLoad2(
                                    llvmType payload,
                                    builder.BuildGEP2(
                                        llvmType payload,
                                        backing,
                                        [| index |],
                                        $"{prefix}_element_address"
                                    ),
                                    $"{prefix}_element"
                                )

                            builder.BuildCall2(dispatchType, dispatch, [| element |], "") |> ignore
                            let loopTail = builder.InsertBlock

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, next, zero64, $"{prefix}_complete"),
                                doneBlock,
                                loopBlock
                            )
                            |> ignore

                            remaining.AddIncoming([| next |], [| loopTail |], 1u)
                            builder.PositionAtEnd doneBlock

                            builder.BuildStore(
                                builder.BuildInsertValue(owner, zero64, layout.CountIndex.Value, $"{prefix}_cleared"),
                                ownerAddress
                            )
                            |> ignore

                        let sharedParts prefix (operand: MirValue) =
                            let payload =
                                match mirTypes[operand.Type].Kind with
                                | MirShared payload
                                | MirWeak payload -> payload
                                | _ -> invalidOp "verified shared intrinsic lacks a shared owner"

                            let owner = emitValue locals operand
                            let controlType = sharedControlType payload

                            let control =
                                builder.BuildPointerCast(
                                    owner,
                                    LLVMTypeRef.CreatePointer(controlType, 0u),
                                    $"{prefix}_control"
                                )

                            payload, owner, controlType, control

                        let atomicIncrement prefix address owner =
                            let functionValue = builder.InsertBlock.Parent
                            let loop = context.AppendBasicBlock(functionValue, $"{prefix}_increment")
                            let attempt = context.AppendBasicBlock(functionValue, $"{prefix}_attempt")
                            let overflow = context.AppendBasicBlock(functionValue, $"{prefix}_overflow")
                            let complete = context.AppendBasicBlock(functionValue, $"{prefix}_complete")
                            builder.BuildBr(loop) |> ignore
                            builder.PositionAtEnd loop

                            let current =
                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpOr,
                                    address,
                                    zero64,
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    false
                                )

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntEQ,
                                    current,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, UInt64.MaxValue, false),
                                    $"{prefix}_at_limit"
                                ),
                                overflow,
                                attempt
                            )
                            |> ignore

                            builder.PositionAtEnd attempt

                            let next =
                                builder.BuildAdd(
                                    current,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    $"{prefix}_next"
                                )

                            let exchanged: LLVMValueRef =
                                LLVM.BuildAtomicCmpXchg(
                                    LLVMBuilderRef.op_Implicit builder,
                                    LLVMValueRef.op_Implicit address,
                                    LLVMValueRef.op_Implicit current,
                                    LLVMValueRef.op_Implicit next,
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    0
                                )
                                |> LLVMValueRef.op_Implicit

                            builder.BuildCondBr(
                                builder.BuildExtractValue(exchanged, 1u, $"{prefix}_won"),
                                complete,
                                loop
                            )
                            |> ignore

                            builder.PositionAtEnd overflow

                            match checkedRefCountPanic with
                            | Some panic -> builder.BuildBr(panic) |> ignore
                            | None ->
                                builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                                builder.BuildUnreachable() |> ignore

                            builder.PositionAtEnd complete
                            owner

                        let freeShared prefix payload controlType control =
                            let plan = sharedControlPlan payload

                            let contextWord =
                                builder.BuildLoad2(
                                    context.Int64Type,
                                    builder.BuildStructGEP2(
                                        controlType,
                                        control,
                                        plan.ContextWordIndex,
                                        $"{prefix}_context_address"
                                    ),
                                    $"{prefix}_context"
                                )

                            let allocatorContext =
                                builder.BuildIntToPtr(
                                    contextWord,
                                    systemContextPointerType,
                                    $"{prefix}_allocator_context"
                                )

                            let heap =
                                builder.BuildLoad2(
                                    pointerType,
                                    builder.BuildStructGEP2(
                                        systemContextType,
                                        allocatorContext,
                                        0u,
                                        $"{prefix}_heap_address"
                                    ),
                                    $"{prefix}_heap"
                                )

                            freeHeap heap (builder.BuildPointerCast(control, pointerType, $"{prefix}_backing"))

                            let countAddress =
                                builder.BuildStructGEP2(
                                    systemContextType,
                                    allocatorContext,
                                    1u,
                                    $"{prefix}_count_address"
                                )

                            let count = builder.BuildLoad2(context.Int64Type, countAddress, $"{prefix}_count")

                            builder.BuildStore(
                                builder.BuildSub(
                                    count,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    $"{prefix}_count_next"
                                ),
                                countAddress
                            )
                            |> ignore

                        let releaseWeak prefix payload controlType control =
                            let plan = sharedControlPlan payload

                            let weakAddress =
                                builder.BuildStructGEP2(
                                    controlType,
                                    control,
                                    plan.WeakCountIndex,
                                    $"{prefix}_weak_address"
                                )

                            let previous =
                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpSub,
                                    weakAddress,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    false
                                )

                            let release = context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_free")

                            let complete =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_complete")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntEQ,
                                    previous,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    $"{prefix}_last"
                                ),
                                release,
                                complete
                            )
                            |> ignore

                            builder.PositionAtEnd release
                            freeShared prefix payload controlType control
                            builder.BuildBr(complete) |> ignore
                            builder.PositionAtEnd complete

                        match value.Kind with
                        | MirInt32Constant number ->
                            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 number), true)
                        | MirInt64Constant number -> LLVMValueRef.CreateConstInt(context.Int64Type, uint64 number, true)
                        | MirUnsignedConstant number -> LLVMValueRef.CreateConstInt(llvmType value.Type, number, false)
                        | MirStringConstant bytes -> stringLiteral bytes
                        | MirBooleanConstant boolean ->
                            LLVMValueRef.CreateConstInt(context.Int1Type, (if boolean then 1UL else 0UL), false)
                        | MirUnitConstant -> LLVMValueRef.CreateConstNamedStruct(unitType, [||])
                        | MirLoadLocal local ->
                            builder.BuildLoad2(llvmType value.Type, locals[local], $"load_{LocalId.value local}")
                        | MirAtomicOperation(operation, operands) ->
                            let ordering (operand: MirValue) =
                                let operand =
                                    match operand.Kind with
                                    | MirPass(_, _, _, _, passed) -> passed
                                    | _ -> operand

                                match operand.Kind with
                                | MirSumCase(_, caseId, []) ->
                                    let case: MirCaseDefinition =
                                        mirTypes[operand.Type].Cases
                                        |> List.find (fun candidate -> candidate.CaseId = caseId)

                                    match case.Name with
                                    | "Relaxed" -> LLVMAtomicOrdering.LLVMAtomicOrderingMonotonic
                                    | "Acquire" -> LLVMAtomicOrdering.LLVMAtomicOrderingAcquire
                                    | "Release" -> LLVMAtomicOrdering.LLVMAtomicOrderingRelease
                                    | "AcqRel" -> LLVMAtomicOrdering.LLVMAtomicOrderingAcquireRelease
                                    | "SeqCst" -> LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent
                                    | _ -> invalidOp "verified atomic operation has an unknown memory order"
                                | _ -> invalidOp "verified atomic operation requires a constant memory order"

                            let atomicAddress (receiver: MirValue) =
                                match layoutsByType[receiver.Type].Representation with
                                | PlannedAddress payload ->
                                    builder.BuildStructGEP2(
                                        llvmType payload,
                                        emitValue locals receiver,
                                        0u,
                                        "atomic_value_address"
                                    )
                                | _ ->
                                    builder.BuildStructGEP2(
                                        llvmType receiver.Type,
                                        addressOf locals receiver,
                                        0u,
                                        "atomic_value_address"
                                    )

                            let rec atomicPayload typeId =
                                match mirTypes[typeId].Kind with
                                | MirAtomic payload -> payload
                                | MirView owner
                                | MirMutView owner -> atomicPayload owner
                                | _ -> invalidOp "verified atomic receiver lacks an Atomic payload"

                            let atomicStorageType payload =
                                if payload = unit.Builtins.Bool then context.Int8Type else llvmType payload

                            let toAtomic payload value =
                                let emitted = emitValue locals value
                                if payload = unit.Builtins.Bool then
                                    builder.BuildZExt(emitted, context.Int8Type, "atomic_bool_store")
                                else
                                    emitted

                            let fromAtomic payload emitted =
                                if payload = unit.Builtins.Bool then
                                    builder.BuildTrunc(emitted, context.Int1Type, "atomic_bool_load")
                                else
                                    emitted

                            let taggedPayload name payload =
                                let definition = mirTypes[value.Type]
                                let case: MirCaseDefinition =
                                    definition.Cases
                                    |> List.find (fun candidate -> candidate.Name = name)

                                builder.BuildInsertValue(
                                    builder.BuildInsertValue(
                                        (llvmType value.Type).Undef,
                                        LLVMValueRef.CreateConstInt(
                                            context.Int32Type,
                                            uint64 (uint32 caseTags[case.CaseId]),
                                            false
                                        ),
                                        tagIndexes[value.Type],
                                        "atomic_result_tag"
                                    ),
                                    payload,
                                    fieldIndexes[case.Fields.Head.FieldId],
                                    "atomic_result_payload"
                                )

                            match operation, operands with
                            | Buk.Semantics.AtomicIsAlwaysLockFree, [] ->
                                LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false)
                            | Buk.Semantics.AtomicCreate, [ initial ] ->
                                let payload = atomicPayload value.Type
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    toAtomic payload initial,
                                    0u,
                                    "atomic_create"
                                )
                            | Buk.Semantics.AtomicLoad, [ receiver; order ] ->
                                let payload = atomicPayload receiver.Type
                                let loaded =
                                    builder.BuildLoad2(atomicStorageType payload, atomicAddress receiver, "atomic_load")

                                LLVM.SetOrdering(loaded, ordering order)
                                fromAtomic payload loaded
                            | Buk.Semantics.AtomicStore, [ receiver; desired; order ] ->
                                let payload = atomicPayload receiver.Type
                                let stored = builder.BuildStore(toAtomic payload desired, atomicAddress receiver)
                                LLVM.SetOrdering(stored, ordering order)
                                unitType.Undef
                            | Buk.Semantics.AtomicExchange, [ receiver; desired; order ] ->
                                let payload = atomicPayload receiver.Type
                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpXchg,
                                    atomicAddress receiver,
                                    toAtomic payload desired,
                                    ordering order,
                                    false
                                )
                                |> fromAtomic payload
                            | Buk.Semantics.AtomicFetchAdd, [ receiver; increment; order ] ->
                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpAdd,
                                    atomicAddress receiver,
                                    emitValue locals increment,
                                    ordering order,
                                    false
                                )
                            | (Buk.Semantics.AtomicCompareExchange | Buk.Semantics.AtomicCompareExchangeWeak),
                              [ receiver; expected; desired; successOrder; failureOrder ] ->
                                let payload = atomicPayload receiver.Type
                                let expectedPhysical = toAtomic payload expected
                                let exchanged: LLVMValueRef =
                                    LLVM.BuildAtomicCmpXchg(
                                        LLVMBuilderRef.op_Implicit builder,
                                        LLVMValueRef.op_Implicit (atomicAddress receiver),
                                        LLVMValueRef.op_Implicit expectedPhysical,
                                        LLVMValueRef.op_Implicit (toAtomic payload desired),
                                        ordering successOrder,
                                        ordering failureOrder,
                                        0
                                    )
                                    |> LLVMValueRef.op_Implicit

                                if operation = Buk.Semantics.AtomicCompareExchangeWeak then
                                    LLVM.SetWeak(exchanged, 1)

                                let observedPhysical = builder.BuildExtractValue(exchanged, 0u, "atomic_observed")
                                let observed = fromAtomic payload observedPhysical
                                let succeeded = builder.BuildExtractValue(exchanged, 1u, "atomic_exchanged")
                                let exchangedResult = taggedPayload "Exchanged" observed
                                let mismatchResult = taggedPayload "Mismatch" observed

                                let failedResult =
                                    if operation = Buk.Semantics.AtomicCompareExchangeWeak then
                                        builder.BuildSelect(
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                observedPhysical,
                                                expectedPhysical,
                                                "atomic_spurious"
                                            ),
                                            taggedPayload "Spurious" observed,
                                            mismatchResult,
                                            "atomic_weak_failure"
                                        )
                                    else
                                        mismatchResult

                                builder.BuildSelect(succeeded, exchangedResult, failedResult, "atomic_result")
                            | _ -> invalidOp "verified atomic operation has malformed operands"
                        | MirFunctionAddress target ->
                            if value.Type = unit.Builtins.USize then
                                builder.BuildPtrToInt(fst functions[target], context.Int64Type, "function_address")
                            elif
                                match mirTypes[value.Type].Kind with
                                | MirCallable _ -> true
                                | _ -> false
                            then
                                let contract =
                                    match mirTypes[value.Type].Kind with
                                    | MirCallable contract -> contract
                                    | _ -> invalidOp "verified callable address lacks callable type"

                                let adapter =
                                    match callableAdapters.TryGetValue((target, value.Type)) with
                                    | true, adapter -> adapter
                                    | _ ->
                                        let returnType = callableExitTypes[value.Type]

                                        let adapterType =
                                            LLVMTypeRef.CreateFunction(
                                                returnType,
                                                [| yield pointerType
                                                   yield!
                                                       List.zip contract.ParameterModes contract.ParameterTypes
                                                       |> List.map (fun (mode, typeId) ->
                                                           if mode = Change then pointerType else llvmType typeId) |],
                                                false
                                            )

                                        let adapter =
                                            llvmModule.AddFunction(
                                                $"buk_callable_adapter_{FunctionId.value target}_{TypeId.value value.Type}",
                                                adapterType
                                            )

                                        let parentBlock = builder.InsertBlock
                                        let entry = context.AppendBasicBlock(adapter, "entry")
                                        builder.PositionAtEnd entry
                                        let targetFunction, targetType = functions[target]

                                        let called =
                                            builder.BuildCall2(
                                                targetType,
                                                targetFunction,
                                                [| for index in 0 .. contract.ParameterTypes.Length - 1 do
                                                       yield adapter.GetParam(uint32 (index + 1)) |],
                                                "callable_target"
                                            )

                                        let targetExit = exits[target]
                                        let mutable outcome = returnType.Undef

                                        let tag, success, failure =
                                            if targetExit.FailureType.IsNone && not targetExit.MayPanic then
                                                LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false), called, None
                                            else
                                                let rawTag =
                                                    builder.BuildExtractValue(called, 0u, "callable_target_tag")

                                                let tag =
                                                    if rawTag.TypeOf = context.Int8Type then
                                                        rawTag
                                                    else
                                                        builder.BuildZExt(
                                                            rawTag,
                                                            context.Int8Type,
                                                            "callable_target_tag8"
                                                        )

                                                let success =
                                                    builder.BuildExtractValue(called, 1u, "callable_target_success")

                                                let failure =
                                                    if targetExit.FailureType.IsSome then
                                                        Some(
                                                            builder.BuildExtractValue(
                                                                called,
                                                                2u,
                                                                "callable_target_failure"
                                                            )
                                                        )
                                                    else
                                                        None

                                                tag, success, failure

                                        outcome <- builder.BuildInsertValue(outcome, tag, 0u, "callable_outcome_tag")

                                        outcome <-
                                            builder.BuildInsertValue(outcome, success, 1u, "callable_outcome_success")

                                        failure
                                        |> Option.iter (fun failed ->
                                            outcome <-
                                                builder.BuildInsertValue(
                                                    outcome,
                                                    failed,
                                                    2u,
                                                    "callable_outcome_failure"
                                                ))

                                        builder.BuildRet outcome |> ignore
                                        builder.PositionAtEnd parentBlock
                                        callableAdapters.Add((target, value.Type), adapter)
                                        adapter

                                let callable = llvmType value.Type

                                builder.BuildInsertValue(
                                    builder.BuildInsertValue(
                                        callable.Undef,
                                        builder.BuildPointerCast(adapter, pointerType, "callable_function"),
                                        0u,
                                        "callable_with_function"
                                    ),
                                    LLVMValueRef.CreateConstPointerNull(pointerType),
                                    1u,
                                    "callable"
                                )
                            else
                                fst functions[target]
                        | MirTransfer(_, None, transferred) -> emitValue locals transferred
                        | MirTransfer _ -> invalidOp "unresolved transfer cleanup reached LLVM backend"
                        | MirPass(_, _, _, _, passed) -> emitValue locals passed
                        | MirAwait _ -> invalidOp "semantic await reached LLVM emission"
                        | MirUnary(MirSharedGet, operand) ->
                            let payload, _, controlType, control = sharedParts "shared_get" operand
                            let plan = sharedControlPlan payload
                            builder.BuildStructGEP2(controlType, control, plan.PayloadIndex, "shared_payload")
                        | MirUnary(MirSharedRetain, operand) ->
                            let payload, owner, controlType, control = sharedParts "shared_retain" operand
                            let plan = sharedControlPlan payload

                            let strong =
                                builder.BuildStructGEP2(
                                    controlType,
                                    control,
                                    plan.StrongCountIndex,
                                    "shared_strong_address"
                                )

                            atomicIncrement "shared_strong" strong owner
                        | MirUnary(MirSharedDowngrade, operand) ->
                            let payload, owner, controlType, control = sharedParts "shared_downgrade" operand
                            let plan = sharedControlPlan payload

                            let weak =
                                builder.BuildStructGEP2(
                                    controlType,
                                    control,
                                    plan.WeakCountIndex,
                                    "shared_weak_address"
                                )

                            atomicIncrement "shared_weak" weak owner
                            |> fun retained -> builder.BuildPointerCast(retained, llvmType value.Type, "weak_owner")
                        | MirUnary(MirWeakRelease, operand) ->
                            let operand =
                                match operand.Kind with
                                | MirTransfer(_, _, nested) -> nested
                                | _ -> operand

                            let payload, _, controlType, control = sharedParts "weak_release" operand
                            releaseWeak "weak_release" payload controlType control
                            unitType.Undef
                        | MirUnary(MirSharedRelease, operand) ->
                            let operand =
                                match operand.Kind with
                                | MirTransfer(_, _, nested) -> nested
                                | _ -> operand

                            let payload, _, controlType, control = sharedParts "shared_release" operand
                            let plan = sharedControlPlan payload

                            let strongAddress =
                                builder.BuildStructGEP2(
                                    controlType,
                                    control,
                                    plan.StrongCountIndex,
                                    "shared_release_strong_address"
                                )

                            let previous =
                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpSub,
                                    strongAddress,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    false
                                )

                            let release =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "shared_release_payload")

                            let complete =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "shared_release_complete")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntEQ,
                                    previous,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    "shared_release_last"
                                ),
                                release,
                                complete
                            )
                            |> ignore

                            builder.PositionAtEnd release

                            let payloadValue =
                                builder.BuildLoad2(
                                    llvmType payload,
                                    builder.BuildStructGEP2(
                                        controlType,
                                        control,
                                        plan.PayloadIndex,
                                        "shared_release_payload_address"
                                    ),
                                    "shared_release_payload_value"
                                )

                            let cleanup =
                                Seq.append
                                    (mir.Functions
                                     |> Seq.map (fun function' ->
                                         function'.FunctionId, function'.OwnerTypeId, function'.IsCleanup))
                                    (mir.ImportedFunctions
                                     |> Seq.map (fun function' ->
                                         function'.FunctionId, function'.OwnerTypeId, function'.IsCleanup))
                                |> Seq.tryFind (fun (_, owner, isCleanup) -> isCleanup && owner = Some payload)

                            match cleanup with
                            | Some(target, _, _) ->
                                let targetFunction, targetType = functions[target]
                                builder.BuildCall2(targetType, targetFunction, [| payloadValue |], "") |> ignore
                            | None when ownsStorage Set.empty payload -> reclaimValue payload payloadValue
                            | None -> ()

                            releaseWeak "shared_release_implicit_weak" payload controlType control
                            builder.BuildBr(complete) |> ignore
                            builder.PositionAtEnd complete
                            unitType.Undef
                        | MirUnary(MirWeakUpgrade, operand) ->
                            let payload, owner, controlType, control = sharedParts "weak_upgrade" operand
                            let plan = sharedControlPlan payload

                            let strongAddress =
                                builder.BuildStructGEP2(
                                    controlType,
                                    control,
                                    plan.StrongCountIndex,
                                    "weak_upgrade_strong_address"
                                )

                            let functionValue = builder.InsertBlock.Parent
                            let loop = context.AppendBasicBlock(functionValue, "weak_upgrade_load")
                            let attempt = context.AppendBasicBlock(functionValue, "weak_upgrade_attempt")
                            let absent = context.AppendBasicBlock(functionValue, "weak_upgrade_none")
                            let overflow = context.AppendBasicBlock(functionValue, "weak_upgrade_overflow")
                            let present = context.AppendBasicBlock(functionValue, "weak_upgrade_some")
                            let complete = context.AppendBasicBlock(functionValue, "weak_upgrade_complete")
                            builder.BuildBr(loop) |> ignore
                            builder.PositionAtEnd loop

                            let current =
                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpOr,
                                    strongAddress,
                                    zero64,
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    false
                                )

                            let nonzero = context.AppendBasicBlock(functionValue, "weak_upgrade_nonzero")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, current, zero64, "weak_upgrade_expired"),
                                absent,
                                nonzero
                            )
                            |> ignore

                            builder.PositionAtEnd nonzero

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntEQ,
                                    current,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, UInt64.MaxValue, false),
                                    "weak_upgrade_at_limit"
                                ),
                                overflow,
                                attempt
                            )
                            |> ignore

                            builder.PositionAtEnd attempt

                            let next =
                                builder.BuildAdd(
                                    current,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    "weak_upgrade_next"
                                )

                            let exchanged: LLVMValueRef =
                                LLVM.BuildAtomicCmpXchg(
                                    LLVMBuilderRef.op_Implicit builder,
                                    LLVMValueRef.op_Implicit strongAddress,
                                    LLVMValueRef.op_Implicit current,
                                    LLVMValueRef.op_Implicit next,
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                                    0
                                )
                                |> LLVMValueRef.op_Implicit

                            builder.BuildCondBr(
                                builder.BuildExtractValue(exchanged, 1u, "weak_upgrade_won"),
                                present,
                                loop
                            )
                            |> ignore

                            builder.PositionAtEnd overflow

                            match checkedRefCountPanic with
                            | Some panic -> builder.BuildBr(panic) |> ignore
                            | None ->
                                builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                                builder.BuildUnreachable() |> ignore

                            let some = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "Some")
                            let none = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "None")

                            let tagged case =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[case.CaseId]),
                                        false
                                    ),
                                    tagIndexes[value.Type],
                                    "weak_upgrade_option_tag"
                                )

                            builder.PositionAtEnd present

                            let selected =
                                builder.BuildInsertValue(
                                    tagged some,
                                    builder.BuildPointerCast(
                                        owner,
                                        llvmType some.Fields.Head.Type,
                                        "weak_upgrade_shared"
                                    ),
                                    fieldIndexes[some.Fields.Head.FieldId],
                                    "weak_upgrade_some"
                                )

                            builder.BuildBr(complete) |> ignore
                            builder.PositionAtEnd absent
                            let empty = tagged none
                            builder.BuildBr(complete) |> ignore
                            builder.PositionAtEnd complete
                            let result = builder.BuildPhi(llvmType value.Type, "weak_upgrade")
                            result.AddIncoming([| selected; empty |], [| present; absent |], 2u)
                            result
                        | MirUnary(MirListDischargeRemaining, operand) ->
                            let operand =
                                match operand.Kind with
                                | MirTransfer(_, _, nested) -> nested
                                | _ -> operand

                            dischargeList "collection_cleanup" operand
                            (llvmType value.Type).Undef
                        | MirUnary(MirOwnedArrayFromList, operand) ->
                            let source = emitValue locals operand

                            [ 0u .. 6u ]
                            |> List.fold
                                (fun converted index ->
                                    builder.BuildInsertValue(
                                        converted,
                                        builder.BuildExtractValue(source, index, $"owned_array_field_{index}"),
                                        index,
                                        $"owned_array_{index}"
                                    ))
                                (llvmType value.Type).Undef
                        | MirClosedThunk(target, captures, _, _) ->
                            match mirTypes[value.Type].Kind with
                            | MirCallable contract ->
                                let captureArgument (capture: MirValue) =
                                    match capture.Kind with
                                    | MirPass(_, Change, _, _, passed) -> addressOf locals passed
                                    | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                    | _ -> invalidOp "verified callable capture has no passing mode"

                                let captured = captures |> List.map (snd >> captureArgument)

                                let environmentType =
                                    context.GetStructType(captured |> List.map _.TypeOf |> List.toArray, false)

                                let environment = builder.BuildAlloca(environmentType, "callable_environment")

                                captured
                                |> List.iteri (fun index capture ->
                                    builder.BuildStore(
                                        capture,
                                        builder.BuildStructGEP2(
                                            environmentType,
                                            environment,
                                            uint32 index,
                                            "callable_capture"
                                        )
                                    )
                                    |> ignore)

                                nativeThreadThunkIndex <- nativeThreadThunkIndex + 1

                                let adapterType =
                                    LLVMTypeRef.CreateFunction(
                                        callableExitTypes[value.Type],
                                        [| yield pointerType
                                           yield!
                                               List.zip contract.ParameterModes contract.ParameterTypes
                                               |> List.map (fun (mode, typeId) ->
                                                   if mode = Change then pointerType else llvmType typeId) |],
                                        false
                                    )

                                let adapter =
                                    llvmModule.AddFunction($"buk_callable_{nativeThreadThunkIndex}", adapterType)

                                let parentBlock = builder.InsertBlock
                                let entry = context.AppendBasicBlock(adapter, "entry")
                                builder.PositionAtEnd entry
                                let targetFunction, targetType = functions[target]

                                let captureValues =
                                    captured
                                    |> List.mapi (fun index capture ->
                                        builder.BuildLoad2(
                                            capture.TypeOf,
                                            builder.BuildStructGEP2(
                                                environmentType,
                                                adapter.GetParam(0u),
                                                uint32 index,
                                                "callable_capture_address"
                                            ),
                                            "callable_capture_value"
                                        ))

                                let called =
                                    builder.BuildCall2(
                                        targetType,
                                        targetFunction,
                                        [| yield! captureValues
                                           for index in 0 .. contract.ParameterTypes.Length - 1 do
                                               yield adapter.GetParam(uint32 (index + 1)) |],
                                        "callable_body"
                                    )

                                let returnType = callableExitTypes[value.Type]
                                let targetExit = exits[target]
                                let mutable outcome = returnType.Undef

                                let tag, success, failure =
                                    if targetExit.FailureType.IsNone && not targetExit.MayPanic then
                                        LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false), called, None
                                    else
                                        let rawTag = builder.BuildExtractValue(called, 0u, "callable_body_tag")

                                        let tag =
                                            if rawTag.TypeOf = context.Int8Type then
                                                rawTag
                                            else
                                                builder.BuildZExt(rawTag, context.Int8Type, "callable_body_tag8")

                                        let success = builder.BuildExtractValue(called, 1u, "callable_body_success")

                                        let failure =
                                            if targetExit.FailureType.IsSome then
                                                Some(builder.BuildExtractValue(called, 2u, "callable_body_failure"))
                                            else
                                                None

                                        tag, success, failure

                                outcome <- builder.BuildInsertValue(outcome, tag, 0u, "callable_outcome_tag")
                                outcome <- builder.BuildInsertValue(outcome, success, 1u, "callable_outcome_success")

                                failure
                                |> Option.iter (fun failed ->
                                    outcome <-
                                        builder.BuildInsertValue(outcome, failed, 2u, "callable_outcome_failure"))

                                builder.BuildRet outcome |> ignore
                                builder.PositionAtEnd parentBlock

                                builder.BuildInsertValue(
                                    builder.BuildInsertValue(
                                        (llvmType value.Type).Undef,
                                        builder.BuildPointerCast(adapter, pointerType, "callable_function"),
                                        0u,
                                        "callable_with_function"
                                    ),
                                    builder.BuildPointerCast(environment, pointerType, "callable_environment_pointer"),
                                    1u,
                                    "callable"
                                )
                            | _ ->
                                captures
                                |> List.fold
                                    (fun environment (field, capture) ->
                                        builder.BuildInsertValue(
                                            environment,
                                            emitValue locals capture,
                                            fieldIndexes[field],
                                            "closed_thunk_capture"
                                        ))
                                    (llvmType value.Type).Undef
                        | MirCallableCall(callable, arguments) ->
                            let callableTypeId = callable.Type

                            let contract =
                                match mirTypes[callableTypeId].Kind with
                                | MirCallable contract -> contract
                                | _ -> invalidOp "verified callable invocation lacks callable type"

                            let callable = emitValue locals callable
                            let functionPointer = builder.BuildExtractValue(callable, 0u, "callable_function")
                            let environment = builder.BuildExtractValue(callable, 1u, "callable_environment")

                            let callableType =
                                LLVMTypeRef.CreateFunction(
                                    callableExitTypes[callableTypeId],
                                    [| yield pointerType
                                       yield!
                                           List.zip contract.ParameterModes contract.ParameterTypes
                                           |> List.map (fun (mode, typeId) ->
                                               if mode = Change then pointerType else llvmType typeId) |],
                                    false
                                )

                            let argument (argument: MirValue) =
                                match argument.Kind with
                                | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                | _ -> invalidOp "verified callable argument has no passing mode"

                            let ordered = arguments |> List.map argument |> List.sortBy fst |> List.map snd

                            let outcome =
                                builder.BuildCall2(
                                    callableType,
                                    builder.BuildPointerCast(functionPointer, pointerType, "callable_target"),
                                    [| yield environment; yield! ordered |],
                                    "callable_call"
                                )

                            builder.BuildExtractValue(outcome, 1u, "callable_success")
                        | MirCall(target, arguments) ->
                            let functionValue, functionType = functions[target]

                            let argument (value: MirValue) =
                                match value.Kind with
                                | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                | _ -> invalidOp "verified call argument has no passing mode"

                            let ordered = arguments |> List.map argument |> List.sortBy fst |> List.map snd

                            match Map.tryFind target foreignAbi, Map.tryFind target importedByFunction with
                            | Some plan, Some imported ->
                                let returnStorage =
                                    match plan.Return.Passing with
                                    | Buk.Semantics.CAbiIndirect _ ->
                                        Some(builder.BuildAlloca(llvmType imported.ResultType, "ffi_result"))
                                    | _ -> None

                                let physicalArguments =
                                    List.zip3 imported.ParameterModes imported.ParameterTypes plan.Parameters
                                    |> List.zip ordered
                                    |> List.map (fun (logical, (mode, typeId, classification)) ->
                                        if mode = Change then
                                            logical
                                        else
                                            toForeign typeId classification logical)

                                let physicalArguments =
                                    match returnStorage with
                                    | Some storage -> storage :: physicalArguments
                                    | None -> physicalArguments

                                let called =
                                    let callName =
                                        match plan.Return.Passing with
                                        | Buk.Semantics.CAbiIndirect _
                                        | Buk.Semantics.CAbiIgnore -> ""
                                        | _ -> "call"

                                    builder.BuildCall2(
                                        functionType,
                                        functionValue,
                                        physicalArguments |> List.toArray,
                                        callName
                                    )

                                match returnStorage, plan.Return.Passing with
                                | Some storage, Buk.Semantics.CAbiIndirect _ ->
                                    builder.BuildLoad2(llvmType imported.ResultType, storage, "ffi_indirect_result")
                                | None, Buk.Semantics.CAbiIgnore -> (llvmType value.Type).Undef
                                | None, Buk.Semantics.CAbiDirect _ -> fromForeign imported.ResultType plan.Return called
                                | _ -> invalidOp "ABI014 invalid foreign return plan"
                            | _ -> builder.BuildCall2(functionType, functionValue, ordered |> List.toArray, "call")
                        | MirInterfaceCall(subject, interfaceId, target, arguments) when
                            erasedInterfaces.ContainsKey subject
                            ->
                            let interface' = interfaces[interfaceId]

                            let method' =
                                interface'.Methods |> List.find (fun method' -> method'.FunctionId = target)

                            let ordered =
                                arguments
                                |> List.sortBy (fun argument ->
                                    match argument.Kind with
                                    | MirPass(index, _, _, _, _) -> index
                                    | _ -> -1)

                            let receiver =
                                match ordered.Head.Kind with
                                | MirPass(0, Look, _, _, passed) -> emitValue locals passed
                                | _ -> invalidOp "verified erased receiver has no Look passing mode"

                            let data = builder.BuildExtractValue(receiver, 0u, "dispatch_data")
                            let table = builder.BuildExtractValue(receiver, 1u, "dispatch_table")

                            let tailTypes =
                                List.zip method'.ParameterModes.Tail method'.ParameterTypes.Tail
                                |> List.map (fun (mode, typeId) ->
                                    let type' = llvmType typeId

                                    if mode = Change then
                                        LLVMTypeRef.CreatePointer(type', 0u)
                                    else
                                        type')

                            let thunkType =
                                LLVMTypeRef.CreateFunction(
                                    llvmType value.Type,
                                    pointerType :: tailTypes |> List.toArray,
                                    false
                                )

                            let tailArguments =
                                ordered.Tail
                                |> List.map (fun argument ->
                                    match argument.Kind with
                                    | MirPass(_, Change, _, _, passed) -> addressOf locals passed
                                    | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                    | _ -> invalidOp "verified erased argument has no passing mode")

                            builder.BuildCall2(thunkType, table, data :: tailArguments |> List.toArray, "dispatch")
                        | MirInterfaceCall _ -> invalidOp "static interface call reached LLVM emission"
                        | MirOpaquePack _ -> invalidOp "opaque static pack reached LLVM emission"
                        | MirErasedPack(implementer, interfaceId, { Kind = MirLoadLocal local }) ->
                            let packed =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    builder.BuildPointerCast(locals[local], pointerType, "erased_data"),
                                    0u,
                                    "erased_data_value"
                                )

                            builder.BuildInsertValue(
                                packed,
                                builder.BuildPointerCast(
                                    erasedThunks[(implementer, interfaceId)],
                                    pointerType,
                                    "erased_table"
                                ),
                                1u,
                                "erased_value"
                            )
                        | MirErasedPack _ -> invalidOp "verified erased interface pack has no stable local"
                        | MirUnary(MirNegate, operand) ->
                            invalidOp $"checked negation remained nested in codegen-ready MIR: {operand}"
                        | MirUnary(MirNot, operand) -> builder.BuildNot(emitValue locals operand, "not")
                        | MirUnary(MirUSizeFromU8, operand) ->
                            builder.BuildZExt(emitValue locals operand, context.Int64Type, "usize_from_u8")
                        | MirUnary(MirUSizeFromU32, operand) ->
                            builder.BuildZExt(emitValue locals operand, context.Int64Type, "usize_from_u32")
                        | MirUnary(MirU32TruncateUSize, operand) ->
                            builder.BuildTrunc(emitValue locals operand, context.Int32Type, "u32_truncate_usize")
                        | MirUnary(MirU16FromU8, operand) ->
                            builder.BuildZExt(emitValue locals operand, context.Int16Type, "u16_from_u8")
                        | MirUnary(MirI32TruncateU32, operand) -> emitValue locals operand
                        | MirUnary(MirCSizeFromUSize, operand) -> emitValue locals operand
                        | MirUnary(MirUSizeTruncateI64, operand) -> emitValue locals operand
                        | MirUnary(MirNullPointer, operand) ->
                            emitValue locals operand |> ignore
                            LLVMValueRef.CreateConstNull(llvmType value.Type)
                        | MirUnary(MirPointerNullable, operand) -> emitValue locals operand
                        | MirUnary(MirPointerIsNotNull, operand) ->
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                emitValue locals operand,
                                LLVMValueRef.CreateConstNull(llvmType operand.Type),
                                "pointer_is_not_null"
                            )
                        | MirUnary(MirViewRead, operand) ->
                            builder.BuildLoad2(llvmType value.Type, emitValue locals operand, "view_read")
                        | MirUnary((MirPointerRead | MirPointerTake | MirOutTake | MirAssumeInit), operand) ->
                            builder.BuildLoad2(llvmType value.Type, emitValue locals operand, "raw_pointer_read")
                        | MirUnary(MirPointerReinterpret, operand) -> emitValue locals operand
                        | MirUnary(MirAssumeNonNull, operand) -> emitValue locals operand
                        | MirUnary(MirUninitCreate, operand) ->
                            emitValue locals operand |> ignore

                            let payload =
                                match layoutsByType[value.Type].Representation with
                                | PlannedAddress payload -> payload
                                | _ -> invalidOp "verified uninitialized value lacks address layout"

                            builder.BuildAlloca(llvmType payload, "uninitialized_storage")
                        | MirUnary((MirBoxGet | MirBoxGetMut), operand) ->
                            let owner =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            builder.BuildExtractValue(emitValue locals operand, owner.BackingPointerIndex, "box_view")
                        | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount), operand) ->
                            builder.BuildExtractValue(emitValue locals operand, 1u, "span_count")
                        | MirUnary((MirSpanAsPointer | MirMutableSpanAsPointer), operand) ->
                            builder.BuildExtractValue(emitValue locals operand, 0u, "span_address")
                        | MirUnary(MirOwnedArrayAsPointer, operand) ->
                            let owner =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            builder.BuildExtractValue(
                                emitValue locals operand,
                                owner.BackingPointerIndex,
                                "owned_array_stable_address"
                            )
                        | MirUnary(MirStringAsBytes, operand) ->
                            let text = emitValue locals operand

                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    builder.BuildExtractValue(text, 0u, "text_bytes_address"),
                                    0u,
                                    "text_bytes_address"
                                ),
                                builder.BuildExtractValue(text, 1u, "text_bytes_count"),
                                1u,
                                "text_bytes_count"
                            )
                        | MirUnary(MirFixedArrayCount, operand) ->
                            emitValue locals operand |> ignore

                            match layoutsByType[operand.Type].Representation with
                            | PlannedFixedArray(_, length) ->
                                LLVMValueRef.CreateConstInt(context.Int64Type, length, false)
                            | _ -> invalidOp "verified fixed-array Count lacks fixed-array layout"
                        | MirUnary((MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan), operand) ->
                            let payload, length =
                                match layoutsByType[operand.Type].Representation with
                                | PlannedFixedArray(payload, length) -> payload, length
                                | _ -> invalidOp "verified fixed-array span lacks fixed-array layout"

                            let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                            let storage =
                                builder.BuildStructGEP2(
                                    llvmType operand.Type,
                                    addressOf locals operand,
                                    0u,
                                    "array_storage"
                                )

                            let address =
                                builder.BuildGEP2(innerType, storage, [| zero64; zero64 |], "array_address")

                            builder.BuildInsertValue(
                                builder.BuildInsertValue((llvmType value.Type).Undef, address, 0u, "array_span_address"),
                                LLVMValueRef.CreateConstInt(context.Int64Type, length, false),
                                1u,
                                "array_span_count"
                            )
                        | MirUnary((MirMutableSpanAsSpan | MirMutableSpanIter), operand) ->
                            let mutableSpan = emitValue locals operand

                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    builder.BuildExtractValue(mutableSpan, 0u, "mutable_span_address"),
                                    0u,
                                    "span_address"
                                ),
                                builder.BuildExtractValue(mutableSpan, 1u, "mutable_span_count"),
                                1u,
                                "span_count"
                            )
                        | MirUnary(MirSpanUtf8View, operand) ->
                            let bytes = emitValue locals operand

                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    stringViewType.Undef,
                                    builder.BuildExtractValue(bytes, 0u, "utf8_address"),
                                    0u,
                                    "utf8_view_address"
                                ),
                                builder.BuildExtractValue(bytes, 1u, "utf8_length"),
                                1u,
                                "utf8_view_length"
                            )
                        | MirUnary((MirSpanIter | MirMutableSpanMut), operand) -> emitValue locals operand
                        | MirUnary((MirSpanNext | MirMutableSpanNext as operation),
                                   ({ Kind = MirLoadLocal local } as operand)) ->
                            let checkedOperation =
                                if operation = MirSpanNext then
                                    MirSpanGetChecked
                                else
                                    MirMutableSpanGetMutChecked

                            let result =
                                emitValue
                                    locals
                                    { Kind =
                                        MirBinary(
                                            operand,
                                            checkedOperation,
                                            { Kind = MirUnsignedConstant 0UL
                                              Type = unit.Builtins.USize }
                                        )
                                      Type = value.Type }

                            let span = emitValue locals operand
                            let address = builder.BuildExtractValue(span, 0u, "span_next_address")
                            let count = builder.BuildExtractValue(span, 1u, "span_next_count")

                            let hasItem =
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, count, zero64, "span_next_has_item")

                            let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

                            let elementType =
                                match mirTypes[operand.Type].Kind with
                                | MirSpan payload
                                | MirMutableSpan payload -> payload
                                | _ -> invalidOp "verified iterator has no element type"

                            let nextAddress =
                                builder.BuildSelect(
                                    hasItem,
                                    builder.BuildGEP2(llvmType elementType, address, [| one |], "span_next_element"),
                                    address,
                                    "span_next_address_value"
                                )

                            let nextCount =
                                builder.BuildSelect(
                                    hasItem,
                                    builder.BuildSub(count, one, "span_next_remaining"),
                                    count,
                                    "span_next_count_value"
                                )

                            let next =
                                builder.BuildInsertValue(
                                    builder.BuildInsertValue(
                                        (llvmType operand.Type).Undef,
                                        nextAddress,
                                        0u,
                                        "span_next_cursor_address"
                                    ),
                                    nextCount,
                                    1u,
                                    "span_next_cursor_count"
                                )

                            builder.BuildStore(next, locals[local]) |> ignore
                            result
                        | MirUnary((MirSpanNext | MirMutableSpanNext), _) ->
                            invalidOp "verified iterator Next has no mutable local"
                        | MirUnary(MirSmallListCreate, operand) ->
                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                                    1u,
                                    "small_list_count"
                                ),
                                emitValue locals operand,
                                2u,
                                "small_list_discharge"
                            )
                        | MirUnary((MirSmallListCount | MirSmallListCapacity as operation), operand) ->
                            let _, _, capacity =
                                match mirTypes[operand.Type].Kind with
                                | MirSmallList(payload, storage, capacity) -> payload, storage, capacity
                                | _ -> invalidOp "verified SmallList query lacks SmallList type"

                            if operation = MirSmallListCapacity then
                                LLVMValueRef.CreateConstInt(context.Int64Type, capacity, false)
                            else
                                builder.BuildExtractValue(emitValue locals operand, 1u, "small_list_count")
                        | MirUnary(MirSmallListClear, operand) ->
                            dischargeSmallList "small_list_clear" operand
                            (llvmType value.Type).Undef
                        | MirUnary(MirSmallListDischargeRemaining, operand) ->
                            let operand =
                                match operand.Kind with
                                | MirTransfer(_, _, nested) -> nested
                                | _ -> operand

                            dischargeSmallList "small_list_cleanup" operand
                            (llvmType value.Type).Undef
                        | MirUnary((MirSmallListAsSpan | MirSmallListAsMutableSpan), operand) ->
                            let payload, storage, capacity =
                                match mirTypes[operand.Type].Kind with
                                | MirSmallList(payload, storage, capacity) -> payload, storage, capacity
                                | _ -> invalidOp "verified SmallList span lacks SmallList type"

                            let storageAddress =
                                builder.BuildStructGEP2(
                                    llvmType operand.Type,
                                    addressOf locals operand,
                                    0u,
                                    "small_list_storage"
                                )

                            let arrayAddress =
                                builder.BuildStructGEP2(llvmType storage, storageAddress, 0u, "small_list_array")

                            let address =
                                builder.BuildGEP2(
                                    LLVMTypeRef.CreateArray2(llvmType payload, capacity),
                                    arrayAddress,
                                    [| zero64; zero64 |],
                                    "small_list_address"
                                )

                            let owner = emitValue locals operand

                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    address,
                                    0u,
                                    "small_list_span_address"
                                ),
                                builder.BuildExtractValue(owner, 1u, "small_list_span_count"),
                                1u,
                                "small_list_span_length"
                            )
                        | MirUnary((MirListCount | MirListCapacity | MirListIsEmpty as operation), operand) ->
                            let owner =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            let list = emitValue locals operand

                            let index =
                                if operation = MirListCapacity then
                                    owner.CapacityIndex.Value
                                else
                                    owner.CountIndex.Value

                            let result = builder.BuildExtractValue(list, index, "list_query")

                            if operation = MirListIsEmpty then
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, result, zero64, "list_empty")
                            else
                                result
                        | MirUnary((MirListAsSpan | MirListAsMutableSpan), operand) ->
                            let owner =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            let list = emitValue locals operand

                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    builder.BuildExtractValue(list, owner.BackingPointerIndex, "list_address"),
                                    0u,
                                    "list_span_address"
                                ),
                                builder.BuildExtractValue(list, owner.CountIndex.Value, "list_count"),
                                1u,
                                "list_span_count"
                            )
                        | MirUnary(MirListIntoIter, operand) -> emitValue locals operand
                        | MirUnary(MirSmallListIntoIter, operand) ->
                            builder.BuildInsertValue(
                                (llvmType value.Type).Undef,
                                emitValue locals operand,
                                0u,
                                "small_list_into_iter"
                            )
                        | MirUnary(MirListNext, ({ Kind = MirLoadLocal local } as operand)) ->
                            let owner =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            let listAddress = locals[local]
                            let list = builder.BuildLoad2(llvmType operand.Type, listAddress, "list_next_owner")

                            let address =
                                builder.BuildExtractValue(list, owner.BackingPointerIndex, "list_next_address")

                            let count =
                                builder.BuildExtractValue(list, owner.CountIndex.Value, "list_next_count")

                            let cursor =
                                builder.BuildExtractValue(list, owner.CursorIndex.Value, "list_next_cursor")

                            let hasItem =
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, count, zero64, "list_next_has_item")

                            let index = cursor

                            let payloadType =
                                match mirTypes[operand.Type].Kind with
                                | MirList payload -> payload
                                | MirOwnedArray payload -> payload
                                | _ -> invalidOp "verified consuming iterator has no element type"

                            let some = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "Some")
                            let none = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "None")

                            let tagged case =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[case.CaseId]),
                                        false
                                    ),
                                    tagIndexes[value.Type],
                                    "list_next_option_tag"
                                )

                            let hasItemBlock =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_next_some")

                            let emptyBlock =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_next_none")

                            let continuation =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_next_continue")

                            builder.BuildCondBr(hasItem, hasItemBlock, emptyBlock) |> ignore
                            builder.PositionAtEnd hasItemBlock

                            let payload =
                                builder.BuildLoad2(
                                    llvmType payloadType,
                                    builder.BuildGEP2(llvmType payloadType, address, [| index |], "list_next_element"),
                                    "list_next_payload"
                                )

                            let selected =
                                builder.BuildInsertValue(
                                    tagged some,
                                    payload,
                                    fieldIndexes[some.Fields.Head.FieldId],
                                    "list_next_some"
                                )

                            let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

                            let remaining = builder.BuildSub(count, one, "list_next_remaining")

                            let updated =
                                builder.BuildInsertValue(list, remaining, owner.CountIndex.Value, "list_next_updated")

                            let updated =
                                builder.BuildInsertValue(
                                    updated,
                                    builder.BuildAdd(cursor, one, "list_next_cursor_updated"),
                                    owner.CursorIndex.Value,
                                    "list_next_advanced"
                                )

                            builder.BuildStore(updated, listAddress) |> ignore
                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd emptyBlock
                            let empty = tagged none
                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd continuation
                            let result = builder.BuildPhi(llvmType value.Type, "list_next")
                            result.AddIncoming([| selected; empty |], [| hasItemBlock; emptyBlock |], 2u)
                            result
                        | MirUnary(MirListNext, _) -> invalidOp "verified consuming iterator Next has no mutable local"
                        | MirUnary(MirThreadSpawn, ({ Kind = MirClosedThunk(target, captures, _, _) } as work)) ->
                            let sumCase typeId name payload =
                                let case = mirTypes[typeId].Cases |> List.find (fun case -> case.Name = name)

                                let tagged =
                                    builder.BuildInsertValue(
                                        (llvmType typeId).Undef,
                                        LLVMValueRef.CreateConstInt(
                                            context.Int32Type,
                                            uint64 (uint32 caseTags[case.CaseId]),
                                            false
                                        ),
                                        tagIndexes[typeId],
                                        $"thread_{name}_tag"
                                    )

                                List.zip case.Fields payload
                                |> List.fold
                                    (fun aggregate (field, item) ->
                                        builder.BuildInsertValue(
                                            aggregate,
                                            item,
                                            fieldIndexes[field.FieldId],
                                            $"thread_{name}_payload"
                                        ))
                                    tagged

                            let spawnDefinition = mirTypes[value.Type]

                            let startedCase =
                                spawnDefinition.Cases |> List.find (fun case -> case.Name = "Started")

                            let notStartedCase =
                                spawnDefinition.Cases |> List.find (fun case -> case.Name = "NotStarted")

                            let handleType = startedCase.Fields.Head.Type
                            let handleDefinition = mirTypes[handleType]

                            let storageType =
                                match handleDefinition.Kind with
                                | MirOpaque representation -> representation
                                | _ -> invalidOp "verified ThreadHandle is not opaque"

                            let storageDefinition = mirTypes[storageType]

                            let handleArguments =
                                mir.TypeApplications
                                |> List.find (fun application -> application.TypeId = handleType)
                                |> _.Arguments

                            let outcomeType =
                                mir.TypeApplications
                                |> List.find (fun application ->
                                    application.Arguments = handleArguments
                                    && mirTypes[application.TypeId].Name = "ThreadOutcome")
                                |> _.TypeId

                            let startFailureType = notStartedCase.Fields.Head.Type
                            let startFailureDefinition = mirTypes[startFailureType]

                            let captureArgument (_, capture: MirValue) =
                                match capture.Kind with
                                | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                | _ -> invalidOp "verified Thread.Spawn capture has no passing mode"

                            let arguments = captures |> List.map captureArgument
                            let targetValue, targetType = functions[target]

                            let environmentType =
                                context.GetStructType(
                                    [| yield llvmType outcomeType; yield! arguments |> List.map _.TypeOf |],
                                    false
                                )

                            let heap =
                                if windowsTarget then
                                    builder.BuildCall2(getProcessHeapType, getProcessHeap, Array.empty, "thread_heap")
                                else
                                    LLVMValueRef.CreateConstIntToPtr(
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                        pointerType
                                    )

                            let environment = allocateHeap heap environmentType.SizeOf "thread_environment"
                            let resultAddress = builder.BuildAlloca(llvmType value.Type, "thread_spawn_result")

                            let allocationReady =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_allocated")

                            let notAllocated =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_not_allocated")

                            let continuation =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_spawn_continue")

                            let notStarted error =
                                let failure =
                                    startFailureDefinition.Fields
                                    |> List.fold
                                        (fun aggregate field ->
                                            let fieldValue =
                                                match field.Name with
                                                | "Work" -> emitValue locals work
                                                | "Error" -> error
                                                | _ -> invalidOp "verified ThreadStartFailure has an unknown field"

                                            builder.BuildInsertValue(
                                                aggregate,
                                                fieldValue,
                                                fieldIndexes[field.FieldId],
                                                "thread_start_failure"
                                            ))
                                        (llvmType startFailureType).Undef

                                sumCase value.Type "NotStarted" [ failure ]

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
                            builder.BuildStore(notStarted zero32, resultAddress) |> ignore
                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd allocationReady

                            arguments
                            |> List.iteri (fun index argument ->
                                builder.BuildStore(
                                    argument,
                                    builder.BuildStructGEP2(
                                        environmentType,
                                        environment,
                                        uint32 (index + 1),
                                        "thread_capture"
                                    )
                                )
                                |> ignore)

                            nativeThreadThunkIndex <- nativeThreadThunkIndex + 1

                            let callbackType =
                                LLVMTypeRef.CreateFunction(
                                    (if windowsTarget then context.Int32Type else pointerType),
                                    [| pointerType |],
                                    false
                                )

                            let callback =
                                llvmModule.AddFunction($"buk_thread_{nativeThreadThunkIndex}", callbackType)

                            let parentBlock = builder.InsertBlock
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
                                            uint32 (index + 1),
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

                            let mutable outcome = sumCase outcomeType "Completed" [ completedValue ]

                            match failureValue with
                            | Some(condition, failed) ->
                                outcome <-
                                    builder.BuildSelect(
                                        condition,
                                        sumCase outcomeType "Failed" [ failed ],
                                        outcome,
                                        "thread_terminal_failure"
                                    )
                            | None -> ()

                            match panicked with
                            | Some condition ->
                                outcome <-
                                    builder.BuildSelect(
                                        condition,
                                        sumCase outcomeType "Panicked" [ zero32 ],
                                        outcome,
                                        "thread_terminal_panic"
                                    )
                            | None -> ()

                            builder.BuildStore(
                                outcome,
                                builder.BuildStructGEP2(
                                    environmentType,
                                    callback.GetParam(0u),
                                    0u,
                                    "thread_outcome_address"
                                )
                            )
                            |> ignore

                            if windowsTarget then
                                builder.BuildRet(zero32) |> ignore
                            else
                                builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore

                            builder.PositionAtEnd parentBlock

                            let nativeThreadStartType =
                                LLVMTypeRef.CreateFunction(context.Int64Type, [| pointerType; pointerType |], false)

                            let nativeThreadStart =
                                let existing = llvmModule.GetNamedFunction("BukThreadStartRaw")

                                if existing.Handle = IntPtr.Zero then
                                    llvmModule.AddFunction("BukThreadStartRaw", nativeThreadStartType)
                                else
                                    existing

                            let native =
                                builder.BuildCall2(
                                    nativeThreadStartType,
                                    nativeThreadStart,
                                    [| callback; environment |],
                                    "thread_start"
                                )

                            let started = context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_started")

                            let startFailed =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_start_failed")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, native, zero64, "thread_did_start"),
                                started,
                                startFailed
                            )
                            |> ignore

                            builder.PositionAtEnd startFailed
                            freeHeap heap environment

                            let nativeThreadStartErrorType =
                                LLVMTypeRef.CreateFunction(context.Int32Type, [||], false)

                            let nativeThreadStartError =
                                let existing = llvmModule.GetNamedFunction("BukThreadStartErrorRaw")

                                if existing.Handle = IntPtr.Zero then
                                    llvmModule.AddFunction("BukThreadStartErrorRaw", nativeThreadStartErrorType)
                                else
                                    existing

                            builder.BuildStore(
                                notStarted (
                                    builder.BuildCall2(
                                        nativeThreadStartErrorType,
                                        nativeThreadStartError,
                                        [||],
                                        "thread_start_error"
                                    )
                                ),
                                resultAddress
                            )
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd started

                            let storage =
                                storageDefinition.Fields
                                |> List.fold
                                    (fun aggregate field ->
                                        let fieldValue =
                                            match field.Name with
                                            | "Native" -> native
                                            | "State" -> environment
                                            | _ -> invalidOp "verified ThreadStorage has an unknown field"

                                        builder.BuildInsertValue(
                                            aggregate,
                                            fieldValue,
                                            fieldIndexes[field.FieldId],
                                            "thread_storage"
                                        ))
                                    (llvmType storageType).Undef

                            let handle =
                                builder.BuildInsertValue(
                                    (llvmType handleType).Undef,
                                    storage,
                                    fieldIndexes[handleDefinition.Fields.Head.FieldId],
                                    "thread_handle"
                                )

                            builder.BuildStore(sumCase value.Type "Started" [ handle ], resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd continuation
                            builder.BuildLoad2(llvmType value.Type, resultAddress, "thread_spawn")
                        | MirUnary(MirThreadSpawn, _) -> invalidOp "verified Thread.Spawn lacks closed work"
                        | MirUnary(MirThreadJoin, operand) ->
                            let handleDefinition = mirTypes[operand.Type]

                            let storageType =
                                match handleDefinition.Kind with
                                | MirOpaque storage -> storage
                                | _ -> invalidOp "verified ThreadHandle.Join receiver is not opaque"

                            let storageDefinition = mirTypes[storageType]

                            let nativeField =
                                storageDefinition.Fields |> List.find (fun field -> field.Name = "Native")

                            let stateField =
                                storageDefinition.Fields |> List.find (fun field -> field.Name = "State")

                            let handle = emitValue locals operand

                            let storage =
                                builder.BuildExtractValue(
                                    handle,
                                    fieldIndexes[handleDefinition.Fields.Head.FieldId],
                                    "thread_storage"
                                )

                            let native =
                                builder.BuildExtractValue(storage, fieldIndexes[nativeField.FieldId], "thread_native")

                            let state =
                                builder.BuildExtractValue(storage, fieldIndexes[stateField.FieldId], "thread_state")

                            let alreadyJoined =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_already_joined")

                            let joinNative =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_join_native")

                            let joined = context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_joined")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, native, zero64, "thread_needs_join"),
                                alreadyJoined,
                                joinNative
                            )
                            |> ignore

                            builder.PositionAtEnd joinNative

                            let nativeThreadJoinType =
                                LLVMTypeRef.CreateFunction(context.Int32Type, [| context.Int64Type |], false)

                            let nativeThreadJoin =
                                let existing = llvmModule.GetNamedFunction("BukThreadJoinRaw")

                                if existing.Handle = IntPtr.Zero then
                                    llvmModule.AddFunction("BukThreadJoinRaw", nativeThreadJoinType)
                                else
                                    existing

                            builder.BuildCall2(nativeThreadJoinType, nativeThreadJoin, [| native |], "thread_join")
                            |> ignore

                            builder.BuildBr joined |> ignore
                            builder.PositionAtEnd alreadyJoined
                            builder.BuildBr joined |> ignore
                            builder.PositionAtEnd joined

                            let outcome = builder.BuildLoad2(llvmType value.Type, state, "thread_outcome")

                            let heap =
                                if windowsTarget then
                                    builder.BuildCall2(
                                        getProcessHeapType,
                                        getProcessHeap,
                                        Array.empty,
                                        "thread_state_heap"
                                    )
                                else
                                    LLVMValueRef.CreateConstIntToPtr(
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                        pointerType
                                    )

                            freeHeap heap state
                            outcome
                        | MirBinary(text, MirStringGetByteChecked, index) ->
                            let text = emitValue locals text
                            let index = emitValue locals index
                            let address = builder.BuildExtractValue(text, 0u, "text_address")
                            let count = builder.BuildExtractValue(text, 1u, "text_count")
                            let some = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "Some")
                            let none = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "None")

                            let tagged case =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[case.CaseId]),
                                        false
                                    ),
                                    tagIndexes[value.Type],
                                    "text_option_tag"
                                )

                            let byte =
                                builder.BuildLoad2(
                                    context.Int8Type,
                                    builder.BuildGEP2(context.Int8Type, address, [| index |], "text_byte_address"),
                                    "text_byte"
                                )

                            let present =
                                builder.BuildInsertValue(
                                    tagged some,
                                    byte,
                                    fieldIndexes[some.Fields.Head.FieldId],
                                    "text_some"
                                )

                            builder.BuildSelect(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "text_in_bounds"),
                                present,
                                tagged none,
                                "text_checked"
                            )
                        | MirBinary(span, MirSpanPrefix, requested) ->
                            let span = emitValue locals span
                            let requested = emitValue locals requested
                            let count = builder.BuildExtractValue(span, 1u, "span_prefix_source_count")

                            let inBounds =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "span_prefix_in_bounds")

                            let outOfBounds =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "span_prefix_out_of_bounds")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULE, requested, count, "span_prefix_valid"),
                                inBounds,
                                outOfBounds
                            )
                            |> ignore

                            builder.PositionAtEnd outOfBounds

                            let functionId =
                                emittingFunction |> Option.defaultWith (fun () -> invalidOp "missing function")

                            let exit = exits[functionId]

                            builder.BuildRet(
                                builder.BuildInsertValue(
                                    exitTypes[functionId].Undef,
                                    tagValue exit (exit.PanicTag |> Option.get),
                                    0u,
                                    "span_prefix_panic_tag"
                                )
                            )
                            |> ignore

                            builder.PositionAtEnd inBounds

                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    builder.BuildExtractValue(span, 0u, "span_prefix_address"),
                                    0u,
                                    "span_prefix_address"
                                ),
                                requested,
                                1u,
                                "span_prefix_count"
                            )
                        | MirBinary(array, MirFixedArrayIntoIter, discharge) ->
                            let representation =
                                match mirTypes[value.Type].Kind with
                                | MirOpaque representation -> representation
                                | _ -> invalidOp "verified fixed-array IntoIter lacks iterator representation"

                            let capacity =
                                match mirTypes[representation].Kind with
                                | MirSmallList(_, storage, capacity) when storage = array.Type -> capacity
                                | _ -> invalidOp "verified fixed-array IntoIter lacks SmallList representation"

                            let owner =
                                builder.BuildInsertValue(
                                    builder.BuildInsertValue(
                                        builder.BuildInsertValue(
                                            (llvmType representation).Undef,
                                            emitValue locals array,
                                            0u,
                                            "array_into_iter_storage"
                                        ),
                                        LLVMValueRef.CreateConstInt(context.Int64Type, capacity, false),
                                        1u,
                                        "array_into_iter_count"
                                    ),
                                    emitValue locals discharge,
                                    2u,
                                    "array_into_iter_discharge"
                                )

                            builder.BuildInsertValue((llvmType value.Type).Undef, owner, 0u, "array_into_iter")
                        | MirBinary(array, MirFixedArrayIndex, index) ->
                            let payload, length =
                                match layoutsByType[array.Type].Representation with
                                | PlannedFixedArray(payload, length) -> payload, length
                                | _ -> invalidOp "verified fixed-array index lacks fixed-array layout"

                            let index = emitValue locals index

                            let inBounds =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "array_index_in_bounds")

                            let outOfBounds =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "array_index_out_of_bounds")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntULT,
                                    index,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, length, false),
                                    "array_index_valid"
                                ),
                                inBounds,
                                outOfBounds
                            )
                            |> ignore

                            builder.PositionAtEnd outOfBounds

                            let functionId =
                                emittingFunction |> Option.defaultWith (fun () -> invalidOp "missing function")

                            let exit = exits[functionId]
                            let exitType = exitTypes[functionId]

                            let tagged =
                                builder.BuildInsertValue(
                                    exitType.Undef,
                                    tagValue exit (exit.PanicTag |> Option.get),
                                    0u,
                                    "array_index_panic_tag"
                                )

                            builder.BuildRet tagged |> ignore
                            builder.PositionAtEnd inBounds

                            let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                            let storage =
                                builder.BuildStructGEP2(
                                    llvmType array.Type,
                                    addressOf locals array,
                                    0u,
                                    "array_storage"
                                )

                            let address =
                                builder.BuildGEP2(innerType, storage, [| zero64; index |], "array_element_address")

                            match mirTypes.TryGetValue value.Type with
                            | true, { Kind = MirView viewed } when viewed = payload -> address
                            | _ -> builder.BuildLoad2(llvmType payload, address, "array_element")
                        | MirBinary(scope,
                                    MirThreadScopeSpawn,
                                    ({ Kind = MirClosedThunk(target, captures, _, _) } as work)) ->
                            let sumCase typeId name payload =
                                let case = mirTypes[typeId].Cases |> List.find (fun case -> case.Name = name)

                                let tagged =
                                    builder.BuildInsertValue(
                                        (llvmType typeId).Undef,
                                        LLVMValueRef.CreateConstInt(
                                            context.Int32Type,
                                            uint64 (uint32 caseTags[case.CaseId]),
                                            false
                                        ),
                                        tagIndexes[typeId],
                                        $"thread_scope_{name}_tag"
                                    )

                                List.zip case.Fields payload
                                |> List.fold
                                    (fun aggregate (field, item) ->
                                        builder.BuildInsertValue(
                                            aggregate,
                                            item,
                                            fieldIndexes[field.FieldId],
                                            $"thread_scope_{name}_payload"
                                        ))
                                    tagged

                            let scopeDefinition = mirTypes[scope.Type]
                            let scopeAddress = addressOf locals scope

                            let scopeValue =
                                builder.BuildLoad2(llvmType scope.Type, scopeAddress, "thread_scope")

                            let field name =
                                scopeDefinition.Fields |> List.find (fun field -> field.Name = name)

                            let capacityField, acceptedField = field "Capacity", field "Accepted"

                            let capacity =
                                builder.BuildExtractValue(
                                    scopeValue,
                                    fieldIndexes[capacityField.FieldId],
                                    "thread_scope_capacity"
                                )

                            let accepted =
                                builder.BuildExtractValue(
                                    scopeValue,
                                    fieldIndexes[acceptedField.FieldId],
                                    "thread_scope_accepted"
                                )

                            let acceptedBlock =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_scope_accepted")

                            let capacityBlock =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_scope_capacity_full")

                            let continuation =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_scope_continue")

                            let resultAddress = builder.BuildAlloca(llvmType value.Type, "thread_scope_result")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntULT,
                                    accepted,
                                    capacity,
                                    "thread_scope_has_capacity"
                                ),
                                acceptedBlock,
                                capacityBlock
                            )
                            |> ignore

                            builder.PositionAtEnd capacityBlock

                            builder.BuildStore(sumCase value.Type "Capacity" [ emitValue locals work ], resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd acceptedBlock

                            builder.BuildStore(
                                builder.BuildInsertValue(
                                    scopeValue,
                                    builder.BuildAdd(
                                        accepted,
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                        "thread_scope_next"
                                    ),
                                    fieldIndexes[acceptedField.FieldId],
                                    "thread_scope_updated"
                                ),
                                scopeAddress
                            )
                            |> ignore

                            let startedCase =
                                mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "Started")

                            let handleType = startedCase.Fields.Head.Type
                            let handleDefinition = mirTypes[handleType]

                            let storageType =
                                match handleDefinition.Kind with
                                | MirOpaque representation -> representation
                                | _ -> invalidOp "verified scoped ThreadHandle is not opaque"

                            let storageDefinition = mirTypes[storageType]

                            let handleArguments =
                                mir.TypeApplications
                                |> List.find (fun application -> application.TypeId = handleType)
                                |> _.Arguments

                            let outcomeType =
                                mir.TypeApplications
                                |> List.find (fun application ->
                                    application.Arguments = handleArguments
                                    && mirTypes[application.TypeId].Name = "ThreadOutcome")
                                |> _.TypeId

                            let captureArgument (_, capture: MirValue) =
                                match capture.Kind with
                                | MirPass(_, Change, _, _, passed) -> addressOf locals passed
                                | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                | _ -> invalidOp "verified Thread.Scope capture has no passing mode"

                            let arguments = captures |> List.map captureArgument
                            let targetValue, targetType = functions[target]

                            let environmentType =
                                context.GetStructType(
                                    [| yield llvmType outcomeType; yield! arguments |> List.map _.TypeOf |],
                                    false
                                )

                            let heap =
                                if windowsTarget then
                                    builder.BuildCall2(
                                        getProcessHeapType,
                                        getProcessHeap,
                                        Array.empty,
                                        "thread_scope_heap"
                                    )
                                else
                                    LLVMValueRef.CreateConstIntToPtr(
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                        pointerType
                                    )

                            let environment =
                                allocateHeap heap environmentType.SizeOf "thread_scope_environment"

                            let allocationReady =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_scope_allocated")

                            let allocationFailed =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_scope_allocation_failed")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    environment,
                                    LLVMValueRef.CreateConstNull(pointerType),
                                    "thread_scope_environment_allocated"
                                ),
                                allocationReady,
                                allocationFailed
                            )
                            |> ignore

                            builder.PositionAtEnd allocationFailed
                            builder.BuildStore(scopeValue, scopeAddress) |> ignore

                            builder.BuildStore(sumCase value.Type "Capacity" [ emitValue locals work ], resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd allocationReady

                            arguments
                            |> List.iteri (fun index argument ->
                                builder.BuildStore(
                                    argument,
                                    builder.BuildStructGEP2(
                                        environmentType,
                                        environment,
                                        uint32 (index + 1),
                                        "thread_scope_capture"
                                    )
                                )
                                |> ignore)

                            nativeThreadThunkIndex <- nativeThreadThunkIndex + 1

                            let callbackType =
                                LLVMTypeRef.CreateFunction(
                                    (if windowsTarget then context.Int32Type else pointerType),
                                    [| pointerType |],
                                    false
                                )

                            let callback =
                                llvmModule.AddFunction($"buk_thread_scope_{nativeThreadThunkIndex}", callbackType)

                            let parentBlock = builder.InsertBlock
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
                                            uint32 (index + 1),
                                            "thread_scope_capture_address"
                                        ),
                                        "thread_scope_capture_value"
                                    ))
                                |> List.toArray

                            let called =
                                builder.BuildCall2(targetType, targetValue, callbackArguments, "thread_scope_work")

                            let targetExit = exits[target]

                            let completedValue, failureValue, panicked =
                                if targetExit.FailureTag.IsNone && not targetExit.MayPanic then
                                    called, None, None
                                else
                                    let tag = builder.BuildExtractValue(called, 0u, "thread_scope_work_tag")
                                    let completed = builder.BuildExtractValue(called, 1u, "thread_scope_work_result")

                                    let failure =
                                        targetExit.FailureTag
                                        |> Option.map (fun failureTag ->
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                tag,
                                                tagValue targetExit failureTag,
                                                "thread_scope_work_failed"
                                            ),
                                            builder.BuildExtractValue(called, 2u, "thread_scope_work_failure"))

                                    let panic =
                                        targetExit.PanicTag
                                        |> Option.map (fun panicTag ->
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                tag,
                                                tagValue targetExit panicTag,
                                                "thread_scope_work_panicked"
                                            ))

                                    completed, failure, panic

                            let mutable outcome = sumCase outcomeType "Completed" [ completedValue ]

                            match failureValue with
                            | Some(condition, failed) ->
                                outcome <-
                                    builder.BuildSelect(
                                        condition,
                                        sumCase outcomeType "Failed" [ failed ],
                                        outcome,
                                        "thread_scope_terminal_failure"
                                    )
                            | None -> ()

                            match panicked with
                            | Some condition ->
                                outcome <-
                                    builder.BuildSelect(
                                        condition,
                                        sumCase outcomeType "Panicked" [ zero32 ],
                                        outcome,
                                        "thread_scope_terminal_panic"
                                    )
                            | None -> ()

                            builder.BuildStore(
                                outcome,
                                builder.BuildStructGEP2(
                                    environmentType,
                                    callback.GetParam(0u),
                                    0u,
                                    "thread_scope_outcome"
                                )
                            )
                            |> ignore

                            if windowsTarget then
                                builder.BuildRet(zero32) |> ignore
                            else
                                builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore

                            builder.PositionAtEnd parentBlock

                            let nativeThreadStartType =
                                LLVMTypeRef.CreateFunction(context.Int64Type, [| pointerType; pointerType |], false)

                            let nativeThreadStart =
                                let existing = llvmModule.GetNamedFunction("BukThreadStartRaw")

                                if existing.Handle = IntPtr.Zero then
                                    llvmModule.AddFunction("BukThreadStartRaw", nativeThreadStartType)
                                else
                                    existing

                            let native =
                                builder.BuildCall2(
                                    nativeThreadStartType,
                                    nativeThreadStart,
                                    [| callback; environment |],
                                    "thread_scope_start"
                                )

                            let started =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_scope_started")

                            let startFailed =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_scope_start_failed")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, native, zero64, "thread_scope_did_start"),
                                started,
                                startFailed
                            )
                            |> ignore

                            builder.PositionAtEnd startFailed
                            freeHeap heap environment
                            builder.BuildStore(scopeValue, scopeAddress) |> ignore

                            builder.BuildStore(sumCase value.Type "Capacity" [ emitValue locals work ], resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd started

                            let storage =
                                storageDefinition.Fields
                                |> List.fold
                                    (fun aggregate field ->
                                        let fieldValue =
                                            match field.Name with
                                            | "Native" -> native
                                            | "State" -> environment
                                            | _ -> invalidOp "verified ThreadStorage has an unknown field"

                                        builder.BuildInsertValue(
                                            aggregate,
                                            fieldValue,
                                            fieldIndexes[field.FieldId],
                                            "thread_scope_storage"
                                        ))
                                    (llvmType storageType).Undef

                            let handle =
                                builder.BuildInsertValue(
                                    (llvmType handleType).Undef,
                                    storage,
                                    fieldIndexes[handleDefinition.Fields.Head.FieldId],
                                    "thread_scope_handle"
                                )

                            builder.BuildStore(sumCase value.Type "Started" [ handle ], resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd continuation
                            builder.BuildLoad2(llvmType value.Type, resultAddress, "thread_scope_spawn")
                        | MirBinary(scope,
                                    MirScopeSpawn,
                                    ({ Kind = MirClosedThunk(target, captures, resultType, _) } as work)) ->
                            let sumCase typeId name payload =
                                let case = mirTypes[typeId].Cases |> List.find (fun case -> case.Name = name)

                                let tagged =
                                    builder.BuildInsertValue(
                                        (llvmType typeId).Undef,
                                        LLVMValueRef.CreateConstInt(
                                            context.Int32Type,
                                            uint64 (uint32 caseTags[case.CaseId]),
                                            false
                                        ),
                                        tagIndexes[typeId],
                                        $"scope_{name}_tag"
                                    )

                                List.zip case.Fields payload
                                |> List.fold
                                    (fun aggregate (field, item) ->
                                        builder.BuildInsertValue(
                                            aggregate,
                                            item,
                                            fieldIndexes[field.FieldId],
                                            $"scope_{name}_payload"
                                        ))
                                    tagged

                            let scopeDefinition = mirTypes[scope.Type]
                            let scopeAddress = addressOf locals scope

                            let scopeValue =
                                builder.BuildLoad2(llvmType scope.Type, scopeAddress, "scope_owner")

                            let field name =
                                scopeDefinition.Fields |> List.find (fun field -> field.Name = name)

                            let capacityField, acceptedField = field "Capacity", field "Accepted"

                            let capacity =
                                builder.BuildExtractValue(
                                    scopeValue,
                                    fieldIndexes[capacityField.FieldId],
                                    "scope_capacity"
                                )

                            let accepted =
                                builder.BuildExtractValue(
                                    scopeValue,
                                    fieldIndexes[acceptedField.FieldId],
                                    "scope_accepted"
                                )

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

                            builder.BuildStore(sumCase value.Type "Capacity" [ emitValue locals work ], resultAddress)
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
                                    fieldIndexes[acceptedField.FieldId],
                                    "scope_accepted_owner"
                                ),
                                scopeAddress
                            )
                            |> ignore

                            let targetValue, targetType = functions[target]

                            let captureArgument (_, capture: MirValue) =
                                match capture.Kind with
                                | MirPass(_, Change, _, _, passed) -> addressOf locals passed
                                | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                | _ -> emitValue locals capture

                            let arguments = captures |> List.map captureArgument

                            let resultType =
                                if exitTypes.ContainsKey target then
                                    exitTypes[target]
                                else
                                    llvmType resultType

                            let environmentType =
                                context.GetStructType(
                                    [| yield! arguments |> List.map _.TypeOf; yield resultType |],
                                    false
                                )

                            let environment = builder.BuildAlloca(environmentType, "scope_thread_environment")

                            arguments
                            |> List.iteri (fun index argument ->
                                builder.BuildStore(
                                    argument,
                                    builder.BuildStructGEP2(
                                        environmentType,
                                        environment,
                                        uint32 index,
                                        "scope_thread_capture"
                                    )
                                )
                                |> ignore)

                            nativeThreadThunkIndex <- nativeThreadThunkIndex + 1

                            let callbackType =
                                LLVMTypeRef.CreateFunction(
                                    (if windowsTarget then context.Int32Type else pointerType),
                                    [| pointerType |],
                                    false
                                )

                            let callback =
                                llvmModule.AddFunction($"buk_scope_thread_{nativeThreadThunkIndex}", callbackType)

                            let parentBlock = builder.InsertBlock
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
                                            uint32 index,
                                            "scope_thread_capture_address"
                                        ),
                                        "scope_thread_capture_value"
                                    ))
                                |> List.toArray

                            let callbackResult =
                                builder.BuildCall2(targetType, targetValue, callbackArguments, "scope_thread_work")

                            builder.BuildStore(
                                callbackResult,
                                builder.BuildStructGEP2(
                                    environmentType,
                                    callback.GetParam(0u),
                                    uint32 arguments.Length,
                                    "scope_thread_result_address"
                                )
                            )
                            |> ignore

                            if windowsTarget then
                                builder.BuildRet(zero32) |> ignore
                            else
                                builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore

                            builder.PositionAtEnd parentBlock

                            let nativeThreadStartType =
                                LLVMTypeRef.CreateFunction(context.Int64Type, [| pointerType; pointerType |], false)

                            let nativeThreadStart =
                                let existing = llvmModule.GetNamedFunction("BukThreadStartRaw")

                                if existing.Handle = IntPtr.Zero then
                                    llvmModule.AddFunction("BukThreadStartRaw", nativeThreadStartType)
                                else
                                    existing

                            let nativeThreadJoinType =
                                LLVMTypeRef.CreateFunction(context.Int32Type, [| context.Int64Type |], false)

                            let nativeThreadJoin =
                                let existing = llvmModule.GetNamedFunction("BukThreadJoinRaw")

                                if existing.Handle = IntPtr.Zero then
                                    llvmModule.AddFunction("BukThreadJoinRaw", nativeThreadJoinType)
                                else
                                    existing

                            let handle =
                                builder.BuildCall2(
                                    nativeThreadStartType,
                                    nativeThreadStart,
                                    [| callback; environment |],
                                    "scope_thread_start"
                                )

                            let nativeStartedBlock =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "scope_thread_started")

                            let nativeFailedBlock =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "scope_thread_not_started")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, handle, zero64, "scope_thread_did_start"),
                                nativeStartedBlock,
                                nativeFailedBlock
                            )
                            |> ignore

                            builder.PositionAtEnd nativeFailedBlock
                            builder.BuildStore(scopeValue, scopeAddress) |> ignore

                            builder.BuildStore(sumCase value.Type "Capacity" [ emitValue locals work ], resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd nativeStartedBlock

                            builder.BuildCall2(
                                nativeThreadJoinType,
                                nativeThreadJoin,
                                [| handle |],
                                "scope_thread_join"
                            )
                            |> ignore

                            let called =
                                builder.BuildLoad2(
                                    resultType,
                                    builder.BuildStructGEP2(
                                        environmentType,
                                        environment,
                                        uint32 arguments.Length,
                                        "scope_thread_joined_result"
                                    ),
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

                            let startedCase =
                                mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "Started")

                            let childType = startedCase.Fields.Head.Type
                            let childDefinition = mirTypes[childType]

                            let outcomeType, threadStorage =
                                match childDefinition.Kind with
                                | MirOpaque representation ->
                                    let represented = mirTypes[representation]

                                    if represented.Name = "ThreadStorage" then
                                        let arguments =
                                            mir.TypeApplications
                                            |> List.find (fun application -> application.TypeId = childType)
                                            |> _.Arguments

                                        let outcomeType =
                                            mir.TypeApplications
                                            |> List.find (fun application ->
                                                application.Arguments = arguments
                                                && mirTypes[application.TypeId].Name = "ThreadOutcome")
                                            |> _.TypeId

                                        outcomeType, Some represented
                                    else
                                        representation, None
                                | _ -> invalidOp "verified Scope.Spawn child is not opaque"

                            let mutable outcome = sumCase outcomeType "Completed" [ completedValue ]

                            match failureValue with
                            | Some(condition, failed) ->
                                outcome <-
                                    builder.BuildSelect(
                                        condition,
                                        sumCase outcomeType "Failed" [ failed ],
                                        outcome,
                                        "scope_terminal_failure"
                                    )
                            | None -> ()

                            match panicked with
                            | Some condition ->
                                outcome <-
                                    builder.BuildSelect(
                                        condition,
                                        sumCase outcomeType "Panicked" [ zero32 ],
                                        outcome,
                                        "scope_terminal_panic"
                                    )
                            | None -> ()

                            let representation =
                                match threadStorage with
                                | None -> outcome
                                | Some storage ->
                                    let heap =
                                        if windowsTarget then
                                            builder.BuildCall2(
                                                getProcessHeapType,
                                                getProcessHeap,
                                                Array.empty,
                                                "scope_thread_state_heap"
                                            )
                                        else
                                            LLVMValueRef.CreateConstIntToPtr(
                                                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                                pointerType
                                            )

                                    let state =
                                        allocateHeap
                                            heap
                                            (LLVMValueRef.CreateConstInt(context.Int64Type, sizeOf outcomeType, false))
                                            "scope_thread_state"

                                    let allocated =
                                        context.AppendBasicBlock(builder.InsertBlock.Parent, "scope_thread_state_ready")

                                    let allocationFailed =
                                        context.AppendBasicBlock(
                                            builder.InsertBlock.Parent,
                                            "scope_thread_state_failed"
                                        )

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntNE,
                                            state,
                                            LLVMValueRef.CreateConstNull(pointerType),
                                            "scope_thread_state_allocated"
                                        ),
                                        allocated,
                                        allocationFailed
                                    )
                                    |> ignore

                                    builder.PositionAtEnd allocationFailed
                                    builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                                    builder.BuildUnreachable() |> ignore
                                    builder.PositionAtEnd allocated
                                    builder.BuildStore(outcome, state) |> ignore

                                    storage.Fields
                                    |> List.fold
                                        (fun aggregate field ->
                                            let fieldValue =
                                                match field.Name with
                                                | "Native" -> zero64
                                                | "State" -> state
                                                | _ -> invalidOp "verified ThreadStorage has an unknown field"

                                            builder.BuildInsertValue(
                                                aggregate,
                                                fieldValue,
                                                fieldIndexes[field.FieldId],
                                                "scope_thread_storage"
                                            ))
                                        (llvmType storage.TypeId).Undef

                            let child =
                                builder.BuildInsertValue(
                                    (llvmType childType).Undef,
                                    representation,
                                    fieldIndexes[childDefinition.Fields.Head.FieldId],
                                    "scope_child"
                                )

                            builder.BuildStore(sumCase value.Type "Started" [ child ], resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd continuation
                            builder.BuildLoad2(llvmType value.Type, resultAddress, "scope_spawn")
                        | MirBinary(config, MirRuntimeRun, { Kind = MirCall(target, captures) }) ->
                            emitValue locals config |> ignore

                            let body, bodyType = functions[target]

                            let captureArgument (capture: MirValue) =
                                match capture.Kind with
                                | MirPass(_, Change, _, _, passed) -> addressOf locals passed
                                | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                | _ -> invalidOp "verified RuntimeHost.Run capture has no passing mode"

                            let outcome =
                                let runtimeType =
                                    mirFunctions[target].Parameters
                                    |> List.last
                                    |> fun parameter -> parameter.Type

                                let runtime =
                                    builder.BuildInsertValue(
                                        (llvmType runtimeType).Undef,
                                        emitValue locals config,
                                        0u,
                                        "runtime_domain"
                                    )

                                builder.BuildCall2(
                                    bodyType,
                                    body,
                                    [| yield! captures |> List.map captureArgument; yield runtime |],
                                    "runtime_body"
                                )

                            let exit = exits[target]

                            if exit.MayPanic then
                                let tag = builder.BuildExtractValue(outcome, 0u, "runtime_body_tag")

                                let succeeded =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntEQ,
                                        tag,
                                        tagValue exit exit.SuccessTag,
                                        "runtime_body_succeeded"
                                    )

                                builder.BuildSelect(
                                    succeeded,
                                    builder.BuildExtractValue(outcome, 1u, "runtime_body_result"),
                                    zero32,
                                    "runtime_body_contained"
                                )
                            else
                                outcome
                        | MirBinary(operand, MirSmallListDrain, { Kind = MirCall(target, captures) }) ->
                            let payload, storageType, capacity =
                                match mirTypes[operand.Type].Kind with
                                | MirSmallList(payload, storage, capacity) -> payload, storage, capacity
                                | _ -> invalidOp "verified SmallList.Drain lacks SmallList type"

                            let ownerAddress = addressOf locals operand

                            let owner =
                                builder.BuildLoad2(llvmType operand.Type, ownerAddress, "small_list_drain_owner")

                            let count = builder.BuildExtractValue(owner, 1u, "small_list_drain_count")
                            let functionValue = builder.InsertBlock.Parent
                            let startBlock = builder.InsertBlock
                            let loopBlock = context.AppendBasicBlock(functionValue, "small_list_drain_loop")
                            let doneBlock = context.AppendBasicBlock(functionValue, "small_list_drain_done")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, count, zero64, "small_list_drain_empty"),
                                doneBlock,
                                loopBlock
                            )
                            |> ignore

                            builder.PositionAtEnd loopBlock
                            let index = builder.BuildPhi(context.Int64Type, "small_list_drain_index")
                            index.AddIncoming([| zero64 |], [| startBlock |], 1u)

                            let storage =
                                builder.BuildStructGEP2(
                                    llvmType operand.Type,
                                    ownerAddress,
                                    0u,
                                    "small_list_drain_storage"
                                )

                            let elements =
                                builder.BuildStructGEP2(llvmType storageType, storage, 0u, "small_list_drain_elements")

                            let elementAddress =
                                builder.BuildGEP2(
                                    LLVMTypeRef.CreateArray2(llvmType payload, capacity),
                                    elements,
                                    [| zero64; index |],
                                    "small_list_drain_element_address"
                                )

                            let consumer, consumerType = functions[target]

                            let captureArgument (capture: MirValue) =
                                match capture.Kind with
                                | MirPass(_, Change, _, _, passed) -> addressOf locals passed
                                | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                | _ -> invalidOp "verified SmallList.Drain capture has no passing mode"

                            builder.BuildCall2(
                                consumerType,
                                consumer,
                                [| yield! captures |> List.map captureArgument
                                   yield
                                       builder.BuildLoad2(llvmType payload, elementAddress, "small_list_drain_element") |],
                                "small_list_drain_consume"
                            )
                            |> ignore

                            let next =
                                builder.BuildAdd(
                                    index,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    "small_list_drain_next"
                                )

                            let loopTail = builder.InsertBlock

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, next, count, "small_list_drain_more"),
                                loopBlock,
                                doneBlock
                            )
                            |> ignore

                            index.AddIncoming([| next |], [| loopTail |], 1u)
                            builder.PositionAtEnd doneBlock

                            builder.BuildStore(
                                zero64,
                                builder.BuildStructGEP2(
                                    llvmType operand.Type,
                                    ownerAddress,
                                    1u,
                                    "small_list_drain_count_address"
                                )
                            )
                            |> ignore

                            unitType.Undef
                        | MirBinary(operand, MirSmallListRemove, index) ->
                            let representation, payload, storageType, capacity =
                                match mirTypes[operand.Type].Kind with
                                | MirSmallList(payload, storage, capacity) -> operand.Type, payload, storage, capacity
                                | MirOpaque representation ->
                                    match mirTypes[representation].Kind with
                                    | MirSmallList(payload, storage, capacity) ->
                                        representation, payload, storage, capacity
                                    | _ -> invalidOp "verified SmallList iterator representation is not a SmallList"
                                | _ -> invalidOp "verified SmallList.Remove lacks SmallList type"

                            let operandAddress = addressOf locals operand

                            let ownerAddress =
                                if representation = operand.Type then
                                    operandAddress
                                else
                                    builder.BuildStructGEP2(
                                        llvmType operand.Type,
                                        operandAddress,
                                        0u,
                                        "small_list_remove_representation"
                                    )

                            let owner =
                                builder.BuildLoad2(llvmType representation, ownerAddress, "small_list_remove_owner")

                            let count = builder.BuildExtractValue(owner, 1u, "small_list_remove_count")
                            let index = emitValue locals index
                            let one64 = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)
                            let some = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "Some")
                            let none = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "None")

                            let tagged case =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[case.CaseId]),
                                        false
                                    ),
                                    tagIndexes[value.Type],
                                    "small_list_remove_tag"
                                )

                            let functionValue = builder.InsertBlock.Parent

                            let presentBlock =
                                context.AppendBasicBlock(functionValue, "small_list_remove_present")

                            let loopBlock = context.AppendBasicBlock(functionValue, "small_list_remove_shift")
                            let doneBlock = context.AppendBasicBlock(functionValue, "small_list_remove_done")
                            let emptyBlock = context.AppendBasicBlock(functionValue, "small_list_remove_empty")

                            let continuation =
                                context.AppendBasicBlock(functionValue, "small_list_remove_continuation")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "small_list_remove_valid"),
                                presentBlock,
                                emptyBlock
                            )
                            |> ignore

                            builder.PositionAtEnd presentBlock

                            let storageAddress =
                                builder.BuildStructGEP2(
                                    llvmType representation,
                                    ownerAddress,
                                    0u,
                                    "small_list_remove_storage"
                                )

                            let innerType = LLVMTypeRef.CreateArray2(llvmType payload, capacity)

                            let arrayAddress =
                                builder.BuildStructGEP2(
                                    llvmType storageType,
                                    storageAddress,
                                    0u,
                                    "small_list_remove_array"
                                )

                            let elementAddress itemIndex name =
                                builder.BuildGEP2(innerType, arrayAddress, [| zero64; itemIndex |], name)

                            let selected =
                                builder.BuildLoad2(
                                    llvmType payload,
                                    elementAddress index "small_list_remove_selected_address",
                                    "small_list_remove_selected"
                                )

                            let next = builder.BuildAdd(index, one64, "small_list_remove_next")

                            let hasShift =
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntULT,
                                    next,
                                    count,
                                    "small_list_remove_has_shift"
                                )

                            builder.BuildCondBr(hasShift, loopBlock, doneBlock) |> ignore

                            builder.PositionAtEnd loopBlock
                            let cursor = builder.BuildPhi(context.Int64Type, "small_list_remove_cursor")
                            let priorBlock = presentBlock
                            cursor.AddIncoming([| index |], [| priorBlock |], 1u)
                            let sourceIndex = builder.BuildAdd(cursor, one64, "small_list_remove_source_index")

                            let shifted =
                                builder.BuildLoad2(
                                    llvmType payload,
                                    elementAddress sourceIndex "small_list_remove_source",
                                    "small_list_remove_shifted"
                                )

                            builder.BuildStore(shifted, elementAddress cursor "small_list_remove_destination")
                            |> ignore

                            let following = builder.BuildAdd(sourceIndex, one64, "small_list_remove_following")

                            let continueShift =
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntULT,
                                    following,
                                    count,
                                    "small_list_remove_more"
                                )

                            let loopTail = builder.InsertBlock
                            builder.BuildCondBr(continueShift, loopBlock, doneBlock) |> ignore
                            cursor.AddIncoming([| sourceIndex |], [| loopTail |], 1u)

                            builder.PositionAtEnd doneBlock
                            let remaining = builder.BuildSub(count, one64, "small_list_remove_remaining")

                            let countAddress =
                                builder.BuildStructGEP2(
                                    llvmType representation,
                                    ownerAddress,
                                    1u,
                                    "small_list_remove_count_address"
                                )

                            builder.BuildStore(remaining, countAddress) |> ignore

                            let selectedResult =
                                builder.BuildInsertValue(
                                    tagged some,
                                    selected,
                                    fieldIndexes[some.Fields.Head.FieldId],
                                    "small_list_remove_some"
                                )

                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd emptyBlock
                            let emptyResult = tagged none
                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd continuation
                            let result = builder.BuildPhi(llvmType value.Type, "small_list_remove")
                            result.AddIncoming([| selectedResult; emptyResult |], [| doneBlock; emptyBlock |], 2u)
                            result
                        | MirBinary(span, operation, index) when
                            operation = MirSpanGetChecked
                            || operation = MirMutableSpanGetChecked
                            || operation = MirMutableSpanGetMutChecked
                            || operation = MirFixedArrayGetChecked
                            || operation = MirFixedArrayGetMutChecked
                            || operation = MirListGetChecked
                            ->
                            let spanType = span.Type
                            let index = emitValue locals index

                            let address, count, elementType =
                                match operation with
                                | MirFixedArrayGetChecked
                                | MirFixedArrayGetMutChecked ->
                                    let payload, length =
                                        match layoutsByType[spanType].Representation with
                                        | PlannedFixedArray(payload, length) -> payload, length
                                        | _ -> invalidOp "verified fixed-array access lacks fixed-array layout"

                                    let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                                    let storage =
                                        builder.BuildStructGEP2(
                                            llvmType spanType,
                                            addressOf locals span,
                                            0u,
                                            "array_storage"
                                        )

                                    builder.BuildGEP2(innerType, storage, [| zero64; zero64 |], "array_address"),
                                    LLVMValueRef.CreateConstInt(context.Int64Type, length, false),
                                    payload
                                | _ ->
                                    let span = emitValue locals span

                                    let elementType =
                                        match mirTypes[spanType].Kind with
                                        | MirSpan payload
                                        | MirMutableSpan payload
                                        | MirList payload
                                        | MirOwnedArray payload -> payload
                                        | _ -> invalidOp "verified span access has no element type"

                                    builder.BuildExtractValue(span, 0u, "span_address"),
                                    builder.BuildExtractValue(span, 1u, "span_count"),
                                    elementType

                            let payload =
                                match mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "Some") with
                                | some -> some

                            let none = mirTypes[value.Type].Cases |> List.find (fun case -> case.Name = "None")

                            let tagged case =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[case.CaseId]),
                                        false
                                    ),
                                    tagIndexes[value.Type],
                                    "span_option_tag"
                                )

                            let some =
                                builder.BuildInsertValue(
                                    tagged payload,
                                    builder.BuildGEP2(llvmType elementType, address, [| index |], "span_element"),
                                    fieldIndexes[payload.Fields.Head.FieldId],
                                    "span_some"
                                )

                            builder.BuildSelect(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "span_in_bounds"),
                                some,
                                tagged none,
                                "span_checked"
                            )
                        | MirBinary(list, MirListAddReserved, payload) ->
                            let owner =
                                unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = list.Type)

                            let listAddress = addressOf locals list

                            let listValue =
                                builder.BuildLoad2(llvmType list.Type, listAddress, "list_add_owner")

                            let count =
                                builder.BuildExtractValue(listValue, owner.CountIndex.Value, "list_add_count")

                            let capacity =
                                builder.BuildExtractValue(listValue, owner.CapacityIndex.Value, "list_add_capacity")

                            let payloadValue = emitValue locals payload

                            let inBounds =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_in_bounds")

                            let overflow =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_overflow")

                            let discharge =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_discharge")

                            let trap = context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_trap")

                            let continuation =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_continue")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, count, capacity, "list_add_reserved"),
                                inBounds,
                                overflow
                            )
                            |> ignore

                            builder.PositionAtEnd overflow

                            let dispatchWord =
                                builder.BuildExtractValue(
                                    listValue,
                                    owner.DischargeWordIndex.Value,
                                    "list_add_dispatch"
                                )

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, "list_add_trivial"),
                                trap,
                                discharge
                            )
                            |> ignore

                            builder.PositionAtEnd discharge

                            let dispatchType =
                                LLVMTypeRef.CreateFunction(unitType, [| llvmType payload.Type |], false)

                            let dispatch =
                                builder.BuildIntToPtr(dispatchWord, pointerType, "list_add_discharge_function")

                            builder.BuildCall2(dispatchType, dispatch, [| payloadValue |], "") |> ignore
                            builder.BuildBr trap |> ignore

                            builder.PositionAtEnd trap
                            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                            builder.BuildUnreachable() |> ignore

                            builder.PositionAtEnd inBounds

                            let address =
                                builder.BuildExtractValue(listValue, owner.BackingPointerIndex, "list_add_address")

                            builder.BuildStore(
                                payloadValue,
                                builder.BuildGEP2(llvmType payload.Type, address, [| count |], "list_add_element")
                            )
                            |> ignore

                            builder.BuildStore(
                                builder.BuildAdd(
                                    count,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    "list_add_next"
                                ),
                                builder.BuildStructGEP2(
                                    llvmType list.Type,
                                    listAddress,
                                    owner.CountIndex.Value,
                                    "list_add_count_address"
                                )
                            )
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd continuation
                            LLVMValueRef.CreateConstNamedStruct(unitType, [||])
                        | MirBinary(left, operation, right) ->
                            let leftType = left.Type

                            let unsigned =
                                left.Type = unit.Builtins.U8
                                || left.Type = unit.Builtins.U16
                                || left.Type = unit.Builtins.U32
                                || left.Type = unit.Builtins.USize

                            let left, right = emitValue locals left, emitValue locals right

                            match operation with
                            | MirAdd
                            | MirSubtract
                            | MirMultiply
                            | MirDivide
                            | MirRemainder -> invalidOp "checked arithmetic remained nested at LLVM emission"
                            | MirEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, left, right, "eq")
                            | MirNotEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, left, right, "ne")
                            | MirLess ->
                                builder.BuildICmp(
                                    (if unsigned then
                                         LLVMIntPredicate.LLVMIntULT
                                     else
                                         LLVMIntPredicate.LLVMIntSLT),
                                    left,
                                    right,
                                    "lt"
                                )
                            | MirLessEqual ->
                                builder.BuildICmp(
                                    (if unsigned then
                                         LLVMIntPredicate.LLVMIntULE
                                     else
                                         LLVMIntPredicate.LLVMIntSLE),
                                    left,
                                    right,
                                    "le"
                                )
                            | MirGreater ->
                                builder.BuildICmp(
                                    (if unsigned then
                                         LLVMIntPredicate.LLVMIntUGT
                                     else
                                         LLVMIntPredicate.LLVMIntSGT),
                                    left,
                                    right,
                                    "gt"
                                )
                            | MirGreaterEqual ->
                                builder.BuildICmp(
                                    (if unsigned then
                                         LLVMIntPredicate.LLVMIntUGE
                                     else
                                         LLVMIntPredicate.LLVMIntSGE),
                                    left,
                                    right,
                                    "ge"
                                )
                            | MirAnd -> builder.BuildAnd(left, right, "and")
                            | MirPointerWrite ->
                                builder.BuildStore(right, left) |> ignore
                                LLVMValueRef.CreateConstNamedStruct(unitType, [||])
                            | MirPointerOffset ->
                                let payload =
                                    match layoutsByType[leftType].Representation with
                                    | PlannedAddress payload -> payload
                                    | _ -> invalidOp "verified pointer offset lacks address layout"

                                builder.BuildGEP2(llvmType payload, left, [| right |], "raw_pointer_offset")
                            | MirStringGetByteChecked ->
                                invalidOp "verified StringView checked byte access missed intrinsic lowering"
                            | MirSpanGetChecked
                            | MirMutableSpanGetChecked
                            | MirMutableSpanGetMutChecked
                            | MirFixedArrayGetChecked
                            | MirFixedArrayGetMutChecked
                            | MirSpanPrefix
                            | MirFixedArrayIntoIter
                            | MirFixedArrayIndex
                            | MirListGetChecked -> invalidOp "verified span access missed intrinsic lowering"
                            | MirListAddReserved -> invalidOp "verified List.AddReserved missed intrinsic lowering"
                            | MirSmallListRemove -> invalidOp "verified SmallList.Remove missed intrinsic lowering"
                            | MirSmallListDrain -> invalidOp "verified SmallList.Drain missed intrinsic lowering"
                            | MirRuntimeRun -> invalidOp "verified RuntimeHost.Run missed intrinsic lowering"
                            | MirScopeSpawn -> invalidOp "verified Scope.Spawn missed intrinsic lowering"
                            | MirThreadScopeSpawn -> invalidOp "verified Thread.Scope.Spawn missed native lowering"
                        | MirProduct(typeId, fields) ->
                            fields
                            |> List.fold
                                (fun product (field, fieldValue) ->
                                    builder.BuildInsertValue(
                                        product,
                                        emitValue locals fieldValue,
                                        fieldIndexes[field],
                                        "field"
                                    ))
                                (llvmType typeId).Undef
                        | MirFixedArrayValue values ->
                            let payload, length =
                                match layoutsByType[value.Type].Representation with
                                | PlannedFixedArray(payload, length) -> payload, length
                                | _ -> invalidOp "verified fixed-array value lacks fixed-array layout"

                            let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                            let inner =
                                values
                                |> List.mapi (fun index item -> uint32 index, item)
                                |> List.fold
                                    (fun array (index, item) ->
                                        builder.BuildInsertValue(array, emitValue locals item, index, "array_item"))
                                    innerType.Undef

                            builder.BuildInsertValue((llvmType value.Type).Undef, inner, 0u, "array")
                        | MirFixedArrayRepeat(item, length) ->
                            let item = emitValue locals item

                            let payload, plannedLength =
                                match layoutsByType[value.Type].Representation with
                                | PlannedFixedArray(payload, plannedLength) when plannedLength = length ->
                                    payload, plannedLength
                                | _ -> invalidOp "verified fixed-array repeat lacks matching layout"

                            let innerType = LLVMTypeRef.CreateArray2(llvmType payload, plannedLength)

                            let inner =
                                if length = 0UL then
                                    innerType.Undef
                                else
                                    [ 0UL .. length - 1UL ]
                                    |> List.fold
                                        (fun array index ->
                                            builder.BuildInsertValue(array, item, uint32 index, "array_item"))
                                        innerType.Undef

                            builder.BuildInsertValue((llvmType value.Type).Undef, inner, 0u, "array")
                        | MirField(receiver, field) ->
                            match mirTypes[receiver.Type].Kind with
                            | MirView payload
                            | MirMutView payload ->
                                let address =
                                    builder.BuildStructGEP2(
                                        llvmType payload,
                                        emitValue locals receiver,
                                        fieldIndexes[field],
                                        "view_field_address"
                                    )

                                match Map.tryFind value.Type mirTypes |> Option.map _.Kind with
                                | Some(MirView _)
                                | Some(MirMutView _) -> address
                                | _ -> builder.BuildLoad2(llvmType value.Type, address, "view_field")
                            | _ ->
                                match Map.tryFind value.Type mirTypes |> Option.map _.Kind with
                                | Some(MirView _)
                                | Some(MirMutView _) -> addressOf locals value
                                | _ -> builder.BuildExtractValue(emitValue locals receiver, fieldIndexes[field], "field")
                        | MirSumCase(typeId, caseId, payload) ->
                            let tagged =
                                builder.BuildInsertValue(
                                    (llvmType typeId).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[caseId]),
                                        false
                                    ),
                                    tagIndexes[typeId],
                                    "tag"
                                )

                            List.zip cases[caseId].Fields payload
                            |> List.fold
                                (fun value (field, payloadValue) ->
                                    builder.BuildInsertValue(
                                        value,
                                        emitValue locals payloadValue,
                                        field.ElementIndex,
                                        "payload"
                                    ))
                                tagged
                        | MirCaseTest(receiver, caseId) ->
                            let tag =
                                match mirTypes[receiver.Type].Kind with
                                | MirView payload
                                | MirMutView payload ->
                                    let address =
                                        builder.BuildStructGEP2(
                                            llvmType payload,
                                            emitValue locals receiver,
                                            tagIndexes[payload],
                                            "view_tag_address"
                                        )

                                    builder.BuildLoad2(context.Int32Type, address, "view_tag")
                                | _ ->
                                    builder.BuildExtractValue(
                                        emitValue locals receiver,
                                        tagIndexes[receiver.Type],
                                        "tag"
                                    )

                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                tag,
                                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                                "case"
                            )
                        | MirCasePayload(receiver, _, field) ->
                            match mirTypes[receiver.Type].Kind with
                            | MirView payload
                            | MirMutView payload ->
                                let address =
                                    builder.BuildStructGEP2(
                                        llvmType payload,
                                        emitValue locals receiver,
                                        fieldIndexes[field],
                                        "view_payload_address"
                                    )

                                match Map.tryFind value.Type mirTypes |> Option.map _.Kind with
                                | Some(MirView _)
                                | Some(MirMutView _) -> address
                                | _ -> builder.BuildLoad2(llvmType value.Type, address, "view_payload")
                            | _ ->
                                builder.BuildExtractValue(emitValue locals receiver, fieldIndexes[field], "payload")
                        | MirInvokeSuccess predecessor ->
                            builder.BuildLoad2(llvmType value.Type, fst invokeSlots[predecessor], "invoke_success")
                        | MirInvokeFailure predecessor ->
                            builder.BuildLoad2(llvmType value.Type, snd invokeSlots[predecessor], "invoke_failure")

                    for function' in mir.Functions do
                        emittingFunction <- Some function'.FunctionId
                        invokeSlots <- Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                        let functionValue, _ = functions[function'.FunctionId]
                        let blocks = Dictionary<BlockId, LLVMBasicBlockRef>()

                        for block in function'.Blocks do
                            blocks.Add(block.Id, context.AppendBasicBlock(functionValue, $"bb{BlockId.value block.Id}"))

                        let locals = Dictionary<LocalId, LLVMValueRef>()
                        builder.PositionAtEnd blocks[function'.Blocks.Head.Id]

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

                        function'.Parameters
                        |> List.iteri (fun index parameter ->
                            let physical = functionValue.GetParam(uint32 (index + parameterOffset))

                            if parameter.Mode = Change then
                                locals.Add(parameter.LocalId, physical)
                            else
                                locals.Add(
                                    parameter.LocalId,
                                    builder.BuildAlloca(
                                        llvmType parameter.Type,
                                        $"local_{LocalId.value parameter.LocalId}"
                                    )
                                )

                                let logical =
                                    match exportedPlan with
                                    | Some plan ->
                                        let classification = plan.Parameters[index]

                                        match classification.Passing with
                                        | Buk.Semantics.CAbiIndirect _ ->
                                            builder.BuildLoad2(
                                                llvmType parameter.Type,
                                                physical,
                                                "ffi_export_argument"
                                            )
                                        | Buk.Semantics.CAbiDirect _ when
                                            foreignType parameter.Type classification <> llvmType parameter.Type
                                            ->
                                            let storage =
                                                builder.BuildAlloca(
                                                    llvmType parameter.Type,
                                                    "ffi_export_argument_bits"
                                                )

                                            builder.BuildStore(physical, storage) |> ignore
                                            builder.BuildLoad2(llvmType parameter.Type, storage, "ffi_export_argument")
                                        | _ -> physical
                                    | None -> physical

                                builder.BuildStore(logical, locals[parameter.LocalId]) |> ignore)

                        for block in function'.Blocks do
                            for instruction in block.Instructions do
                                match instruction with
                                | MirDeclareLocal(local, _, type') when not (locals.ContainsKey local) ->
                                    locals.Add(
                                        local,
                                        builder.BuildAlloca(llvmType type', $"local_{LocalId.value local}")
                                    )
                                | _ -> ()

                        for block in function'.Blocks do
                            match block.Terminator with
                            | Some(MirInvoke(target, _, _, _)) ->
                                let target = exits[target]

                                invokeSlots.Add(
                                    block.Id,
                                    (builder.BuildAlloca(
                                        llvmType target.SuccessType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                     ),
                                     builder.BuildAlloca(
                                         llvmType (target.FailureType |> Option.get),
                                         $"invoke_failure_{BlockId.value block.Id}"
                                     ))
                                )
                            | Some(MirInvokePanic(target, _, _, _)) ->
                                let target = exits[target]

                                let success =
                                    builder.BuildAlloca(
                                        llvmType target.SuccessType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | Some(MirInvokeNoPanic(target, _, _)) ->
                                let target = exits[target]

                                let success =
                                    builder.BuildAlloca(
                                        llvmType target.SuccessType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | Some(MirInvokeFailurePanic(target, _, _, _, _)) ->
                                let target = exits[target]

                                invokeSlots.Add(
                                    block.Id,
                                    (builder.BuildAlloca(
                                        llvmType target.SuccessType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                     ),
                                     builder.BuildAlloca(
                                         llvmType (target.FailureType |> Option.get),
                                         $"invoke_failure_{BlockId.value block.Id}"
                                     ))
                                )
                            | Some(MirCallableInvoke(callable, _, _, failure, _)) ->
                                let contract =
                                    match mirTypes[callable.Type].Kind with
                                    | MirCallable contract -> contract
                                    | _ -> invalidOp "verified callable invoke lacks callable type"

                                let success =
                                    builder.BuildAlloca(
                                        llvmType contract.ResultType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                    )

                                let failure =
                                    match failure, contract.FailureType with
                                    | Some _, Some failureType ->
                                        builder.BuildAlloca(
                                            llvmType failureType,
                                            $"invoke_failure_{BlockId.value block.Id}"
                                        )
                                    | None, None -> success
                                    | _ -> invalidOp "verified callable invoke has inconsistent failure edge"

                                invokeSlots.Add(block.Id, (success, failure))
                            | Some(MirInterfaceInvoke _)
                            | Some(MirInterfaceInvokePanic _)
                            | Some(MirInterfaceInvokeFailurePanic _) ->
                                invalidOp "interface panic invoke reached LLVM emission"
                            | Some(MirSystemBoxAllocate(_, boxType, _, _, _)) ->
                                invokeSlots.Add(
                                    block.Id,
                                    (builder.BuildAlloca(llvmType boxType, $"invoke_success_{BlockId.value block.Id}"),
                                     builder.BuildAlloca(
                                         llvmType unit.Builtins.AllocError,
                                         $"invoke_failure_{BlockId.value block.Id}"
                                     ))
                                )
                            | Some(MirSystemListReserve(_, _, _, _)) ->
                                invokeSlots.Add(
                                    block.Id,
                                    (builder.BuildAlloca(unitType, $"invoke_success_{BlockId.value block.Id}"),
                                     builder.BuildAlloca(
                                         llvmType unit.Builtins.AllocError,
                                         $"invoke_failure_{BlockId.value block.Id}"
                                     ))
                                )
                            | Some(MirBoxCreate _)
                            | Some(MirListReserve _) -> invalidOp "semantic storage operation reached LLVM emission"
                            | Some(MirSmallListAdd _) -> ()
                            | Some(MirSmallListSet(receiver, _, _, _, _)) ->
                                let payloadType =
                                    match mirTypes[receiver.Type].Kind with
                                    | MirSmallList(payloadType, _, _) -> payloadType
                                    | MirOwnedArray payloadType -> payloadType
                                    | _ -> invalidOp "verified collection Set receiver is not replaceable"

                                let success =
                                    builder.BuildAlloca(
                                        llvmType payloadType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | Some(MirCheckedBinary(left, _, _, _, _)) ->
                                let success =
                                    builder.BuildAlloca(llvmType left.Type, $"checked_success_{BlockId.value block.Id}")

                                invokeSlots.Add(block.Id, (success, success))
                            | Some(MirCheckedRefCount(_, _, resultType, _, _)) ->
                                let success =
                                    builder.BuildAlloca(
                                        llvmType resultType,
                                        $"refcount_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | _ -> ()

                        for block in function'.Blocks do
                            builder.PositionAtEnd blocks[block.Id]

                            for instruction in block.Instructions do
                                match instruction with
                                | MirDeclareLocal _ -> ()
                                | MirStoreLocal(local, value) ->
                                    builder.BuildStore(emitValue locals value, locals[local]) |> ignore
                                | MirStoreField(local, path, value) ->
                                    let stored = emitValue locals value

                                    match mirTypes[fst path.Head].Kind with
                                    | MirMutView payload ->
                                        let address = builder.BuildLoad2(pointerType, locals[local], "mut_view")

                                        let firstFieldAddress =
                                            builder.BuildStructGEP2(
                                                llvmType payload,
                                                address,
                                                fieldIndexes[snd path.Head],
                                                "mut_view_field_address"
                                            )

                                        let fieldAddress =
                                            path.Tail
                                            |> List.fold
                                                (fun ownerAddress (owner, field) ->
                                                    match mirTypes[owner].Kind with
                                                    | MirMutView payload ->
                                                        let address =
                                                            builder.BuildLoad2(
                                                                pointerType,
                                                                ownerAddress,
                                                                "nested_mut_view"
                                                            )

                                                        builder.BuildStructGEP2(
                                                            llvmType payload,
                                                            address,
                                                            fieldIndexes[field],
                                                            "mut_view_field_address"
                                                        )
                                                    | _ ->
                                                        builder.BuildStructGEP2(
                                                            llvmType owner,
                                                            ownerAddress,
                                                            fieldIndexes[field],
                                                            "mut_view_field_address"
                                                        ))
                                                firstFieldAddress

                                        builder.BuildStore(stored, fieldAddress) |> ignore
                                    | _ ->

                                        let rec replace aggregate remaining =
                                            match remaining with
                                            | [ _, field ] ->
                                                builder.BuildInsertValue(
                                                    aggregate,
                                                    stored,
                                                    fieldIndexes[field],
                                                    "field_store"
                                                )
                                            | (_, field) :: rest ->
                                                let nested =
                                                    builder.BuildExtractValue(
                                                        aggregate,
                                                        fieldIndexes[field],
                                                        "field_owner"
                                                    )

                                                builder.BuildInsertValue(
                                                    aggregate,
                                                    replace nested rest,
                                                    fieldIndexes[field],
                                                    "field_store"
                                                )
                                            | [] -> invalidOp "verified field store has an empty path"

                                        let owner = path.Head |> fst
                                        let aggregate = builder.BuildLoad2(llvmType owner, locals[local], "field_root")
                                        builder.BuildStore(replace aggregate path, locals[local]) |> ignore
                                | MirEvaluate value -> emitValue locals value |> ignore
                                | MirRegisterCleanup _
                                | MirRunCleanups _
                                | MirRetireLocal _ -> invalidOp "semantic ownership instruction reached LLVM emission"
                                | MirSuspendPoint _ -> ()
                                | MirStorageReclaim(local, typeId) ->
                                    reclaimValue
                                        typeId
                                        (builder.BuildLoad2(llvmType typeId, locals[local], "reclaim_owner"))

                            match block.Terminator with
                            | Some(MirReturn value) ->
                                let threadHandleCleanup =
                                    function'.IsCleanup
                                    && (function'.OwnerTypeId
                                        |> Option.bind (fun owner -> Map.tryFind owner mirTypes)
                                        |> Option.exists (fun owner -> owner.Name = "ThreadHandle"))

                                if threadHandleCleanup then
                                    let owner = function'.OwnerTypeId.Value
                                    let parameter = function'.Parameters.Head

                                    let handleDefinition = mirTypes[owner]

                                    let storageType =
                                        match handleDefinition.Kind with
                                        | MirOpaque storage -> storage
                                        | _ -> invalidOp "verified ThreadHandle cleanup receiver is not opaque"

                                    let storageDefinition = mirTypes[storageType]

                                    let handleArguments =
                                        mir.TypeApplications
                                        |> List.tryFind (fun application -> application.TypeId = owner)
                                        |> Option.defaultWith (fun () ->
                                            invalidOp "verified ThreadHandle cleanup lacks its type application")
                                        |> _.Arguments

                                    let outcomeType =
                                        mir.TypeApplications
                                        |> List.tryFind (fun application ->
                                            application.Arguments = handleArguments
                                            && mirTypes[application.TypeId].Name = "ThreadOutcome")
                                        |> Option.defaultWith (fun () ->
                                            invalidOp
                                                "verified ThreadHandle cleanup lacks its ThreadOutcome application")
                                        |> _.TypeId

                                    let handle =
                                        builder.BuildLoad2(
                                            llvmType parameter.Type,
                                            locals[parameter.LocalId],
                                            "thread_cleanup_handle"
                                        )

                                    let storage =
                                        builder.BuildExtractValue(
                                            handle,
                                            fieldIndexes[(handleDefinition.Fields
                                                          |> List.tryHead
                                                          |> Option.defaultWith (fun () ->
                                                              invalidOp
                                                                  "verified ThreadHandle cleanup lacks opaque storage field"))
                                                             .FieldId],
                                            "thread_cleanup_storage"
                                        )

                                    let nativeField =
                                        storageDefinition.Fields
                                        |> List.tryFind (fun field -> field.Name = "Native")
                                        |> Option.defaultWith (fun () ->
                                            invalidOp "verified ThreadHandle cleanup lacks native storage field")

                                    let stateField =
                                        storageDefinition.Fields
                                        |> List.tryFind (fun field -> field.Name = "State")
                                        |> Option.defaultWith (fun () ->
                                            invalidOp "verified ThreadHandle cleanup lacks state storage field")

                                    let native =
                                        builder.BuildExtractValue(
                                            storage,
                                            fieldIndexes[nativeField.FieldId],
                                            "thread_cleanup_native"
                                        )

                                    let state =
                                        builder.BuildExtractValue(
                                            storage,
                                            fieldIndexes[stateField.FieldId],
                                            "thread_cleanup_state"
                                        )

                                    let nativeThreadJoinType =
                                        LLVMTypeRef.CreateFunction(context.Int32Type, [| context.Int64Type |], false)

                                    let nativeThreadJoin =
                                        let existing = llvmModule.GetNamedFunction("BukThreadJoinRaw")

                                        if existing.Handle = IntPtr.Zero then
                                            llvmModule.AddFunction("BukThreadJoinRaw", nativeThreadJoinType)
                                        else
                                            existing

                                    builder.BuildCall2(
                                        nativeThreadJoinType,
                                        nativeThreadJoin,
                                        [| native |],
                                        "thread_cleanup_join"
                                    )
                                    |> ignore

                                    let outcome =
                                        builder.BuildLoad2(llvmType outcomeType, state, "thread_cleanup_outcome")

                                    let heap =
                                        if windowsTarget then
                                            builder.BuildCall2(
                                                getProcessHeapType,
                                                getProcessHeap,
                                                Array.empty,
                                                "thread_cleanup_heap"
                                            )
                                        else
                                            LLVMValueRef.CreateConstIntToPtr(
                                                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                                pointerType
                                            )

                                    freeHeap heap state

                                    let outcomeDefinition = mirTypes[outcomeType]

                                    let cleanupTarget typeId =
                                        Seq.append
                                            (mir.Functions
                                             |> Seq.map (fun candidate ->
                                                 candidate.FunctionId, candidate.OwnerTypeId, candidate.IsCleanup))
                                            (mir.ImportedFunctions
                                             |> Seq.map (fun candidate ->
                                                 candidate.FunctionId, candidate.OwnerTypeId, candidate.IsCleanup))
                                        |> Seq.tryFind (fun (_, candidateOwner, cleanup) ->
                                            cleanup && candidateOwner = Some typeId)

                                    let relevant =
                                        outcomeDefinition.Cases
                                        |> List.filter (fun case ->
                                            case.Fields
                                            |> List.exists (fun field ->
                                                cleanupTarget field.Type |> Option.isSome
                                                || ownsStorage Set.empty field.Type))

                                    if not relevant.IsEmpty then
                                        let disposed =
                                            context.AppendBasicBlock(functionValue, "thread_cleanup_disposed")

                                        let tag =
                                            builder.BuildExtractValue(
                                                outcome,
                                                tagIndexes[outcomeType],
                                                "thread_cleanup_tag"
                                            )

                                        for index, case in relevant |> List.indexed do
                                            let selected =
                                                context.AppendBasicBlock(functionValue, "thread_cleanup_case")

                                            let next =
                                                if index = relevant.Length - 1 then
                                                    disposed
                                                else
                                                    context.AppendBasicBlock(functionValue, "thread_cleanup_next")

                                            builder.BuildCondBr(
                                                builder.BuildICmp(
                                                    LLVMIntPredicate.LLVMIntEQ,
                                                    tag,
                                                    LLVMValueRef.CreateConstInt(
                                                        context.Int32Type,
                                                        uint64 (uint32 caseTags[case.CaseId]),
                                                        false
                                                    ),
                                                    "thread_cleanup_matches"
                                                ),
                                                selected,
                                                next
                                            )
                                            |> ignore

                                            builder.PositionAtEnd selected

                                            for field in case.Fields do
                                                let payload =
                                                    builder.BuildExtractValue(
                                                        outcome,
                                                        fieldIndexes[field.FieldId],
                                                        "thread_cleanup_payload"
                                                    )

                                                match cleanupTarget field.Type with
                                                | Some(target, _, _) ->
                                                    let cleanupFunction, cleanupType = functions[target]

                                                    builder.BuildCall2(cleanupType, cleanupFunction, [| payload |], "")
                                                    |> ignore
                                                | None when ownsStorage Set.empty field.Type ->
                                                    reclaimValue field.Type payload
                                                | None -> ()

                                            builder.BuildBr disposed |> ignore
                                            builder.PositionAtEnd next

                                        builder.PositionAtEnd disposed

                                let returned = emitValue locals value

                                match exportedPlan, function'.FailureType, exits[function'.FunctionId].MayPanic with
                                | Some plan, None, false ->
                                    match plan.Return.Passing with
                                    | Buk.Semantics.CAbiIndirect _ ->
                                        builder.BuildStore(returned, functionValue.GetParam(0u)) |> ignore
                                        builder.BuildRetVoid() |> ignore
                                    | Buk.Semantics.CAbiIgnore -> builder.BuildRetVoid() |> ignore
                                    | Buk.Semantics.CAbiDirect _ when
                                        foreignType function'.ResultType plan.Return <> llvmType function'.ResultType
                                        ->
                                        let storage =
                                            builder.BuildAlloca(llvmType function'.ResultType, "ffi_export_result")

                                        builder.BuildStore(returned, storage) |> ignore

                                        builder.BuildRet(
                                            builder.BuildLoad2(
                                                foreignType function'.ResultType plan.Return,
                                                storage,
                                                "ffi_export_result_bits"
                                            )
                                        )
                                        |> ignore
                                    | Buk.Semantics.CAbiDirect _ -> builder.BuildRet returned |> ignore
                                | None, None, false -> builder.BuildRet returned |> ignore
                                | _, _, _ ->
                                    let exit = exits[function'.FunctionId]
                                    let exitType = exitTypes[function'.FunctionId]

                                    let tagged =
                                        builder.BuildInsertValue(
                                            exitType.Undef,
                                            tagValue exit exit.SuccessTag,
                                            0u,
                                            "success_tag"
                                        )

                                    builder.BuildRet(builder.BuildInsertValue(tagged, returned, 1u, "success"))
                                    |> ignore
                            | Some(MirFail value) ->
                                let exit = exits[function'.FunctionId]
                                let exitType = exitTypes[function'.FunctionId]

                                let tagged =
                                    builder.BuildInsertValue(
                                        exitType.Undef,
                                        tagValue exit (exit.FailureTag |> Option.get),
                                        0u,
                                        "failure_tag"
                                    )

                                builder.BuildRet(
                                    builder.BuildInsertValue(tagged, emitValue locals value, 2u, "failure")
                                )
                                |> ignore
                            | Some MirPanic ->
                                let exit = exits[function'.FunctionId]
                                let exitType = exitTypes[function'.FunctionId]

                                let tagged =
                                    builder.BuildInsertValue(
                                        exitType.Undef,
                                        tagValue exit (exit.PanicTag |> Option.get),
                                        0u,
                                        "panic_tag"
                                    )

                                builder.BuildRet tagged |> ignore
                            | Some MirTrap ->
                                let threadJoin =
                                    function'.OwnerTypeId
                                    |> Option.bind (fun owner -> Map.tryFind owner mirTypes)
                                    |> Option.exists (fun owner ->
                                        owner.Name = "ThreadHandle"
                                        && function'.Parameters.Length = 1
                                        && mirTypes[function'.ResultType].Name = "ThreadOutcome")

                                if threadJoin then
                                    let parameter = function'.Parameters.Head
                                    let handleDefinition = mirTypes[parameter.Type]

                                    let storageType =
                                        match handleDefinition.Kind with
                                        | MirOpaque storage -> storage
                                        | _ -> invalidOp "verified ThreadHandle.Join receiver is not opaque"

                                    let storageDefinition = mirTypes[storageType]

                                    let nativeField =
                                        storageDefinition.Fields |> List.find (fun field -> field.Name = "Native")

                                    let stateField =
                                        storageDefinition.Fields |> List.find (fun field -> field.Name = "State")

                                    let handle =
                                        builder.BuildLoad2(
                                            llvmType parameter.Type,
                                            locals[parameter.LocalId],
                                            "thread_handle"
                                        )

                                    let storage =
                                        builder.BuildExtractValue(
                                            handle,
                                            fieldIndexes[handleDefinition.Fields.Head.FieldId],
                                            "thread_storage"
                                        )

                                    let native =
                                        builder.BuildExtractValue(
                                            storage,
                                            fieldIndexes[nativeField.FieldId],
                                            "thread_native"
                                        )

                                    let state =
                                        builder.BuildExtractValue(
                                            storage,
                                            fieldIndexes[stateField.FieldId],
                                            "thread_state"
                                        )

                                    let alreadyJoined = context.AppendBasicBlock(functionValue, "thread_already_joined")

                                    let joinNative = context.AppendBasicBlock(functionValue, "thread_join_native")
                                    let joined = context.AppendBasicBlock(functionValue, "thread_joined")

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntEQ,
                                            native,
                                            zero64,
                                            "thread_needs_join"
                                        ),
                                        alreadyJoined,
                                        joinNative
                                    )
                                    |> ignore

                                    builder.PositionAtEnd joinNative

                                    let nativeThreadJoinType =
                                        LLVMTypeRef.CreateFunction(context.Int32Type, [| context.Int64Type |], false)

                                    let nativeThreadJoin =
                                        let existing = llvmModule.GetNamedFunction("BukThreadJoinRaw")

                                        if existing.Handle = IntPtr.Zero then
                                            llvmModule.AddFunction("BukThreadJoinRaw", nativeThreadJoinType)
                                        else
                                            existing

                                    builder.BuildCall2(
                                        nativeThreadJoinType,
                                        nativeThreadJoin,
                                        [| native |],
                                        "thread_join"
                                    )
                                    |> ignore

                                    builder.BuildBr joined |> ignore
                                    builder.PositionAtEnd alreadyJoined
                                    builder.BuildBr joined |> ignore
                                    builder.PositionAtEnd joined

                                    let outcome =
                                        builder.BuildLoad2(llvmType function'.ResultType, state, "thread_outcome")

                                    let heap =
                                        if windowsTarget then
                                            builder.BuildCall2(
                                                getProcessHeapType,
                                                getProcessHeap,
                                                Array.empty,
                                                "thread_state_heap"
                                            )
                                        else
                                            LLVMValueRef.CreateConstIntToPtr(
                                                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                                pointerType
                                            )

                                    freeHeap heap state
                                    builder.BuildRet outcome |> ignore
                                else
                                    builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                                    builder.BuildUnreachable() |> ignore
                            | Some(MirInvoke(target, arguments, success, failure)) ->
                                let functionValue, functionType = functions[target]

                                let argument (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                    | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                    | _ -> invalidOp "verified invoke argument has no passing mode"

                                let outcome =
                                    builder.BuildCall2(
                                        functionType,
                                        functionValue,
                                        arguments
                                        |> List.map argument
                                        |> List.sortBy fst
                                        |> List.map snd
                                        |> List.toArray,
                                        "invoke"
                                    )

                                let targetExit = exits[target]
                                let tag = builder.BuildExtractValue(outcome, 0u, "invoke_tag")

                                let successSlot, failureSlot = invokeSlots[block.Id]

                                builder.BuildStore(
                                    builder.BuildExtractValue(outcome, 1u, "invoke_success"),
                                    successSlot
                                )
                                |> ignore

                                builder.BuildStore(
                                    builder.BuildExtractValue(outcome, 2u, "invoke_failure"),
                                    failureSlot
                                )
                                |> ignore

                                let succeeded =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntEQ,
                                        tag,
                                        tagValue targetExit targetExit.SuccessTag,
                                        "invoke_succeeded"
                                    )

                                builder.BuildCondBr(succeeded, blocks[success], blocks[failure]) |> ignore
                            | Some(MirInvokePanic(target, arguments, success, panic)) ->
                                let targetFunction, functionType = functions[target]
                                let targetExit = exits[target]

                                let argument (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                    | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                    | _ -> invalidOp "verified invoke argument has no passing mode"

                                let outcome =
                                    builder.BuildCall2(
                                        functionType,
                                        targetFunction,
                                        arguments
                                        |> List.map argument
                                        |> List.sortBy fst
                                        |> List.map snd
                                        |> List.toArray,
                                        "invoke_panic"
                                    )

                                let tag = builder.BuildExtractValue(outcome, 0u, "invoke_tag")
                                let successSlot, _ = invokeSlots[block.Id]

                                builder.BuildStore(
                                    builder.BuildExtractValue(outcome, 1u, "invoke_success"),
                                    successSlot
                                )
                                |> ignore

                                let succeeded =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntEQ,
                                        tag,
                                        tagValue targetExit targetExit.SuccessTag,
                                        "invoke_succeeded"
                                    )

                                builder.BuildCondBr(succeeded, blocks[success], blocks[panic]) |> ignore
                            | Some(MirInvokeNoPanic(target, arguments, success)) ->
                                let targetFunction, functionType = functions[target]

                                let argument (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                    | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                    | _ -> invalidOp "verified invoke argument has no passing mode"

                                let outcome =
                                    builder.BuildCall2(
                                        functionType,
                                        targetFunction,
                                        arguments
                                        |> List.map argument
                                        |> List.sortBy fst
                                        |> List.map snd
                                        |> List.toArray,
                                        "invoke_no_panic"
                                    )

                                let successSlot, _ = invokeSlots[block.Id]
                                builder.BuildStore(outcome, successSlot) |> ignore
                                builder.BuildBr(blocks[success]) |> ignore
                            | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) ->
                                let targetFunction, functionType = functions[target]
                                let targetExit = exits[target]

                                let argument (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                    | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                    | _ -> invalidOp "verified invoke argument has no passing mode"

                                let outcome =
                                    builder.BuildCall2(
                                        functionType,
                                        targetFunction,
                                        arguments
                                        |> List.map argument
                                        |> List.sortBy fst
                                        |> List.map snd
                                        |> List.toArray,
                                        "invoke_failure_panic"
                                    )

                                let tag = builder.BuildExtractValue(outcome, 0u, "invoke_tag")
                                let successSlot, failureSlot = invokeSlots[block.Id]

                                builder.BuildStore(
                                    builder.BuildExtractValue(outcome, 1u, "invoke_success"),
                                    successSlot
                                )
                                |> ignore

                                builder.BuildStore(
                                    builder.BuildExtractValue(outcome, 2u, "invoke_failure"),
                                    failureSlot
                                )
                                |> ignore

                                let dispatch =
                                    context.AppendBasicBlock(functionValue, $"panic_dispatch_{BlockId.value block.Id}")

                                let succeeded =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntEQ,
                                        tag,
                                        tagValue targetExit targetExit.SuccessTag,
                                        "invoke_succeeded"
                                    )

                                builder.BuildCondBr(succeeded, blocks[success], dispatch) |> ignore
                                builder.PositionAtEnd dispatch

                                let failed =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntEQ,
                                        tag,
                                        tagValue targetExit (targetExit.FailureTag |> Option.get),
                                        "invoke_failed"
                                    )

                                builder.BuildCondBr(failed, blocks[failure], blocks[panic]) |> ignore
                            | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) ->
                                let contract =
                                    match mirTypes[callable.Type].Kind with
                                    | MirCallable contract -> contract
                                    | _ -> invalidOp "verified callable invoke lacks callable type"

                                let callableValue = emitValue locals callable

                                let functionPointer =
                                    builder.BuildExtractValue(callableValue, 0u, "callable_function")

                                let environment =
                                    builder.BuildExtractValue(callableValue, 1u, "callable_environment")

                                let callableType =
                                    LLVMTypeRef.CreateFunction(
                                        callableExitTypes[callable.Type],
                                        [| yield pointerType
                                           yield!
                                               List.zip contract.ParameterModes contract.ParameterTypes
                                               |> List.map (fun (mode, typeId) ->
                                                   if mode = Change then pointerType else llvmType typeId) |],
                                        false
                                    )

                                let argument (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                    | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                    | _ -> invalidOp "verified callable invoke argument has no passing mode"

                                let ordered = arguments |> List.map argument |> List.sortBy fst |> List.map snd

                                let outcome =
                                    builder.BuildCall2(
                                        callableType,
                                        builder.BuildPointerCast(functionPointer, pointerType, "callable_target"),
                                        [| yield environment; yield! ordered |],
                                        "callable_invoke"
                                    )

                                let tag = builder.BuildExtractValue(outcome, 0u, "callable_invoke_tag")
                                let successSlot, failureSlot = invokeSlots[block.Id]

                                builder.BuildStore(
                                    builder.BuildExtractValue(outcome, 1u, "callable_invoke_success"),
                                    successSlot
                                )
                                |> ignore

                                match failure with
                                | Some failureBlock ->
                                    builder.BuildStore(
                                        builder.BuildExtractValue(outcome, 2u, "callable_invoke_failure"),
                                        failureSlot
                                    )
                                    |> ignore

                                    let dispatch =
                                        context.AppendBasicBlock(
                                            functionValue,
                                            $"callable_dispatch_{BlockId.value block.Id}"
                                        )

                                    let succeeded =
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntEQ,
                                            tag,
                                            LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false),
                                            "callable_succeeded"
                                        )

                                    builder.BuildCondBr(succeeded, blocks[success], dispatch) |> ignore
                                    builder.PositionAtEnd dispatch

                                    match panic with
                                    | Some panicBlock ->
                                        let failed =
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                tag,
                                                LLVMValueRef.CreateConstInt(context.Int8Type, 1UL, false),
                                                "callable_failed"
                                            )

                                        builder.BuildCondBr(failed, blocks[failureBlock], blocks[panicBlock]) |> ignore
                                    | None -> builder.BuildBr(blocks[failureBlock]) |> ignore
                                | None ->
                                    match panic with
                                    | Some panicBlock ->
                                        let succeeded =
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                tag,
                                                LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false),
                                                "callable_succeeded"
                                            )

                                        builder.BuildCondBr(succeeded, blocks[success], blocks[panicBlock]) |> ignore
                                    | None -> builder.BuildBr(blocks[success]) |> ignore
                            | Some(MirInterfaceInvoke _)
                            | Some(MirInterfaceInvokePanic _)
                            | Some(MirInterfaceInvokeFailurePanic _) ->
                                invalidOp "interface panic invoke reached LLVM emission"
                            | Some(MirBoxCreate _) -> invalidOp "semantic Box.Create reached LLVM emission"
                            | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure)) ->
                                let passed index =
                                    arguments
                                    |> List.find (fun value ->
                                        match value.Kind with
                                        | MirPass(candidate, _, _, _, _) -> candidate = index
                                        | _ -> false)

                                let first = emitValue locals (passed 0)
                                let allocator = emitValue locals (passed 1)

                                let shared =
                                    match mirTypes[boxType].Kind with
                                    | MirShared _ -> true
                                    | _ -> false

                                let owner =
                                    unit.Layout.StorageOwners
                                    |> List.tryFind (fun owner -> owner.TypeId = boxType)
                                    |> Option.defaultValue
                                        { TypeId = boxType
                                          FieldPath = []
                                          BackingPointerIndex = 0u
                                          CountIndex = None
                                          CapacityIndex = None
                                          ProviderWordIndex = 0u
                                          ContextWordIndex = 0u
                                          DischargeWordIndex = None
                                          CursorIndex = None }

                                let ownedArray =
                                    match mirTypes[boxType].Kind with
                                    | MirOwnedArray _ -> true
                                    | _ -> false

                                let allocationBytes, allocationOverflow =
                                    if shared then
                                        let plan = sharedControlPlan payloadType

                                        LLVMValueRef.CreateConstInt(context.Int64Type, uint64 plan.Size, false),
                                        LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false)
                                    else
                                        match owner.CapacityIndex with
                                        | None ->
                                            LLVMValueRef.CreateConstInt(context.Int64Type, sizeOf payloadType, false),
                                            LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false)
                                        | Some _ ->
                                            let elementBytes = sizeOf payloadType

                                            let bytes =
                                                builder.BuildMul(
                                                    first,
                                                    LLVMValueRef.CreateConstInt(context.Int64Type, elementBytes, false),
                                                    "list_allocation_bytes"
                                                )

                                            builder.BuildSelect(
                                                builder.BuildICmp(
                                                    LLVMIntPredicate.LLVMIntEQ,
                                                    bytes,
                                                    zero64,
                                                    "list_zero_capacity"
                                                ),
                                                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                                bytes,
                                                "storage_allocation_bytes"
                                            ),
                                            (if elementBytes = 0UL then
                                                 LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false)
                                             else
                                                 builder.BuildICmp(
                                                     LLVMIntPredicate.LLVMIntUGT,
                                                     first,
                                                     LLVMValueRef.CreateConstInt(
                                                         context.Int64Type,
                                                         UInt64.MaxValue / elementBytes,
                                                         false
                                                     ),
                                                     "storage_allocation_overflow"
                                                 ))

                                let provider =
                                    builder.BuildExtractValue(
                                        allocator,
                                        unit.Layout.CapturedCapabilities.Head.ProviderWordIndex,
                                        "allocate_provider"
                                    )

                                let contextWord =
                                    builder.BuildExtractValue(
                                        allocator,
                                        unit.Layout.CapturedCapabilities.Head.ContextWordIndex,
                                        "allocate_context"
                                    )

                                let allocatorContext =
                                    builder.BuildIntToPtr(
                                        contextWord,
                                        systemContextPointerType,
                                        "allocate_context_pointer"
                                    )

                                let heapAddress =
                                    builder.BuildStructGEP2(
                                        systemContextType,
                                        allocatorContext,
                                        0u,
                                        "allocate_heap_address"
                                    )

                                let heap = builder.BuildLoad2(pointerType, heapAddress, "allocate_heap")

                                let allocate = context.AppendBasicBlock(functionValue, "box_allocate")
                                let allocated = context.AppendBasicBlock(functionValue, "box_allocated")
                                let exhausted = context.AppendBasicBlock(functionValue, "box_allocation_failed")

                                builder.BuildCondBr(allocationOverflow, exhausted, allocate) |> ignore
                                builder.PositionAtEnd allocate

                                let backing = allocateHeap heap allocationBytes "storage_backing"

                                builder.BuildCondBr(
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntNE,
                                        backing,
                                        LLVMValueRef.CreateConstNull(pointerType),
                                        "box_allocation_succeeded"
                                    ),
                                    allocated,
                                    exhausted
                                )
                                |> ignore

                                builder.PositionAtEnd allocated

                                if ownedArray then
                                    let initialize =
                                        arguments
                                        |> List.tryPick (fun argument ->
                                            match argument.Kind with
                                            | MirCall(target, captures) -> Some(target, captures)
                                            | _ -> None)
                                        |> Option.defaultWith (fun () ->
                                            invalidOp "verified OwnedArray.Create lacks initializer")

                                    let target, captures = initialize
                                    let targetFunction, targetType = functions[target]
                                    let targetExit = exits[target]
                                    let initialized = context.AppendBasicBlock(functionValue, "owned_array_initialized")
                                    let loop = context.AppendBasicBlock(functionValue, "owned_array_initialize")

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntEQ,
                                            first,
                                            zero64,
                                            "owned_array_empty"
                                        ),
                                        initialized,
                                        loop
                                    )
                                    |> ignore

                                    builder.PositionAtEnd loop
                                    let index = builder.BuildPhi(context.Int64Type, "owned_array_initialize_index")
                                    index.AddIncoming([| zero64 |], [| allocated |], 1u)

                                    let captureArgument (capture: MirValue) =
                                        match capture.Kind with
                                        | MirPass(_, Change, _, _, captured) -> addressOf locals captured
                                        | MirPass(_, _, _, _, captured) -> emitValue locals captured
                                        | _ -> invalidOp "verified OwnedArray.Create capture has no passing mode"

                                    let outcome =
                                        builder.BuildCall2(
                                            targetType,
                                            targetFunction,
                                            [| yield! captures |> List.map captureArgument; yield index |],
                                            "owned_array_initialize_value"
                                        )

                                    let value =
                                        if targetExit.MayPanic then
                                            let succeeded =
                                                context.AppendBasicBlock(
                                                    functionValue,
                                                    "owned_array_initialize_succeeded"
                                                )

                                            let panicked =
                                                context.AppendBasicBlock(
                                                    functionValue,
                                                    "owned_array_initialize_panicked"
                                                )

                                            let tag =
                                                builder.BuildExtractValue(outcome, 0u, "owned_array_initialize_tag")

                                            builder.BuildCondBr(
                                                builder.BuildICmp(
                                                    LLVMIntPredicate.LLVMIntEQ,
                                                    tag,
                                                    tagValue targetExit targetExit.SuccessTag,
                                                    "owned_array_initialize_ok"
                                                ),
                                                succeeded,
                                                panicked
                                            )
                                            |> ignore

                                            builder.PositionAtEnd panicked
                                            let dispatchWord = emitValue locals (passed 2)

                                            let cleanup =
                                                context.AppendBasicBlock(functionValue, "owned_array_partial_cleanup")

                                            let release =
                                                context.AppendBasicBlock(functionValue, "owned_array_partial_release")

                                            let payloadOwnsStorage = ownsStorage Set.empty payloadType

                                            let cleanupRequired =
                                                if payloadOwnsStorage then
                                                    builder.BuildICmp(
                                                        LLVMIntPredicate.LLVMIntNE,
                                                        index,
                                                        zero64,
                                                        "owned_array_partial_nonempty"
                                                    )
                                                else
                                                    builder.BuildAnd(
                                                        builder.BuildICmp(
                                                            LLVMIntPredicate.LLVMIntNE,
                                                            index,
                                                            zero64,
                                                            "owned_array_partial_nonempty"
                                                        ),
                                                        builder.BuildICmp(
                                                            LLVMIntPredicate.LLVMIntNE,
                                                            dispatchWord,
                                                            zero64,
                                                            "owned_array_partial_nontrivial"
                                                        ),
                                                        "owned_array_partial_required"
                                                    )

                                            builder.BuildCondBr(cleanupRequired, cleanup, release) |> ignore

                                            builder.PositionAtEnd cleanup

                                            let remaining =
                                                builder.BuildPhi(context.Int64Type, "owned_array_partial_remaining")

                                            remaining.AddIncoming([| index |], [| panicked |], 1u)

                                            let next =
                                                builder.BuildSub(
                                                    remaining,
                                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                                    "owned_array_partial_next"
                                                )

                                            let element =
                                                builder.BuildLoad2(
                                                    llvmType payloadType,
                                                    builder.BuildGEP2(
                                                        llvmType payloadType,
                                                        backing,
                                                        [| next |],
                                                        "owned_array_partial_element_address"
                                                    ),
                                                    "owned_array_partial_element"
                                                )

                                            if payloadOwnsStorage then
                                                let reclaim =
                                                    context.AppendBasicBlock(
                                                        functionValue,
                                                        "owned_array_partial_reclaim"
                                                    )

                                                let discharge =
                                                    context.AppendBasicBlock(
                                                        functionValue,
                                                        "owned_array_partial_discharge"
                                                    )

                                                let cleaned =
                                                    context.AppendBasicBlock(
                                                        functionValue,
                                                        "owned_array_partial_cleaned"
                                                    )

                                                builder.BuildCondBr(
                                                    builder.BuildICmp(
                                                        LLVMIntPredicate.LLVMIntEQ,
                                                        dispatchWord,
                                                        zero64,
                                                        "owned_array_partial_storage_only"
                                                    ),
                                                    reclaim,
                                                    discharge
                                                )
                                                |> ignore

                                                builder.PositionAtEnd reclaim
                                                reclaimValue payloadType element
                                                builder.BuildBr(cleaned) |> ignore

                                                builder.PositionAtEnd discharge

                                                let dispatchType =
                                                    LLVMTypeRef.CreateFunction(
                                                        unitType,
                                                        [| llvmType payloadType |],
                                                        false
                                                    )

                                                builder.BuildCall2(
                                                    dispatchType,
                                                    builder.BuildIntToPtr(
                                                        dispatchWord,
                                                        pointerType,
                                                        "owned_array_partial_discharge_target"
                                                    ),
                                                    [| element |],
                                                    ""
                                                )
                                                |> ignore

                                                builder.BuildBr(cleaned) |> ignore
                                                builder.PositionAtEnd cleaned
                                            else
                                                let dispatchType =
                                                    LLVMTypeRef.CreateFunction(
                                                        unitType,
                                                        [| llvmType payloadType |],
                                                        false
                                                    )

                                                builder.BuildCall2(
                                                    dispatchType,
                                                    builder.BuildIntToPtr(
                                                        dispatchWord,
                                                        pointerType,
                                                        "owned_array_partial_discharge"
                                                    ),
                                                    [| element |],
                                                    ""
                                                )
                                                |> ignore

                                            let cleanupTail = builder.InsertBlock

                                            builder.BuildCondBr(
                                                builder.BuildICmp(
                                                    LLVMIntPredicate.LLVMIntEQ,
                                                    next,
                                                    zero64,
                                                    "owned_array_partial_complete"
                                                ),
                                                release,
                                                cleanup
                                            )
                                            |> ignore

                                            remaining.AddIncoming([| next |], [| cleanupTail |], 1u)
                                            builder.PositionAtEnd release

                                            freeHeap heap backing

                                            let currentExit = exits[function'.FunctionId]

                                            let tagged =
                                                builder.BuildInsertValue(
                                                    exitTypes[function'.FunctionId].Undef,
                                                    tagValue currentExit (currentExit.PanicTag |> Option.get),
                                                    0u,
                                                    "owned_array_initialize_panic_tag"
                                                )

                                            builder.BuildRet tagged |> ignore
                                            builder.PositionAtEnd succeeded
                                            builder.BuildExtractValue(outcome, 1u, "owned_array_initialized_value")
                                        else
                                            outcome

                                    builder.BuildStore(
                                        value,
                                        builder.BuildGEP2(
                                            llvmType payloadType,
                                            backing,
                                            [| index |],
                                            "owned_array_initialize_address"
                                        )
                                    )
                                    |> ignore

                                    let next =
                                        builder.BuildAdd(
                                            index,
                                            LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                            "owned_array_initialize_next"
                                        )

                                    let tail = builder.InsertBlock

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntULT,
                                            next,
                                            first,
                                            "owned_array_initialize_more"
                                        ),
                                        loop,
                                        initialized
                                    )
                                    |> ignore

                                    index.AddIncoming([| next |], [| tail |], 1u)
                                    builder.PositionAtEnd initialized

                                if not shared && owner.CountIndex.IsNone then
                                    builder.BuildStore(first, backing) |> ignore

                                let box =
                                    if shared then
                                        let controlType = sharedControlType payloadType
                                        let plan = sharedControlPlan payloadType

                                        let control =
                                            builder.BuildPointerCast(
                                                backing,
                                                LLVMTypeRef.CreatePointer(controlType, 0u),
                                                "shared_control"
                                            )

                                        let store (index: uint32) (value: LLVMValueRef) (name: string) =
                                            builder.BuildStore(
                                                value,
                                                builder.BuildStructGEP2(controlType, control, index, name)
                                            )
                                            |> ignore

                                        store
                                            plan.StrongCountIndex
                                            (LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false))
                                            "shared_strong_address"

                                        store
                                            plan.WeakCountIndex
                                            (LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false))
                                            "shared_weak_address"

                                        store plan.ProviderWordIndex provider "shared_provider_address"
                                        store plan.ContextWordIndex contextWord "shared_context_address"
                                        store plan.PayloadIndex first "shared_payload_address"
                                        builder.BuildPointerCast(control, llvmType boxType, "shared_owner")
                                    else
                                        builder.BuildInsertValue(
                                            (llvmType boxType).Undef,
                                            backing,
                                            owner.BackingPointerIndex,
                                            "storage_backing_value"
                                        )
                                        |> fun value ->
                                            match owner.CountIndex, owner.CapacityIndex with
                                            | Some countIndex, Some capacityIndex ->
                                                builder.BuildInsertValue(
                                                    value,
                                                    (if ownedArray then first else zero64),
                                                    countIndex,
                                                    "list_count_value"
                                                )
                                                |> fun value ->
                                                    builder.BuildInsertValue(
                                                        value,
                                                        first,
                                                        capacityIndex,
                                                        "list_capacity_value"
                                                    )
                                            | _ -> value
                                        |> fun value ->
                                            builder.BuildInsertValue(
                                                value,
                                                provider,
                                                owner.ProviderWordIndex,
                                                "storage_provider_value"
                                            )
                                        |> fun value ->
                                            builder.BuildInsertValue(
                                                value,
                                                contextWord,
                                                owner.ContextWordIndex,
                                                "storage_context_value"
                                            )
                                        |> fun value ->
                                            match owner.DischargeWordIndex with
                                            | Some index ->
                                                builder.BuildInsertValue(
                                                    value,
                                                    emitValue locals (passed 2),
                                                    index,
                                                    "list_discharge_value"
                                                )
                                            | None -> value
                                        |> fun value ->
                                            match owner.CursorIndex with
                                            | Some index ->
                                                builder.BuildInsertValue(value, zero64, index, "list_cursor_value")
                                            | None -> value

                                let countAddress =
                                    builder.BuildStructGEP2(
                                        systemContextType,
                                        allocatorContext,
                                        1u,
                                        "allocate_count_address"
                                    )

                                let count = builder.BuildLoad2(context.Int64Type, countAddress, "allocate_count")

                                builder.BuildStore(
                                    builder.BuildAdd(
                                        count,
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                        "allocate_count_next"
                                    ),
                                    countAddress
                                )
                                |> ignore

                                let successSlot, failureSlot = invokeSlots[block.Id]
                                builder.BuildStore(box, successSlot) |> ignore
                                builder.BuildBr(blocks[success]) |> ignore

                                builder.PositionAtEnd exhausted

                                builder.BuildStore(
                                    LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false),
                                    failureSlot
                                )
                                |> ignore

                                builder.BuildBr(blocks[failure]) |> ignore
                            | Some(MirListReserve _) -> invalidOp "semantic List.Reserve reached LLVM emission"
                            | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
                                let owner =
                                    unit.Layout.StorageOwners
                                    |> List.find (fun owner -> owner.TypeId = receiver.Type)

                                let payloadType =
                                    match mirTypes[receiver.Type].Kind with
                                    | MirList payloadType -> payloadType
                                    | _ -> invalidOp "verified List.Reserve receiver is not a list"

                                let listAddress = addressOf locals receiver

                                let listValue =
                                    builder.BuildLoad2(llvmType receiver.Type, listAddress, "list_reserve_owner")

                                let count =
                                    builder.BuildExtractValue(listValue, owner.CountIndex.Value, "list_reserve_count")

                                let capacity =
                                    builder.BuildExtractValue(
                                        listValue,
                                        owner.CapacityIndex.Value,
                                        "list_reserve_capacity"
                                    )

                                let additional = emitValue locals additional
                                let required = builder.BuildAdd(count, additional, "list_reserve_required")

                                let countOverflow =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntULT,
                                        required,
                                        count,
                                        "list_reserve_count_overflow"
                                    )

                                let enough =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntUGE,
                                        capacity,
                                        required,
                                        "list_reserve_enough"
                                    )

                                let complete = context.AppendBasicBlock(functionValue, "list_reserve_complete")
                                let grow = context.AppendBasicBlock(functionValue, "list_reserve_grow")
                                let exhausted = context.AppendBasicBlock(functionValue, "list_reserve_failed")
                                builder.BuildCondBr(countOverflow, exhausted, complete) |> ignore

                                builder.PositionAtEnd complete
                                let noGrowth = context.AppendBasicBlock(functionValue, "list_reserve_no_growth")
                                builder.BuildCondBr(enough, noGrowth, grow) |> ignore

                                builder.PositionAtEnd noGrowth
                                let successSlot, failureSlot = invokeSlots[block.Id]
                                builder.BuildStore(unitType.Undef, successSlot) |> ignore
                                builder.BuildBr(blocks[success]) |> ignore

                                builder.PositionAtEnd grow
                                let max64 = UInt64.MaxValue

                                let canDouble =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntULE,
                                        capacity,
                                        LLVMValueRef.CreateConstInt(context.Int64Type, max64 / 2UL, false),
                                        "list_reserve_can_double"
                                    )

                                let doubled =
                                    builder.BuildMul(
                                        capacity,
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 2UL, false),
                                        "list_reserve_doubled"
                                    )

                                let grown = builder.BuildSelect(canDouble, doubled, required, "list_reserve_growth")

                                let desired =
                                    builder.BuildSelect(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntUGT,
                                            grown,
                                            required,
                                            "list_reserve_use_growth"
                                        ),
                                        grown,
                                        required,
                                        "list_reserve_capacity"
                                    )

                                let elementBytes = max 1UL (sizeOf payloadType)

                                let bytesOverflow =
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntUGT,
                                        desired,
                                        LLVMValueRef.CreateConstInt(context.Int64Type, max64 / elementBytes, false),
                                        "list_reserve_bytes_overflow"
                                    )

                                let resize = context.AppendBasicBlock(functionValue, "list_reserve_resize")
                                builder.BuildCondBr(bytesOverflow, exhausted, resize) |> ignore
                                builder.PositionAtEnd resize

                                let contextWord =
                                    builder.BuildExtractValue(listValue, owner.ContextWordIndex, "list_reserve_context")

                                let allocatorContext =
                                    builder.BuildIntToPtr(
                                        contextWord,
                                        systemContextPointerType,
                                        "list_reserve_context_pointer"
                                    )

                                let heapAddress =
                                    builder.BuildStructGEP2(
                                        systemContextType,
                                        allocatorContext,
                                        0u,
                                        "list_reserve_heap_address"
                                    )

                                let heap = builder.BuildLoad2(pointerType, heapAddress, "list_reserve_heap")

                                let backing =
                                    builder.BuildExtractValue(
                                        listValue,
                                        owner.BackingPointerIndex,
                                        "list_reserve_backing"
                                    )

                                let resized =
                                    resizeHeap
                                        heap
                                        backing
                                        (builder.BuildMul(
                                            desired,
                                            LLVMValueRef.CreateConstInt(context.Int64Type, elementBytes, false),
                                            "list_reserve_bytes"
                                        ))
                                        "list_reserve_resized"

                                let resizedBlock =
                                    context.AppendBasicBlock(functionValue, "list_reserve_resized_ok")

                                builder.BuildCondBr(
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntNE,
                                        resized,
                                        LLVMValueRef.CreateConstNull(pointerType),
                                        "list_reserve_succeeded"
                                    ),
                                    resizedBlock,
                                    exhausted
                                )
                                |> ignore

                                builder.PositionAtEnd resizedBlock

                                builder.BuildStore(
                                    resized,
                                    builder.BuildStructGEP2(
                                        llvmType receiver.Type,
                                        listAddress,
                                        owner.BackingPointerIndex,
                                        "list_reserve_backing_address"
                                    )
                                )
                                |> ignore

                                builder.BuildStore(
                                    desired,
                                    builder.BuildStructGEP2(
                                        llvmType receiver.Type,
                                        listAddress,
                                        owner.CapacityIndex.Value,
                                        "list_reserve_capacity_address"
                                    )
                                )
                                |> ignore

                                builder.BuildStore(unitType.Undef, successSlot) |> ignore
                                builder.BuildBr(blocks[success]) |> ignore

                                builder.PositionAtEnd exhausted

                                builder.BuildStore(
                                    LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false),
                                    failureSlot
                                )
                                |> ignore

                                builder.BuildBr(blocks[failure]) |> ignore
                            | Some(MirSmallListAdd(receiver, payload, success, failure)) ->
                                let payloadType, storageType, capacity =
                                    match mirTypes[receiver.Type].Kind with
                                    | MirSmallList(payloadType, storageType, capacity) ->
                                        payloadType, storageType, capacity
                                    | _ -> invalidOp "verified SmallList.Add receiver is not a SmallList"

                                let receiverAddress = addressOf locals receiver

                                let receiverValue =
                                    builder.BuildLoad2(llvmType receiver.Type, receiverAddress, "small_list_add_owner")

                                let count = builder.BuildExtractValue(receiverValue, 1u, "small_list_add_count")
                                let accepted = context.AppendBasicBlock(functionValue, "small_list_add_accepted")

                                builder.BuildCondBr(
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntULT,
                                        count,
                                        LLVMValueRef.CreateConstInt(context.Int64Type, capacity, false),
                                        "small_list_add_available"
                                    ),
                                    accepted,
                                    blocks[failure]
                                )
                                |> ignore

                                builder.PositionAtEnd accepted

                                let storage =
                                    builder.BuildStructGEP2(
                                        llvmType receiver.Type,
                                        receiverAddress,
                                        0u,
                                        "small_list_add_storage"
                                    )

                                let elements =
                                    builder.BuildStructGEP2(
                                        llvmType storageType,
                                        storage,
                                        0u,
                                        "small_list_add_elements"
                                    )

                                builder.BuildStore(
                                    emitValue locals payload,
                                    builder.BuildGEP2(
                                        LLVMTypeRef.CreateArray2(llvmType payloadType, capacity),
                                        elements,
                                        [| zero64; count |],
                                        "small_list_add_element"
                                    )
                                )
                                |> ignore

                                builder.BuildStore(
                                    builder.BuildAdd(
                                        count,
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                        "small_list_add_next_count"
                                    ),
                                    builder.BuildStructGEP2(
                                        llvmType receiver.Type,
                                        receiverAddress,
                                        1u,
                                        "small_list_add_count_address"
                                    )
                                )
                                |> ignore

                                builder.BuildBr(blocks[success]) |> ignore
                            | Some(MirSmallListSet(receiver, index, replacement, success, failure)) ->
                                let payloadType =
                                    match mirTypes[receiver.Type].Kind with
                                    | MirSmallList(payloadType, _, _)
                                    | MirOwnedArray payloadType -> payloadType
                                    | _ -> invalidOp "verified collection Set receiver is not replaceable"

                                let receiverAddress = addressOf locals receiver

                                let receiverValue =
                                    builder.BuildLoad2(llvmType receiver.Type, receiverAddress, "small_list_set_owner")

                                let count = builder.BuildExtractValue(receiverValue, 1u, "small_list_set_count")
                                let accepted = context.AppendBasicBlock(functionValue, "small_list_set_accepted")

                                builder.BuildCondBr(
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntULT,
                                        emitValue locals index,
                                        count,
                                        "small_list_set_in_bounds"
                                    ),
                                    accepted,
                                    blocks[failure]
                                )
                                |> ignore

                                builder.PositionAtEnd accepted

                                let element =
                                    match mirTypes[receiver.Type].Kind with
                                    | MirSmallList(_, storageType, capacity) ->
                                        let storage =
                                            builder.BuildStructGEP2(
                                                llvmType receiver.Type,
                                                receiverAddress,
                                                0u,
                                                "small_list_set_storage"
                                            )

                                        let elements =
                                            builder.BuildStructGEP2(
                                                llvmType storageType,
                                                storage,
                                                0u,
                                                "small_list_set_elements"
                                            )

                                        builder.BuildGEP2(
                                            LLVMTypeRef.CreateArray2(llvmType payloadType, capacity),
                                            elements,
                                            [| zero64; emitValue locals index |],
                                            "small_list_set_element"
                                        )
                                    | MirOwnedArray _ ->
                                        builder.BuildGEP2(
                                            llvmType payloadType,
                                            builder.BuildExtractValue(receiverValue, 0u, "owned_array_set_address"),
                                            [| emitValue locals index |],
                                            "owned_array_set_element"
                                        )
                                    | _ -> invalidOp "verified collection Set receiver is not replaceable"

                                builder.BuildStore(
                                    builder.BuildLoad2(llvmType payloadType, element, "small_list_set_replaced"),
                                    fst invokeSlots[block.Id]
                                )
                                |> ignore

                                builder.BuildStore(emitValue locals replacement, element) |> ignore
                                builder.BuildBr(blocks[success]) |> ignore
                            | Some(MirCheckedBinary(left, operation, right, success, panic)) ->
                                let unsigned =
                                    left.Type = unit.Builtins.U8
                                    || left.Type = unit.Builtins.U16
                                    || left.Type = unit.Builtins.U32
                                    || left.Type = unit.Builtins.USize

                                let leftValue, rightValue = emitValue locals left, emitValue locals right
                                let successSlot, _ = invokeSlots[block.Id]

                                match operation with
                                | MirAdd
                                | MirSubtract
                                | MirMultiply ->
                                    let stem =
                                        match operation with
                                        | MirAdd -> "add"
                                        | MirSubtract -> "sub"
                                        | MirMultiply -> "mul"
                                        | _ -> invalidOp "unreachable checked arithmetic"

                                    let width =
                                        if left.Type = unit.Builtins.U8 then
                                            8
                                        elif left.Type = unit.Builtins.U16 then
                                            16
                                        elif left.Type = unit.Builtins.I32 || left.Type = unit.Builtins.U32 then
                                            32
                                        else
                                            64

                                    let prefix = if unsigned then "u" else "s"
                                    let name = $"llvm.{prefix}{stem}.with.overflow.i{width}"

                                    let intrinsic, intrinsicType =
                                        match overflowIntrinsics.TryGetValue name with
                                        | true, value -> value
                                        | false, _ ->
                                            let resultType =
                                                context.GetStructType([| llvmType left.Type; context.Int1Type |], false)

                                            let functionType =
                                                LLVMTypeRef.CreateFunction(
                                                    resultType,
                                                    [| llvmType left.Type; llvmType right.Type |],
                                                    false
                                                )

                                            let value = llvmModule.AddFunction(name, functionType), functionType
                                            overflowIntrinsics.Add(name, value)
                                            value

                                    let outcome =
                                        builder.BuildCall2(
                                            intrinsicType,
                                            intrinsic,
                                            [| leftValue; rightValue |],
                                            $"checked_{stem}"
                                        )

                                    builder.BuildStore(
                                        builder.BuildExtractValue(outcome, 0u, $"checked_{stem}_value"),
                                        successSlot
                                    )
                                    |> ignore

                                    builder.BuildCondBr(
                                        builder.BuildExtractValue(outcome, 1u, $"checked_{stem}_overflow"),
                                        blocks[panic],
                                        blocks[success]
                                    )
                                    |> ignore
                                | MirDivide
                                | MirRemainder ->
                                    let zero = LLVMValueRef.CreateConstInt(llvmType right.Type, 0UL, false)

                                    let invalidZero =
                                        builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, rightValue, zero, "checked_zero")

                                    let invalid =
                                        if unsigned then
                                            invalidZero
                                        else
                                            let width = if left.Type = unit.Builtins.I32 then 32 else 64
                                            let minimum = 1UL <<< (width - 1)

                                            let negativeOne =
                                                if width = 32 then
                                                    uint64 UInt32.MaxValue
                                                else
                                                    UInt64.MaxValue

                                            builder.BuildOr(
                                                invalidZero,
                                                builder.BuildAnd(
                                                    builder.BuildICmp(
                                                        LLVMIntPredicate.LLVMIntEQ,
                                                        leftValue,
                                                        LLVMValueRef.CreateConstInt(llvmType left.Type, minimum, false),
                                                        "checked_minimum"
                                                    ),
                                                    builder.BuildICmp(
                                                        LLVMIntPredicate.LLVMIntEQ,
                                                        rightValue,
                                                        LLVMValueRef.CreateConstInt(
                                                            llvmType right.Type,
                                                            negativeOne,
                                                            false
                                                        ),
                                                        "checked_negative_one"
                                                    ),
                                                    "checked_signed_division_overflow"
                                                ),
                                                "checked_division_invalid"
                                            )

                                    let valid = context.AppendBasicBlock(functionValue, "checked_division_valid")
                                    builder.BuildCondBr(invalid, blocks[panic], valid) |> ignore
                                    builder.PositionAtEnd valid

                                    let result =
                                        match operation, unsigned with
                                        | MirDivide, true -> builder.BuildUDiv(leftValue, rightValue, "checked_divide")
                                        | MirDivide, false -> builder.BuildSDiv(leftValue, rightValue, "checked_divide")
                                        | MirRemainder, true ->
                                            builder.BuildURem(leftValue, rightValue, "checked_remainder")
                                        | MirRemainder, false ->
                                            builder.BuildSRem(leftValue, rightValue, "checked_remainder")
                                        | _ -> invalidOp "unreachable checked division"

                                    builder.BuildStore(result, successSlot) |> ignore
                                    builder.BuildBr(blocks[success]) |> ignore
                                | _ -> invalidOp "non-arithmetic operator reached checked arithmetic terminator"
                            | Some(MirCheckedRefCount(operation, operand, resultType, success, panic)) ->
                                checkedRefCountPanic <- Some blocks[panic]

                                let result =
                                    emitValue
                                        locals
                                        { Kind = MirUnary(operation, operand)
                                          Type = resultType }

                                checkedRefCountPanic <- None
                                builder.BuildStore(result, fst invokeSlots[block.Id]) |> ignore
                                builder.BuildBr(blocks[success]) |> ignore
                            | Some(MirTryResult(result, okCase, success, _, failure)) ->
                                let condition =
                                    { Kind = MirCaseTest(result, okCase)
                                      Type = unit.Builtins.Bool }

                                builder.BuildCondBr(emitValue locals condition, blocks[success], blocks[failure])
                                |> ignore
                            | Some(MirGoto target) -> builder.BuildBr(blocks[target]) |> ignore
                            | Some(MirBranch(condition, whenTrue, whenFalse)) ->
                                builder.BuildCondBr(emitValue locals condition, blocks[whenTrue], blocks[whenFalse])
                                |> ignore
                            | Some MirUnreachable -> builder.BuildUnreachable() |> ignore
                            | None -> invalidOp "verified CodegenReady MIR block has no terminator"

                    if not emitStartup && not (functions.ContainsKey mir.MainFunctionId) then
                        let emptyType = LLVMTypeRef.CreateFunction(context.Int32Type, Array.empty, false)

                        let empty =
                            llvmModule.AddFunction($"buk_empty_module_{FunctionId.value mir.MainFunctionId}", emptyType)

                        let emptyEntry = context.AppendBasicBlock(empty, "entry")
                        builder.PositionAtEnd emptyEntry

                        builder.BuildRet(LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false))
                        |> ignore

                        functions.Add(mir.MainFunctionId, (empty, emptyType))

                    let startupType = LLVMTypeRef.CreateFunction(context.Int32Type, Array.empty, false)
                    let startup = llvmModule.AddFunction(unit.Abi.Symbol, startupType)
                    let startupEntry = context.AppendBasicBlock(startup, "entry")
                    builder.PositionAtEnd startupEntry
                    let mainFunction, mainType = functions[mir.MainFunctionId]

                    let allocatorContext, outstandingAddress =
                        if usesSystemAllocator then
                            let allocatorContext =
                                builder.BuildAlloca(systemContextType, "system_allocator_context")

                            let heap =
                                if windowsTarget then
                                    builder.BuildCall2(getProcessHeapType, getProcessHeap, Array.empty, "process_heap")
                                else
                                    LLVMValueRef.CreateConstIntToPtr(
                                        LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                        pointerType
                                    )

                            let heapReady = context.AppendBasicBlock(startup, "process_heap_ready")
                            let heapUnavailable = context.AppendBasicBlock(startup, "process_heap_unavailable")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    heap,
                                    LLVMValueRef.CreateConstNull(pointerType),
                                    "process_heap_available"
                                ),
                                heapReady,
                                heapUnavailable
                            )
                            |> ignore

                            builder.PositionAtEnd heapUnavailable
                            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                            builder.BuildUnreachable() |> ignore
                            builder.PositionAtEnd heapReady

                            builder.BuildStore(
                                heap,
                                builder.BuildStructGEP2(systemContextType, allocatorContext, 0u, "system_heap_address")
                            )
                            |> ignore

                            let outstandingAddress =
                                builder.BuildStructGEP2(
                                    systemContextType,
                                    allocatorContext,
                                    1u,
                                    "system_outstanding_address"
                                )

                            builder.BuildStore(zero64, outstandingAddress) |> ignore
                            Some allocatorContext, Some outstandingAddress
                        else
                            None, None

                    let startupArguments =
                        match Map.tryFind mir.MainFunctionId mirFunctions |> Option.map _.Parameters with
                        | Some [] -> Array.empty
                        | Some [ parameter ] when
                            parameter.Role = StorageDestination
                            && parameter.Mode = Look
                            && parameter.Type = unit.Builtins.Allocator
                            ->
                            let contextWord =
                                allocatorContext
                                |> Option.map (fun allocatorContext ->
                                    builder.BuildPtrToInt(
                                        allocatorContext,
                                        context.Int64Type,
                                        "system_allocator_context_word"
                                    ))
                                |> Option.defaultValue zero64

                            let captured =
                                builder.BuildInsertValue(
                                    allocatorType.Undef,
                                    providerWord,
                                    unit.Layout.CapturedCapabilities.Head.ProviderWordIndex,
                                    "system_allocator_provider"
                                )

                            [| builder.BuildInsertValue(
                                   captured,
                                   contextWord,
                                   unit.Layout.CapturedCapabilities.Head.ContextWordIndex,
                                   "system_allocator"
                               ) |]
                        | _ when not emitStartup -> Array.empty
                        | None -> invalidOp "verified executable has no Main function"
                        | _ -> invalidOp "verified Main has an unsupported startup signature"

                    let result = builder.BuildCall2(mainType, mainFunction, startupArguments, "main")

                    outstandingAddress
                    |> Option.iter (fun outstandingAddress ->
                        let balanced = context.AppendBasicBlock(startup, "storage_balanced")
                        let leaked = context.AppendBasicBlock(startup, "storage_leaked")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                builder.BuildLoad2(context.Int64Type, outstandingAddress, "system_outstanding"),
                                zero64,
                                "storage_is_balanced"
                            ),
                            balanced,
                            leaked
                        )
                        |> ignore

                        builder.PositionAtEnd leaked
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd balanced)

                    if emitStartup && exits[mir.MainFunctionId].MayPanic then
                        let mainExit = exits[mir.MainFunctionId]
                        let success = context.AppendBasicBlock(startup, "success")
                        let panicked = context.AppendBasicBlock(startup, "panicked")
                        let tag = builder.BuildExtractValue(result, 0u, "main_tag")

                        let succeeded =
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                tag,
                                tagValue mainExit mainExit.SuccessTag,
                                "main_succeeded"
                            )

                        builder.BuildCondBr(succeeded, success, panicked) |> ignore
                        builder.PositionAtEnd success

                        builder.BuildRet(builder.BuildExtractValue(result, 1u, "main_success"))
                        |> ignore

                        builder.PositionAtEnd panicked

                        builder.BuildRet(
                            LLVMValueRef.CreateConstInt(
                                context.Int32Type,
                                uint64 (uint32 unit.Abi.PanicExitCode),
                                false
                            )
                        )
                        |> ignore
                    else
                        builder.BuildRet result |> ignore

                    if not emitStartup then
                        startup.DeleteFunction()

                    llvmModule.Verify LLVMVerifierFailureAction.LLVMReturnStatusAction
                    action llvmModule
                finally
                    llvmModule.Dispose()
            with problem ->
                Error $"LLVM002 {problem}"
