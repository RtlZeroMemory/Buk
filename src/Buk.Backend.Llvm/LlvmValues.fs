// What this file is:
// The mutually recursive MIR value and address lowering boundary.
// What it does:
// Dispatches value families, emits call arguments with their planned passing (a lent place,
// or an entry-block temporary for a computed value; an async child requires a place), and
// interns module string data without pre-evaluating family operands. Stores a value into its
// place; a repeat initializer of more than 64 flattened elements is filled in memory there
// (decision RA1): a constant global and memcpy, memset when every byte is equal, or a counted
// store loop. Without a place it fills a fresh entry-block slot. Smaller repeats keep their
// aggregate-value lowering, so their objects do not change.
// Why and how:
// Each recursive operation receives FunctionState, so nested emission follows the active builder. Family owners choose evaluation order and give generated helper bodies separate builders.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open LLVMSharp.Interop

open LlvmState

module internal LlvmValues =
    let stringLiteral
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (stringViewType: LLVMTypeRef)
        (naming: HelperNaming)
        (stringLiterals: Dictionary<string, LLVMValueRef>)
        (bytes: ImmutableBytes)
        =
        let pointer = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)

        let address =
            if bytes.Length = 0 then
                LLVMValueRef.CreateConstPointerNull pointer
            else
                let key = Convert.ToHexString(bytes.AsSpan())

                match stringLiterals.TryGetValue key with
                | true, globalValue -> globalValue
                | false, _ ->
                    let arrayType = LLVMTypeRef.CreateArray2(context.Int8Type, uint64 bytes.Length)

                    // Content-named (CS-NATIVE2, R6): equal text in two objects is one COMDAT.
                    let globalValue =
                        literalConstant llvmModule naming "text" arrayType 1u (bytes.AsSpan().ToArray()) (fun () ->
                            LLVMValueRef.CreateConstArray(
                                context.Int8Type,
                                Array.init bytes.Length (fun index ->
                                    LLVMValueRef.CreateConstInt(context.Int8Type, uint64 bytes[index], false))
                            ))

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


    let operations
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (foreignAbi: Map<FunctionId, PlannedForeignFunction>)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (dischargeTypes: Set<TypeId>)
        (unitType: LLVMTypeRef)
        (stringViewType: LLVMTypeRef)
        (layoutsByType: Map<TypeId, PlannedTypeLayout>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (cases: Dictionary<CaseId, PlannedCase>)
        (caseTags: Dictionary<CaseId, int64>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (sharedControlPlan: TypeId -> SharedControlBlockPlan)
        (sharedControlType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (tagValue: PlannedFunctionExit -> byte -> LLVMValueRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        (processArguments: ProcessArgumentsPlan)
        (processArgumentCount: LLVMValueRef)
        (processArgumentValues: LLVMValueRef)
        (nativeLengthType: LLVMTypeRef)
        nativeLength
        (zero32: LLVMValueRef)
        (zero64: LLVMValueRef)
        (scratchContextType: LLVMTypeRef)
        scratchProvider
        allocatorAllocate
        allocatorReclaim
        reclaimOwnedValue
        reclaimStorageBacking
        dischargeOwnedValue
        unsignedChecked
        (callableExitTypes: Dictionary<TypeId, LLVMTypeRef>)
        (interfaces: Map<InterfaceId, MirInterface>)
        (erasedInterfaces: Map<TypeId, MirErasedInterface>)
        (execution: FunctionId -> Buk.Semantics.ExecutionKind)
        (asyncInitializerTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        (importedByFunction: Map<FunctionId, MirImportedFunction>)
        (foreignType: TypeId -> Buk.Semantics.CAbiClassification -> LLVMTypeRef)
        (asyncInitializerType: MirParameterPassing list -> TypeId list -> LLVMTypeRef)
        (erasedThunks: Dictionary<TypeId * InterfaceId, LLVMValueRef>)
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
        (callableAdapters: Dictionary<FunctionId * TypeId, LLVMValueRef>)
        (structuredEventDischarges: Dictionary<TypeId, LLVMValueRef>)
        stringLiteral
        dischargeCallableEnvironment
        : AddressOf * EmitValue * StoreValue * PassArgument * PassArgument =
        // The aggregate a field or case payload belongs to: a view receiver projects
        // from its referent.
        let projectionOwner (receiver: MirValue) =
            match mirTypes[receiver.Type].Kind with
            | MirView payload
            | MirMutView payload -> payload
            | _ -> receiver.Type

        // MIR encodes a projection that lends a field as a result of type View[T] or
        // MutView[T] over the field's declared type T. Any other result is the field's
        // own value, including a field that is itself declared as a view token.
        let lendsField (receiver: MirValue) (field: FieldId) (resultType: TypeId) =
            let owner = mirTypes[projectionOwner receiver]

            let declared =
                owner.Fields @ (owner.Cases |> List.collect _.Fields)
                |> List.tryFind (fun candidate -> candidate.FieldId = field)
                |> Option.map _.Type
                |> Option.defaultWith (fun () -> invalidOp "verified field projection names no declared field")

            match Map.tryFind resultType mirTypes |> Option.map _.Kind with
            | Some(MirView payload)
            | Some(MirMutView payload) -> payload = declared
            | _ -> false

        // The values whose addressOf is the storage that holds them. A projection that
        // lends a field is a view of that field: its value is the field's address,
        // held nowhere.
        let rec isPlace (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _
            | MirUnary(MirViewRead, _) -> true
            | MirTransfer(_, _, nested) -> isPlace nested
            | MirField(receiver, field) ->
                if lendsField receiver field value.Type then
                    false
                else
                    match layoutsByType[receiver.Type].Representation with
                    | PlannedAddress _ -> true
                    | _ -> isPlace receiver
            | MirCasePayload(receiver, _, field, _) ->
                match mirTypes[receiver.Type].Kind with
                | MirView _
                | MirMutView _ -> not (lendsField receiver field value.Type)
                | _ -> isPlace receiver
            | _ -> false

        // RA1's bound: a repeat whose flattened element count exceeds it lowers to memory.
        let repeatAggregateLimit = 64UL

        // The flattened element count of a fixed-array type, saturating just above the bound.
        let rec flattenedElements typeId =
            match Map.tryFind typeId layoutsByType with
            | Some { Representation = PlannedFixedArray(payload, extent) } when extent > 0UL ->
                let inner = flattenedElements payload

                if inner > repeatAggregateLimit / extent then
                    repeatAggregateLimit + 1UL
                else
                    extent * inner
            | Some { Representation = PlannedFixedArray _ } -> 0UL
            | _ -> 1UL

        let largeRepeat (value: MirValue) =
            match value.Kind with
            | MirFixedArrayRepeat(_, KnownExtent _) -> flattenedElements value.Type > repeatAggregateLimit
            | _ -> false

        // The one byte value every in-memory byte of constant `value` holds, when there is one.
        // Only integers, zeros and aggregates of them qualify; anything else is copied.
        let rec uniformByte (value: LLVMValueRef) =
            let valueType = value.TypeOf

            if value.IsNull then
                Some 0uy
            else
                match valueType.Kind with
                | LLVMTypeKind.LLVMIntegerTypeKind when value.IsAConstantInt.Handle <> IntPtr.Zero ->
                    let width = valueType.IntWidth
                    let bits = value.ConstIntZExt

                    if width = 1u then
                        Some(byte bits)
                    elif width % 8u = 0u && width <= 64u then
                        let first = byte bits

                        if
                            List.forall (fun index -> byte (bits >>> (8 * index)) = first) [ 0 .. int (width / 8u) - 1 ]
                        then
                            Some first
                        else
                            None
                    else
                        None
                | LLVMTypeKind.LLVMStructTypeKind
                | LLVMTypeKind.LLVMArrayTypeKind ->
                    let count =
                        if valueType.Kind = LLVMTypeKind.LLVMStructTypeKind then
                            valueType.StructElementTypesCount
                        else
                            valueType.ArrayLength

                    let elements =
                        [ for index in 0u .. count - 1u ->
                              uniformByte (
                                  LLVMValueRef.op_Implicit (
                                      LLVM.GetAggregateElement(LLVMValueRef.op_Implicit value, index)
                                  )
                              ) ]

                    match elements with
                    | Some first :: rest when rest |> List.forall ((=) (Some first)) -> Some first
                    | _ -> None
                | _ -> None

        let rec addressOf (functionState: FunctionState) (value: MirValue) =
            let builder = functionState.Builder
            let locals = functionState.Locals

            match value.Kind with
            | MirLoadLocal local -> locals[local]
            | MirUnary(MirViewRead, operand) -> emitValue functionState operand
            | MirTransfer(_, _, nested) -> addressOf functionState nested
            | MirUnary((MirFixedArrayAsMutableSpan | MirListAsMutableSpan | MirSmallListAsMutableSpan), _) ->
                let storage = entryAlloca builder (llvmType value.Type) "mutable_span_argument"
                builder.BuildStore(emitValue functionState value, storage) |> ignore
                storage
            | MirField(receiver, field) ->
                match layoutsByType[receiver.Type].Representation with
                | PlannedAddress payload ->
                    builder.BuildStructGEP2(
                        llvmType payload,
                        emitValue functionState receiver,
                        fieldIndexes[field],
                        "view_field_address"
                    )
                | _ ->
                    builder.BuildStructGEP2(
                        llvmType receiver.Type,
                        addressOf functionState receiver,
                        fieldIndexes[field],
                        "field_address"
                    )
            // A case payload is a member of its union's storage, as `emitValue` reads it.
            // A lent payload is itself an address held nowhere, so it has no place.
            | MirCasePayload(receiver, _, field, _) when isPlace value ->
                match mirTypes[receiver.Type].Kind with
                | MirView payload
                | MirMutView payload ->
                    builder.BuildStructGEP2(
                        llvmType payload,
                        emitValue functionState receiver,
                        fieldIndexes[field],
                        "view_payload_address"
                    )
                | _ ->
                    builder.BuildStructGEP2(
                        llvmType receiver.Type,
                        addressOf functionState receiver,
                        fieldIndexes[field],
                        "payload_address"
                    )
            | MirClosedThunk _
            | MirFunctionAddress _ ->
                let storage = entryAlloca builder (llvmType value.Type) "scoped_callable"
                builder.BuildStore(emitValue functionState value, storage) |> ignore
                storage
            // A payload lent through a view receiver (a `for` element over a Span) is a view
            // value held nowhere: a Look or Change capture of its binding reads a slot that
            // holds that view, as a scoped callable's does (IE-38).
            | MirCasePayload(receiver, _, field, _) when lendsField receiver field value.Type ->
                let storage = entryAlloca builder (llvmType value.Type) "lent_payload"
                builder.BuildStore(emitValue functionState value, storage) |> ignore
                storage
            | _ -> invalidOp "verified Change argument is not an addressable place"

        and emitValue (functionState: FunctionState) (value: MirValue) =
            let builder = functionState.Builder
            let locals = functionState.Locals
            let toForeign = LlvmCallables.toForeign llvmType foreignType functionState

            let fromForeign = LlvmCallables.fromForeign llvmType foreignType functionState

            let dischargeSmallList =
                LlvmCleanup.dischargeSmallList
                    context
                    unit
                    mirTypes
                    unitType
                    llvmType
                    pointerType
                    trapType
                    trapFunction
                    zero64
                    reclaimOwnedValue
                    addressOf
                    functionState

            let dischargeList =
                LlvmCleanup.dischargeList
                    context
                    unit
                    mirTypes
                    unitType
                    llvmType
                    pointerType
                    trapType
                    trapFunction
                    zero64
                    reclaimOwnedValue
                    addressOf
                    functionState

            let sharedParts =
                LlvmCleanup.sharedParts mirTypes sharedControlType emitValue functionState

            let atomicIncrement =
                LlvmCleanup.atomicIncrement context trapType trapFunction zero64 functionState

            let freeShared =
                LlvmCleanup.freeShared context sharedControlPlan pointerType allocatorReclaim functionState

            let releaseWeak =
                LlvmCleanup.releaseWeak context sharedControlPlan freeShared functionState

            let emitClosureCleanup =
                LlvmCallables.emitClosureCleanup
                    context
                    llvmModule
                    unit
                    llvmType
                    functions
                    pointerType
                    reclaimOwnedValue
                    reclaimStorageBacking
                    caches
                    emitValue
                    functionState

            match value.Kind with
            | MirInterfaceMethodAddress _ ->
                invalidOp "admitted executable MIR retains an unresolved Discharge selection"
            | MirScalarConstantRecipe _
            | MirConstantParameter _ -> invalidOp "admitted executable MIR retains an unresolved constant parameter"
            | MirScratchAllocator(local, _) ->
                let contextSlot, backingSlot, capacity = functionState.ScratchSlots[local]

                let backing =
                    if LlvmStorage.oracleEnabled unit then
                        LlvmStorage.enterOracleScratch context builder capacity
                    else
                        builder.BuildPointerCast(backingSlot, pointerType, "scratch_base")

                builder.BuildStore(
                    backing,
                    builder.BuildStructGEP2(scratchContextType, contextSlot, 0u, "scratch_base_address")
                )
                |> ignore

                builder.BuildStore(
                    LLVMValueRef.CreateConstInt(context.Int64Type, capacity, false),
                    builder.BuildStructGEP2(scratchContextType, contextSlot, 1u, "scratch_capacity_address")
                )
                |> ignore

                builder.BuildStore(
                    zero64,
                    builder.BuildStructGEP2(scratchContextType, contextSlot, 2u, "scratch_cursor_address")
                )
                |> ignore

                llvmType value.Type
                |> fun allocator -> allocator.Undef
                |> fun allocator ->
                    builder.BuildInsertValue(
                        allocator,
                        builder.BuildPtrToInt(scratchProvider, context.Int64Type, "scratch_provider_word"),
                        unit.Layout.CapturedCapabilities.Head.ProviderWordIndex,
                        "scratch_allocator_provider"
                    )
                |> fun allocator ->
                    builder.BuildInsertValue(
                        allocator,
                        builder.BuildPtrToInt(contextSlot, context.Int64Type, "scratch_context_word"),
                        unit.Layout.CapturedCapabilities.Head.ContextWordIndex,
                        "scratch_allocator_context"
                    )
            | MirInt32Constant number -> LLVMValueRef.CreateConstInt(llvmType value.Type, uint64 (int64 number), true)
            | MirFloatConstant bits ->
                let integerType =
                    if value.Type = unit.Builtins.F32 then
                        context.Int32Type
                    else
                        context.Int64Type

                LLVMValueRef.CreateConstBitCast(
                    LLVMValueRef.CreateConstInt(integerType, bits, false),
                    llvmType value.Type
                )
            | MirInt64Constant number -> LLVMValueRef.CreateConstInt(llvmType value.Type, uint64 number, true)
            | MirUnsignedConstant number -> LLVMValueRef.CreateConstInt(llvmType value.Type, number, false)
            | MirStringConstant bytes -> stringLiteral bytes
            | MirBooleanConstant boolean ->
                LLVMValueRef.CreateConstInt(context.Int1Type, (if boolean then 1UL else 0UL), false)
            | MirUnitConstant -> LLVMValueRef.CreateConstNamedStruct(unitType, [||])
            | MirLoadLocal local ->
                builder.BuildLoad2(llvmType value.Type, locals[local], $"load_{LocalId.value local}")
            | MirStructuredCallbackScope _
            | MirUnary(MirRetainedCallbackFinish _, _)
            | MirBinary(_, MirRetainedCallbackStart _, _)
            | MirBinary(_, MirStructuredChildStart _, _)
            | MirBinary(_, MirScopeSpawn _, { Kind = MirClosedThunk _ }) ->
                LlvmConcurrency.emit
                    context
                    llvmModule
                    unit
                    dischargeTypes
                    unitType
                    fieldIndexes
                    llvmType
                    functions
                    exitTypes
                    exits
                    tagValue
                    pointerType
                    zero32
                    zero64
                    allocatorAllocate
                    allocatorReclaim
                    dischargeOwnedValue
                    unsignedChecked
                    callableExitTypes
                    structuredScopePlan
                    structuredChildPlan
                    structuredScopePlanFor
                    nativeThreadPlan
                    nativeThreadHandlePlan
                    nativeThreadSpawnPlan
                    nativeThreadSumCase
                    startNativeThread
                    joinNativeThread
                    structuredSlotTypes
                    caches
                    structuredEventDischarges
                    addressOf
                    emitValue
                    passArgument
                    functionState
                    value
            | MirAtomicOperation _ ->
                LlvmAtomics.emit
                    context
                    unit
                    mirTypes
                    unitType
                    layoutsByType
                    fieldIndexes
                    caseTags
                    tagIndexes
                    llvmType
                    addressOf
                    emitValue
                    functionState
                    value
            | MirFunctionAddress _
            | MirClosedThunk _
            | MirCallableCall _
            | MirCall _
            | MirInterfaceCall _
            | MirOpaquePack _
            | MirErasedPack _ ->
                LlvmCallables.emit
                    context
                    llvmModule
                    unit
                    foreignAbi
                    mirTypes
                    fieldIndexes
                    llvmType
                    functions
                    exits
                    pointerType
                    callableExitTypes
                    interfaces
                    erasedInterfaces
                    execution
                    asyncInitializerTypes
                    asyncInitializers
                    importedByFunction
                    asyncInitializerType
                    erasedThunks
                    caches
                    callableAdapters
                    toForeign
                    fromForeign
                    emitClosureCleanup
                    addressOf
                    emitValue
                    passArgument
                    functionState
                    value
            | MirUnary _
            | MirBinary _
            | MirFloatOperation _
            | MirIntegerNamed _ ->
                LlvmPrimitives.emit
                    context
                    llvmModule
                    unit
                    mirTypes
                    unitType
                    stringViewType
                    layoutsByType
                    fieldIndexes
                    caseTags
                    tagIndexes
                    llvmType
                    sharedControlPlan
                    functions
                    trapType
                    trapFunction
                    pointerType
                    processArguments
                    processArgumentCount
                    processArgumentValues
                    nativeLengthType
                    nativeLength
                    zero64
                    dischargeOwnedValue
                    reclaimStorageBacking
                    dischargeCallableEnvironment
                    dischargeSmallList
                    dischargeList
                    sharedParts
                    atomicIncrement
                    releaseWeak
                    addressOf
                    emitValue
                    passArgument
                    functionState
                    value
            | MirTransfer(_, None, transferred) -> emitValue functionState transferred
            | MirTransfer _ -> invalidOp "unresolved transfer cleanup reached LLVM backend"
            | MirPass(_, _, _, _, passed) -> emitValue functionState passed
            | MirAwait _ -> invalidOp "semantic await reached LLVM emission"
            | MirProduct(typeId, fields) ->
                fields
                |> List.fold
                    (fun product (field, fieldValue) ->
                        builder.BuildInsertValue(
                            product,
                            emitValue functionState fieldValue,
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
                            builder.BuildInsertValue(array, emitValue functionState item, index, "array_item"))
                        innerType.Undef

                builder.BuildInsertValue((llvmType value.Type).Undef, inner, 0u, "array")
            | MirFixedArrayRepeat(_, DependentExtent _) ->
                invalidOp "dependent fixed-array repeat reached LLVM emission"
            | MirFixedArrayRepeat _ when largeRepeat value ->
                // No place receives this repeat, so it fills a fresh entry-block slot.
                let slot = entryAlloca builder (llvmType value.Type) "repeat_slot"
                fillRepeat functionState value (fun () -> slot)
                builder.BuildLoad2(llvmType value.Type, slot, "repeat")
            | MirFixedArrayRepeat(item, KnownExtent length) ->
                let item = emitValue functionState item

                let payload, plannedLength =
                    match layoutsByType[value.Type].Representation with
                    | PlannedFixedArray(payload, plannedLength) when plannedLength = length -> payload, plannedLength
                    | _ -> invalidOp "verified fixed-array repeat lacks matching layout"

                let innerType = LLVMTypeRef.CreateArray2(llvmType payload, plannedLength)

                let inner =
                    if length = 0UL then
                        innerType.Undef
                    elif item.IsConstant && length <= uint64 Int32.MaxValue then
                        // Inserting constants one at a time makes LLVM refold the whole array
                        // for each element. Bulk construction keeps its canonical constant form.
                        LLVMValueRef.CreateConstArray(llvmType payload, Array.create (int length) item)
                    else
                        [ 0UL .. length - 1UL ]
                        |> List.fold
                            (fun array index -> builder.BuildInsertValue(array, item, uint32 index, "array_item"))
                            innerType.Undef

                builder.BuildInsertValue((llvmType value.Type).Undef, inner, 0u, "array")
            | MirField(receiver, field) ->
                match mirTypes[receiver.Type].Kind with
                | MirView payload
                | MirMutView payload ->
                    let address =
                        builder.BuildStructGEP2(
                            llvmType payload,
                            emitValue functionState receiver,
                            fieldIndexes[field],
                            "view_field_address"
                        )

                    if lendsField receiver field value.Type then
                        address
                    else
                        builder.BuildLoad2(llvmType value.Type, address, "view_field")
                | _ ->
                    if lendsField receiver field value.Type then
                        addressOf functionState value
                    else
                        builder.BuildExtractValue(emitValue functionState receiver, fieldIndexes[field], "field")
                        |> LlvmCallables.coercedCallable
                            mirTypes
                            (mirTypes[receiver.Type].Fields
                             |> List.find (fun candidate -> candidate.FieldId = field)
                             |> _.Type)
                            value.Type
                            functionState
                            (llvmType value.Type)
            | MirSumCase(typeId, caseId, payload) ->
                match Map.tryFind typeId layoutsByType with
                | Some { Representation = PlannedInteger integerType } ->
                    LLVMValueRef.CreateConstInt(llvmType integerType, uint64 caseTags[caseId], false)
                | _ ->
                    let tagged =
                        builder.BuildInsertValue(
                            (llvmType typeId).Undef,
                            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
                            tagIndexes[typeId],
                            "tag"
                        )

                    List.zip cases[caseId].Fields payload
                    |> List.fold
                        (fun value (field, payloadValue) ->
                            builder.BuildInsertValue(
                                value,
                                emitValue functionState payloadValue,
                                field.ElementIndex,
                                "payload"
                            ))
                        tagged
            | MirCaseTest(receiver, caseId) ->
                match Map.tryFind receiver.Type layoutsByType with
                | Some { Representation = PlannedInteger integerType } ->
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        emitValue functionState receiver,
                        LLVMValueRef.CreateConstInt(llvmType integerType, uint64 caseTags[caseId], false),
                        "case"
                    )
                | _ ->
                    let tag =
                        match mirTypes[receiver.Type].Kind with
                        | MirView payload
                        | MirMutView payload ->
                            let address =
                                builder.BuildStructGEP2(
                                    llvmType payload,
                                    emitValue functionState receiver,
                                    tagIndexes[payload],
                                    "view_tag_address"
                                )

                            builder.BuildLoad2(context.Int32Type, address, "view_tag")
                        | _ ->
                            builder.BuildExtractValue(
                                emitValue functionState receiver,
                                tagIndexes[receiver.Type],
                                "tag"
                            )

                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        tag,
                        LLVMValueRef.CreateConstInt(context.Int32Type, uint64 caseTags[caseId], false),
                        "case"
                    )
            | MirCasePayload(receiver, _, field, _) ->
                match mirTypes[receiver.Type].Kind with
                | MirView payload
                | MirMutView payload ->
                    let address =
                        builder.BuildStructGEP2(
                            llvmType payload,
                            emitValue functionState receiver,
                            fieldIndexes[field],
                            "view_payload_address"
                        )

                    if lendsField receiver field value.Type then
                        address
                    else
                        builder.BuildLoad2(llvmType value.Type, address, "view_payload")
                | _ -> builder.BuildExtractValue(emitValue functionState receiver, fieldIndexes[field], "payload")
            | MirInvokeSuccess predecessor ->
                builder.BuildLoad2(llvmType value.Type, fst functionState.InvokeSlots[predecessor], "invoke_success")
            | MirInvokeFailure predecessor ->
                builder.BuildLoad2(llvmType value.Type, snd functionState.InvokeSlots[predecessor], "invoke_failure")

        // A by-address Look argument lends the caller's place. A computed value has no
        // place, so it lends a temporary that lives until the caller returns.
        and passArgument (functionState: FunctionState) passing (argument: MirValue) =
            match argument.Kind, passing with
            | MirPass(_, Change, _, _, passed), PassByAddress -> addressOf functionState passed
            | MirPass(_, Look, _, _, passed), PassByAddress when isPlace passed -> addressOf functionState passed
            | MirPass(_, Look, _, _, passed), PassByAddress ->
                let builder = functionState.Builder
                let storage = entryAlloca builder (llvmType passed.Type) "look_argument"
                builder.BuildStore(emitValue functionState passed, storage) |> ignore
                storage
            | MirPass(_, (Look | Take), _, _, passed), PassByValue -> emitValue functionState passed
            | _ -> invalidOp "verified call argument does not match its planned passing"

        // An async child outlives the caller's native frame, so it can borrow only a
        // place the caller's async frame retains. MIR lowering's sequencing snapshot
        // gives a computed Copy argument such a local; a computed non-Copy argument
        // fails closed here (LENT-TEMPORARY-001).
        and passChildArgument (functionState: FunctionState) passing (argument: MirValue) =
            match argument.Kind, passing with
            | MirPass(_, Look, _, _, passed), PassByAddress when not (isPlace passed) ->
                invalidOp "an async child's by-address argument is not a retained place"
            | _ -> passArgument functionState passing argument

        // RA1: fills the planned storage at `destination` with a large repeat, in memory. The item
        // is emitted before the place's address, the order of every other store.
        and fillRepeat (functionState: FunctionState) (value: MirValue) (destination: unit -> LLVMValueRef) =
            let builder = functionState.Builder

            match value.Kind, layoutsByType[value.Type] with
            | MirFixedArrayRepeat(item, KnownExtent length),
              ({ Representation = PlannedFixedArray(payload, plannedLength) } as layout) when plannedLength = length ->
                let item = emitValue functionState item
                let destination = destination ()
                let innerType = LLVMTypeRef.CreateArray2(llvmType payload, plannedLength)
                let size = LLVMValueRef.CreateConstInt(context.Int64Type, uint64 layout.Size, false)
                let alignment = uint32 layout.Alignment

                if layout.Size = 0 then
                    // Zero-size elements occupy no bytes; there is nothing to store.
                    ()
                elif item.IsConstant then
                    match uniformByte item with
                    | Some fill ->
                        LLVM.BuildMemSet(
                            LLVMBuilderRef.op_Implicit builder,
                            LLVMValueRef.op_Implicit destination,
                            LLVMValueRef.op_Implicit (LLVMValueRef.CreateConstInt(context.Int8Type, uint64 fill, false)),
                            LLVMValueRef.op_Implicit size,
                            alignment
                        )
                        |> ignore
                    | None ->
                        // Owner-named (R41): its content spells dense struct type names.
                        let mutable constant =
                            addUniqueGlobal llvmModule (siteHelperName caches.Naming builder "repeat") innerType

                        constant.Linkage <- LLVMLinkage.LLVMPrivateLinkage
                        constant.IsGlobalConstant <- true
                        constant.HasUnnamedAddr <- true
                        constant.Alignment <- alignment

                        constant.Initializer <-
                            LLVMValueRef.CreateConstArray(llvmType payload, Array.create (int plannedLength) item)

                        LLVM.BuildMemCpy(
                            LLVMBuilderRef.op_Implicit builder,
                            LLVMValueRef.op_Implicit destination,
                            alignment,
                            LLVMValueRef.op_Implicit constant,
                            alignment,
                            LLVMValueRef.op_Implicit size
                        )
                        |> ignore
                else
                    let zero = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

                    LlvmCleanup.countedLoop
                        context
                        builder
                        (LLVMValueRef.CreateConstInt(context.Int64Type, plannedLength, false))
                        "repeat_fill"
                        (fun index ->
                            let element =
                                builder.BuildInBoundsGEP2(innerType, destination, [| zero; index |], "repeat_element")

                            builder.BuildStore(item, element) |> ignore)
            | _ -> invalidOp "verified fixed-array repeat lacks matching layout"

        // The one store of a value into its place: the value (for a large repeat, its item) is
        // emitted before the place's address is computed.
        let storeValue (functionState: FunctionState) (value: MirValue) (destination: unit -> LLVMValueRef) =
            if largeRepeat value then
                fillRepeat functionState value destination
            else
                let stored = emitValue functionState value
                functionState.Builder.BuildStore(stored, destination ()) |> ignore

        addressOf, emitValue, storeValue, passArgument, passChildArgument
