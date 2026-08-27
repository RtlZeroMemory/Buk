namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

type BackendArtifact =
    { LlvmText: string
      ObjectBytes: byte array }

[<RequireQualifiedAccess>]
module Backend =
    let private initialization =
        lazy
            LLVM.InitializeX86TargetInfo()
            LLVM.InitializeX86Target()
            LLVM.InitializeX86TargetMC()
            LLVM.InitializeX86AsmPrinter()

    let private withModule functionSymbols emitStartup unit action =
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

                    let usesSystemAllocator =
                        mir.Functions
                        |> List.collect _.Blocks
                        |> List.exists (fun block ->
                            match block.Terminator with
                            | Some(MirSystemBoxAllocate _) -> true
                            | _ -> false)


                    let mirTypes =
                        mir.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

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

                    let layoutsByType =
                        unit.Layout.Types
                        |> List.map (fun layout -> layout.TypeId, layout)
                        |> Map.ofList

                    let rec llvmType type' =
                        if type' = unit.Builtins.I32 then
                            context.Int32Type
                        elif type' = unit.Builtins.U8 then
                            context.Int8Type
                        elif type' = unit.Builtins.USize then
                            context.Int64Type
                        elif type' = unit.Builtins.Bool then
                            context.Int1Type
                        elif type' = unit.Builtins.Unit then
                            unitType
                        elif type' = unit.Builtins.Allocator then
                            allocatorType
                        elif type' = unit.Builtins.AllocError then
                            context.Int32Type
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
                            then
                                invalidOp "LLVM storage-owner layout differs from the verified LayoutPlan"
                    finally
                        LLVM.DisposeTargetData targetData

                    let functions = Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>()
                    let exitTypes = Dictionary<FunctionId, LLVMTypeRef>()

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

                    let getProcessHeapType = LLVMTypeRef.CreateFunction(pointerType, Array.empty, false)

                    let getProcessHeap =
                        llvmModule.AddFunction(system.GetProcessHeapSymbol, getProcessHeapType)

                    let heapAllocateType =
                        LLVMTypeRef.CreateFunction(
                            pointerType,
                            [| pointerType; context.Int32Type; context.Int64Type |],
                            false
                        )

                    let heapAllocate = llvmModule.AddFunction(system.AllocateSymbol, heapAllocateType)

                    let heapFreeType =
                        LLVMTypeRef.CreateFunction(
                            context.Int32Type,
                            [| pointerType; context.Int32Type; pointerType |],
                            false
                        )

                    let heapFree = llvmModule.AddFunction(system.FreeSymbol, heapFreeType)

                    let zero32 = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)
                    let zero64 = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

                    let providerWord =
                        LLVMValueRef.CreateConstInt(context.Int64Type, system.ProviderWord, false)

                    let sizeOf typeId =
                        if typeId = unit.Builtins.I32 || typeId = unit.Builtins.AllocError then
                            4UL
                        elif typeId = unit.Builtins.U8 then
                            1UL
                        elif typeId = unit.Builtins.USize then
                            8UL
                        elif typeId = unit.Builtins.Bool then
                            1UL
                        elif typeId = unit.Builtins.Unit then
                            0UL
                        elif typeId = unit.Builtins.Allocator then
                            16UL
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

                    for function' in mir.Functions do
                        let functionType =
                            LLVMTypeRef.CreateFunction(
                                (if exitTypes.ContainsKey function'.FunctionId then
                                     exitTypes[function'.FunctionId]
                                 else
                                     llvmType function'.ResultType),
                                function'.Parameters
                                |> List.map (fun parameter ->
                                    let type' = llvmType parameter.Type

                                    if parameter.Mode = Change then
                                        LLVMTypeRef.CreatePointer(type', 0u)
                                    else
                                        type')
                                |> List.toArray,
                                false
                            )

                        let symbol =
                            Map.tryFind function'.FunctionId functionSymbols
                            |> Option.defaultValue $"buk_fn_{FunctionId.value function'.FunctionId}"

                        functions.Add(
                            function'.FunctionId,
                            (llvmModule.AddFunction(symbol, functionType), functionType)
                        )

                    for imported in mir.ImportedFunctions do
                        let functionType =
                            LLVMTypeRef.CreateFunction(
                                (if exitTypes.ContainsKey imported.FunctionId then
                                     exitTypes[imported.FunctionId]
                                 else
                                     llvmType imported.ResultType),
                                List.zip imported.ParameterModes imported.ParameterTypes
                                |> List.map (fun (mode, typeId) ->
                                    let type' = llvmType typeId

                                    if mode = Change then
                                        LLVMTypeRef.CreatePointer(type', 0u)
                                    else
                                        type')
                                |> List.toArray,
                                false
                            )

                        functions.Add(
                            imported.FunctionId,
                            (llvmModule.AddFunction(imported.LinkName, functionType), functionType)
                        )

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

                    let rec emitValue (locals: Dictionary<LocalId, LLVMValueRef>) (value: MirValue) =
                        match value.Kind with
                        | MirInt32Constant number ->
                            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 number), true)
                        | MirUnsignedConstant number -> LLVMValueRef.CreateConstInt(llvmType value.Type, number, false)
                        | MirBooleanConstant boolean ->
                            LLVMValueRef.CreateConstInt(context.Int1Type, (if boolean then 1UL else 0UL), false)
                        | MirUnitConstant -> LLVMValueRef.CreateConstNamedStruct(unitType, [||])
                        | MirLoadLocal local ->
                            builder.BuildLoad2(llvmType value.Type, locals[local], $"load_{LocalId.value local}")
                        | MirTransfer(_, None, transferred) -> emitValue locals transferred
                        | MirTransfer _ -> invalidOp "unresolved transfer cleanup reached LLVM backend"
                        | MirPass(_, _, _, _, passed) -> emitValue locals passed
                        | MirCall(target, arguments) ->
                            let functionValue, functionType = functions[target]

                            let argument (value: MirValue) =
                                match value.Kind with
                                | MirPass(index, Change, _, _, { Kind = MirLoadLocal local }) -> index, locals[local]
                                | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                | _ -> invalidOp "verified call argument has no passing mode"

                            builder.BuildCall2(
                                functionType,
                                functionValue,
                                arguments
                                |> List.map argument
                                |> List.sortBy fst
                                |> List.map snd
                                |> List.toArray,
                                "call"
                            )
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
                                    | MirPass(_, Change, _, _, { Kind = MirLoadLocal local }) -> locals[local]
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
                            builder.BuildSub(
                                LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                                emitValue locals operand,
                                "neg"
                            )
                        | MirUnary(MirUSizeFromU8, operand) ->
                            builder.BuildZExt(emitValue locals operand, context.Int64Type, "usize_from_u8")
                        | MirUnary((MirBoxGet | MirBoxGetMut), operand) ->
                            let owner =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            builder.BuildExtractValue(emitValue locals operand, owner.BackingPointerIndex, "box_view")
                        | MirUnary((MirSpanCount | MirMutableSpanCount), operand) ->
                            builder.BuildExtractValue(emitValue locals operand, 1u, "span_count")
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
                        | MirUnary(MirListIntoIter, operand) ->
                            let owner =
                                unit.Layout.StorageOwners
                                |> List.find (fun owner -> owner.TypeId = operand.Type)

                            let list = emitValue locals operand

                            let count =
                                builder.BuildExtractValue(list, owner.CountIndex.Value, "list_into_iter_count")

                            builder.BuildInsertValue(list, count, owner.CapacityIndex.Value, "list_into_iter")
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

                            let total =
                                builder.BuildExtractValue(list, owner.CapacityIndex.Value, "list_next_total")

                            let hasItem =
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, count, zero64, "list_next_has_item")

                            let index = builder.BuildSub(total, count, "list_next_index")

                            let payloadType =
                                match mirTypes[operand.Type].Kind with
                                | MirList payload -> payload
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
                        | MirBinary(span, operation, index) when
                            operation = MirSpanGetChecked
                            || operation = MirMutableSpanGetChecked
                            || operation = MirMutableSpanGetMutChecked
                            || operation = MirListGetChecked
                            ->
                            let spanType = span.Type
                            let span = emitValue locals span
                            let index = emitValue locals index
                            let address = builder.BuildExtractValue(span, 0u, "span_address")
                            let count = builder.BuildExtractValue(span, 1u, "span_count")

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

                            let elementType =
                                match mirTypes[spanType].Kind with
                                | MirSpan payload
                                | MirMutableSpan payload
                                | MirList payload -> payload
                                | _ -> invalidOp "verified span access has no element type"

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
                        | MirBinary(({ Kind = MirLoadLocal local } as list), MirListAddReserved, payload) ->
                            let owner =
                                unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = list.Type)

                            let listAddress = locals[local]

                            let listValue =
                                builder.BuildLoad2(llvmType list.Type, listAddress, "list_add_owner")

                            let count =
                                builder.BuildExtractValue(listValue, owner.CountIndex.Value, "list_add_count")

                            let capacity =
                                builder.BuildExtractValue(listValue, owner.CapacityIndex.Value, "list_add_capacity")

                            let inBounds =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_in_bounds")

                            let overflow =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_overflow")

                            let continuation =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_continue")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, count, capacity, "list_add_reserved"),
                                inBounds,
                                overflow
                            )
                            |> ignore

                            builder.PositionAtEnd overflow
                            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                            builder.BuildUnreachable() |> ignore

                            builder.PositionAtEnd inBounds

                            let address =
                                builder.BuildExtractValue(listValue, owner.BackingPointerIndex, "list_add_address")

                            builder.BuildStore(
                                emitValue locals payload,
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
                            let unsigned = left.Type = unit.Builtins.U8 || left.Type = unit.Builtins.USize
                            let left, right = emitValue locals left, emitValue locals right

                            match operation with
                            | MirAdd -> builder.BuildAdd(left, right, "add")
                            | MirSubtract -> builder.BuildSub(left, right, "sub")
                            | MirMultiply -> builder.BuildMul(left, right, "mul")
                            | MirDivide ->
                                if unsigned then
                                    builder.BuildUDiv(left, right, "div")
                                else
                                    builder.BuildSDiv(left, right, "div")
                            | MirRemainder ->
                                if unsigned then
                                    builder.BuildURem(left, right, "rem")
                                else
                                    builder.BuildSRem(left, right, "rem")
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
                            | MirSpanGetChecked
                            | MirMutableSpanGetChecked
                            | MirMutableSpanGetMutChecked
                            | MirListGetChecked -> invalidOp "verified span access missed intrinsic lowering"
                            | MirListAddReserved -> invalidOp "verified List.AddReserved missed intrinsic lowering"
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

                                builder.BuildLoad2(llvmType value.Type, address, "view_field")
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
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                builder.BuildExtractValue(emitValue locals receiver, tagIndexes[receiver.Type], "tag"),
                                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                                "case"
                            )
                        | MirCasePayload(receiver, _, field) ->
                            builder.BuildExtractValue(emitValue locals receiver, fieldIndexes[field], "payload")
                        | MirInvokeSuccess predecessor ->
                            builder.BuildLoad2(llvmType value.Type, fst invokeSlots[predecessor], "invoke_success")
                        | MirInvokeFailure predecessor ->
                            builder.BuildLoad2(llvmType value.Type, snd invokeSlots[predecessor], "invoke_failure")

                    for function' in mir.Functions do
                        invokeSlots <- Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                        let functionValue, _ = functions[function'.FunctionId]
                        let blocks = Dictionary<BlockId, LLVMBasicBlockRef>()

                        for block in function'.Blocks do
                            blocks.Add(block.Id, context.AppendBasicBlock(functionValue, $"bb{BlockId.value block.Id}"))

                        let locals = Dictionary<LocalId, LLVMValueRef>()
                        builder.PositionAtEnd blocks[function'.Blocks.Head.Id]

                        function'.Parameters
                        |> List.iteri (fun index parameter ->
                            if parameter.Mode = Change then
                                locals.Add(parameter.LocalId, functionValue.GetParam(uint32 index))
                            else
                                locals.Add(
                                    parameter.LocalId,
                                    builder.BuildAlloca(
                                        llvmType parameter.Type,
                                        $"local_{LocalId.value parameter.LocalId}"
                                    )
                                )

                                builder.BuildStore(functionValue.GetParam(uint32 index), locals[parameter.LocalId])
                                |> ignore)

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
                            | Some(MirBoxCreate _) -> invalidOp "semantic Box.Create reached LLVM emission"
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
                                | MirRunCleanups _ -> invalidOp "semantic cleanup reached LLVM emission"
                                | MirStorageReclaim(local, typeId) ->
                                    let owner =
                                        unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = typeId)

                                    let box = builder.BuildLoad2(llvmType typeId, locals[local], "reclaim_owner")

                                    let provider =
                                        builder.BuildExtractValue(box, owner.ProviderWordIndex, "reclaim_provider")

                                    let contextWord =
                                        builder.BuildExtractValue(box, owner.ContextWordIndex, "reclaim_context")

                                    let allocatorContext =
                                        builder.BuildIntToPtr(
                                            contextWord,
                                            systemContextPointerType,
                                            "reclaim_context_pointer"
                                        )

                                    let heapAddress =
                                        builder.BuildStructGEP2(
                                            systemContextType,
                                            allocatorContext,
                                            0u,
                                            "reclaim_heap_address"
                                        )

                                    let heap = builder.BuildLoad2(pointerType, heapAddress, "reclaim_heap")

                                    let backing =
                                        builder.BuildExtractValue(box, owner.BackingPointerIndex, "reclaim_backing")

                                    builder.BuildCall2(heapFreeType, heapFree, [| heap; zero32; backing |], "")
                                    |> ignore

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

                            match block.Terminator with
                            | Some(MirReturn value) ->
                                let returned = emitValue locals value

                                match function'.FailureType, exits[function'.FunctionId].MayPanic with
                                | None, false -> builder.BuildRet returned |> ignore
                                | _, _ ->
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
                                builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                                builder.BuildUnreachable() |> ignore
                            | Some(MirInvoke(target, arguments, success, failure)) ->
                                let functionValue, functionType = functions[target]

                                let argument (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(index, Change, _, _, { Kind = MirLoadLocal local }) ->
                                        index, locals[local]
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

                                let succeeded = builder.BuildExtractValue(outcome, 0u, "invoke_tag")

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

                                builder.BuildCondBr(succeeded, blocks[success], blocks[failure]) |> ignore
                            | Some(MirInvokePanic(target, arguments, success, panic)) ->
                                let targetFunction, functionType = functions[target]
                                let targetExit = exits[target]

                                let argument (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(index, Change, _, _, { Kind = MirLoadLocal local }) ->
                                        index, locals[local]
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
                                    | MirPass(index, Change, _, _, { Kind = MirLoadLocal local }) ->
                                        index, locals[local]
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
                                    | MirPass(index, Change, _, _, { Kind = MirLoadLocal local }) ->
                                        index, locals[local]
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

                                let owner =
                                    unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = boxType)

                                let allocationBytes =
                                    match owner.CapacityIndex with
                                    | None -> LLVMValueRef.CreateConstInt(context.Int64Type, sizeOf payloadType, false)
                                    | Some _ ->
                                        let bytes =
                                            builder.BuildMul(
                                                first,
                                                LLVMValueRef.CreateConstInt(
                                                    context.Int64Type,
                                                    sizeOf payloadType,
                                                    false
                                                ),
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
                                        )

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

                                let backing =
                                    builder.BuildCall2(
                                        heapAllocateType,
                                        heapAllocate,
                                        [| heap; zero32; allocationBytes |],
                                        "storage_backing"
                                    )

                                let allocated = context.AppendBasicBlock(functionValue, "box_allocated")
                                let exhausted = context.AppendBasicBlock(functionValue, "box_allocation_failed")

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

                                if owner.CountIndex.IsNone then
                                    builder.BuildStore(first, backing) |> ignore

                                let box =
                                    builder.BuildInsertValue(
                                        (llvmType boxType).Undef,
                                        backing,
                                        owner.BackingPointerIndex,
                                        "storage_backing_value"
                                    )
                                    |> fun value ->
                                        match owner.CountIndex, owner.CapacityIndex with
                                        | Some countIndex, Some capacityIndex ->
                                            builder.BuildInsertValue(value, zero64, countIndex, "list_count_value")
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
                                builder.BuildCall2(getProcessHeapType, getProcessHeap, Array.empty, "process_heap")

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
                        match mirFunctions[mir.MainFunctionId].Parameters with
                        | [] -> Array.empty
                        | [ parameter ] when
                            parameter.IsUsing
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

                    if exits[mir.MainFunctionId].MayPanic then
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
                Error $"LLVM002 {problem.Message}"

    let render unit =
        withModule Map.empty true unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let renderLibrary functionSymbols unit =
        withModule functionSymbols false unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let private emitObjectWith functionSymbols emitStartup unit =
        withModule functionSymbols emitStartup unit (fun llvmModule ->
            let root =
                Path.Combine(Path.GetTempPath(), "buk-object-" + Guid.NewGuid().ToString("N"))

            let path = Path.Combine(root, "module.obj")
            Directory.CreateDirectory root |> ignore
            let target = LLVMTargetRef.GetTargetFromTriple unit.Abi.Target.Triple

            let machine =
                target.CreateTargetMachine(
                    unit.Abi.Target.Triple,
                    "generic",
                    "",
                    LLVMCodeGenOptLevel.LLVMCodeGenLevelDefault,
                    LLVMRelocMode.LLVMRelocDefault,
                    LLVMCodeModel.LLVMCodeModelDefault
                )

            try
                machine.EmitToFile(llvmModule, path, LLVMCodeGenFileType.LLVMObjectFile)

                Ok
                    { LlvmText = llvmModule.PrintToString()
                      ObjectBytes = File.ReadAllBytes path }
            finally
                LLVM.DisposeTargetMachine machine

                let tempPrefix =
                    Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)
                    + string Path.DirectorySeparatorChar

                let resolved = Path.GetFullPath root

                if
                    resolved.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(resolved).StartsWith("buk-object-", StringComparison.Ordinal)
                then
                    Directory.Delete(resolved, true))

    let emitObject unit = emitObjectWith Map.empty true unit

    let emitLibraryObject functionSymbols unit =
        emitObjectWith functionSymbols false unit
