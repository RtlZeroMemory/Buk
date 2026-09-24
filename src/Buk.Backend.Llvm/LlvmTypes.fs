// What this file is:
// The translation of admitted physical layouts into LLVM types.
// What it does:
// Creates aggregate shells, fills their bodies, and materializes scalar, runtime and exit representations.
// Why and how:
// Shells allow recursive references before bodies exist. TargetData checks the planned layout; it does not select a replacement ABI.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmTypes =
    let tagType (context: LLVMContextRef) exit =
        if exit.TagBits = 8 then
            context.Int8Type
        else
            context.Int1Type

    let tagValue (tagType: PlannedFunctionExit -> LLVMTypeRef) exit (value: byte) =
        LLVMValueRef.CreateConstInt(tagType exit, uint64 value, false)

    // Admission checked these widths against the target planner before LLVM entry.
    let private cIntegerType (moduleState: ModuleState) typeId =
        let layout =
            moduleState.Unit.Layout.CScalarLayouts |> List.find (fst >> (=) typeId) |> snd

        moduleState.Context.GetIntType(uint32 (layout.CSize * 8))

    let rec llvmType (moduleState: ModuleState) (types: TypeState) type' =
        let context = moduleState.Context
        let unit = moduleState.Unit
        let unitType = types.UnitType
        let stringViewType = types.StringViewType
        let allocatorType = types.AllocatorType
        let mirTypes = types.MirTypes
        let layoutsByType = types.LayoutsByType
        let userTypes = types.UserTypes
        let cIntegerType = cIntegerType moduleState

        match Buk.Semantics.IntegerConversion.admitted unit.Builtins type' with
        | Some(bits, _) -> context.GetIntType(uint32 bits)
        | None ->

            if type' = unit.Builtins.Rune then
                context.Int32Type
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
            elif type' = unit.Builtins.CShort || type' = unit.Builtins.CUShort then
                context.Int16Type
            elif type' = unit.Builtins.CInt || type' = unit.Builtins.CUInt then
                context.Int32Type
            elif type' = unit.Builtins.CLong then
                cIntegerType unit.Builtins.CLong
            elif type' = unit.Builtins.CULong then
                cIntegerType unit.Builtins.CULong
            elif type' = unit.Builtins.CWChar then
                cIntegerType unit.Builtins.CWChar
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
                    | PlannedInteger _ -> true
                    | _ -> false)
            then
                match layoutsByType[type'].Representation with
                | PlannedAddress _ -> LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
                | PlannedInteger integerType -> llvmType moduleState types integerType
                | _ -> invalidOp "unreachable planned scalar representation"
            elif userTypes.ContainsKey type' then
                userTypes[type']
            else
                invalidOp "verified CodegenReady MIR contains an unsupported type"

    let sharedControlPlan (moduleState: ModuleState) payload =
        let unit = moduleState.Unit

        unit.Layout.SharedControlBlocks
        |> List.find (fun plan -> plan.PayloadType = payload)

    let sharedControlType (moduleState: ModuleState) (types: TypeState) payload =
        let context = moduleState.Context
        let sharedControlTypes = types.SharedControlTypes
        let llvmType = llvmType moduleState types
        let sharedControlPlan = sharedControlPlan moduleState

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

    let create (moduleState: ModuleState) (mirTypes: Map<TypeId, MirTypeDefinition>) =
        let context = moduleState.Context
        let unit = moduleState.Unit
        let userTypes = Dictionary<TypeId, LLVMTypeRef>()
        let allocatorType = context.CreateNamedStruct("buk_captured_allocator")
        allocatorType.StructSetBody([| context.Int64Type; context.Int64Type |], false)
        let systemContextType = context.CreateNamedStruct("buk_system_allocator_context")

        systemContextType.StructSetBody([| LLVMTypeRef.CreatePointer(context.Int8Type, 0u); context.Int64Type |], false)

        for definition in unit.Layout.Types do
            match definition.Representation with
            | PlannedAddress _
            | PlannedInteger _ -> ()
            | _ ->
                userTypes.Add(
                    definition.TypeId,
                    context.CreateNamedStruct($"buk_type_{TypeId.value definition.TypeId}")
                )

        let unitType = context.CreateNamedStruct("buk_unit")
        unitType.StructSetBody([||], false)
        let stringViewType = context.CreateNamedStruct("buk_string_view")

        stringViewType.StructSetBody([| LLVMTypeRef.CreatePointer(context.Int8Type, 0u); context.Int64Type |], false)

        let layoutsByType =
            unit.Layout.Types
            |> List.map (fun layout -> layout.TypeId, layout)
            |> Map.ofList

        let fieldIndexes = Dictionary<FieldId, uint32>()
        let cases = Dictionary<CaseId, PlannedCase>()
        let caseTags = Dictionary<CaseId, int64>()
        let tagIndexes = Dictionary<TypeId, uint32>()
        let sharedControlTypes = Dictionary<TypeId, LLVMTypeRef>()

        let types: TypeState =
            { UserTypes = userTypes
              AllocatorType = allocatorType
              SystemContextType = systemContextType
              UnitType = unitType
              StringViewType = stringViewType
              LayoutsByType = layoutsByType
              MirTypes = mirTypes
              FieldIndexes = fieldIndexes
              Cases = cases
              CaseTags = caseTags
              TagIndexes = tagIndexes
              SharedControlTypes = sharedControlTypes }

        let llvmType = llvmType moduleState types
        let sharedControlType = sharedControlType moduleState types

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
            | PlannedCallable ->
                userTypes[definition.TypeId]
                    .StructSetBody(
                        [| LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
                           LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
                           LLVMTypeRef.CreatePointer(context.Int8Type, 0u) |],
                        false
                    )
            | PlannedAddressCount payload ->
                userTypes[definition.TypeId]
                    .StructSetBody([| LLVMTypeRef.CreatePointer(llvmType payload, 0u); context.Int64Type |], false)
            | PlannedAddress _ -> ()
            | PlannedInteger _ -> ()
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
            | PlannedByteAggregate -> userTypes[definition.TypeId].StructSetBody([| context.Int8Type |], false)
            | PlannedAggregate ->
                userTypes[definition.TypeId]
                    .StructSetBody(definition.Elements |> List.map llvmType |> List.toArray, false)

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
                    invalidOp
                        $"LLVM physical type layout differs from the verified LayoutPlan for type #{TypeId.value definition.TypeId}: LLVM={targetData.ABISizeOfType llvmDefinition}/{targetData.ABIAlignmentOfType llvmDefinition}; plan={definition.Size}/{definition.Alignment}"

                let verifyField field =
                    if
                        targetData.OffsetOfElement(llvmDefinition, field.ElementIndex)
                        <> uint64 field.Offset
                    then
                        invalidOp "LLVM field offset differs from the verified LayoutPlan"

                definition.Fields |> List.iter verifyField
                definition.Cases |> List.collect _.Fields |> List.iter verifyField

                match definition.TagElementIndex, definition.TagOffset with
                | Some index, Some offset when targetData.OffsetOfElement(llvmDefinition, index) = uint64 offset -> ()
                | None, None -> ()
                | _ -> invalidOp "LLVM tag offset differs from the verified LayoutPlan"

            for owner in unit.Layout.StorageOwners do
                if owner.FieldPath.IsEmpty then
                    let ownerType = userTypes[owner.TypeId]

                    let optionalOffset index expected =
                        index
                        |> Option.forall (fun index -> targetData.OffsetOfElement(ownerType, index) = expected)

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

        types

    let sizeOf (moduleState: ModuleState) typeId =
        let unit = moduleState.Unit

        let cScalarSize typeId =
            unit.Layout.CScalarLayouts
            |> List.find (fst >> (=) typeId)
            |> snd
            |> fun layout -> uint64 layout.CSize

        match Buk.Semantics.IntegerConversion.admitted unit.Builtins typeId with
        | Some(bits, _) -> uint64 (bits / 8)
        | None ->

            if typeId = unit.Builtins.AllocError || typeId = unit.Builtins.Rune then
                4UL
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
            elif typeId = unit.Builtins.CShort || typeId = unit.Builtins.CUShort then
                2UL
            elif
                typeId = unit.Builtins.CInt
                || typeId = unit.Builtins.CUInt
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
            elif typeId = unit.Builtins.CLong then
                cScalarSize unit.Builtins.CLong
            elif typeId = unit.Builtins.CULong then
                cScalarSize unit.Builtins.CULong
            elif typeId = unit.Builtins.CWChar then
                cScalarSize unit.Builtins.CWChar
            else
                unit.Layout.Types
                |> List.find (fun layout -> layout.TypeId = typeId)
                |> _.Size
                |> uint64

    let rec runtimePhysicalType
        (moduleState: ModuleState)
        (types: TypeState)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        =
        let context = moduleState.Context
        let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
        let llvmType = llvmType moduleState types

        let runtimePhysicalType physical =
            runtimePhysicalType moduleState types exitTypes physical

        function
        | RuntimeVoid -> context.VoidType
        | RuntimeBool -> context.Int1Type
        | RuntimeByte -> context.Int8Type
        | RuntimeI32 -> context.Int32Type
        | RuntimeI64 -> context.Int64Type
        | RuntimePointer -> pointerType
        | RuntimeValue typeId -> llvmType typeId
        | RuntimeFunctionExit functionId -> exitTypes[functionId]
        | RuntimeBytes size -> LLVMTypeRef.CreateArray2(context.Int8Type, uint64 size)
        | RuntimeArray(element, count) -> LLVMTypeRef.CreateArray2(runtimePhysicalType element, uint64 count)
        | RuntimeStruct fields ->
            fields
            |> List.map runtimePhysicalType
            |> List.toArray
            |> fun fields -> context.GetStructType(fields, false)
        | RuntimeOverlay(size, alternatives) ->
            context.GetStructType(
                [| yield LLVMTypeRef.CreateArray2(context.Int8Type, uint64 size)
                   yield!
                       alternatives
                       |> List.map (fun alternative -> LLVMTypeRef.CreateArray2(runtimePhysicalType alternative, 0UL)) |],
                false
            )


    /// Materializes planned success/failure/panic carriers for functions and callables.
    let declareExitTypes
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mir: UncheckedMir)
        (llvmType: TypeId -> LLVMTypeRef)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (tagType: PlannedFunctionExit -> LLVMTypeRef)
        =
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

        callableExitTypes
