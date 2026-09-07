namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

module internal LlvmLowering =
    type private StructuredOutcomeShape =
        { TypeId: TypeId
          CompletedCase: CaseId
          CompletedField: FieldId
          FailedCase: CaseId
          FailedField: FieldId
          FailureType: TypeId
          PanickedCase: CaseId
          PanickedField: FieldId
          PanicReportType: TypeId }

    type private StructuredScopeShape =
        { ResultType: TypeId
          RepresentationType: TypeId
          RepresentationField: FieldId
          EventType: TypeId
          BodyEventCase: CaseId
          BodyEventField: FieldId
          ChildEventCase: CaseId
          ChildEventField: FieldId
          ChildRecordType: TypeId
          ChildIndexField: FieldId
          ChildOutcomeField: FieldId
          RejectedEventCase: CaseId
          RejectedEventField: FieldId
          RejectedRecordType: TypeId
          RejectedIndexField: FieldId
          RejectedErrorField: FieldId
          StartErrorType: TypeId
          AllocationErrorCase: CaseId
          AllocationErrorField: FieldId
          PlatformErrorCase: CaseId
          PlatformErrorField: FieldId
          ScopeType: TypeId
          ScopeCapacityField: FieldId
          ScopeAcceptedField: FieldId
          ScopeStateField: FieldId
          Outcome: StructuredOutcomeShape }

    type private StructuredChildShape =
        { SpawnType: TypeId
          StartedCase: CaseId
          NotStartedCase: CaseId
          NotStartedField: FieldId
          NotStartedType: TypeId
          NotStartedWorkField: FieldId
          NotStartedErrorField: FieldId
          CapacityCase: CaseId
          CapacityField: FieldId
          CapacityType: TypeId
          CapacityWorkField: FieldId }

    let private initialization =
        lazy
            LLVM.InitializeX86TargetInfo()
            LLVM.InitializeX86Target()
            LLVM.InitializeX86TargetMC()
            LLVM.InitializeX86AsmPrinter()

    let internal withModule
        functionSymbols
        emitStartup
        (providedAsyncAbiAnchor: string option)
        (requiredAsyncAbiAnchors: string list)
        unit
        action
        =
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

                    let providedNativeThreadAbiAnchor =
                        unit.Abi.NativeThread
                        |> Option.map (fun plan -> "__buk_native_thread_abi_" + plan.AbiDigest)

                    unit.Abi.NativeThread
                    |> Option.iter (fun plan ->
                        let mutable identity =
                            llvmModule.AddGlobal(context.Int8Type, "__buk_native_thread_abi_" + plan.AbiDigest)

                        identity.IsGlobalConstant <- true
                        identity.Initializer <- LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false))

                    providedAsyncAbiAnchor
                    |> Option.iter (fun symbol ->
                        let mutable asyncAbiAnchor = llvmModule.AddGlobal(context.Int8Type, symbol)
                        asyncAbiAnchor.IsGlobalConstant <- true
                        asyncAbiAnchor.Initializer <- LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false))

                    let requiredAsyncAbiAnchors =
                        requiredAsyncAbiAnchors
                        |> List.filter (fun required ->
                            providedAsyncAbiAnchor <> Some required
                            && providedNativeThreadAbiAnchor <> Some required)
                        |> List.distinct

                    if not requiredAsyncAbiAnchors.IsEmpty then
                        let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)

                        let required =
                            requiredAsyncAbiAnchors
                            |> List.map (fun symbol -> llvmModule.AddGlobal(context.Int8Type, symbol))
                            |> List.toArray

                        let requirementType = LLVMTypeRef.CreateArray2(pointerType, uint64 required.Length)

                        let mutable requirements =
                            llvmModule.AddGlobal(requirementType, "__buk_abi_requirements")

                        requirements.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                        requirements.IsGlobalConstant <- true
                        requirements.Initializer <- LLVMValueRef.CreateConstArray(pointerType, required)

                        let usedType = LLVMTypeRef.CreateArray2(pointerType, 1UL)
                        let mutable used = llvmModule.AddGlobal(usedType, "llvm.used")
                        used.Linkage <- LLVMLinkage.LLVMAppendingLinkage
                        used.Section <- "llvm.metadata"
                        used.Initializer <- LLVMValueRef.CreateConstArray(pointerType, [| requirements |])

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

                    let cleanupTargets =
                        Seq.append
                            (mir.Functions
                             |> Seq.choose (fun function' ->
                                 if function'.IsCleanup then
                                     function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                                 else
                                     None))
                            (mir.ImportedFunctions
                             |> Seq.choose (fun function' ->
                                 if function'.IsCleanup then
                                     function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                                 else
                                     None))
                        |> Map.ofSeq

                    let cleanupChildren typeId =
                        match Map.tryFind typeId mirTypes with
                        | Some { Kind = MirBox payload }
                        | Some { Kind = MirList payload }
                        | Some { Kind = MirOwnedArray payload }
                        | Some { Kind = MirSmallList(payload, _, _) } -> [ payload ]
                        | Some definition ->
                            definition.Fields @ (definition.Cases |> List.collect _.Fields)
                            |> List.map _.Type
                        | None ->
                            Map.tryFind typeId fixedArrays
                            |> Option.map (fun array -> [ array.ElementTypeId ])
                            |> Option.defaultValue []

                    let cleanupTypeIds =
                        Set.union (mirTypes |> Map.keys |> Set.ofSeq) (fixedArrays |> Map.keys |> Set.ofSeq)

                    let cleanupPending = Dictionary<TypeId, int>()
                    let cleanupDependents = Dictionary<TypeId, ResizeArray<TypeId>>()

                    for typeId in cleanupTypeIds do
                        let dependencies =
                            cleanupChildren typeId |> List.filter cleanupTypeIds.Contains |> List.distinct

                        cleanupPending[typeId] <- dependencies.Length

                        for dependency in dependencies do
                            match cleanupDependents.TryGetValue dependency with
                            | true, values -> values.Add typeId
                            | false, _ -> cleanupDependents[dependency] <- ResizeArray([ typeId ])

                    let cleanupDepths = Dictionary<TypeId, int>()

                    let cleanupWork =
                        Queue<TypeId>(
                            cleanupPending
                            |> Seq.choose (fun entry -> if entry.Value = 0 then Some entry.Key else None)
                        )

                    while cleanupWork.Count > 0 do
                        let typeId = cleanupWork.Dequeue()
                        let depth = max 1 (cleanupDepths.GetValueOrDefault typeId)
                        cleanupDepths[typeId] <- depth

                        if depth > 512 then
                            invalidOp "LLVM003 value cleanup nesting exceeds the admitted backend depth"

                        match cleanupDependents.TryGetValue typeId with
                        | true, dependents ->
                            for dependent in dependents do
                                cleanupDepths[dependent] <- max (cleanupDepths.GetValueOrDefault dependent) (depth + 1)
                                cleanupPending[dependent] <- cleanupPending[dependent] - 1

                                if cleanupPending[dependent] = 0 then
                                    cleanupWork.Enqueue dependent
                        | false, _ -> ()

                    if cleanupDepths.Count <> cleanupTypeIds.Count then
                        invalidOp "LLVM003 recursive value cleanup graph"

                    let propagateCleanupFacts (seeds: seq<TypeId>) =
                        let facts = HashSet<TypeId>(seeds)
                        let pending = Queue<TypeId>(facts)

                        while pending.Count > 0 do
                            match cleanupDependents.TryGetValue(pending.Dequeue()) with
                            | true, dependents ->
                                for dependent in dependents do
                                    if facts.Add dependent then
                                        pending.Enqueue dependent
                            | false, _ -> ()

                        facts

                    let storageRoots =
                        mir.Types
                        |> List.choose (fun definition ->
                            match definition.Kind with
                            | MirBox _
                            | MirList _
                            | MirOwnedArray _ -> Some definition.TypeId
                            | _ -> None)

                    let storageTypes = propagateCleanupFacts storageRoots

                    let dischargeTypes =
                        propagateCleanupFacts (Seq.append storageRoots (cleanupTargets |> Map.keys))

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

                    let cIntegerType scalar =
                        match Buk.Semantics.Ffi.scalarLayout unit.Abi.Target scalar with
                        | Ok { CSize = 2 } -> context.Int16Type
                        | Ok { CSize = 4 } -> context.Int32Type
                        | Ok { CSize = 8 } -> context.Int64Type
                        | Ok layout -> invalidOp $"unsupported C integer width {layout.CSize}"
                        | Error error -> invalidOp error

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
                        elif type' = unit.Builtins.CShort || type' = unit.Builtins.CUShort then
                            context.Int16Type
                        elif type' = unit.Builtins.CInt || type' = unit.Builtins.CUInt then
                            context.Int32Type
                        elif type' = unit.Builtins.CLong then
                            cIntegerType Buk.Semantics.CScalar.CLong
                        elif type' = unit.Builtins.CULong then
                            cIntegerType Buk.Semantics.CScalar.CULong
                        elif type' = unit.Builtins.CWChar then
                            cIntegerType Buk.Semantics.CScalar.CWChar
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
                            | PlannedAddress _ -> LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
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
                    let processArguments = unit.Abi.ProcessArguments

                    let mutable processArgumentCount =
                        llvmModule.AddGlobal(context.Int64Type, processArguments.CountSymbol)

                    let mutable processArgumentValues =
                        llvmModule.AddGlobal(pointerType, processArguments.ValuesSymbol)

                    if emitStartup then
                        processArgumentCount.Initializer <- LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)
                        processArgumentValues.Initializer <- LLVMValueRef.CreateConstNull(pointerType)

                    let nativeLengthType =
                        LLVMTypeRef.CreateFunction(
                            (if processArguments.LengthBits = 32 then
                                 context.Int32Type
                             else
                                 context.Int64Type),
                            [| pointerType |],
                            false
                        )

                    let nativeLength =
                        llvmModule.AddFunction(processArguments.LengthSymbol, nativeLengthType)

                    let acquireArguments =
                        match processArguments.Acquisition with
                        | NativeEntryArguments -> None
                        | WindowsCommandLine(get, parse, free) ->
                            let getType = LLVMTypeRef.CreateFunction(pointerType, Array.empty, false)

                            let parseType =
                                LLVMTypeRef.CreateFunction(pointerType, [| pointerType; pointerType |], false)

                            let freeType = LLVMTypeRef.CreateFunction(pointerType, [| pointerType |], false)

                            Some(
                                getType,
                                llvmModule.AddFunction(get, getType),
                                parseType,
                                llvmModule.AddFunction(parse, parseType),
                                freeType,
                                llvmModule.AddFunction(free, freeType)
                            )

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

                        let released =
                            builder.BuildCall2(
                                heapFreeType,
                                heapFree,
                                (if windowsTarget then
                                     [| heap; flags; backing |]
                                 else
                                     [| backing |]),
                                (if windowsTarget then "heap_released" else "")
                            )

                        if windowsTarget then
                            let succeeded =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "heap_free_succeeded")

                            let failed =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "heap_free_failed")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    released,
                                    LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                                    "heap_free_accepted"
                                ),
                                succeeded,
                                failed
                            )
                            |> ignore

                            builder.PositionAtEnd failed
                            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                            builder.BuildUnreachable() |> ignore
                            builder.PositionAtEnd succeeded


                    let zero32 = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)
                    let zero1 = LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false)
                    let zero64 = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

                    let allocatorAllocateType =
                        LLVMTypeRef.CreateFunction(pointerType, [| context.Int64Type; context.Int64Type |], false)

                    let allocatorResizeType =
                        LLVMTypeRef.CreateFunction(
                            pointerType,
                            [| context.Int64Type; pointerType; context.Int64Type |],
                            false
                        )

                    let allocatorReclaimType =
                        LLVMTypeRef.CreateFunction(context.Int1Type, [| context.Int64Type; pointerType |], false)

                    let mutable systemAllocate =
                        llvmModule.AddFunction("buk_system_allocator_allocate", allocatorAllocateType)

                    let mutable systemResize =
                        llvmModule.AddFunction("buk_system_allocator_resize", allocatorResizeType)

                    let mutable systemReclaim =
                        llvmModule.AddFunction("buk_system_allocator_reclaim", allocatorReclaimType)

                    systemAllocate.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                    systemResize.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                    systemReclaim.Linkage <- LLVMLinkage.LLVMPrivateLinkage

                    // Allocator keeps the provider table address and its opaque context in its two words.
                    // The leading ABI word authenticates the table shape without selecting System: every
                    // admitted provider implements this exact operation contract and owns its own context.
                    let allocatorProviderType =
                        context.GetStructType([| context.Int64Type; pointerType; pointerType; pointerType |], false)

                    let mutable systemProvider =
                        llvmModule.AddGlobal(allocatorProviderType, "buk_system_allocator_provider")

                    systemProvider.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                    systemProvider.IsGlobalConstant <- true

                    systemProvider.Initializer <-
                        LLVMValueRef.CreateConstNamedStruct(
                            allocatorProviderType,
                            [| LLVMValueRef.CreateConstInt(context.Int64Type, system.ProviderWord, false)
                               systemAllocate
                               systemResize
                               systemReclaim |]
                        )

                    let authenticatedAllocatorProvider provider contextWord prefix =
                        let accepted =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_authenticated")

                        let rejected =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_rejected")

                        builder.BuildCondBr(
                            builder.BuildAnd(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    provider,
                                    zero64,
                                    $"{prefix}_allocator_provider_present"
                                ),
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    contextWord,
                                    zero64,
                                    $"{prefix}_allocator_context_valid"
                                ),
                                $"{prefix}_allocator_valid"
                            ),
                            accepted,
                            rejected
                        )
                        |> ignore

                        builder.PositionAtEnd rejected
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd accepted

                        let table =
                            builder.BuildIntToPtr(provider, pointerType, $"{prefix}_allocator_provider")

                        let abi =
                            builder.BuildLoad2(
                                context.Int64Type,
                                builder.BuildStructGEP2(
                                    allocatorProviderType,
                                    table,
                                    0u,
                                    $"{prefix}_allocator_abi_address"
                                ),
                                $"{prefix}_allocator_abi"
                            )

                        let valid =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_abi_valid")

                        let invalid =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_abi_invalid")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                abi,
                                LLVMValueRef.CreateConstInt(context.Int64Type, system.ProviderWord, false),
                                $"{prefix}_allocator_abi_matches"
                            ),
                            valid,
                            invalid
                        )
                        |> ignore

                        builder.PositionAtEnd invalid
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd valid
                        table

                    let allocatorOperation table index prefix =
                        let operation =
                            builder.BuildLoad2(
                                pointerType,
                                builder.BuildStructGEP2(
                                    allocatorProviderType,
                                    table,
                                    index,
                                    $"{prefix}_allocator_operation_address"
                                ),
                                $"{prefix}_allocator_operation"
                            )

                        let present =
                            context.AppendBasicBlock(
                                builder.InsertBlock.Parent,
                                $"{prefix}_allocator_operation_present"
                            )

                        let missing =
                            context.AppendBasicBlock(
                                builder.InsertBlock.Parent,
                                $"{prefix}_allocator_operation_missing"
                            )

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                operation,
                                LLVMValueRef.CreateConstNull(pointerType),
                                $"{prefix}_allocator_operation_valid"
                            ),
                            present,
                            missing
                        )
                        |> ignore

                        builder.PositionAtEnd missing
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd present
                        operation

                    let allocatorAllocate provider contextWord bytes prefix =
                        let table = authenticatedAllocatorProvider provider contextWord prefix

                        builder.BuildCall2(
                            allocatorAllocateType,
                            allocatorOperation table 1u prefix,
                            [| contextWord; bytes |],
                            $"{prefix}_backing"
                        )

                    let allocatorResize provider contextWord backing bytes prefix =
                        let table = authenticatedAllocatorProvider provider contextWord prefix

                        builder.BuildCall2(
                            allocatorResizeType,
                            allocatorOperation table 2u prefix,
                            [| contextWord; backing; bytes |],
                            $"{prefix}_resized"
                        )

                    let allocatorReclaim provider contextWord backing prefix =
                        let table = authenticatedAllocatorProvider provider contextWord prefix

                        let reclaimed =
                            builder.BuildCall2(
                                allocatorReclaimType,
                                allocatorOperation table 3u prefix,
                                [| contextWord; backing |],
                                $"{prefix}_reclaimed"
                            )

                        let complete =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_reclaim_complete")

                        let failed =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_reclaim_failed")

                        builder.BuildCondBr(reclaimed, complete, failed) |> ignore
                        builder.PositionAtEnd failed
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd complete

                    let ownsStorage (_: Set<TypeId>) (typeId: TypeId) = storageTypes.Contains typeId

                    let cleanupTarget typeId = Map.tryFind typeId cleanupTargets

                    let needsDischarge (_: Set<TypeId>) (typeId: TypeId) = dischargeTypes.Contains typeId

                    let mutable cleanupEmissionWork = 0

                    let reclaimValueWith requiresChild dischargeChild typeId (value: LLVMValueRef) =
                        cleanupEmissionWork <- cleanupEmissionWork + 1

                        if cleanupEmissionWork > 16384 then
                            invalidOp "LLVM003 value cleanup emission exceeds the admitted backend work"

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

                            if requiresChild payload then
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

                                    dischargeChild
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

                                    dischargeChild
                                        payload
                                        (builder.BuildLoad2(llvmType payload, typedBacking, "reclaim_payload_value"))

                            let providerIndex, contextIndex = if isList then 3u, 4u else 1u, 2u
                            let provider = builder.BuildExtractValue(value, providerIndex, "reclaim_provider")
                            let contextWord = builder.BuildExtractValue(value, contextIndex, "reclaim_context")
                            allocatorReclaim provider contextWord backing "reclaim"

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

                                dischargeChild payload element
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
                        | Some { Kind = MirSmallList(payload, storageType, capacity) } when requiresChild payload ->
                            reclaimInline
                                payload
                                storageType
                                capacity
                                (builder.BuildExtractValue(value, 1u, "reclaim_inline_count"))
                                (builder.BuildExtractValue(value, 0u, "reclaim_inline_owner_storage"))
                        | Some { Kind = MirStruct; Fields = fields }
                        | Some { Kind = MirTuple _; Fields = fields }
                        | Some { Kind = MirOpaque _; Fields = fields } ->
                            fields
                            |> List.iter (fun field ->
                                if requiresChild field.Type then
                                    dischargeChild
                                        field.Type
                                        (builder.BuildExtractValue(value, fieldIndexes[field.FieldId], "reclaim_field")))
                        | Some { Kind = MirUnion; Cases = unionCases } ->
                            let relevant =
                                unionCases
                                |> List.filter (fun case ->
                                    case.Fields |> List.exists (fun field -> requiresChild field.Type))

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
                                        if requiresChild field.Type then
                                            dischargeChild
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
                            | Some array when requiresChild array.ElementTypeId ->
                                reclaimInline
                                    array.ElementTypeId
                                    typeId
                                    array.Length
                                    (LLVMValueRef.CreateConstInt(context.Int64Type, array.Length, false))
                                    value
                            | _ -> ()

                    let rec reclaimValue typeId value =
                        reclaimValueWith (ownsStorage Set.empty) reclaimValue typeId value

                    let rec dischargeOwnedValue typeId value =
                        match cleanupTarget typeId with
                        | Some target ->
                            let targetFunction, targetType = functions[target]
                            builder.BuildCall2(targetType, targetFunction, [| value |], "") |> ignore
                        | None when needsDischarge Set.empty typeId ->
                            reclaimValueWith (needsDischarge Set.empty) dischargeOwnedValue typeId value
                        | None -> ()

                    let unsignedChecked intrinsicName left right prefix =
                        let resultType =
                            context.GetStructType([| context.Int64Type; context.Int1Type |], false)

                        let functionType =
                            LLVMTypeRef.CreateFunction(resultType, [| context.Int64Type; context.Int64Type |], false)

                        let intrinsic =
                            match overflowIntrinsics.TryGetValue intrinsicName with
                            | true, (value, existingType) ->
                                if existingType <> functionType then
                                    invalidOp $"LLVM overflow intrinsic '{intrinsicName}' has conflicting types"

                                value
                            | false, _ ->
                                let value = llvmModule.AddFunction(intrinsicName, functionType)
                                overflowIntrinsics.Add(intrinsicName, (value, functionType))
                                value

                        let outcome =
                            builder.BuildCall2(functionType, intrinsic, [| left; right |], $"{prefix}_checked")

                        builder.BuildExtractValue(outcome, 0u, $"{prefix}_value"),
                        builder.BuildExtractValue(outcome, 1u, $"{prefix}_overflow")

                    let incrementSystemOutstanding outstandingAddress prefix =
                        let count =
                            builder.BuildLoad2(context.Int64Type, outstandingAddress, $"{prefix}_allocator_outstanding")

                        let next, overflow =
                            unsignedChecked
                                "llvm.uadd.with.overflow.i64"
                                count
                                (LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false))
                                $"{prefix}_allocator_outstanding"

                        let counted =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_incremented")

                        let unbalanced =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_overflow")

                        builder.BuildCondBr(overflow, unbalanced, counted) |> ignore
                        builder.PositionAtEnd unbalanced
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd counted
                        builder.BuildStore(next, outstandingAddress) |> ignore

                    let freeSystemBacking heap outstandingAddress backing prefix =
                        let count =
                            builder.BuildLoad2(context.Int64Type, outstandingAddress, $"{prefix}_allocator_outstanding")

                        let counted =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_counted")

                        let unbalanced =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_unbalanced")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                count,
                                zero64,
                                $"{prefix}_allocator_has_outstanding"
                            ),
                            counted,
                            unbalanced
                        )
                        |> ignore

                        builder.PositionAtEnd unbalanced
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd counted

                        freeHeap heap backing

                        builder.BuildStore(
                            builder.BuildSub(
                                count,
                                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                $"{prefix}_allocator_outstanding_next"
                            ),
                            outstandingAddress
                        )
                        |> ignore

                    let systemAllocatorContext (contextWord: LLVMValueRef) prefix =
                        let allocatorContext =
                            builder.BuildIntToPtr(contextWord, systemContextPointerType, $"{prefix}_context")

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

                        let outstandingAddress =
                            builder.BuildStructGEP2(
                                systemContextType,
                                allocatorContext,
                                1u,
                                $"{prefix}_outstanding_address"
                            )

                        heap, outstandingAddress

                    // System is one provider implementation of the generic operation-table ABI. Its
                    // accounting remains private to its context; callers preserve provider/context words.
                    if usesSystemAllocator then
                        let systemAllocateEntry = context.AppendBasicBlock(systemAllocate, "entry")
                        builder.PositionAtEnd systemAllocateEntry

                        let systemAllocateHeap, systemAllocateOutstanding =
                            systemAllocatorContext (systemAllocate.GetParam(0u)) "system_allocate"

                        let systemBacking =
                            allocateHeap systemAllocateHeap (systemAllocate.GetParam(1u)) "system_allocate_backing"

                        let systemAllocateCounted = context.AppendBasicBlock(systemAllocate, "counted")
                        let systemAllocateRejected = context.AppendBasicBlock(systemAllocate, "rejected")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                systemBacking,
                                LLVMValueRef.CreateConstNull(pointerType),
                                "system_allocate_succeeded"
                            ),
                            systemAllocateCounted,
                            systemAllocateRejected
                        )
                        |> ignore

                        builder.PositionAtEnd systemAllocateCounted
                        incrementSystemOutstanding systemAllocateOutstanding "system_allocate"
                        builder.BuildRet(systemBacking) |> ignore
                        builder.PositionAtEnd systemAllocateRejected
                        builder.BuildRet(systemBacking) |> ignore

                        let systemResizeEntry = context.AppendBasicBlock(systemResize, "entry")
                        builder.PositionAtEnd systemResizeEntry

                        let systemResizeHeap, systemResizeOutstanding =
                            systemAllocatorContext (systemResize.GetParam(0u)) "system_resize"

                        let systemResizeExisting = context.AppendBasicBlock(systemResize, "existing")
                        let systemResizeMissing = context.AppendBasicBlock(systemResize, "missing")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                systemResize.GetParam(1u),
                                LLVMValueRef.CreateConstNull(pointerType),
                                "system_resize_has_backing"
                            ),
                            systemResizeExisting,
                            systemResizeMissing
                        )
                        |> ignore

                        builder.PositionAtEnd systemResizeExisting

                        builder.BuildRet(
                            resizeHeap
                                systemResizeHeap
                                (systemResize.GetParam(1u))
                                (systemResize.GetParam(2u))
                                "system_resize_backing"
                        )
                        |> ignore

                        builder.PositionAtEnd systemResizeMissing

                        let systemResizeAllocated =
                            allocateHeap systemResizeHeap (systemResize.GetParam(2u)) "system_resize_allocated"

                        let systemResizeCounted = context.AppendBasicBlock(systemResize, "allocated")
                        let systemResizeRejected = context.AppendBasicBlock(systemResize, "rejected")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                systemResizeAllocated,
                                LLVMValueRef.CreateConstNull(pointerType),
                                "system_resize_allocate_succeeded"
                            ),
                            systemResizeCounted,
                            systemResizeRejected
                        )
                        |> ignore

                        builder.PositionAtEnd systemResizeCounted
                        incrementSystemOutstanding systemResizeOutstanding "system_resize_allocate"
                        builder.BuildRet(systemResizeAllocated) |> ignore
                        builder.PositionAtEnd systemResizeRejected
                        builder.BuildRet(systemResizeAllocated) |> ignore

                        let systemReclaimEntry = context.AppendBasicBlock(systemReclaim, "entry")
                        builder.PositionAtEnd systemReclaimEntry

                        let systemReclaimHeap, systemReclaimOutstanding =
                            systemAllocatorContext (systemReclaim.GetParam(0u)) "system_reclaim"

                        freeSystemBacking
                            systemReclaimHeap
                            systemReclaimOutstanding
                            (systemReclaim.GetParam(1u))
                            "system_reclaim"

                        builder.BuildRet(LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false))
                        |> ignore
                    else
                        builder.PositionAtEnd(context.AppendBasicBlock(systemAllocate, "entry"))
                        builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore
                        builder.PositionAtEnd(context.AppendBasicBlock(systemResize, "entry"))
                        builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore
                        builder.PositionAtEnd(context.AppendBasicBlock(systemReclaim, "entry"))

                        builder.BuildRet(LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false))
                        |> ignore

                    let sizeOf typeId =
                        let cScalarSize scalar =
                            Buk.Semantics.Ffi.scalarLayout unit.Abi.Target scalar
                            |> Result.map (fun layout -> uint64 layout.CSize)
                            |> Result.defaultWith invalidOp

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
                            cScalarSize Buk.Semantics.CScalar.CLong
                        elif typeId = unit.Builtins.CULong then
                            cScalarSize Buk.Semantics.CScalar.CULong
                        elif typeId = unit.Builtins.CWChar then
                            cScalarSize Buk.Semantics.CScalar.CWChar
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

                    let interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' -> interface'.InterfaceId, interface')
                        |> Map.ofList

                    let erasedInterfaces =
                        mir.ErasedInterfaces
                        |> List.map (fun erased -> erased.TypeId, erased)
                        |> Map.ofList

                    let localFunctions =
                        mir.Functions
                        |> List.map (fun function' -> function'.FunctionId, function')
                        |> Map.ofList

                    let importedFunctions =
                        mir.ImportedFunctions
                        |> List.map (fun function' -> function'.FunctionId, function')
                        |> Map.ofList

                    let execution target =
                        Map.tryFind target localFunctions
                        |> Option.map _.Execution
                        |> Option.orElseWith (fun () -> Map.tryFind target importedFunctions |> Option.map _.Execution)
                        |> Option.defaultWith (fun () ->
                            invalidOp $"missing execution contract for function #{FunctionId.value target}")

                    let rec runtimePhysicalType =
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
                                       |> List.map (fun alternative ->
                                           LLVMTypeRef.CreateArray2(runtimePhysicalType alternative, 0UL)) |],
                                false
                            )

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

                    let runtimeHeaderIndex role =
                        unit.Runtime.Header |> List.find (_.Role >> (=) role) |> _.Field.Index

                    let runtimeSchedulerIndex role =
                        unit.Runtime.Scheduler |> List.find (_.Role >> (=) role) |> _.Field.Index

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

                    let asyncState functionId blockId =
                        unit.Runtime.AsyncFunctions[functionId].States
                        |> List.find (fun state -> state.Role = LogicalState blockId)
                        |> _.Encoding

                    let asyncInitialState functionId =
                        unit.Runtime.AsyncFunctions[functionId].States
                        |> List.find (_.Role >> (=) PrimitiveInitialState)
                        |> _.Encoding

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
                                | RetainedLocal local ->
                                    asyncLocalIndexes.Add((function'.FunctionId, local), field.Field.Index)
                                | ClosureEnvironment(block, instructionIndex) ->
                                    asyncClosureIndexes.Add(
                                        (function'.FunctionId, block, instructionIndex),
                                        field.Field.Index
                                    )
                                | ResultArea -> ()

                                fields.Add(runtimePhysicalType field.Field.Type)

                            plan.SuspensionEdges
                            |> List.iter (fun edge ->
                                asyncAwaitPoints[(function'.FunctionId, edge.InvokeBlock)] <- edge.SuspensionPoint)

                            plan.ResultSlots
                            |> List.iter (fun slot ->
                                asyncInvokeIndexes.Add(
                                    (function'.FunctionId, slot.Block),
                                    (slot.FieldIndex, slot.FieldIndex)
                                ))

                            frameType.StructSetBody(fields.ToArray(), false)
                            asyncFrameTypes.Add(function'.FunctionId, frameType)

                    let runtimeValueId (RuntimeProgramValueId value) = value
                    let runtimeBlockId (RuntimeProgramBlockId value) = value

                    let runtimeProgramFunctions =
                        Dictionary<RuntimeProgramRole, LLVMTypeRef * LLVMValueRef>()

                    let emitRuntimeProgram (name: string) (program: RuntimeProgram) =
                        let functionType =
                            LLVMTypeRef.CreateFunction(
                                runtimePhysicalType program.Result,
                                program.Inputs |> List.map (snd >> runtimePhysicalType) |> List.toArray,
                                false
                            )

                        let mutable functionValue: LLVMValueRef = llvmModule.AddFunction(name, functionType)
                        functionValue.Linkage <- LLVMLinkage.LLVMPrivateLinkage

                        let blocks =
                            program.ProgramBlocks
                            |> List.map (fun block ->
                                block.Id, context.AppendBasicBlock(functionValue, $"block_{runtimeBlockId block.Id}"))
                            |> Map.ofList

                        let values = Dictionary<RuntimeProgramValueId, LLVMValueRef>()
                        let scratch = Dictionary<int, LLVMValueRef>()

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
                                        (LLVMValueRef.CreateConstInt(
                                            context.Int1Type,
                                            (if constant then 1UL else 0UL),
                                            false
                                        ))
                                | ConstantI32(result, constant) ->
                                    define
                                        result
                                        (LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 constant), false))
                                | ConstantSemanticI32(result, typeId, constant) ->
                                    let value =
                                        LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 constant), false)

                                    match Map.tryFind typeId mirTypes with
                                    | Some { Kind = MirOpaque representation } when representation = unit.Builtins.I32 ->
                                        builder.BuildInsertValue(
                                            (llvmType typeId).Undef,
                                            value,
                                            0u,
                                            "runtime_program_semantic_i32"
                                        )
                                        |> define result
                                    | _ -> define result value
                                | ConstantU64(result, constant) ->
                                    define result (LLVMValueRef.CreateConstInt(context.Int64Type, constant, false))
                                | ConstantByte(result, constant) ->
                                    define
                                        result
                                        (LLVMValueRef.CreateConstInt(context.Int8Type, uint64 constant, false))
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
                                | Store(location, stored) ->
                                    builder.BuildStore(value stored, locationAddress location) |> ignore
                                | CheckedAddU64(result, overflow, left, right) ->
                                    let produced, overflowed =
                                        unsignedChecked
                                            "llvm.uadd.with.overflow.i64"
                                            (value left)
                                            (value right)
                                            "runtime_program_add"

                                    define result produced
                                    define overflow overflowed
                                | CheckedMultiplyU64(result, overflow, left, right) ->
                                    let produced, overflowed =
                                        unsignedChecked
                                            "llvm.umul.with.overflow.i64"
                                            (value left)
                                            (value right)
                                            "runtime_program_multiply"

                                    define result produced
                                    define overflow overflowed
                                | AddU64(result, left, right) ->
                                    define result (builder.BuildAdd(value left, value right, "runtime_program_add"))
                                | MultiplyU64(result, left, right) ->
                                    define
                                        result
                                        (builder.BuildMul(value left, value right, "runtime_program_multiply"))
                                | SubtractU64(result, left, right) ->
                                    define
                                        result
                                        (builder.BuildSub(value left, value right, "runtime_program_subtract"))
                                | DivideU64(result, left, right) ->
                                    define result (builder.BuildUDiv(value left, value right, "runtime_program_divide"))
                                | RemainderU64(result, left, right) ->
                                    define
                                        result
                                        (builder.BuildURem(value left, value right, "runtime_program_remainder"))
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
                                        (builder.BuildPtrToInt(
                                            value pointer,
                                            context.Int64Type,
                                            "runtime_program_pointer_word"
                                        ))
                                | U64ToPointer(result, word) ->
                                    define
                                        result
                                        (builder.BuildIntToPtr(value word, pointerType, "runtime_program_pointer"))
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
                                        builder.BuildPtrToInt(
                                            value pointer,
                                            context.Int64Type,
                                            "runtime_program_align_word"
                                        )

                                    let aligned =
                                        builder.BuildAnd(
                                            builder.BuildAdd(
                                                word,
                                                LLVMValueRef.CreateConstInt(
                                                    context.Int64Type,
                                                    uint64 (alignment - 1),
                                                    false
                                                ),
                                                "runtime_program_align_sum"
                                            ),
                                            LLVMValueRef.CreateConstInt(
                                                context.Int64Type,
                                                ~~~(uint64 (alignment - 1)),
                                                false
                                            ),
                                            "runtime_program_aligned_word"
                                        )

                                    define
                                        result
                                        (builder.BuildIntToPtr(aligned, pointerType, "runtime_program_aligned_pointer"))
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
                                        (allocatorAllocate provider contextWord (value bytes) "runtime_program")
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

                                    allocatorReclaim provider contextWord (value backing) "runtime_program"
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
                                        |> Option.defaultWith (fun () ->
                                            invalidOp "continuation start outside host program")

                                    let initializerType =
                                        List.zip hostPlan.BodyParameterModes hostPlan.BodyParameterTypes
                                        |> List.map (fun (mode, typeId) ->
                                            if mode = Change then
                                                RuntimePointer
                                            else
                                                RuntimeValue typeId)
                                        |> RuntimePlan.entryAbi
                                        |> fun entryAbi ->
                                            LLVMTypeRef.CreateFunction(
                                                runtimePhysicalType entryAbi.InitializerResult,
                                                entryAbi.InitializerParameters
                                                |> List.map runtimePhysicalType
                                                |> List.toArray,
                                                false
                                            )

                                    define
                                        result
                                        (builder.BuildCall2(
                                            initializerType,
                                            builder.BuildPointerCast(
                                                value initializer,
                                                pointerType,
                                                "runtime_program_initializer"
                                            ),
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
                                    let tagged =
                                        builder.BuildInsertValue(
                                            (llvmType typeId).Undef,
                                            LLVMValueRef.CreateConstInt(
                                                context.Int32Type,
                                                uint64 (uint32 caseTags[caseId]),
                                                false
                                            ),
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
                                        (builder.BuildInsertValue(
                                            tagged,
                                            value payload,
                                            index,
                                            "runtime_program_exit_payload"
                                        ))
                                | InvokeBodyDischarge(discharge, body) ->
                                    let hostPlan =
                                        runtimeHostPlan
                                        |> Option.defaultWith (fun () ->
                                            invalidOp "body discharge outside host program")

                                    let contract =
                                        match mirTypes[hostPlan.BodyDischargeType].Kind with
                                        | MirCallable contract -> contract
                                        | _ -> invalidOp "verified runtime discharge is not callable"

                                    let callable = value discharge

                                    let target =
                                        builder.BuildExtractValue(callable, 0u, "runtime_program_discharge_target")

                                    let environment =
                                        builder.BuildExtractValue(callable, 1u, "runtime_program_discharge_environment")

                                    let dischargeType =
                                        LLVMTypeRef.CreateFunction(
                                            callableExitTypes[hostPlan.BodyDischargeType],
                                            [| yield pointerType
                                               yield!
                                                   List.zip contract.ParameterModes contract.ParameterTypes
                                                   |> List.map (fun (mode, typeId) ->
                                                       if mode = Change then pointerType else llvmType typeId) |],
                                            false
                                        )

                                    builder.BuildCall2(
                                        dischargeType,
                                        builder.BuildPointerCast(target, pointerType, "runtime_program_discharge"),
                                        [| environment; value body |],
                                        "runtime_program_discharged"
                                    )
                                    |> ignore

                            match block.Terminator with
                            | Jump target -> builder.BuildBr(Map.find target blocks) |> ignore
                            | Branch(condition, yes, no) ->
                                builder.BuildCondBr(value condition, Map.find yes blocks, Map.find no blocks)
                                |> ignore
                            | Switch(discriminant, cases, fallback) ->
                                let switch =
                                    builder.BuildSwitch(
                                        value discriminant,
                                        Map.find fallback blocks,
                                        uint32 cases.Length
                                    )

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

                    let plannedEnqueueType, plannedEnqueue =
                        emitRuntimeProgram "buk_runtime_program_enqueue" unit.Runtime.EnqueueProgram

                    runtimeProgramFunctions.Add(EnqueueProgram, (plannedEnqueueType, plannedEnqueue))

                    let plannedAllocateType, plannedAllocate =
                        emitRuntimeProgram "buk_runtime_program_allocate_frame" unit.Runtime.AllocateFrameProgram

                    runtimeProgramFunctions.Add(AllocateFrameProgram, (plannedAllocateType, plannedAllocate))

                    let plannedReleaseType, plannedRelease =
                        emitRuntimeProgram "buk_runtime_program_release_frame" unit.Runtime.ReleaseFrameProgram

                    runtimeProgramFunctions.Add(ReleaseFrameProgram, (plannedReleaseType, plannedRelease))

                    let plannedHosts =
                        unit.Runtime.RuntimeHosts
                        |> Map.map (fun functionId host ->
                            let functionType, functionValue =
                                emitRuntimeProgram
                                    $"buk_runtime_program_host_{FunctionId.value functionId}"
                                    host.Program

                            runtimeProgramFunctions.Add(host.Program.Role, (functionType, functionValue))
                            functionType, functionValue)

                    let asyncEnqueueType, asyncEnqueue = plannedEnqueueType, plannedEnqueue
                    let asyncAllocateType, asyncAllocate = plannedAllocateType, plannedAllocate
                    let asyncReleaseType, asyncRelease = plannedReleaseType, plannedRelease

                    let asyncRequestCancelType =
                        LLVMTypeRef.CreateFunction(
                            context.VoidType,
                            [| asyncSchedulerPointerType; pointerType |],
                            false
                        )

                    let mutable asyncRequestCancel =
                        llvmModule.AddFunction("buk_async_request_cancel", asyncRequestCancelType)

                    asyncRequestCancel.Linkage <- LLVMLinkage.LLVMPrivateLinkage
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

                    let cancelRequestHeaderField role (name: string) =
                        builder.BuildStructGEP2(asyncHeaderType, cancelRequestHeader, runtimeHeaderIndex role, name)

                    let alreadyRequested =
                        builder.BuildLoad2(
                            context.Int8Type,
                            cancelRequestHeaderField CancellationRequested "cancel_requested_address",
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
                        cancelRequestHeaderField CancellationRequested "cancel_requested_address"
                    )
                    |> ignore

                    let activeChild =
                        builder.BuildLoad2(
                            pointerType,
                            cancelRequestHeaderField ChildFrame "cancel_active_child_address",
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
                            cancelRequestHeaderField CancelEntry "cancel_function_address",
                            "cancel_function"
                        )

                    builder.BuildStore(cancelResume, cancelRequestHeaderField ResumeEntry "cancel_resume_address")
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
                        | Buk.Semantics.CAbiDirect classes when aggregate && classes |> List.forall ((=) "integer") ->
                            classes
                            |> List.mapi (fun index _ ->
                                min 8 (classification.Layout.CSize - index * 8)
                                |> (*) 8
                                |> uint32
                                |> context.GetIntType)
                            |> function
                                | [ lane ] -> lane
                                | lanes -> context.GetStructType(List.toArray lanes, false)
                        | Buk.Semantics.CAbiDirect _ -> llvmType typeId

                    for function' in mir.Functions do
                        let exportedPlan =
                            Map.tryFind function'.FunctionId foreignAbi
                            |> Option.filter (fun value -> value.NativeDependency.IsNone)

                        let functionType =
                            if function'.Execution = Buk.Semantics.Suspending then
                                let entryAbi = unit.Runtime.AsyncFunctions[function'.FunctionId].EntryAbi

                                LLVMTypeRef.CreateFunction(
                                    runtimePhysicalType entryAbi.ResumeResult,
                                    entryAbi.ResumeParameters |> List.map runtimePhysicalType |> List.toArray,
                                    false
                                )
                            else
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

                        let exportedSymbol = Map.tryFind function'.FunctionId functionSymbols

                        let symbol =
                            exportedSymbol
                            |> Option.defaultValue $"buk_fn_{FunctionId.value function'.FunctionId}"

                        let mutable functionValue = llvmModule.AddFunction(symbol, functionType)

                        if exportedSymbol.IsNone then
                            functionValue.Linkage <- LLVMLinkage.LLVMPrivateLinkage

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
                            if imported.Execution = Buk.Semantics.Suspending then
                                let entryAbi =
                                    List.zip imported.ParameterModes imported.ParameterTypes
                                    |> List.map (fun (mode, typeId) ->
                                        if mode = Change then
                                            RuntimePointer
                                        else
                                            RuntimeValue typeId)
                                    |> RuntimePlan.entryAbi

                                LLVMTypeRef.CreateFunction(
                                    runtimePhysicalType entryAbi.ResumeResult,
                                    entryAbi.ResumeParameters |> List.map runtimePhysicalType |> List.toArray,
                                    false
                                )
                            else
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

                    let asyncCompanionSymbol (symbol: string) (asyncAbiDigest: string) =
                        let bytes: byte array = System.Text.Encoding.UTF8.GetBytes symbol
                        let digest: byte array = System.Security.Cryptography.SHA256.HashData bytes

                        "__buk_async_init_"
                        + Convert.ToHexString(digest).ToLowerInvariant()
                        + "_"
                        + asyncAbiDigest

                    let asyncEntryAbi modes types =
                        List.zip modes types
                        |> List.map (fun (mode, typeId) ->
                            if mode = Change then
                                RuntimePointer
                            else
                                RuntimeValue typeId)
                        |> RuntimePlan.entryAbi

                    let asyncInitializerTypeFromPlan entryAbi =
                        LLVMTypeRef.CreateFunction(
                            runtimePhysicalType entryAbi.InitializerResult,
                            entryAbi.InitializerParameters |> List.map runtimePhysicalType |> List.toArray,
                            false
                        )

                    let asyncInitializerType modes types =
                        asyncEntryAbi modes types |> asyncInitializerTypeFromPlan

                    let declareAsyncInitializer functionId symbol asyncAbiDigest entryAbi privateLinkage =
                        let type' = asyncInitializerTypeFromPlan entryAbi

                        let mutable value =
                            llvmModule.AddFunction(asyncCompanionSymbol symbol asyncAbiDigest, type')

                        if privateLinkage then
                            value.Linkage <- LLVMLinkage.LLVMPrivateLinkage

                        asyncInitializerTypes.Add(functionId, type')
                        asyncInitializers.Add(functionId, value)

                    for function' in mir.Functions do
                        if function'.Execution = Buk.Semantics.Suspending then
                            let exportedSymbol = Map.tryFind function'.FunctionId functionSymbols

                            let symbol =
                                exportedSymbol
                                |> Option.defaultValue $"buk_fn_{FunctionId.value function'.FunctionId}"

                            declareAsyncInitializer
                                function'.FunctionId
                                symbol
                                unit.Runtime.AsyncFunctions[function'.FunctionId].AsyncAbiDigest
                                unit.Runtime.AsyncFunctions[function'.FunctionId].EntryAbi
                                exportedSymbol.IsNone

                            let cancelType =
                                let entryAbi = unit.Runtime.AsyncFunctions[function'.FunctionId].EntryAbi

                                LLVMTypeRef.CreateFunction(
                                    runtimePhysicalType entryAbi.CancelResult,
                                    entryAbi.CancelParameters |> List.map runtimePhysicalType |> List.toArray,
                                    false
                                )

                            let mutable cancel =
                                llvmModule.AddFunction(
                                    asyncCompanionSymbol
                                        symbol
                                        unit.Runtime.AsyncFunctions[function'.FunctionId].AsyncAbiDigest
                                    + "_cancel",
                                    cancelType
                                )

                            if exportedSymbol.IsNone then
                                cancel.Linkage <- LLVMLinkage.LLVMPrivateLinkage

                            asyncCancelFunctions.Add(function'.FunctionId, cancel)

                    for imported in mir.ImportedFunctions do
                        if imported.Execution = Buk.Semantics.Suspending then
                            declareAsyncInitializer
                                imported.FunctionId
                                imported.LinkName
                                (imported.AsyncAbiDigest
                                 |> Option.defaultWith (fun () ->
                                     invalidOp $"missing projected async ABI digest for '{imported.LinkName}'"))
                                (asyncEntryAbi imported.ParameterModes imported.ParameterTypes)
                                false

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
                                LLVMValueRef.CreateConstInt(
                                    context.Int64Type,
                                    asyncFrameSizes[function'.FunctionId],
                                    false
                                )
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
                                builder.BuildPointerCast(
                                    fst functions[function'.FunctionId],
                                    pointerType,
                                    "async_resume"
                                ),
                                headerField ResumeEntry "async_resume_address"
                            )
                            |> ignore

                            builder.BuildStore(
                                builder.BuildPointerCast(
                                    asyncCancelFunctions[function'.FunctionId],
                                    pointerType,
                                    "async_cancel"
                                ),
                                headerField CancelEntry "async_cancel_address"
                            )
                            |> ignore

                            builder.BuildStore(initializer.GetParam(2u), headerField ParentFrame "async_parent_address")
                            |> ignore

                            for index, role in
                                [ ParentSuccessState; ParentFailureState; ParentPanicState ] |> List.indexed do
                                builder.BuildStore(
                                    initializer.GetParam(4u + uint32 index),
                                    headerField role "async_continuation_state"
                                )
                                |> ignore

                            builder.BuildStore(
                                initializer.GetParam(7u),
                                headerField SuccessDestination "async_success_destination"
                            )
                            |> ignore

                            builder.BuildStore(
                                initializer.GetParam(8u),
                                headerField FailureDestination "async_failure_destination"
                            )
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
                                LLVMValueRef.CreateConstInt(
                                    context.Int64Type,
                                    asyncFrameSizes[function'.FunctionId],
                                    false
                                )
                            )
                            |> ignore

                    let erasedThunks = Dictionary<TypeId * InterfaceId, LLVMValueRef>()

                    for erased in mir.ErasedInterfaces do
                        let interface' = interfaces[erased.InterfaceId]
                        let method' = interface'.Methods |> List.exactlyOne

                        for conformance in mir.Conformances do
                            if conformance.InterfaceId = erased.InterfaceId then
                                let target =
                                    conformance.MethodBindings |> List.find (fst >> (=) method'.FunctionId) |> snd

                                let tailTypes =
                                    List.zip method'.ParameterModes.Tail method'.ParameterTypes.Tail
                                    |> List.map (fun (mode, typeId) ->
                                        let type' = llvmType typeId

                                        if mode = Change then
                                            LLVMTypeRef.CreatePointer(type', 0u)
                                        else
                                            type')

                                let thunkType =
                                    match method'.Execution with
                                    | Buk.Semantics.Direct ->
                                        if execution target <> Buk.Semantics.Direct || exitTypes.ContainsKey target then
                                            invalidOp
                                                "erased direct interface thunk target has an incompatible control exit"

                                        LLVMTypeRef.CreateFunction(
                                            llvmType method'.ResultType,
                                            pointerType :: tailTypes |> List.toArray,
                                            false
                                        )
                                    | Buk.Semantics.Suspending ->
                                        if execution target <> Buk.Semantics.Suspending then
                                            invalidOp "erased suspending interface thunk target is not suspending"

                                        asyncInitializerType method'.ParameterModes.Tail method'.ParameterTypes.Tail
                                    | Buk.Semantics.Selectable ->
                                        invalidOp "unresolved Selectable erased interface reached LLVM emission"

                                let thunk =
                                    llvmModule.AddFunction(
                                        $"buk_erased_{InterfaceId.value erased.InterfaceId}_{TypeId.value conformance.TargetTypeId}",
                                        thunkType
                                    )

                                let entry = context.AppendBasicBlock(thunk, "entry")
                                builder.PositionAtEnd entry

                                let environmentIndex =
                                    if method'.Execution = Buk.Semantics.Suspending then
                                        3u
                                    else
                                        0u

                                let selfPointer =
                                    builder.BuildPointerCast(
                                        thunk.GetParam(environmentIndex),
                                        LLVMTypeRef.CreatePointer(llvmType conformance.TargetTypeId, 0u),
                                        "self_pointer"
                                    )

                                let self =
                                    builder.BuildLoad2(llvmType conformance.TargetTypeId, selfPointer, "self")

                                let targetValue, targetType = functions[target]

                                match method'.Execution with
                                | Buk.Semantics.Direct ->
                                    let arguments =
                                        [| yield self
                                           for index in 1 .. tailTypes.Length do
                                               yield thunk.GetParam(uint32 index) |]

                                    let result = builder.BuildCall2(targetType, targetValue, arguments, "dispatch")
                                    builder.BuildRet result |> ignore
                                | Buk.Semantics.Suspending ->
                                    let targetInitializer = asyncInitializers[target]
                                    let targetInitializerType = asyncInitializerTypes[target]

                                    let forwarded =
                                        [| yield! [ 0u .. 2u ] |> List.map thunk.GetParam
                                           yield LLVMValueRef.CreateConstNull(pointerType)
                                           yield! [ 4u .. 8u ] |> List.map thunk.GetParam
                                           yield self
                                           for index in 0 .. tailTypes.Length - 1 do
                                               yield thunk.GetParam(uint32 (9 + index)) |]

                                    builder.BuildRet(
                                        builder.BuildCall2(
                                            targetInitializerType,
                                            targetInitializer,
                                            forwarded,
                                            "async_erased_dispatch"
                                        )
                                    )
                                    |> ignore
                                | Buk.Semantics.Selectable ->
                                    invalidOp "unresolved Selectable erased interface reached LLVM emission"

                                erasedThunks.Add((conformance.TargetTypeId, erased.InterfaceId), thunk)

                    let mirFunctions =
                        mir.Functions |> List.map (fun value -> value.FunctionId, value) |> Map.ofList

                    let structuredOutcomeShape typeId =
                        match mirTypes[typeId] with
                        | { Kind = MirUnion
                            Cases = [ completed; failed; panicked ] } ->
                            match completed.Fields, failed.Fields, panicked.Fields with
                            | [ completedField ], [ failedField ], [ panickedField ] ->
                                { TypeId = typeId
                                  CompletedCase = completed.CaseId
                                  CompletedField = completedField.FieldId
                                  FailedCase = failed.CaseId
                                  FailedField = failedField.FieldId
                                  FailureType = failedField.Type
                                  PanickedCase = panicked.CaseId
                                  PanickedField = panickedField.FieldId
                                  PanicReportType = panickedField.Type }
                            | _ -> invalidOp "verified structured outcome has malformed cases"
                        | _ -> invalidOp "verified structured outcome is not a three-case union"

                    let structuredScopeShape resultType bodyType =
                        let representationType, representationField =
                            match mirTypes[resultType] with
                            | { Kind = MirOpaque representation
                                Fields = [ field ] } -> representation, field.FieldId
                            | _ -> invalidOp "verified structured scope result is not an opaque owner"

                        let eventType =
                            match mirTypes[representationType].Kind with
                            | MirList payload -> payload
                            | _ -> invalidOp "verified structured scope result is not backed by List"

                        let bodyEvent, childEvent, rejectedEvent =
                            match mirTypes[eventType] with
                            | { Kind = MirUnion
                                Cases = [ bodyEvent; childEvent; rejectedEvent ] } ->
                                bodyEvent, childEvent, rejectedEvent
                            | _ -> invalidOp "verified structured scope event contract is malformed"

                        let single (case': MirCaseDefinition) detail =
                            match case'.Fields with
                            | [ field ] -> field
                            | _ -> invalidOp $"verified structured scope {detail} event is malformed"

                        let bodyField = single bodyEvent "body"
                        let childField = single childEvent "child"
                        let rejectedField = single rejectedEvent "rejected"

                        let childIndex, childOutcome =
                            match mirTypes[childField.Type] with
                            | { Kind = MirStruct
                                Fields = [ index; outcome ] } when index.Type = unit.Builtins.USize -> index, outcome
                            | _ -> invalidOp "verified structured child event payload is malformed"

                        let rejectedIndex, rejectedError =
                            match mirTypes[rejectedField.Type] with
                            | { Kind = MirStruct
                                Fields = [ index; error ] } when index.Type = unit.Builtins.USize -> index, error
                            | _ -> invalidOp "verified structured rejection event payload is malformed"

                        let allocation, platform =
                            match mirTypes[rejectedError.Type] with
                            | { Kind = MirUnion
                                Cases = [ allocation; platform ] } -> allocation, platform
                            | _ -> invalidOp "verified structured start error is malformed"

                        let allocationField = single allocation "allocation"
                        let platformField = single platform "platform"

                        if
                            allocationField.Type <> unit.Builtins.AllocError
                            || platformField.Type <> unit.Builtins.I32
                        then
                            invalidOp "verified structured start error payloads are malformed"

                        let scopeType =
                            match mirTypes[bodyType].Kind with
                            | MirCallable { ParameterModes = [ Change ]
                                            ParameterTypes = [ scopeType ] } -> scopeType
                            | _ -> invalidOp "verified structured body callable is malformed"

                        let capacityField, acceptedField, stateField =
                            match mirTypes[scopeType] with
                            | { Kind = MirViewStruct
                                Fields = [ capacity; accepted; state ] } when
                                capacity.Type = unit.Builtins.USize && accepted.Type = unit.Builtins.USize
                                ->
                                capacity, accepted, state
                            | _ -> invalidOp "verified structured scope carrier is malformed"

                        { ResultType = resultType
                          RepresentationType = representationType
                          RepresentationField = representationField
                          EventType = eventType
                          BodyEventCase = bodyEvent.CaseId
                          BodyEventField = bodyField.FieldId
                          ChildEventCase = childEvent.CaseId
                          ChildEventField = childField.FieldId
                          ChildRecordType = childField.Type
                          ChildIndexField = childIndex.FieldId
                          ChildOutcomeField = childOutcome.FieldId
                          RejectedEventCase = rejectedEvent.CaseId
                          RejectedEventField = rejectedField.FieldId
                          RejectedRecordType = rejectedField.Type
                          RejectedIndexField = rejectedIndex.FieldId
                          RejectedErrorField = rejectedError.FieldId
                          StartErrorType = rejectedError.Type
                          AllocationErrorCase = allocation.CaseId
                          AllocationErrorField = allocationField.FieldId
                          PlatformErrorCase = platform.CaseId
                          PlatformErrorField = platformField.FieldId
                          ScopeType = scopeType
                          ScopeCapacityField = capacityField.FieldId
                          ScopeAcceptedField = acceptedField.FieldId
                          ScopeStateField = stateField.FieldId
                          Outcome = structuredOutcomeShape bodyField.Type }

                    let structuredChildShape spawnType workType startErrorType =
                        let started, notStarted, capacity =
                            match mirTypes[spawnType] with
                            | { Kind = MirUnion
                                Cases = [ started; notStarted; capacity ] } -> started, notStarted, capacity
                            | _ -> invalidOp "verified structured child result is malformed"

                        if not started.Fields.IsEmpty then
                            invalidOp "verified structured child Started case carries a value"

                        let single (case': MirCaseDefinition) detail =
                            match case'.Fields with
                            | [ field ] -> field
                            | _ -> invalidOp $"verified structured child {detail} case is malformed"

                        let notStartedField = single notStarted "NotStarted"
                        let capacityField = single capacity "Capacity"

                        let failureWork, failureError =
                            match mirTypes[notStartedField.Type] with
                            | { Kind = MirStruct
                                Fields = [ work; error ] } when work.Type = workType && error.Type = startErrorType ->
                                work, error
                            | _ -> invalidOp "verified structured child start failure is malformed"

                        let capacityWork =
                            match mirTypes[capacityField.Type] with
                            | { Kind = MirStruct; Fields = [ work ] } when work.Type = workType -> work
                            | _ -> invalidOp "verified structured child capacity failure is malformed"

                        { SpawnType = spawnType
                          StartedCase = started.CaseId
                          NotStartedCase = notStarted.CaseId
                          NotStartedField = notStartedField.FieldId
                          NotStartedType = notStartedField.Type
                          NotStartedWorkField = failureWork.FieldId
                          NotStartedErrorField = failureError.FieldId
                          CapacityCase = capacity.CaseId
                          CapacityField = capacityField.FieldId
                          CapacityType = capacityField.Type
                          CapacityWorkField = capacityWork.FieldId }

                    let structuredScopeShapeFor scopeType =
                        [ yield!
                              mir.Functions
                              |> List.choose (fun function' ->
                                  if function'.ConcurrencyPrimitive = Some Buk.Semantics.StructuredCallbackScope then
                                      match function'.Parameters |> List.map _.Type with
                                      | [ _; bodyType; _; _ ] ->
                                          Some(structuredScopeShape function'.ResultType bodyType)
                                      | _ -> None
                                  else
                                      None)
                          yield!
                              mir.ImportedFunctions
                              |> List.choose (fun function' ->
                                  if function'.ConcurrencyPrimitive = Some Buk.Semantics.StructuredCallbackScope then
                                      match function'.ParameterTypes with
                                      | [ _; bodyType; _; _ ] ->
                                          Some(structuredScopeShape function'.ResultType bodyType)
                                      | _ -> None
                                  else
                                      None) ]
                        |> List.filter (_.ScopeType >> (=) scopeType)
                        |> List.distinct
                        |> List.tryExactlyOne
                        |> Option.defaultWith (fun () ->
                            invalidOp "verified structured child has no unique enclosing scope contract")

                    let nativeThreadPlan () =
                        unit.Abi.NativeThread
                        |> Option.defaultWith (fun () ->
                            invalidOp "verified native Thread lowering lacks its runtime plan")

                    let nativeThreadHandlePlan typeId =
                        (nativeThreadPlan ()).Handles
                        |> Map.tryFind typeId
                        |> Option.defaultWith (fun () -> invalidOp "verified native Thread handle lacks its ABI plan")

                    let nativeThreadSpawnPlan typeId =
                        (nativeThreadPlan ()).Spawns
                        |> Map.tryFind typeId
                        |> Option.defaultWith (fun () -> invalidOp "verified native Thread spawn lacks its ABI plan")

                    let nativeThreadSumCase typeId caseId fields payload name =
                        let tagged =
                            builder.BuildInsertValue(
                                (llvmType typeId).Undef,
                                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                                tagIndexes[typeId],
                                name + "_tag"
                            )

                        List.zip fields payload
                        |> List.fold
                            (fun aggregate (field, item) ->
                                builder.BuildInsertValue(aggregate, item, fieldIndexes[field], name + "_payload"))
                            tagged

                    let startNativeThread callback environment name =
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
                                LLVMValueRef.CreateConstInt(
                                    context.Int32Type,
                                    uint64 (uint32 caseTags[plan.StartedCase]),
                                    false
                                ),
                                name + "_succeeded"
                            )

                        let handle =
                            builder.BuildExtractValue(result, fieldIndexes[plan.StartedHandleField], name + "_handle")

                        let error =
                            builder.BuildExtractValue(result, fieldIndexes[plan.FailedErrorField], name + "_error")

                        started, handle, error

                    let joinNativeThread handle name =
                        let plan = nativeThreadPlan ()
                        let functionValue, functionType = functions[plan.JoinFunctionId]

                        let joined =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, name + "_succeeded")

                        let failed = context.AppendBasicBlock(builder.InsertBlock.Parent, name + "_failed")

                        builder.BuildCondBr(
                            builder.BuildCall2(functionType, functionValue, [| handle |], name),
                            joined,
                            failed
                        )
                        |> ignore

                        builder.PositionAtEnd failed
                        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                        builder.BuildUnreachable() |> ignore
                        builder.PositionAtEnd joined

                    let structuredSlotTypes scopeType outcomeType =
                        let workType =
                            [ yield!
                                  mir.Functions
                                  |> List.choose (fun function' ->
                                      if function'.ConcurrencyPrimitive = Some Buk.Semantics.StructuredChildStart then
                                          match function'.Parameters |> List.map _.Type with
                                          | [ candidateScope; work ] when candidateScope = scopeType -> Some work
                                          | _ -> None
                                      else
                                          None)
                              yield!
                                  mir.ImportedFunctions
                                  |> List.choose (fun function' ->
                                      if function'.ConcurrencyPrimitive = Some Buk.Semantics.StructuredChildStart then
                                          match function'.ParameterTypes with
                                          | [ candidateScope; work ] when candidateScope = scopeType -> Some work
                                          | _ -> None
                                      else
                                          None) ]
                            |> List.distinct
                            |> List.tryExactlyOne

                        let environmentType =
                            context.GetStructType(
                                [| yield llvmType outcomeType
                                   match workType with
                                   | Some work -> yield llvmType work
                                   | None -> () |],
                                false
                            )

                        let alignUp value alignment =
                            if alignment <= 1UL then
                                value
                            else
                                ((value + alignment - 1UL) / alignment) * alignment

                        let captureEnvironments =
                            mir.Functions
                            |> List.collect _.Blocks
                            |> List.collect _.Instructions
                            |> List.choose (function
                                | MirSnapshotLocal(_, value)
                                | MirStoreLocal(_, value)
                                | MirStoreField(_, _, value)
                                | MirEvaluate value -> Some value
                                | _ -> None)
                            |> List.choose (fun value ->
                                match value.Kind with
                                | MirBinary({ Type = candidateScope },
                                            MirStructuredChildStart _,
                                            { Kind = MirClosedThunk(_, captures, _, _, _) }) when
                                    candidateScope = scopeType
                                    ->
                                    let fields =
                                        captures
                                        |> List.map (fun (_, capture) ->
                                            match capture.Kind with
                                            | MirPass(_, (Look | Change), _, _, _) -> pointerType, 8UL, 8UL
                                            | MirPass(_, _, _, _, passed) ->
                                                let layout = layoutsByType[passed.Type]
                                                llvmType passed.Type, uint64 layout.Size, uint64 layout.Alignment
                                            | _ -> invalidOp "verified structured child capture has no passing mode")

                                    let size, alignment =
                                        fields
                                        |> List.fold
                                            (fun (offset, maximum) (_, size, alignment) ->
                                                alignUp offset alignment + size, max maximum alignment)
                                            (0UL, 1UL)

                                    Some(
                                        context.GetStructType(
                                            fields |> List.map (fun (type', _, _) -> type') |> List.toArray,
                                            false
                                        ),
                                        alignUp size alignment
                                    )
                                | _ -> None)

                        let captureBytes = captureEnvironments |> List.map snd |> List.fold max 0UL

                        let captureStorageType =
                            context.GetStructType(
                                [| yield!
                                       captureEnvironments
                                       |> List.map (fun (environment, _) -> LLVMTypeRef.CreateArray2(environment, 0UL))
                                   yield LLVMTypeRef.CreateArray2(context.Int8Type, captureBytes) |],
                                false
                            )

                        let nativeType = llvmType (nativeThreadPlan ()).NativeHandleType

                        let slotType =
                            context.GetStructType(
                                [| context.Int32Type
                                   nativeType
                                   LLVMTypeRef.CreateArray2(environmentType, 0UL)
                                   environmentType
                                   captureStorageType |],
                                false
                            )

                        let headerType =
                            context.GetStructType([| pointerType; LLVMTypeRef.CreateArray2(slotType, 0UL) |], false)

                        slotType, headerType, environmentType, workType

                    let mutable invokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                    let mutable nativeThreadThunkIndex = 0
                    let mutable currentFunctionId = None
                    let callableAdapters = Dictionary<FunctionId * TypeId, LLVMValueRef>()
                    let structuredEventDischarges = Dictionary<TypeId, LLVMValueRef>()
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

                    let mutable checkedRefCountPanic = None
                    let mutable closureEnvironment = None

                    let dischargeCallableEnvironment (callable: LLVMValueRef) (prefix: string) =
                        let environment = builder.BuildExtractValue(callable, 1u, prefix + "_environment")
                        let cleanup = builder.BuildExtractValue(callable, 2u, prefix + "_cleanup")
                        let function' = builder.InsertBlock.Parent
                        let invoke = context.AppendBasicBlock(function', prefix + "_invoke")
                        let complete = context.AppendBasicBlock(function', prefix + "_complete")

                        builder.BuildCondBr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                cleanup,
                                LLVMValueRef.CreateConstNull(pointerType),
                                prefix + "_has_cleanup"
                            ),
                            invoke,
                            complete
                        )
                        |> ignore

                        builder.PositionAtEnd invoke

                        let cleanupType =
                            LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

                        builder.BuildCall2(cleanupType, cleanup, [| environment |], "") |> ignore
                        builder.BuildBr(complete) |> ignore
                        builder.PositionAtEnd complete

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
                                | MirSmallListIterator representation ->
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

                            let provider =
                                builder.BuildLoad2(
                                    context.Int64Type,
                                    builder.BuildStructGEP2(
                                        controlType,
                                        control,
                                        plan.ProviderWordIndex,
                                        $"{prefix}_provider_address"
                                    ),
                                    $"{prefix}_provider"
                                )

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

                            allocatorReclaim
                                provider
                                contextWord
                                (builder.BuildPointerCast(control, pointerType, $"{prefix}_backing"))
                                prefix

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

                        let emitClosureCleanup
                            (environmentType: LLVMTypeRef)
                            (captures: (FieldId * MirValue) list)
                            (cleanup: MirClosureCleanupPlan)
                            =
                            if cleanup.Actions.IsEmpty && cleanup.Reclaims.IsEmpty then
                                LLVMValueRef.CreateConstNull(pointerType)
                            else
                                nativeThreadThunkIndex <- nativeThreadThunkIndex + 1

                                let cleanupType =
                                    LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

                                let cleanupFunction =
                                    llvmModule.AddFunction(
                                        $"buk_callable_cleanup_{nativeThreadThunkIndex}",
                                        cleanupType
                                    )

                                let parentBlock = builder.InsertBlock
                                let entry = context.AppendBasicBlock(cleanupFunction, "entry")
                                builder.PositionAtEnd entry

                                let fields =
                                    captures
                                    |> List.mapi (fun index (field, _) -> field, uint32 index)
                                    |> Map.ofList

                                let address field (name: string) =
                                    builder.BuildStructGEP2(
                                        environmentType,
                                        cleanupFunction.GetParam(0u),
                                        fields[field],
                                        name
                                    )

                                let load field typeId name =
                                    builder.BuildLoad2(llvmType typeId, address field (name + "_address"), name)

                                cleanup.Actions
                                |> List.iter (function
                                    | MirClosureDeferredThunk(target, captured) ->
                                        let targetValue, targetType = functions[target]

                                        let arguments =
                                            captured
                                            |> List.map (fun (field, mode, typeId) ->
                                                if mode = Change then
                                                    address field "callable_cleanup_change"
                                                else
                                                    load field typeId "callable_cleanup_capture")

                                        builder.BuildCall2(targetType, targetValue, arguments |> List.toArray, "")
                                        |> ignore
                                    | MirClosureStaticCleanup(field, typeId, target) ->
                                        let targetValue, targetType = functions[target]

                                        builder.BuildCall2(
                                            targetType,
                                            targetValue,
                                            [| load field typeId "callable_cleanup_owner" |],
                                            ""
                                        )
                                        |> ignore
                                    | MirClosureIntrinsicCleanup(field, typeId, operation) ->
                                        let local = LocalId.create (FieldId.value field)
                                        let cleanupLocals = Dictionary<LocalId, LLVMValueRef>()
                                        cleanupLocals.Add(local, address field "callable_intrinsic_owner")

                                        emitValue
                                            cleanupLocals
                                            { Kind =
                                                MirUnary(
                                                    operation,
                                                    { Kind =
                                                        MirTransfer(
                                                            true,
                                                            None,
                                                            { Kind = MirLoadLocal local
                                                              Type = typeId }
                                                        )
                                                      Type = typeId }
                                                )
                                              Type = unit.Builtins.Unit }
                                        |> ignore
                                    | MirClosureCallableCleanup(field, typeId) ->
                                        let callable = load field typeId "callable_dynamic_owner"

                                        let environment =
                                            builder.BuildExtractValue(callable, 1u, "callable_dynamic_environment")

                                        let cleanupPointer =
                                            builder.BuildExtractValue(callable, 2u, "callable_dynamic_cleanup")

                                        let invoke =
                                            context.AppendBasicBlock(cleanupFunction, "callable_dynamic_invoke")

                                        let complete =
                                            context.AppendBasicBlock(cleanupFunction, "callable_dynamic_complete")

                                        builder.BuildCondBr(
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntNE,
                                                cleanupPointer,
                                                LLVMValueRef.CreateConstNull(pointerType),
                                                "callable_dynamic_has_cleanup"
                                            ),
                                            invoke,
                                            complete
                                        )
                                        |> ignore

                                        builder.PositionAtEnd invoke

                                        let cleanupType =
                                            LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

                                        builder.BuildCall2(cleanupType, cleanupPointer, [| environment |], "") |> ignore

                                        builder.BuildBr(complete) |> ignore
                                        builder.PositionAtEnd complete)

                                cleanup.Reclaims
                                |> List.iter (fun (field, typeId) ->
                                    reclaimValue typeId (load field typeId "callable_reclaim"))

                                builder.BuildRetVoid() |> ignore
                                builder.PositionAtEnd parentBlock
                                builder.BuildPointerCast(cleanupFunction, pointerType, "callable_cleanup")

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
                        | MirStructuredCallbackScope(_, [ capacityValue; bodyValue; dischargeValue; storageValue ]) ->
                            let shape = structuredScopeShape value.Type bodyValue.Type
                            let capacity = emitValue locals capacityValue
                            let bodyCallable = emitValue locals bodyValue
                            let bodyDischarge = emitValue locals dischargeValue
                            let allocator = emitValue locals storageValue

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
                                structuredSlotTypes shape.ScopeType shape.Outcome.TypeId

                            let targetData =
                                LLVMTargetDataRef.FromStringRepresentation(unit.Layout.Target.DataLayout)

                            let eventSize = targetData.ABISizeOfType(llvmType shape.EventType)
                            let slotSize = targetData.ABISizeOfType slotType
                            let headerSize = targetData.ABISizeOfType headerType
                            LLVM.DisposeTargetData targetData
                            let one = LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false)

                            let eventCount, eventCountOverflow =
                                unsignedChecked "llvm.uadd.with.overflow.i64" capacity one "structured_event_count"

                            let eventBytes, eventBytesOverflow =
                                unsignedChecked
                                    "llvm.umul.with.overflow.i64"
                                    eventCount
                                    (LLVMValueRef.CreateConstInt(context.Int64Type, eventSize, false))
                                    "structured_event_bytes"

                            let childBytes, childBytesOverflow =
                                unsignedChecked
                                    "llvm.umul.with.overflow.i64"
                                    capacity
                                    (LLVMValueRef.CreateConstInt(context.Int64Type, slotSize, false))
                                    "structured_child_bytes"

                            let scopeBytes, scopeBytesOverflow =
                                unsignedChecked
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
                                allocatorAllocate provider contextWord eventBytes "structured_events"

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
                                allocatorAllocate provider contextWord scopeBytes "structured_scope"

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
                            allocatorReclaim provider contextWord eventBacking "structured_events_rejected"
                            builder.BuildBr allocationFailure |> ignore

                            builder.PositionAtEnd allocationFailure

                            let dischargeContract =
                                match mirTypes[dischargeValue.Type].Kind with
                                | MirCallable contract -> contract
                                | _ -> invalidOp "verified structured body discharge is not callable"

                            let dischargeFunction =
                                builder.BuildExtractValue(bodyDischarge, 0u, "structured_discharge_function")

                            let dischargeEnvironment =
                                builder.BuildExtractValue(bodyDischarge, 1u, "structured_discharge_environment")

                            let dischargeType =
                                LLVMTypeRef.CreateFunction(
                                    callableExitTypes[dischargeValue.Type],
                                    [| pointerType; llvmType bodyValue.Type |],
                                    false
                                )

                            if
                                dischargeContract.ParameterModes <> [ Take ]
                                || dischargeContract.ParameterTypes <> [ bodyValue.Type ]
                            then
                                invalidOp "verified structured body discharge contract is malformed"

                            builder.BuildCall2(
                                dischargeType,
                                builder.BuildPointerCast(dischargeFunction, pointerType, "structured_discharge_target"),
                                [| dischargeEnvironment; bodyCallable |],
                                "structured_discharge"
                            )
                            |> ignore

                            let enclosing =
                                currentFunctionId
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
                                builder.BuildPointerCast(
                                    scopeBacking,
                                    LLVMTypeRef.CreatePointer(headerType, 0u),
                                    "structured_header"
                                )

                            builder.BuildStore(
                                eventBacking,
                                builder.BuildStructGEP2(headerType, header, 0u, "structured_events_address")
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
                                match mirTypes[bodyValue.Type].Kind with
                                | MirCallable contract -> contract
                                | _ -> invalidOp "verified structured body is not callable"

                            let bodyFunction =
                                builder.BuildExtractValue(bodyCallable, 0u, "structured_body_function")

                            let bodyEnvironment =
                                builder.BuildExtractValue(bodyCallable, 1u, "structured_body_environment")

                            let bodyPhysicalType =
                                LLVMTypeRef.CreateFunction(
                                    callableExitTypes[bodyValue.Type],
                                    [| pointerType; pointerType |],
                                    false
                                )

                            if
                                bodyContract.ParameterModes <> [ Change ]
                                || bodyContract.ParameterTypes <> [ shape.ScopeType ]
                            then
                                invalidOp "verified structured body contract is malformed"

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
                                nativeThreadSumCase
                                    shape.Outcome.TypeId
                                    shape.Outcome.CompletedCase
                                    [ shape.Outcome.CompletedField ]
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
                                        nativeThreadSumCase
                                            shape.Outcome.TypeId
                                            shape.Outcome.FailedCase
                                            [ shape.Outcome.FailedField ]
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
                                        nativeThreadSumCase
                                            shape.Outcome.TypeId
                                            shape.Outcome.PanickedCase
                                            [ shape.Outcome.PanickedField ]
                                            [ LLVMValueRef.CreateConstNull(llvmType shape.Outcome.PanicReportType) ]
                                            "structured_body_panic",
                                        bodyOutcome,
                                        "structured_body_terminal_panic"
                                    )

                            let bodyEvent =
                                nativeThreadSumCase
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
                                builder.BuildGEP2(
                                    llvmType shape.EventType,
                                    eventPointer,
                                    [| zero64 |],
                                    "structured_body_event_address"
                                )
                            )
                            |> ignore

                            let scopeAfterBody =
                                builder.BuildLoad2(
                                    llvmType shape.ScopeType,
                                    scopeAddress,
                                    "structured_scope_after_body"
                                )

                            let accepted =
                                builder.BuildExtractValue(
                                    scopeAfterBody,
                                    fieldIndexes[shape.ScopeAcceptedField],
                                    "structured_scope_final_count"
                                )

                            let slots =
                                builder.BuildPointerCast(
                                    builder.BuildStructGEP2(headerType, header, 1u, "structured_slots"),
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
                                    builder.BuildStructGEP2(slotType, slot, 0u, "structured_lifecycle_address"),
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
                                    builder.BuildStructGEP2(slotType, slot, 1u, "structured_native_address"),
                                    "structured_native"
                                )

                            joinNativeThread native "structured_join"

                            let environment =
                                builder.BuildStructGEP2(slotType, slot, 3u, "structured_join_environment")

                            let outcome =
                                builder.BuildLoad2(
                                    llvmType shape.Outcome.TypeId,
                                    builder.BuildPointerCast(
                                        environment,
                                        LLVMTypeRef.CreatePointer(llvmType shape.Outcome.TypeId, 0u),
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
                                nativeThreadSumCase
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
                            allocatorReclaim provider contextWord scopeBacking "structured_scope_complete"

                            let eventDischargeWord =
                                if dischargeTypes.Contains shape.EventType then
                                    let discharge =
                                        match structuredEventDischarges.TryGetValue shape.EventType with
                                        | true, discharge -> discharge
                                        | false, _ ->
                                            let functionType =
                                                LLVMTypeRef.CreateFunction(
                                                    unitType,
                                                    [| llvmType shape.EventType |],
                                                    false
                                                )

                                            let mutable function' =
                                                llvmModule.AddFunction(
                                                    $"buk_structured_event_discharge_{TypeId.value shape.EventType}",
                                                    functionType
                                                )

                                            function'.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                                            let parent = builder.InsertBlock
                                            builder.PositionAtEnd(context.AppendBasicBlock(function', "entry"))
                                            dischargeOwnedValue shape.EventType (function'.GetParam(0u))

                                            builder.BuildRet(LLVMValueRef.CreateConstNamedStruct(unitType, [||]))
                                            |> ignore

                                            builder.PositionAtEnd parent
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
                                builder.BuildInsertValue(
                                    events,
                                    finalCount,
                                    ownerLayout.CountIndex.Value,
                                    "structured_events_count"
                                )

                            events <-
                                builder.BuildInsertValue(
                                    events,
                                    eventCount,
                                    ownerLayout.CapacityIndex.Value,
                                    "structured_events_capacity"
                                )

                            events <-
                                builder.BuildInsertValue(
                                    events,
                                    provider,
                                    ownerLayout.ProviderWordIndex,
                                    "structured_events_provider"
                                )

                            events <-
                                builder.BuildInsertValue(
                                    events,
                                    contextWord,
                                    ownerLayout.ContextWordIndex,
                                    "structured_events_context"
                                )

                            events <-
                                builder.BuildInsertValue(
                                    events,
                                    eventDischargeWord,
                                    ownerLayout.DischargeWordIndex.Value,
                                    "structured_events_discharge"
                                )

                            events <-
                                builder.BuildInsertValue(
                                    events,
                                    zero64,
                                    ownerLayout.CursorIndex.Value,
                                    "structured_events_cursor"
                                )

                            builder.BuildInsertValue(
                                (llvmType value.Type).Undef,
                                events,
                                fieldIndexes[shape.RepresentationField],
                                "structured_scope_outcome"
                            )
                        | MirStructuredCallbackScope _ ->
                            invalidOp "verified structured callback scope has malformed operands"
                        | MirAtomicOperation(operation, plan, operands) ->
                            let ordering =
                                function
                                | Buk.Semantics.AtomicRelaxed -> LLVMAtomicOrdering.LLVMAtomicOrderingMonotonic
                                | Buk.Semantics.AtomicAcquire -> LLVMAtomicOrdering.LLVMAtomicOrderingAcquire
                                | Buk.Semantics.AtomicRelease -> LLVMAtomicOrdering.LLVMAtomicOrderingRelease
                                | Buk.Semantics.AtomicAcquireRelease ->
                                    LLVMAtomicOrdering.LLVMAtomicOrderingAcquireRelease
                                | Buk.Semantics.AtomicSequentiallyConsistent ->
                                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent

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
                                if payload = unit.Builtins.Bool then
                                    context.Int8Type
                                else
                                    llvmType payload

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

                            let taggedPayload caseId payload =
                                let definition = mirTypes[value.Type]

                                let case: MirCaseDefinition =
                                    definition.Cases |> List.find (fun candidate -> candidate.CaseId = caseId)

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

                                LLVM.SetOrdering(loaded, ordering plan.Orders.Head)
                                fromAtomic payload loaded
                            | Buk.Semantics.AtomicStore, [ receiver; desired; order ] ->
                                let payload = atomicPayload receiver.Type
                                let stored = builder.BuildStore(toAtomic payload desired, atomicAddress receiver)
                                LLVM.SetOrdering(stored, ordering plan.Orders.Head)
                                unitType.Undef
                            | Buk.Semantics.AtomicExchange, [ receiver; desired; order ] ->
                                let payload = atomicPayload receiver.Type

                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpXchg,
                                    atomicAddress receiver,
                                    toAtomic payload desired,
                                    ordering plan.Orders.Head,
                                    false
                                )
                                |> fromAtomic payload
                            | Buk.Semantics.AtomicFetchAdd, [ receiver; increment; order ] ->
                                builder.BuildAtomicRMW(
                                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpAdd,
                                    atomicAddress receiver,
                                    emitValue locals increment,
                                    ordering plan.Orders.Head,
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
                                        ordering plan.Orders[0],
                                        ordering plan.Orders[1],
                                        0
                                    )
                                    |> LLVMValueRef.op_Implicit

                                if operation = Buk.Semantics.AtomicCompareExchangeWeak then
                                    LLVM.SetWeak(exchanged, 1)

                                let observedPhysical = builder.BuildExtractValue(exchanged, 0u, "atomic_observed")
                                let observed = fromAtomic payload observedPhysical
                                let succeeded = builder.BuildExtractValue(exchanged, 1u, "atomic_exchanged")
                                let resultCases = plan.ResultCases.Value
                                let exchangedResult = taggedPayload resultCases.Exchanged observed
                                let mismatchResult = taggedPayload resultCases.Mismatch observed

                                let failedResult =
                                    if operation = Buk.Semantics.AtomicCompareExchangeWeak then
                                        builder.BuildSelect(
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                observedPhysical,
                                                expectedPhysical,
                                                "atomic_spurious"
                                            ),
                                            taggedPayload resultCases.Spurious.Value observed,
                                            mismatchResult,
                                            "atomic_weak_failure"
                                        )
                                    else
                                        mismatchResult

                                builder.BuildSelect(succeeded, exchangedResult, failedResult, "atomic_result")
                            | _ -> invalidOp "verified atomic operation has malformed operands"
                        | MirFunctionAddress target when
                            match Map.tryFind value.Type mirTypes |> Option.map _.Kind with
                            | Some(MirCallable contract) -> contract.Execution = Buk.Semantics.Suspending
                            | _ -> false
                            ->
                            if execution target <> Buk.Semantics.Suspending then
                                invalidOp "suspending callable address target is not suspending"

                            let callable =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    builder.BuildPointerCast(
                                        asyncInitializers[target],
                                        pointerType,
                                        "async_callable_initializer"
                                    ),
                                    0u,
                                    "async_callable_with_initializer"
                                )

                            let callable =
                                builder.BuildInsertValue(
                                    callable,
                                    LLVMValueRef.CreateConstNull(pointerType),
                                    1u,
                                    "async_callable_without_environment"
                                )

                            builder.BuildInsertValue(
                                callable,
                                LLVMValueRef.CreateConstNull(pointerType),
                                2u,
                                "async_callable"
                            )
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

                                if contract.Execution <> Buk.Semantics.Direct then
                                    invalidOp "unresolved Selectable callable address reached LLVM emission"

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

                                let callable =
                                    builder.BuildInsertValue(
                                        builder.BuildInsertValue(
                                            callable.Undef,
                                            builder.BuildPointerCast(adapter, pointerType, "callable_function"),
                                            0u,
                                            "callable_with_function"
                                        ),
                                        LLVMValueRef.CreateConstPointerNull(pointerType),
                                        1u,
                                        "callable_with_environment"
                                    )

                                builder.BuildInsertValue(
                                    callable,
                                    LLVMValueRef.CreateConstPointerNull(pointerType),
                                    2u,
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
                        | MirUnary(MirCallableDischarge, operand) ->
                            let operand =
                                match operand.Kind with
                                | MirTransfer(_, _, nested) -> nested
                                | _ -> operand

                            dischargeCallableEnvironment (emitValue locals operand) "callable_discharge"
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

                            dischargeOwnedValue payload payloadValue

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

                            let option = unit.Runtime.OptionCarriers[value.Type]

                            let tagged caseId =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[caseId]),
                                        false
                                    ),
                                    tagIndexes[value.Type],
                                    "weak_upgrade_option_tag"
                                )

                            builder.PositionAtEnd present

                            let selected =
                                builder.BuildInsertValue(
                                    tagged option.SomeCase,
                                    builder.BuildPointerCast(owner, llvmType option.PayloadType, "weak_upgrade_shared"),
                                    fieldIndexes[option.SomeField],
                                    "weak_upgrade_some"
                                )

                            builder.BuildBr(complete) |> ignore
                            builder.PositionAtEnd absent
                            let empty = tagged option.NoneCase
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
                        | MirClosedThunk(target, captures, _, _, cleanup) when
                            match mirTypes[value.Type].Kind with
                            | MirCallable contract -> contract.Execution = Buk.Semantics.Suspending
                            | _ -> false
                            ->
                            match mirTypes[value.Type].Kind with
                            | MirCallable contract when execution target = Buk.Semantics.Suspending ->
                                let captureArgument (capture: MirValue) =
                                    match capture.Kind with
                                    | MirPass(_, (Look | Change), _, _, passed) -> addressOf locals passed
                                    | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                    | _ -> invalidOp "verified callable capture has no passing mode"

                                let captured = captures |> List.map (snd >> captureArgument)

                                let environmentType =
                                    context.GetStructType(captured |> List.map _.TypeOf |> List.toArray, false)

                                let environment =
                                    closureEnvironment
                                    |> Option.defaultWith (fun () ->
                                        builder.BuildAlloca(environmentType, "async_callable_environment"))

                                captured
                                |> List.iteri (fun index capture ->
                                    builder.BuildStore(
                                        capture,
                                        builder.BuildStructGEP2(
                                            environmentType,
                                            environment,
                                            uint32 index,
                                            "async_callable_capture"
                                        )
                                    )
                                    |> ignore)

                                nativeThreadThunkIndex <- nativeThreadThunkIndex + 1

                                let initializerType =
                                    asyncInitializerType contract.ParameterModes contract.ParameterTypes

                                let initializer =
                                    llvmModule.AddFunction(
                                        $"buk_async_callable_{nativeThreadThunkIndex}",
                                        initializerType
                                    )

                                let parentBlock = builder.InsertBlock
                                let entry = context.AppendBasicBlock(initializer, "entry")
                                builder.PositionAtEnd entry

                                let capturedValues =
                                    List.zip captures captured
                                    |> List.mapi (fun index ((_, source), stored) ->
                                        let value =
                                            builder.BuildLoad2(
                                                stored.TypeOf,
                                                builder.BuildStructGEP2(
                                                    environmentType,
                                                    initializer.GetParam(3u),
                                                    uint32 index,
                                                    "async_callable_capture_address"
                                                ),
                                                "async_callable_capture_value"
                                            )

                                        match source.Kind with
                                        | MirPass(_, Look, _, _, passed) ->
                                            builder.BuildLoad2(
                                                llvmType passed.Type,
                                                value,
                                                "async_callable_look_capture"
                                            )
                                        | _ -> value)

                                let targetInitializer = asyncInitializers[target]
                                let targetInitializerType = asyncInitializerTypes[target]

                                let forwarded =
                                    [| yield! [ 0u .. 2u ] |> List.map initializer.GetParam
                                       yield LLVMValueRef.CreateConstNull(pointerType)
                                       yield! [ 4u .. 8u ] |> List.map initializer.GetParam
                                       yield! capturedValues
                                       for index in 0 .. contract.ParameterTypes.Length - 1 do
                                           yield initializer.GetParam(uint32 (9 + index)) |]

                                builder.BuildRet(
                                    builder.BuildCall2(
                                        targetInitializerType,
                                        targetInitializer,
                                        forwarded,
                                        "async_callable_forward"
                                    )
                                )
                                |> ignore

                                builder.PositionAtEnd parentBlock
                                let cleanupPointer = emitClosureCleanup environmentType captures cleanup

                                let callable =
                                    builder.BuildInsertValue(
                                        builder.BuildInsertValue(
                                            (llvmType value.Type).Undef,
                                            builder.BuildPointerCast(
                                                initializer,
                                                pointerType,
                                                "async_callable_initializer"
                                            ),
                                            0u,
                                            "async_callable_with_initializer"
                                        ),
                                        builder.BuildPointerCast(
                                            environment,
                                            pointerType,
                                            "async_callable_environment_pointer"
                                        ),
                                        1u,
                                        "async_callable_with_environment"
                                    )

                                builder.BuildInsertValue(callable, cleanupPointer, 2u, "async_callable")
                            | MirCallable _ ->
                                invalidOp "Selectable callable target did not specialize to a concrete execution"
                            | _ -> invalidOp "verified suspending closure lacks callable type"
                        | MirClosedThunk(target, captures, _, _, cleanup) ->
                            match mirTypes[value.Type].Kind with
                            | MirCallable contract ->
                                if contract.Execution <> Buk.Semantics.Direct then
                                    invalidOp "unresolved Selectable callable reached LLVM emission"

                                let captureArgument (capture: MirValue) =
                                    match capture.Kind with
                                    | MirPass(_, (Look | Change), _, _, passed) -> addressOf locals passed
                                    | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                    | _ -> invalidOp "verified callable capture has no passing mode"

                                let captured = captures |> List.map (snd >> captureArgument)

                                let environmentType =
                                    context.GetStructType(captured |> List.map _.TypeOf |> List.toArray, false)

                                let environment =
                                    closureEnvironment
                                    |> Option.defaultWith (fun () ->
                                        builder.BuildAlloca(environmentType, "callable_environment"))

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
                                    List.zip captures captured
                                    |> List.mapi (fun index ((_, source), stored) ->
                                        let value =
                                            builder.BuildLoad2(
                                                stored.TypeOf,
                                                builder.BuildStructGEP2(
                                                    environmentType,
                                                    adapter.GetParam(0u),
                                                    uint32 index,
                                                    "callable_capture_address"
                                                ),
                                                "callable_capture_value"
                                            )

                                        match source.Kind with
                                        | MirPass(_, Look, _, _, passed) ->
                                            builder.BuildLoad2(llvmType passed.Type, value, "callable_look_capture")
                                        | _ -> value)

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
                                let cleanupPointer = emitClosureCleanup environmentType captures cleanup

                                let callable =
                                    builder.BuildInsertValue(
                                        builder.BuildInsertValue(
                                            (llvmType value.Type).Undef,
                                            builder.BuildPointerCast(adapter, pointerType, "callable_function"),
                                            0u,
                                            "callable_with_function"
                                        ),
                                        builder.BuildPointerCast(
                                            environment,
                                            pointerType,
                                            "callable_environment_pointer"
                                        ),
                                        1u,
                                        "callable_with_environment"
                                    )

                                builder.BuildInsertValue(callable, cleanupPointer, 2u, "callable")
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
                        | MirInterfaceCall(subject, interfaceId, target, arguments, _) when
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
                        | MirUnary((MirPointerReinterpret | MirViewFromRaw _ | MirMutViewFromRaw _), operand) ->
                            emitValue locals operand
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

                            let option = unit.Runtime.OptionCarriers[value.Type]

                            let tagged caseId =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[caseId]),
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
                                    tagged option.SomeCase,
                                    payload,
                                    fieldIndexes[option.SomeField],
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
                            let empty = tagged option.NoneCase
                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd continuation
                            let result = builder.BuildPhi(llvmType value.Type, "list_next")
                            result.AddIncoming([| selected; empty |], [| hasItemBlock; emptyBlock |], 2u)
                            result
                        | MirUnary(MirListNext, _) -> invalidOp "verified consuming iterator Next has no mutable local"
                        | MirBinary(storageAllocator,
                                    MirRetainedCallbackStart _,
                                    ({ Kind = MirClosedThunk(target, captures, _, _, _) } as work)) ->
                            let spawn = nativeThreadSpawnPlan value.Type
                            let handle = nativeThreadHandlePlan spawn.HandleType
                            let outcome = handle.Outcome
                            let handleType = handle.HandleType
                            let storageType = handle.StorageType
                            let startFailureType = spawn.FailureType

                            let captureArgument (_, capture: MirValue) =
                                match capture.Kind with
                                | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                | _ -> invalidOp "verified Thread.Spawn capture has no passing mode"

                            let arguments = captures |> List.map captureArgument
                            let targetValue, targetType = functions[target]
                            let allocator = emitValue locals storageAllocator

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
                                allocatorAllocate provider contextWord environmentType.SizeOf "thread_environment"

                            let resultAddress = builder.BuildAlloca(llvmType value.Type, "thread_spawn_result")

                            let allocationReady =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_allocated")

                            let notAllocated =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_not_allocated")

                            let continuation =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_spawn_continue")

                            let allocationError =
                                nativeThreadSumCase
                                    spawn.StartErrorType
                                    spawn.AllocationErrorCase
                                    [ spawn.AllocationErrorField ]
                                    [ LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false) ]
                                    "thread_allocation_error"

                            let platformError error =
                                nativeThreadSumCase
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
                                            emitValue locals work,
                                            fieldIndexes[spawn.FailureWorkField],
                                            "thread_start_failure_work"
                                        ),
                                        error,
                                        fieldIndexes[spawn.FailureErrorField],
                                        "thread_start_failure_error"
                                    )

                                nativeThreadSumCase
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

                            builder.BuildStore(
                                provider,
                                builder.BuildStructGEP2(environmentType, environment, 1u, "thread_provider")
                            )
                            |> ignore

                            builder.BuildStore(
                                contextWord,
                                builder.BuildStructGEP2(environmentType, environment, 2u, "thread_context")
                            )
                            |> ignore

                            arguments
                            |> List.iteri (fun index argument ->
                                builder.BuildStore(
                                    argument,
                                    builder.BuildStructGEP2(
                                        environmentType,
                                        environment,
                                        uint32 (index + 3),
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
                                llvmModule.AddFunction("buk_thread_" + string nativeThreadThunkIndex, callbackType)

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
                                nativeThreadSumCase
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
                                        nativeThreadSumCase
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
                                        nativeThreadSumCase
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

                            let didStart, native, startError =
                                startNativeThread callback environment "thread_start"

                            let started = context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_started")

                            let startFailed =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "thread_start_failed")

                            builder.BuildCondBr(didStart, started, startFailed) |> ignore

                            builder.PositionAtEnd startFailed
                            allocatorReclaim provider contextWord environment "thread_start_failure"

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
                                nativeThreadSumCase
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
                        | MirBinary(_, MirRetainedCallbackStart _, _) ->
                            invalidOp "verified retained callback start lacks closed work"
                        | MirUnary(MirProcessArgumentCount _, operand) ->
                            emitValue locals operand |> ignore
                            builder.BuildLoad2(context.Int64Type, processArgumentCount, "process_argument_count")
                        | MirUnary(MirProcessArgument _, operand) ->
                            let index = emitValue locals operand

                            let count =
                                builder.BuildLoad2(context.Int64Type, processArgumentCount, "process_argument_count")

                            let available =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "argument_index_valid")

                            let rejected =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "argument_index_invalid")

                            builder.BuildCondBr(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "argument_in_bounds"),
                                available,
                                rejected
                            )
                            |> ignore

                            builder.PositionAtEnd rejected
                            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                            builder.BuildUnreachable() |> ignore
                            builder.PositionAtEnd available

                            let values =
                                builder.BuildLoad2(pointerType, processArgumentValues, "process_argument_values")

                            let slot = builder.BuildGEP2(pointerType, values, [| index |], "argument_slot")
                            let address = builder.BuildLoad2(pointerType, slot, "argument_address")

                            let readable =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "argument_readable")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    address,
                                    LLVMValueRef.CreateConstNull(pointerType),
                                    "argument_nonnull"
                                ),
                                readable,
                                rejected
                            )
                            |> ignore

                            builder.PositionAtEnd readable

                            let length =
                                builder.BuildCall2(nativeLengthType, nativeLength, [| address |], "argument_length")

                            let length =
                                if processArguments.LengthBits = 32 then
                                    builder.BuildZExt(length, context.Int64Type, "argument_length_size")
                                else
                                    length

                            let terminatedLength =
                                builder.BuildAdd(
                                    length,
                                    LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                                    "argument_terminated_length"
                                )

                            builder.BuildInsertValue(
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    address,
                                    0u,
                                    "argument_span_address"
                                ),
                                terminatedLength,
                                1u,
                                "argument_span"
                            )
                        | MirUnary(MirRetainedCallbackFinish _, operand) ->
                            let handle = nativeThreadHandlePlan operand.Type
                            let outcomeType = handle.Outcome.OutcomeType
                            let valueHandle = emitValue locals operand

                            let storage =
                                builder.BuildExtractValue(
                                    valueHandle,
                                    fieldIndexes[handle.HandleStorageField],
                                    "thread_storage"
                                )

                            let native =
                                builder.BuildExtractValue(storage, fieldIndexes[handle.NativeField], "thread_native")

                            let state =
                                builder.BuildExtractValue(storage, fieldIndexes[handle.StateField], "thread_state")

                            joinNativeThread native "thread_join"

                            let outcome = builder.BuildLoad2(llvmType outcomeType, state, "thread_outcome")

                            let controlHeaderType =
                                context.GetStructType(
                                    [| llvmType outcomeType; context.Int64Type; context.Int64Type |],
                                    false
                                )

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

                            allocatorReclaim provider contextWord state "thread_join"

                            if value.Type = unit.Builtins.Unit then
                                dischargeOwnedValue outcomeType outcome
                                (llvmType value.Type).Undef
                            else
                                outcome
                        | MirBinary(text, MirStringGetByteChecked, index) ->
                            let text = emitValue locals text
                            let index = emitValue locals index
                            let address = builder.BuildExtractValue(text, 0u, "text_address")
                            let count = builder.BuildExtractValue(text, 1u, "text_count")
                            let option = unit.Runtime.OptionCarriers[value.Type]

                            let tagged caseId =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[caseId]),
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
                                    tagged option.SomeCase,
                                    byte,
                                    fieldIndexes[option.SomeField],
                                    "text_some"
                                )

                            builder.BuildSelect(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "text_in_bounds"),
                                present,
                                tagged option.NoneCase,
                                "text_checked"
                            )
                        | MirBinary(_, (MirSpanPrefix | MirMutableSpanSplitAt), _) ->
                            invalidOp "nested checked span partition reached LLVM emission"
                        | MirBinary(array, MirFixedArrayIntoIter, discharge) ->
                            let representation =
                                match mirTypes[value.Type].Kind with
                                | MirSmallListIterator representation -> representation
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
                        | MirBinary(_, MirFixedArrayIndex, _) ->
                            invalidOp "nested checked fixed-array index reached LLVM emission"
                        | MirBinary(scope, MirStructuredChildStart _, work) ->
                            let scopeShape = structuredScopeShapeFor scope.Type

                            let slotType, headerType, environmentType, workType =
                                structuredSlotTypes scope.Type scopeShape.Outcome.TypeId

                            let workType =
                                workType
                                |> Option.defaultWith (fun () ->
                                    invalidOp "verified structured child has no callable contract")

                            let workContract =
                                match mirTypes[workType].Kind with
                                | MirCallable contract -> contract
                                | _ -> invalidOp "verified structured child work is not callable"

                            if
                                work.Type <> workType
                                || workContract.ParameterTypes <> []
                                || workContract.ResultType <> unit.Builtins.Unit
                                || workContract.FailureType <> Some scopeShape.Outcome.FailureType
                            then
                                invalidOp "verified structured child work has the wrong terminal contract"

                            let child = structuredChildShape value.Type workType scopeShape.StartErrorType
                            let scopeAddress = addressOf locals scope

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

                            let returnedWork () = emitValue locals work

                            let capacityResult () =
                                let payload =
                                    builder.BuildInsertValue(
                                        (llvmType child.CapacityType).Undef,
                                        returnedWork (),
                                        fieldIndexes[child.CapacityWorkField],
                                        "structured_capacity_work"
                                    )

                                nativeThreadSumCase
                                    value.Type
                                    child.CapacityCase
                                    [ child.CapacityField ]
                                    [ payload ]
                                    "structured_capacity"

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntULT,
                                    accepted,
                                    capacity,
                                    "structured_child_has_capacity"
                                ),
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
                                builder.BuildPointerCast(
                                    state,
                                    LLVMTypeRef.CreatePointer(headerType, 0u),
                                    "structured_header"
                                )

                            let slots =
                                builder.BuildPointerCast(
                                    builder.BuildStructGEP2(headerType, header, 1u, "structured_slots"),
                                    LLVMTypeRef.CreatePointer(slotType, 0u),
                                    "structured_slots_typed"
                                )

                            let slot = builder.BuildGEP2(slotType, slots, [| accepted |], "structured_slot")

                            builder.BuildStore(
                                LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                                builder.BuildStructGEP2(slotType, slot, 0u, "structured_lifecycle_initial")
                            )
                            |> ignore

                            let environmentStorage =
                                builder.BuildStructGEP2(slotType, slot, 3u, "structured_environment")

                            let environment =
                                builder.BuildPointerCast(
                                    environmentStorage,
                                    LLVMTypeRef.CreatePointer(environmentType, 0u),
                                    "structured_environment_typed"
                                )

                            let previousEnvironment = closureEnvironment

                            closureEnvironment <-
                                Some(builder.BuildStructGEP2(slotType, slot, 4u, "structured_capture_environment"))

                            let storedWork =
                                try
                                    returnedWork ()
                                finally
                                    closureEnvironment <- previousEnvironment

                            builder.BuildStore(
                                storedWork,
                                builder.BuildStructGEP2(environmentType, environment, 1u, "structured_work_address")
                            )
                            |> ignore

                            nativeThreadThunkIndex <- nativeThreadThunkIndex + 1

                            let callbackType =
                                LLVMTypeRef.CreateFunction(
                                    (if windowsTarget then context.Int32Type else pointerType),
                                    [| pointerType |],
                                    false
                                )

                            let callback =
                                llvmModule.AddFunction($"buk_structured_child_{nativeThreadThunkIndex}", callbackType)

                            let parentBlock = builder.InsertBlock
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
                                        1u,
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
                                nativeThreadSumCase
                                    scopeShape.Outcome.TypeId
                                    scopeShape.Outcome.CompletedCase
                                    [ scopeShape.Outcome.CompletedField ]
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
                                    nativeThreadSumCase
                                        scopeShape.Outcome.TypeId
                                        scopeShape.Outcome.FailedCase
                                        [ scopeShape.Outcome.FailedField ]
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
                                        nativeThreadSumCase
                                            scopeShape.Outcome.TypeId
                                            scopeShape.Outcome.PanickedCase
                                            [ scopeShape.Outcome.PanickedField ]
                                            [ LLVMValueRef.CreateConstNull(llvmType scopeShape.Outcome.PanicReportType) ]
                                            "structured_child_panicked",
                                        terminal,
                                        "structured_child_terminal_panic"
                                    )

                            builder.BuildStore(
                                terminal,
                                builder.BuildStructGEP2(
                                    environmentType,
                                    callbackEnvironment,
                                    0u,
                                    "structured_child_outcome"
                                )
                            )
                            |> ignore

                            if windowsTarget then
                                builder.BuildRet(zero32) |> ignore
                            else
                                builder.BuildRet(LLVMValueRef.CreateConstNull(pointerType)) |> ignore

                            builder.PositionAtEnd parentBlock

                            let didStart, native, startError =
                                startNativeThread callback environment "structured_child_start"

                            let started =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_child_started")

                            let rejected =
                                context.AppendBasicBlock(builder.InsertBlock.Parent, "structured_child_rejected")

                            builder.BuildCondBr(didStart, started, rejected) |> ignore

                            builder.PositionAtEnd rejected

                            let platformError =
                                nativeThreadSumCase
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
                                nativeThreadSumCase
                                    scopeShape.EventType
                                    scopeShape.RejectedEventCase
                                    [ scopeShape.RejectedEventField ]
                                    [ rejectedRecord ]
                                    "structured_rejected_event"

                            let events =
                                builder.BuildLoad2(
                                    pointerType,
                                    builder.BuildStructGEP2(headerType, header, 0u, "structured_events_address"),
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
                                nativeThreadSumCase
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

                            builder.BuildStore(native, builder.BuildStructGEP2(slotType, slot, 1u, "structured_native"))
                            |> ignore

                            builder.BuildStore(
                                LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false),
                                builder.BuildStructGEP2(slotType, slot, 0u, "structured_lifecycle")
                            )
                            |> ignore

                            builder.BuildStore(
                                nativeThreadSumCase value.Type child.StartedCase [] [] "structured_started",
                                resultAddress
                            )
                            |> ignore

                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd continuation
                            builder.BuildLoad2(llvmType value.Type, resultAddress, "structured_child_result")
                        | MirBinary(scope,
                                    MirScopeSpawn _,
                                    ({ Kind = MirClosedThunk(target, captures, _, _, _) } as work)) ->
                            let sumCase typeId case payload label =
                                let tagged =
                                    builder.BuildInsertValue(
                                        (llvmType typeId).Undef,
                                        LLVMValueRef.CreateConstInt(
                                            context.Int32Type,
                                            uint64 (uint32 caseTags[case.CaseId]),
                                            false
                                        ),
                                        tagIndexes[typeId],
                                        $"scope_{label}_tag"
                                    )

                                List.zip case.Fields payload
                                |> List.fold
                                    (fun aggregate (field, item) ->
                                        builder.BuildInsertValue(
                                            aggregate,
                                            item,
                                            fieldIndexes[field.FieldId],
                                            $"scope_{label}_payload"
                                        ))
                                    tagged

                            let scopeDefinition = mirTypes[scope.Type]
                            let scopeAddress = addressOf locals scope

                            let scopeValue =
                                builder.BuildLoad2(llvmType scope.Type, scopeAddress, "scope_owner")

                            let capacityField, acceptedField =
                                match scopeDefinition.Fields with
                                | [ _; capacity; accepted ] -> capacity, accepted
                                | _ -> invalidOp "verified runtime scope has invalid storage"

                            let startedCase, capacityCase =
                                match mirTypes[value.Type].Cases with
                                | [ started; capacity ] -> started, capacity
                                | _ -> invalidOp "verified runtime scope spawn has invalid cases"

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

                            builder.BuildStore(
                                sumCase value.Type capacityCase [ emitValue locals work ] "capacity",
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

                            let called =
                                builder.BuildCall2(
                                    targetType,
                                    targetValue,
                                    captures |> List.map captureArgument |> List.toArray,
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

                            let childType = startedCase.Fields.Head.Type
                            let childDefinition = mirTypes[childType]

                            let outcomeType =
                                match childDefinition.Kind with
                                | MirOpaque representation -> representation
                                | _ -> invalidOp "verified Scope.Spawn child is not opaque"

                            let completedCase, failedCase, panickedCase =
                                match mirTypes[outcomeType].Cases with
                                | completed :: failed :: _ :: panicked :: _ -> completed, failed, panicked
                                | _ -> invalidOp "verified runtime child outcome has invalid cases"

                            let mutable outcome =
                                sumCase outcomeType completedCase [ completedValue ] "completed"

                            match failureValue with
                            | Some(condition, failed) ->
                                outcome <-
                                    builder.BuildSelect(
                                        condition,
                                        sumCase outcomeType failedCase [ failed ] "failed",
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
                                            panickedCase
                                            [ LLVMValueRef.CreateConstNull(llvmType panickedCase.Fields.Head.Type) ]
                                            "panicked",
                                        outcome,
                                        "scope_terminal_panic"
                                    )
                            | None -> ()

                            let child =
                                builder.BuildInsertValue(
                                    (llvmType childType).Undef,
                                    outcome,
                                    fieldIndexes[childDefinition.Fields.Head.FieldId],
                                    "scope_child"
                                )

                            builder.BuildStore(sumCase value.Type startedCase [ child ] "started", resultAddress)
                            |> ignore

                            builder.BuildBr continuation |> ignore
                            builder.PositionAtEnd continuation
                            builder.BuildLoad2(llvmType value.Type, resultAddress, "scope_spawn")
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
                                | MirSmallListIterator representation ->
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
                            let option = unit.Runtime.OptionCarriers[value.Type]

                            let tagged caseId =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[caseId]),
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
                                    tagged option.SomeCase,
                                    selected,
                                    fieldIndexes[option.SomeField],
                                    "small_list_remove_some"
                                )

                            builder.BuildBr continuation |> ignore

                            builder.PositionAtEnd emptyBlock
                            let emptyResult = tagged option.NoneCase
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

                            let option = unit.Runtime.OptionCarriers[value.Type]

                            let tagged caseId =
                                builder.BuildInsertValue(
                                    (llvmType value.Type).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[caseId]),
                                        false
                                    ),
                                    tagIndexes[value.Type],
                                    "span_option_tag"
                                )

                            let some =
                                builder.BuildInsertValue(
                                    tagged option.SomeCase,
                                    builder.BuildGEP2(llvmType elementType, address, [| index |], "span_element"),
                                    fieldIndexes[option.SomeField],
                                    "span_some"
                                )

                            builder.BuildSelect(
                                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, count, "span_in_bounds"),
                                some,
                                tagged option.NoneCase,
                                "span_checked"
                            )
                        | MirBinary(left, operation, right) ->
                            let leftType = left.Type

                            let unsigned =
                                left.Type = unit.Builtins.U8
                                || left.Type = unit.Builtins.Bool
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
                            | MirStructuredChildStart _ ->
                                invalidOp "structured child start reached generic binary emission"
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
                            | MirSpanFromRaw _
                            | MirMutableSpanFromRaw _ ->
                                builder.BuildInsertValue(
                                    builder.BuildInsertValue((llvmType value.Type).Undef, left, 0u, "raw_span_address"),
                                    right,
                                    1u,
                                    "raw_span_count"
                                )
                            | MirStringGetByteChecked ->
                                invalidOp "verified StringView checked byte access missed intrinsic lowering"
                            | MirSpanGetChecked
                            | MirMutableSpanGetChecked
                            | MirMutableSpanGetMutChecked
                            | MirFixedArrayGetChecked
                            | MirFixedArrayGetMutChecked
                            | MirSpanPrefix
                            | MirMutableSpanSplitAt
                            | MirFixedArrayIntoIter
                            | MirFixedArrayIndex
                            | MirListGetChecked -> invalidOp "verified span access missed intrinsic lowering"
                            | MirListAddReserved -> invalidOp "verified List.AddReserved missed intrinsic lowering"
                            | MirSmallListRemove -> invalidOp "verified SmallList.Remove missed intrinsic lowering"
                            | MirSmallListDrain -> invalidOp "verified SmallList.Drain missed intrinsic lowering"
                            | MirRetainedCallbackStart _ ->
                                invalidOp "verified retained callback start missed intrinsic lowering"
                            | MirScopeSpawn _ -> invalidOp "verified Scope.Spawn missed intrinsic lowering"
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
                                | _ ->
                                    builder.BuildExtractValue(emitValue locals receiver, fieldIndexes[field], "field")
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
                            | _ -> builder.BuildExtractValue(emitValue locals receiver, fieldIndexes[field], "payload")
                        | MirInvokeSuccess predecessor ->
                            builder.BuildLoad2(llvmType value.Type, fst invokeSlots[predecessor], "invoke_success")
                        | MirInvokeFailure predecessor ->
                            builder.BuildLoad2(llvmType value.Type, snd invokeSlots[predecessor], "invoke_failure")

                    for function' in mir.Functions do
                        if function'.Execution = Buk.Semantics.Suspending then
                            invokeSlots <- Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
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

                            function'.Parameters
                            |> List.iter (fun parameter ->
                                let field =
                                    builder.BuildStructGEP2(
                                        frameType,
                                        frame,
                                        asyncLocalIndexes[(function'.FunctionId, parameter.LocalId)],
                                        $"cancel_local_{LocalId.value parameter.LocalId}"
                                    )

                                locals.Add(
                                    parameter.LocalId,
                                    if parameter.Mode = Change then
                                        builder.BuildLoad2(pointerType, field, "cancel_change_parameter")
                                    else
                                        field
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
                                    | MirSuspendPoint _ ->
                                        invalidOp "verified suspend point has no invoke cancellation plan"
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
                                |> List.map (fun (point, plan) ->
                                    point, plan, context.AppendBasicBlock(cancel, $"cancel_{point}"))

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
                                        captures
                                        |> List.map (fun (local, mode, typeId, _) ->
                                            if mode = Change then
                                                locals[local]
                                            else
                                                loadLocal local typeId "cancel_capture")

                                    builder.BuildCall2(targetType, targetValue, arguments |> List.toArray, "")
                                    |> ignore
                                | MirStaticCleanup(owner, ownerType, target) ->
                                    let targetValue, targetType = functions[target]

                                    builder.BuildCall2(
                                        targetType,
                                        targetValue,
                                        [| loadLocal owner ownerType "cancel_owner" |],
                                        ""
                                    )
                                    |> ignore
                                | MirIntrinsicCleanup(owner, ownerType, operation) ->
                                    emitValue
                                        locals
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
                                    dischargeCallableEnvironment
                                        (loadLocal owner ownerType "cancel_callable_owner")
                                        "cancel_callable_discharge"
                                | MirStaticPlaceCleanup(place, target) ->
                                    let targetValue, targetType = functions[target]

                                    builder.BuildCall2(
                                        targetType,
                                        targetValue,
                                        [| emitValue locals (placeValue place) |],
                                        ""
                                    )
                                    |> ignore
                                | MirIntrinsicPlaceCleanup(place, operation) ->
                                    emitValue
                                        locals
                                        { Kind =
                                            MirUnary(
                                                operation,
                                                { Kind = MirTransfer(true, None, placeValue place)
                                                  Type = place.Type }
                                            )
                                          Type = unit.Builtins.Unit }
                                    |> ignore
                                | MirCallablePlaceCleanup place ->
                                    dischargeCallableEnvironment
                                        (emitValue locals (placeValue place))
                                        "cancel_callable_place_discharge"

                            let completeCancellation () =
                                let cancelScheduler =
                                    builder.BuildPointerCast(
                                        cancel.GetParam(0u),
                                        asyncSchedulerPointerType,
                                        "cancel_scheduler"
                                    )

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

                                builder.BuildCall2(
                                    asyncReleaseType,
                                    asyncRelease,
                                    [| cancelScheduler; cancel.GetParam(1u) |],
                                    ""
                                )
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

                                builder.BuildCall2(
                                    asyncReleaseType,
                                    asyncRelease,
                                    [| cancelScheduler; cancel.GetParam(1u) |],
                                    ""
                                )
                                |> ignore

                                builder.BuildRetVoid() |> ignore

                            for _, plan, target in cases do
                                builder.PositionAtEnd target
                                plan.Actions |> List.iter emitAction

                                plan.Reclaims
                                |> List.iter (fun place ->
                                    reclaimValue place.Type (emitValue locals (placeValue place)))

                                completeCancellation ()

                            builder.PositionAtEnd invalid
                            builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
                            builder.BuildUnreachable() |> ignore

                    for function' in mir.Functions do
                        currentFunctionId <- Some function'.FunctionId
                        invokeSlots <- Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                        let functionValue, _ = functions[function'.FunctionId]
                        let suspending = function'.Execution = Buk.Semantics.Suspending

                        let asyncCompletion =
                            if suspending then
                                unit.Runtime.AsyncFunctions[function'.FunctionId].Completion
                            else
                                unit.Runtime.Completion

                        let blocks = Dictionary<BlockId, LLVMBasicBlockRef>()

                        let asyncDispatch =
                            if suspending then
                                Some(context.AppendBasicBlock(functionValue, "async_dispatch"))
                            else
                                None

                        for block in function'.Blocks do
                            blocks.Add(block.Id, context.AppendBasicBlock(functionValue, $"bb{BlockId.value block.Id}"))

                        let locals = Dictionary<LocalId, LLVMValueRef>()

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

                                function'.Parameters
                                |> List.iter (fun parameter ->
                                    let field =
                                        builder.BuildStructGEP2(
                                            frameType,
                                            frame,
                                            asyncLocalIndexes[(function'.FunctionId, parameter.LocalId)],
                                            $"local_{LocalId.value parameter.LocalId}"
                                        )

                                    locals.Add(
                                        parameter.LocalId,
                                        if parameter.Mode = Change then
                                            builder.BuildLoad2(pointerType, field, "change_parameter")
                                        else
                                            field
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
                                        invokeSlots.Add(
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
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                state,
                                                expected,
                                                "async_state_matches"
                                            ),
                                            blocks[block.Id],
                                            invalidState
                                        )
                                        |> ignore
                                    else
                                        let next = context.AppendBasicBlock(functionValue, "async_dispatch_next")

                                        builder.BuildCondBr(
                                            builder.BuildICmp(
                                                LLVMIntPredicate.LLVMIntEQ,
                                                state,
                                                expected,
                                                "async_state_matches"
                                            ),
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

                        let completeAsync tag (value: LLVMValueRef option) =
                            let _, frame = asyncFrame |> Option.get

                            let header =
                                builder.BuildPointerCast(
                                    frame,
                                    LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                                    "async_header"
                                )

                            let headerField role (name: string) =
                                builder.BuildStructGEP2(asyncHeaderType, header, runtimeHeaderIndex role, name)

                            let scheduler =
                                builder.BuildPointerCast(
                                    functionValue.GetParam(0u),
                                    asyncSchedulerPointerType,
                                    "async_scheduler"
                                )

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
                                builder.BuildLoad2(
                                    pointerType,
                                    headerField ParentFrame "async_parent_address",
                                    "async_parent"
                                )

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
                                builder.BuildPointerCast(
                                    parent,
                                    LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                                    "async_parent_header"
                                )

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

                            builder.BuildCall2(
                                asyncEnqueueType,
                                asyncEnqueue,
                                [| scheduler; parent |],
                                "async_parent_cancel_enqueued"
                            )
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

                            builder.BuildCall2(
                                asyncEnqueueType,
                                asyncEnqueue,
                                [| scheduler; parent |],
                                "async_parent_enqueued"
                            )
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
                            if suspending then
                                ()
                            else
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

                                                builder.BuildLoad2(
                                                    llvmType parameter.Type,
                                                    storage,
                                                    "ffi_export_argument"
                                                )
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
                                        locals.Add(
                                            local,
                                            builder.BuildAlloca(llvmType type', $"local_{LocalId.value local}")
                                        )
                                | _ -> ()

                        let startAsyncChild
                            (blockId: BlockId)
                            (targetInitializer: LLVMValueRef)
                            (targetInitializerType: LLVMTypeRef)
                            (environment: LLVMValueRef)
                            (arguments: MirValue list)
                            (success: BlockId)
                            (failure: BlockId option)
                            (panic: BlockId option)
                            (successDestination: LLVMValueRef)
                            (failureDestination: LLVMValueRef option)
                            =
                            let _, parentFrame = asyncFrame |> Option.get

                            let scheduler =
                                builder.BuildPointerCast(
                                    functionValue.GetParam(0u),
                                    asyncSchedulerPointerType,
                                    "async_scheduler"
                                )

                            let awaitPoint = asyncAwaitPoints[(function'.FunctionId, blockId)]

                            let parentHeader =
                                builder.BuildPointerCast(
                                    parentFrame,
                                    LLVMTypeRef.CreatePointer(asyncHeaderType, 0u),
                                    "async_parent_header"
                                )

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
                                       |> List.map (fun (_, argument) ->
                                           match argument.Kind with
                                           | MirPass(_, Change, _, _, _) -> pointerType.Undef
                                           | MirPass _ -> (llvmType argument.Type).Undef
                                           | _ -> invalidOp "verified invoke argument has no passing mode") |]

                            let requiredBytes =
                                builder.BuildCall2(
                                    targetInitializerType,
                                    targetInitializer,
                                    queryArguments,
                                    "async_child_required_bytes"
                                )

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
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntULE,
                                    requiredBytes,
                                    configuredBytes,
                                    "async_child_fits"
                                ),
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
                                    LLVMValueRef.CreateConstInt(
                                        context.Int8Type,
                                        uint64 runtimePolicy.CapacityTerminal,
                                        false
                                    ),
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
                                   yield
                                       builder.BuildPointerCast(
                                           successDestination,
                                           pointerType,
                                           "async_success_destination"
                                       )
                                   yield
                                       failureDestination
                                       |> Option.map (fun value ->
                                           builder.BuildPointerCast(value, pointerType, "async_failure_destination"))
                                       |> Option.defaultValue (LLVMValueRef.CreateConstNull(pointerType))
                                   yield!
                                       orderedArguments
                                       |> List.map (fun (_, argument) ->
                                           match argument.Kind with
                                           | MirPass(_, Change, _, _, passed) -> addressOf locals passed
                                           | MirPass(_, _, _, _, passed) -> emitValue locals passed
                                           | _ -> invalidOp "verified invoke argument has no passing mode") |]

                            builder.BuildCall2(
                                targetInitializerType,
                                targetInitializer,
                                initializeArguments,
                                "async_child_initialized"
                            )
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

                            builder.BuildCall2(
                                asyncEnqueueType,
                                asyncEnqueue,
                                [| scheduler; child |],
                                "async_child_enqueued"
                            )
                            |> ignore

                            builder.BuildRetVoid() |> ignore

                        let startAsyncInvoke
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
                                arguments
                                success
                                failure
                                panic
                                successDestination
                                failureDestination

                        let startAsyncInterfaceInvoke
                            (blockId: BlockId)
                            subject
                            interfaceId
                            slot
                            (arguments: MirValue list)
                            (success: BlockId)
                            (failure: BlockId option)
                            (panic: BlockId option)
                            =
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
                                | 0, { Kind = MirPass(0, Look, _, _, passed) } -> emitValue locals passed
                                | _ -> invalidOp "verified erased receiver has no Look passing mode"

                            let data = builder.BuildExtractValue(receiver, 0u, "async_dispatch_data")

                            let initializer =
                                builder.BuildExtractValue(receiver, 1u, "async_dispatch_initializer")

                            let successSlot, failureSlot = invokeSlots[blockId]

                            startAsyncChild
                                blockId
                                (builder.BuildPointerCast(initializer, pointerType, "async_dispatch_target"))
                                (asyncInitializerType method'.ParameterModes.Tail method'.ParameterTypes.Tail)
                                data
                                (ordered.Tail |> List.map snd)
                                success
                                failure
                                panic
                                successSlot
                                (failure |> Option.map (fun _ -> failureSlot))

                        if suspending then
                            // Resume-local operation outcomes are stack temporaries, but their
                            // addresses must dominate every state target and must precede the
                            // dispatch terminator. The state-chain builder intentionally leaves
                            // its insertion point at the final, already-terminated test block.
                            builder.PositionBefore((asyncDispatch |> Option.get).Terminator)

                        for block in function'.Blocks do
                            match block.Terminator with
                            | Some(MirInvoke(target, _, _, _)) when
                                not suspending || execution target <> Buk.Semantics.Suspending
                                ->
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
                            | Some(MirInvokePanic(target, _, _, _)) when
                                not suspending || execution target <> Buk.Semantics.Suspending
                                ->
                                let target = exits[target]

                                let success =
                                    builder.BuildAlloca(
                                        llvmType target.SuccessType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | Some(MirInvokeNoPanic(target, _, _)) when
                                not suspending || execution target <> Buk.Semantics.Suspending
                                ->
                                let target = exits[target]

                                let success =
                                    builder.BuildAlloca(
                                        llvmType target.SuccessType,
                                        $"invoke_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | Some(MirInvokeFailurePanic(target, _, _, _, _)) when
                                not suspending || execution target <> Buk.Semantics.Suspending
                                ->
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

                                if suspending && contract.Execution = Buk.Semantics.Suspending then
                                    ()
                                else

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
                            | Some(MirInterfaceInvoke(subject, interfaceId, slot, _, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, slot, _, _, _))
                            | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, _, _, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, slot, _, _, _, _, _)) when
                                suspending
                                && erasedInterfaces.ContainsKey subject
                                && (interfaces[interfaceId].Methods
                                    |> List.find (fun method' -> method'.FunctionId = slot)
                                    |> _.Execution) = Buk.Semantics.Suspending
                                ->
                                ()
                            | Some(MirInterfaceInvoke _)
                            | Some(MirInterfaceInvokeNoPanic _)
                            | Some(MirInterfaceInvokePanic _)
                            | Some(MirInterfaceInvokeFailurePanic _) ->
                                invalidOp "interface panic invoke reached LLVM emission"
                            | Some(MirSystemBoxAllocate(_, boxType, _, _, _, _)) ->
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
                            | Some(MirCheckedBinary(_, _, _, resultType, _, _)) ->
                                let success =
                                    builder.BuildAlloca(
                                        llvmType resultType,
                                        $"checked_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | Some(MirCheckedRefCount(_, _, resultType, _, _)) ->
                                let success =
                                    builder.BuildAlloca(
                                        llvmType resultType,
                                        $"refcount_success_{BlockId.value block.Id}"
                                    )

                                invokeSlots.Add(block.Id, (success, success))
                            | _ -> ()

                        let frameClosureStores =
                            function'.Frame
                            |> Option.map _.AwaitPoints
                            |> Option.defaultValue []
                            |> List.collect _.FrameClosureStores
                            |> Set.ofList

                        for block in function'.Blocks do
                            builder.PositionAtEnd blocks[block.Id]

                            for index, instruction in block.Instructions |> List.indexed do
                                match instruction with
                                | MirDeclareLocal _ -> ()
                                | MirSnapshotLocal(local, value)
                                | MirStoreLocal(local, value) ->
                                    let previousEnvironment = closureEnvironment

                                    closureEnvironment <-
                                        match
                                            Set.contains (block.Id, index) frameClosureStores,
                                            asyncFrame,
                                            asyncClosureIndexes.TryGetValue((function'.FunctionId, block.Id, index))
                                        with
                                        | true, Some(frameType, frame), (true, fieldIndex) ->
                                            Some(
                                                builder.BuildStructGEP2(
                                                    frameType,
                                                    frame,
                                                    fieldIndex,
                                                    "async_callable_environment"
                                                )
                                            )
                                        | _ -> None

                                    let stored =
                                        try
                                            emitValue locals value
                                        finally
                                            closureEnvironment <- previousEnvironment

                                    builder.BuildStore(stored, locals[local]) |> ignore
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
                                | MirCancellationSnapshot _
                                | MirRetireLocal _ -> invalidOp "semantic ownership instruction reached LLVM emission"
                                | MirSuspendPoint _ -> ()
                                | MirStorageReclaim(local, typeId) ->
                                    reclaimValue
                                        typeId
                                        (builder.BuildLoad2(llvmType typeId, locals[local], "reclaim_owner"))

                            let terminator = block.Terminator

                            match terminator with
                            | Some(MirReturn value) ->
                                let returned = emitValue locals value

                                if suspending then
                                    completeAsync asyncCompletion.Success (Some returned)
                                else
                                    match exportedPlan, function'.FailureType, exits[function'.FunctionId].MayPanic with
                                    | Some plan, None, false ->
                                        match plan.Return.Passing with
                                        | Buk.Semantics.CAbiIndirect _ ->
                                            builder.BuildStore(returned, functionValue.GetParam(0u)) |> ignore
                                            builder.BuildRetVoid() |> ignore
                                        | Buk.Semantics.CAbiIgnore -> builder.BuildRetVoid() |> ignore
                                        | Buk.Semantics.CAbiDirect _ when
                                            foreignType function'.ResultType plan.Return
                                            <> llvmType function'.ResultType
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
                                if suspending then
                                    completeAsync asyncCompletion.Failure (Some(emitValue locals value))
                                else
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
                                if suspending then
                                    completeAsync asyncCompletion.Panic None
                                else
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
                            | Some(MirInvoke(target, arguments, success, failure)) when
                                execution target = Buk.Semantics.Suspending
                                ->
                                let successSlot, failureSlot = invokeSlots[block.Id]

                                startAsyncInvoke
                                    block.Id
                                    target
                                    arguments
                                    success
                                    (Some failure)
                                    None
                                    successSlot
                                    (Some failureSlot)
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
                            | Some(MirInvokePanic(target, arguments, success, panic)) when
                                execution target = Buk.Semantics.Suspending
                                ->
                                let successSlot, _ = invokeSlots[block.Id]
                                startAsyncInvoke block.Id target arguments success None (Some panic) successSlot None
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
                                if execution target = Buk.Semantics.Suspending then
                                    let successSlot, _ = invokeSlots[block.Id]
                                    startAsyncInvoke block.Id target arguments success None None successSlot None
                                else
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
                            | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) when
                                execution target = Buk.Semantics.Suspending
                                ->
                                let successSlot, failureSlot = invokeSlots[block.Id]

                                startAsyncInvoke
                                    block.Id
                                    target
                                    arguments
                                    success
                                    (Some failure)
                                    (Some panic)
                                    successSlot
                                    (Some failureSlot)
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
                            | Some(MirCallableInvoke(callable, arguments, _, _, _)) when
                                function'.ConcurrencyPrimitive = Some Buk.Semantics.RuntimeHostEntry
                                && (match mirTypes[callable.Type].Kind with
                                    | MirCallable contract -> contract.Execution = Buk.Semantics.Suspending
                                    | _ -> false)
                                ->
                                let runtimeHostPlan = unit.Runtime.RuntimeHosts[function'.FunctionId]

                                if runtimeHostPlan.BodyInvokeBlock <> block.Id then
                                    invalidOp "runtime host invocation does not match its authenticated source adapter"

                                let callableValue = emitValue locals callable

                                let initializer =
                                    builder.BuildExtractValue(callableValue, 0u, "runtime_body_initializer")

                                let environment =
                                    builder.BuildExtractValue(callableValue, 1u, "runtime_body_environment")

                                let dischargeCallable =
                                    builder.BuildLoad2(
                                        llvmType runtimeHostPlan.BodyDischargeType,
                                        locals[runtimeHostPlan.BodyDischargeLocal],
                                        "runtime_body_discharge_policy"
                                    )

                                let config =
                                    builder.BuildLoad2(
                                        llvmType runtimeHostPlan.ConfigType,
                                        locals[runtimeHostPlan.ConfigParameter],
                                        "runtime_config"
                                    )

                                let allocator =
                                    builder.BuildLoad2(
                                        llvmType unit.Builtins.Allocator,
                                        locals[runtimeHostPlan.StorageParameter],
                                        "runtime_allocator"
                                    )

                                let orderedArguments =
                                    arguments
                                    |> List.map (fun argument ->
                                        match argument.Kind with
                                        | MirPass(index, Change, _, _, passed) -> index, addressOf locals passed
                                        | MirPass(index, _, _, _, passed) -> index, emitValue locals passed
                                        | _ -> invalidOp "verified runtime body argument has no passing mode")
                                    |> List.sortBy fst
                                    |> List.map snd

                                let successSlot, failureSlot = invokeSlots[block.Id]
                                let hostType, hostProgram = plannedHosts[function'.FunctionId]

                                let outcome =
                                    builder.BuildCall2(
                                        hostType,
                                        hostProgram,
                                        [| config
                                           callableValue
                                           dischargeCallable
                                           allocator
                                           initializer
                                           environment
                                           builder.BuildPointerCast(
                                               successSlot,
                                               pointerType,
                                               "runtime_success_destination"
                                           )
                                           builder.BuildPointerCast(
                                               failureSlot,
                                               pointerType,
                                               "runtime_failure_destination"
                                           )
                                           yield! orderedArguments |],
                                        "runtime_host_outcome"
                                    )

                                builder.BuildRet(outcome) |> ignore
                            | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) when
                                match mirTypes[callable.Type].Kind with
                                | MirCallable contract -> contract.Execution = Buk.Semantics.Suspending
                                | _ -> false
                                ->
                                let contract =
                                    match mirTypes[callable.Type].Kind with
                                    | MirCallable contract -> contract
                                    | _ -> invalidOp "verified callable invoke lacks callable type"

                                let callableValue = emitValue locals callable

                                let initializer =
                                    builder.BuildExtractValue(callableValue, 0u, "async_callable_initializer")

                                let environment =
                                    builder.BuildExtractValue(callableValue, 1u, "async_callable_environment")

                                let successSlot, failureSlot = invokeSlots[block.Id]

                                startAsyncChild
                                    block.Id
                                    (builder.BuildPointerCast(initializer, pointerType, "async_callable_start"))
                                    (asyncInitializerType contract.ParameterModes contract.ParameterTypes)
                                    environment
                                    arguments
                                    success
                                    failure
                                    panic
                                    successSlot
                                    (failure |> Option.map (fun _ -> failureSlot))
                            | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) ->
                                let contract =
                                    match mirTypes[callable.Type].Kind with
                                    | MirCallable contract -> contract
                                    | _ -> invalidOp "verified callable invoke lacks callable type"

                                if contract.Execution <> Buk.Semantics.Direct then
                                    invalidOp "suspending callable invocation reached direct LLVM emission"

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
                            | Some(MirInterfaceInvoke(subject, interfaceId, slot, arguments, success, failure, _)) ->
                                startAsyncInterfaceInvoke
                                    block.Id
                                    subject
                                    interfaceId
                                    slot
                                    arguments
                                    success
                                    (Some failure)
                                    None
                            | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, slot, arguments, success, _)) ->
                                startAsyncInterfaceInvoke block.Id subject interfaceId slot arguments success None None
                            | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic, _)) ->
                                startAsyncInterfaceInvoke
                                    block.Id
                                    subject
                                    interfaceId
                                    slot
                                    arguments
                                    success
                                    None
                                    (Some panic)
                            | Some(MirInterfaceInvokeFailurePanic(subject,
                                                                  interfaceId,
                                                                  slot,
                                                                  arguments,
                                                                  success,
                                                                  failure,
                                                                  panic,
                                                                  _)) ->
                                startAsyncInterfaceInvoke
                                    block.Id
                                    subject
                                    interfaceId
                                    slot
                                    arguments
                                    success
                                    (Some failure)
                                    (Some panic)
                            | Some(MirBoxCreate _) -> invalidOp "semantic Box.Create reached LLVM emission"
                            | Some(MirSystemBoxAllocate(payloadType,
                                                        boxType,
                                                        arguments,
                                                        success,
                                                        failure,
                                                        initialization)) ->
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

                                let allocate = context.AppendBasicBlock(functionValue, "box_allocate")
                                let allocated = context.AppendBasicBlock(functionValue, "box_allocated")
                                let exhausted = context.AppendBasicBlock(functionValue, "box_allocation_failed")

                                builder.BuildCondBr(allocationOverflow, exhausted, allocate) |> ignore
                                builder.PositionAtEnd allocate

                                let backing = allocatorAllocate provider contextWord allocationBytes "allocate"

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

                                if initialization.IsSome then
                                    let plan = initialization.Value
                                    let target = plan.Initializer

                                    let captures =
                                        match arguments[3].Kind with
                                        | MirCall(_, captures) -> captures
                                        | _ -> invalidOp "verified initialization lacks captures"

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

                                            allocatorReclaim provider contextWord backing "owned_array_partial"

                                            builder.BuildBr blocks[plan.Panic.Value] |> ignore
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
                                                    (if initialization.IsSome then first else zero64),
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

                                let successSlot, failureSlot = invokeSlots[block.Id]
                                builder.BuildStore(box, successSlot) |> ignore
                                builder.BuildBr(blocks[success]) |> ignore

                                builder.PositionAtEnd exhausted

                                match mirTypes[boxType].Kind with
                                | MirBox payload
                                | MirShared payload when payload = payloadType -> dischargeOwnedValue payloadType first
                                | _ -> ()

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

                                let provider =
                                    builder.BuildExtractValue(
                                        listValue,
                                        owner.ProviderWordIndex,
                                        "list_reserve_provider"
                                    )

                                let contextWord =
                                    builder.BuildExtractValue(listValue, owner.ContextWordIndex, "list_reserve_context")

                                let backing =
                                    builder.BuildExtractValue(
                                        listValue,
                                        owner.BackingPointerIndex,
                                        "list_reserve_backing"
                                    )

                                let resized =
                                    allocatorResize
                                        provider
                                        contextWord
                                        backing
                                        (builder.BuildMul(
                                            desired,
                                            LLVMValueRef.CreateConstInt(context.Int64Type, elementBytes, false),
                                            "list_reserve_bytes"
                                        ))
                                        "list_reserve"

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
                            | Some(MirCheckedBinary(list, MirListAddReserved, payload, _, success, panic)) ->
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
                                    builder.BuildICmp(
                                        LLVMIntPredicate.LLVMIntEQ,
                                        dispatchWord,
                                        zero64,
                                        "list_add_trivial"
                                    ),
                                    blocks[panic],
                                    discharge
                                )
                                |> ignore

                                builder.PositionAtEnd discharge

                                let dispatchType =
                                    LLVMTypeRef.CreateFunction(unitType, [| llvmType payload.Type |], false)

                                let dispatch =
                                    builder.BuildIntToPtr(dispatchWord, pointerType, "list_add_discharge_function")

                                builder.BuildCall2(dispatchType, dispatch, [| payloadValue |], "") |> ignore
                                builder.BuildBr blocks[panic] |> ignore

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

                                let successSlot, _ = invokeSlots[block.Id]

                                builder.BuildStore(LLVMValueRef.CreateConstNamedStruct(unitType, [||]), successSlot)
                                |> ignore

                                builder.BuildBr blocks[success] |> ignore
                            | Some(MirCheckedBinary(left, operation, right, resultType, success, panic)) ->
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
                                | MirSpanPrefix ->
                                    let count = builder.BuildExtractValue(leftValue, 1u, "span_prefix_source_count")
                                    let valid = context.AppendBasicBlock(functionValue, "span_prefix_in_bounds")

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntULE,
                                            rightValue,
                                            count,
                                            "span_prefix_valid"
                                        ),
                                        valid,
                                        blocks[panic]
                                    )
                                    |> ignore

                                    builder.PositionAtEnd valid

                                    let prefix =
                                        builder.BuildInsertValue(
                                            builder.BuildInsertValue(
                                                (llvmType resultType).Undef,
                                                builder.BuildExtractValue(leftValue, 0u, "span_prefix_address"),
                                                0u,
                                                "span_prefix_address"
                                            ),
                                            rightValue,
                                            1u,
                                            "span_prefix_count"
                                        )

                                    builder.BuildStore(prefix, successSlot) |> ignore
                                    builder.BuildBr(blocks[success]) |> ignore
                                | MirMutableSpanSplitAt ->
                                    let count = builder.BuildExtractValue(leftValue, 1u, "span_split_source_count")
                                    let valid = context.AppendBasicBlock(functionValue, "span_split_in_bounds")

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntULE,
                                            rightValue,
                                            count,
                                            "span_split_valid"
                                        ),
                                        valid,
                                        blocks[panic]
                                    )
                                    |> ignore

                                    builder.PositionAtEnd valid
                                    let address = builder.BuildExtractValue(leftValue, 0u, "span_split_address")

                                    let payload =
                                        match mirTypes[left.Type].Kind with
                                        | MirMutableSpan payload -> payload
                                        | _ -> invalidOp "verified MutableSpan.SplitAtMut lacks mutable span input"

                                    let rightAddress =
                                        builder.BuildGEP2(
                                            llvmType payload,
                                            address,
                                            [| rightValue |],
                                            "span_split_right_address"
                                        )

                                    let spanType = llvmType left.Type

                                    let leftSpan =
                                        builder.BuildInsertValue(
                                            builder.BuildInsertValue(
                                                spanType.Undef,
                                                address,
                                                0u,
                                                "span_split_left_address"
                                            ),
                                            rightValue,
                                            1u,
                                            "span_split_left_count"
                                        )

                                    let rightSpan =
                                        builder.BuildInsertValue(
                                            builder.BuildInsertValue(
                                                spanType.Undef,
                                                rightAddress,
                                                0u,
                                                "span_split_right_address"
                                            ),
                                            builder.BuildSub(count, rightValue, "span_split_right_count"),
                                            1u,
                                            "span_split_right_count"
                                        )

                                    let split =
                                        builder.BuildInsertValue(
                                            builder.BuildInsertValue(
                                                (llvmType resultType).Undef,
                                                leftSpan,
                                                0u,
                                                "span_split_left"
                                            ),
                                            rightSpan,
                                            1u,
                                            "span_split_right"
                                        )

                                    builder.BuildStore(split, successSlot) |> ignore
                                    builder.BuildBr(blocks[success]) |> ignore
                                | MirFixedArrayIndex ->
                                    let payload, length =
                                        match layoutsByType[left.Type].Representation with
                                        | PlannedFixedArray(payload, length) -> payload, length
                                        | _ -> invalidOp "verified fixed-array index lacks fixed-array layout"

                                    let valid = context.AppendBasicBlock(functionValue, "array_index_in_bounds")

                                    builder.BuildCondBr(
                                        builder.BuildICmp(
                                            LLVMIntPredicate.LLVMIntULT,
                                            rightValue,
                                            LLVMValueRef.CreateConstInt(context.Int64Type, length, false),
                                            "array_index_valid"
                                        ),
                                        valid,
                                        blocks[panic]
                                    )
                                    |> ignore

                                    builder.PositionAtEnd valid
                                    let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                                    let storage =
                                        builder.BuildStructGEP2(
                                            llvmType left.Type,
                                            addressOf locals left,
                                            0u,
                                            "array_storage"
                                        )

                                    let address =
                                        builder.BuildGEP2(
                                            innerType,
                                            storage,
                                            [| zero64; rightValue |],
                                            "array_element_address"
                                        )

                                    let indexed =
                                        match mirTypes.TryGetValue resultType with
                                        | true, { Kind = MirView viewed } when viewed = payload -> address
                                        | _ -> builder.BuildLoad2(llvmType payload, address, "array_element")

                                    builder.BuildStore(indexed, successSlot) |> ignore
                                    builder.BuildBr(blocks[success]) |> ignore
                                | _ -> invalidOp "unsupported operator reached checked binary terminator"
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


                    let processExit =
                        unit.Abi.ProcessExitSymbol
                        |> Option.map (fun symbol ->
                            let exitType =
                                LLVMTypeRef.CreateFunction(context.VoidType, [| context.Int32Type |], false)

                            exitType, llvmModule.AddFunction(symbol, exitType))

                    let finishStartup result =
                        match processExit with
                        | Some(exitType, exitFunction) ->
                            builder.BuildCall2(exitType, exitFunction, [| result |], "") |> ignore
                            builder.BuildUnreachable() |> ignore
                        | None -> builder.BuildRet result |> ignore

                    let startupType =
                        LLVMTypeRef.CreateFunction(
                            context.Int32Type,
                            (match processArguments.Acquisition with
                             | WindowsCommandLine _ -> Array.empty
                             | NativeEntryArguments -> [| context.Int32Type; pointerType |]),
                            false
                        )

                    let startup = llvmModule.AddFunction(unit.Abi.Symbol, startupType)
                    let startupEntry = context.AppendBasicBlock(startup, "entry")
                    builder.PositionAtEnd startupEntry

                    let main =
                        match mir.MainFunctionId with
                        | Some main -> Some(main, functions[main])
                        | None when not emitStartup -> None
                        | None -> invalidOp "verified executable has no Main function"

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

                    let argumentCount, argumentValues =
                        match acquireArguments with
                        | Some(getType, get, parseType, parse, _, _) ->
                            let countAddress = builder.BuildAlloca(context.Int32Type, "argument_count_out")
                            let command = builder.BuildCall2(getType, get, Array.empty, "command_line")

                            let values =
                                builder.BuildCall2(parseType, parse, [| command; countAddress |], "argument_values")

                            let acquired = context.AppendBasicBlock(startup, "arguments_acquired")
                            let failed = context.AppendBasicBlock(startup, "arguments_unavailable")

                            builder.BuildCondBr(
                                builder.BuildICmp(
                                    LLVMIntPredicate.LLVMIntNE,
                                    values,
                                    LLVMValueRef.CreateConstNull(pointerType),
                                    "arguments_available"
                                ),
                                acquired,
                                failed
                            )
                            |> ignore

                            builder.PositionAtEnd failed

                            finishStartup (
                                LLVMValueRef.CreateConstInt(
                                    context.Int32Type,
                                    uint64 processArguments.FailureExitCode,
                                    false
                                )
                            )

                            builder.PositionAtEnd acquired
                            builder.BuildLoad2(context.Int32Type, countAddress, "argument_count"), values
                        | None -> startup.GetParam(0u), startup.GetParam(1u)

                    let argumentsValid = context.AppendBasicBlock(startup, "arguments_valid")
                    let argumentsInvalid = context.AppendBasicBlock(startup, "arguments_invalid")

                    let nonnegativeCount =
                        builder.BuildICmp(
                            LLVMIntPredicate.LLVMIntSGE,
                            argumentCount,
                            LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                            "argument_count_nonnegative"
                        )

                    let vectorAvailable =
                        builder.BuildOr(
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                argumentCount,
                                LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                                "arguments_empty"
                            ),
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntNE,
                                argumentValues,
                                LLVMValueRef.CreateConstNull(pointerType),
                                "argument_vector_available"
                            ),
                            "argument_vector_valid"
                        )

                    builder.BuildCondBr(
                        builder.BuildAnd(nonnegativeCount, vectorAvailable, "arguments_input_valid"),
                        argumentsValid,
                        argumentsInvalid
                    )
                    |> ignore

                    builder.PositionAtEnd argumentsInvalid

                    match acquireArguments with
                    | Some(_, _, _, _, freeType, free) ->
                        builder.BuildCall2(freeType, free, [| argumentValues |], "") |> ignore
                    | None -> ()

                    finishStartup (
                        LLVMValueRef.CreateConstInt(context.Int32Type, uint64 processArguments.FailureExitCode, false)
                    )

                    builder.PositionAtEnd argumentsValid

                    builder.BuildStore(
                        builder.BuildZExt(argumentCount, context.Int64Type, "argument_count_size"),
                        processArgumentCount
                    )
                    |> ignore

                    builder.BuildStore(argumentValues, processArgumentValues) |> ignore

                    let startupArguments =
                        match
                            main
                            |> Option.bind (fun (main, _) -> Map.tryFind main mirFunctions)
                            |> Option.map _.Parameters
                        with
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
                                    builder.BuildPtrToInt(
                                        systemProvider,
                                        context.Int64Type,
                                        "system_allocator_provider_word"
                                    ),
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

                    let result =
                        match main with
                        | Some(_, (mainFunction, mainType)) ->
                            builder.BuildCall2(mainType, mainFunction, startupArguments, "main")
                        | None -> LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

                    match acquireArguments with
                    | Some(_, _, _, _, freeType, free) ->
                        builder.BuildCall2(freeType, free, [| argumentValues |], "") |> ignore
                    | None -> ()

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

                    match main with
                    | Some(mainFunctionId, _) when emitStartup && exits[mainFunctionId].MayPanic ->
                        let mainExit = exits[mainFunctionId]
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

                        finishStartup (builder.BuildExtractValue(result, 1u, "main_success"))

                        builder.PositionAtEnd panicked

                        finishStartup (
                            LLVMValueRef.CreateConstInt(
                                context.Int32Type,
                                uint64 (uint32 unit.Abi.PanicExitCode),
                                false
                            )
                        )
                    | _ -> finishStartup result

                    if not emitStartup then
                        startup.DeleteFunction()

                    llvmModule.Verify LLVMVerifierFailureAction.LLVMReturnStatusAction
                    action llvmModule
                finally
                    llvmModule.Dispose()
            with problem ->
                Error $"LLVM002 {problem}"
