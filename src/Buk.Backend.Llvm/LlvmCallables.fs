// What this file is:
// The native representation and helper emission for closures and erased callables.
// What it does:
// Builds environments, cleanup functions, callable adapters and erased dispatch thunks.
// Why and how:
// Generated helpers have fresh function state. Capture fields preserve their planned order, and environment cleanup runs semantic actions before reclaiming backing storage.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmCallables =
    let toForeign
        (llvmType: TypeId -> LLVMTypeRef)
        (foreignType: TypeId -> Buk.Semantics.CAbiClassification -> LLVMTypeRef)
        (functionState: FunctionState)
        typeId
        (classification: Buk.Semantics.CAbiClassification)
        logical
        =
        let builder = functionState.Builder
        let locals = functionState.Locals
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

    let fromForeign
        (llvmType: TypeId -> LLVMTypeRef)
        (foreignType: TypeId -> Buk.Semantics.CAbiClassification -> LLVMTypeRef)
        (functionState: FunctionState)
        typeId
        (classification: Buk.Semantics.CAbiClassification)
        physical
        =
        let builder = functionState.Builder
        let locals = functionState.Locals
        let physicalType = foreignType typeId classification

        if physicalType = llvmType typeId then
            physical
        else
            let storage = builder.BuildAlloca(llvmType typeId, "ffi_direct_result")
            builder.BuildStore(physical, storage) |> ignore
            builder.BuildLoad2(llvmType typeId, storage, "ffi_result_bits")

    let emitClosureCleanup
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (llvmType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (pointerType: LLVMTypeRef)
        reclaimValue
        (caches: HelperCaches)
        (emitValue: EmitValue)
        (functionState: FunctionState)
        (environmentType: LLVMTypeRef)
        (captures: (FieldId * MirValue) list)
        (cleanup: MirClosureCleanupPlan)
        =
        let builder = functionState.Builder
        let locals = functionState.Locals

        if cleanup.Actions.IsEmpty && cleanup.Reclaims.IsEmpty then
            LLVMValueRef.CreateConstNull(pointerType)
        else
            caches.NativeThreadThunkIndex <- caches.NativeThreadThunkIndex + 1

            let cleanupType =
                LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

            let cleanupFunction =
                llvmModule.AddFunction($"buk_callable_cleanup_{caches.NativeThreadThunkIndex}", cleanupType)

            let callerBuilder = builder
            let callerFunctionState = functionState
            use builder = context.CreateBuilder()

            let functionState =
                { functionState with
                    Builder = builder
                    FunctionId = None
                    Locals = Dictionary<LocalId, LLVMValueRef>()
                    Blocks = Dictionary<BlockId, LLVMBasicBlockRef>()
                    InvokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                    ClosureEnvironment = None
                    CheckedRefCountPanic = None }

            let entry = context.AppendBasicBlock(cleanupFunction, "entry")
            builder.PositionAtEnd entry

            let fields =
                captures
                |> List.mapi (fun index (field, _) -> field, uint32 index)
                |> Map.ofList

            let address field (name: string) =
                builder.BuildStructGEP2(environmentType, cleanupFunction.GetParam(0u), fields[field], name)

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

                    builder.BuildCall2(targetType, targetValue, [| load field typeId "callable_cleanup_owner" |], "")
                    |> ignore
                | MirClosureIntrinsicCleanup(field, typeId, operation) ->
                    let local = LocalId.create (FieldId.value field)
                    let cleanupLocals = Dictionary<LocalId, LLVMValueRef>()
                    cleanupLocals.Add(local, address field "callable_intrinsic_owner")

                    emitValue
                        { functionState with
                            Locals = cleanupLocals }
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

                    let invoke = context.AppendBasicBlock(cleanupFunction, "callable_dynamic_invoke")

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
            |> List.iter (fun (field, typeId) -> (reclaimValue builder) typeId (load field typeId "callable_reclaim"))

            builder.BuildRetVoid() |> ignore
            let builder = callerBuilder
            let functionState = callerFunctionState
            builder.BuildPointerCast(cleanupFunction, pointerType, "callable_cleanup")

    let emit
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (foreignAbi: Map<FunctionId, PlannedForeignFunction>)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (pointerType: LLVMTypeRef)
        (callableExitTypes: Dictionary<TypeId, LLVMTypeRef>)
        (interfaces: Map<InterfaceId, MirInterface>)
        (erasedInterfaces: Map<TypeId, MirErasedInterface>)
        (execution: FunctionId -> Buk.Semantics.ExecutionKind)
        (asyncInitializerTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        (importedByFunction: Map<FunctionId, MirImportedFunction>)
        (asyncInitializerType: PassingMode list -> TypeId list -> LLVMTypeRef)
        (erasedThunks: Dictionary<TypeId * InterfaceId, LLVMValueRef>)
        (caches: HelperCaches)
        (callableAdapters: Dictionary<FunctionId * TypeId, LLVMValueRef>)
        toForeign
        fromForeign
        emitClosureCleanup
        (addressOf: AddressOf)
        (emitValue: EmitValue)
        (functionState: FunctionState)
        (value: MirValue)
        =
        let builder = functionState.Builder
        let locals = functionState.Locals

        match value.Kind with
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
                    builder.BuildPointerCast(asyncInitializers[target], pointerType, "async_callable_initializer"),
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

            builder.BuildInsertValue(callable, LLVMValueRef.CreateConstNull(pointerType), 2u, "async_callable")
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

                        let callerBuilder = builder
                        let callerFunctionState = functionState
                        use builder = context.CreateBuilder()

                        let functionState =
                            { functionState with
                                Builder = builder
                                FunctionId = None
                                Locals = Dictionary<LocalId, LLVMValueRef>()
                                Blocks = Dictionary<BlockId, LLVMBasicBlockRef>()
                                InvokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                                ClosureEnvironment = None
                                CheckedRefCountPanic = None }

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
                                let rawTag = builder.BuildExtractValue(called, 0u, "callable_target_tag")

                                let tag =
                                    if rawTag.TypeOf = context.Int8Type then
                                        rawTag
                                    else
                                        builder.BuildZExt(rawTag, context.Int8Type, "callable_target_tag8")

                                let success = builder.BuildExtractValue(called, 1u, "callable_target_success")

                                let failure =
                                    if targetExit.FailureType.IsSome then
                                        Some(builder.BuildExtractValue(called, 2u, "callable_target_failure"))
                                    else
                                        None

                                tag, success, failure

                        outcome <- builder.BuildInsertValue(outcome, tag, 0u, "callable_outcome_tag")

                        outcome <- builder.BuildInsertValue(outcome, success, 1u, "callable_outcome_success")

                        failure
                        |> Option.iter (fun failed ->
                            outcome <- builder.BuildInsertValue(outcome, failed, 2u, "callable_outcome_failure"))

                        builder.BuildRet outcome |> ignore
                        let builder = callerBuilder
                        let functionState = callerFunctionState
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

                builder.BuildInsertValue(callable, LLVMValueRef.CreateConstPointerNull(pointerType), 2u, "callable")
            else
                fst functions[target]
        | MirClosedThunk(target, captures, _, _, cleanup) when
            match mirTypes[value.Type].Kind with
            | MirCallable contract -> contract.Execution = Buk.Semantics.Suspending
            | _ -> false
            ->
            match mirTypes[value.Type].Kind with
            | MirCallable contract when execution target = Buk.Semantics.Suspending ->
                let captureArgument (capture: MirValue) =
                    match capture.Kind with
                    | MirPass(_, (Look | Change), _, _, passed) -> addressOf functionState passed
                    | MirPass(_, _, _, _, passed) -> emitValue functionState passed
                    | _ -> invalidOp "verified callable capture has no passing mode"

                let captured = captures |> List.map (snd >> captureArgument)

                let environmentType =
                    context.GetStructType(captured |> List.map _.TypeOf |> List.toArray, false)

                let environment =
                    functionState.ClosureEnvironment
                    |> Option.defaultWith (fun () -> builder.BuildAlloca(environmentType, "async_callable_environment"))

                captured
                |> List.iteri (fun index capture ->
                    builder.BuildStore(
                        capture,
                        builder.BuildStructGEP2(environmentType, environment, uint32 index, "async_callable_capture")
                    )
                    |> ignore)

                caches.NativeThreadThunkIndex <- caches.NativeThreadThunkIndex + 1

                let initializerType =
                    asyncInitializerType contract.ParameterModes contract.ParameterTypes

                let initializer =
                    llvmModule.AddFunction($"buk_async_callable_{caches.NativeThreadThunkIndex}", initializerType)

                let callerBuilder = builder
                let callerFunctionState = functionState
                use builder = context.CreateBuilder()

                let functionState =
                    { functionState with
                        Builder = builder
                        FunctionId = None
                        Locals = Dictionary<LocalId, LLVMValueRef>()
                        Blocks = Dictionary<BlockId, LLVMBasicBlockRef>()
                        InvokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                        ClosureEnvironment = None
                        CheckedRefCountPanic = None }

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
                            builder.BuildLoad2(llvmType passed.Type, value, "async_callable_look_capture")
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
                    builder.BuildCall2(targetInitializerType, targetInitializer, forwarded, "async_callable_forward")
                )
                |> ignore

                let builder = callerBuilder
                let functionState = callerFunctionState
                let cleanupPointer = emitClosureCleanup environmentType captures cleanup

                let callable =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue(
                            (llvmType value.Type).Undef,
                            builder.BuildPointerCast(initializer, pointerType, "async_callable_initializer"),
                            0u,
                            "async_callable_with_initializer"
                        ),
                        builder.BuildPointerCast(environment, pointerType, "async_callable_environment_pointer"),
                        1u,
                        "async_callable_with_environment"
                    )

                builder.BuildInsertValue(callable, cleanupPointer, 2u, "async_callable")
            | MirCallable _ -> invalidOp "Selectable callable target did not specialize to a concrete execution"
            | _ -> invalidOp "verified suspending closure lacks callable type"
        | MirClosedThunk(target, captures, _, _, cleanup) ->
            match mirTypes[value.Type].Kind with
            | MirCallable contract ->
                if contract.Execution <> Buk.Semantics.Direct then
                    invalidOp "unresolved Selectable callable reached LLVM emission"

                let captureArgument (capture: MirValue) =
                    match capture.Kind with
                    | MirPass(_, (Look | Change), _, _, passed) -> addressOf functionState passed
                    | MirPass(_, _, _, _, passed) -> emitValue functionState passed
                    | _ -> invalidOp "verified callable capture has no passing mode"

                let captured = captures |> List.map (snd >> captureArgument)

                let environmentType =
                    context.GetStructType(captured |> List.map _.TypeOf |> List.toArray, false)

                let environment =
                    functionState.ClosureEnvironment
                    |> Option.defaultWith (fun () -> builder.BuildAlloca(environmentType, "callable_environment"))

                captured
                |> List.iteri (fun index capture ->
                    builder.BuildStore(
                        capture,
                        builder.BuildStructGEP2(environmentType, environment, uint32 index, "callable_capture")
                    )
                    |> ignore)

                caches.NativeThreadThunkIndex <- caches.NativeThreadThunkIndex + 1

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
                    llvmModule.AddFunction($"buk_callable_{caches.NativeThreadThunkIndex}", adapterType)

                let callerBuilder = builder
                let callerFunctionState = functionState
                use builder = context.CreateBuilder()

                let functionState =
                    { functionState with
                        Builder = builder
                        FunctionId = None
                        Locals = Dictionary<LocalId, LLVMValueRef>()
                        Blocks = Dictionary<BlockId, LLVMBasicBlockRef>()
                        InvokeSlots = Dictionary<BlockId, LLVMValueRef * LLVMValueRef>()
                        ClosureEnvironment = None
                        CheckedRefCountPanic = None }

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
                    outcome <- builder.BuildInsertValue(outcome, failed, 2u, "callable_outcome_failure"))

                builder.BuildRet outcome |> ignore
                let builder = callerBuilder
                let functionState = callerFunctionState
                let cleanupPointer = emitClosureCleanup environmentType captures cleanup

                let callable =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue(
                            (llvmType value.Type).Undef,
                            builder.BuildPointerCast(adapter, pointerType, "callable_function"),
                            0u,
                            "callable_with_function"
                        ),
                        builder.BuildPointerCast(environment, pointerType, "callable_environment_pointer"),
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
                            emitValue functionState capture,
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

            let callable = emitValue functionState callable
            let functionPointer = builder.BuildExtractValue(callable, 0u, "callable_function")
            let environment = builder.BuildExtractValue(callable, 1u, "callable_environment")

            let callableType =
                LLVMTypeRef.CreateFunction(
                    callableExitTypes[callableTypeId],
                    [| yield pointerType
                       yield!
                           List.zip contract.ParameterModes contract.ParameterTypes
                           |> List.map (fun (mode, typeId) -> if mode = Change then pointerType else llvmType typeId) |],
                    false
                )

            let argument (argument: MirValue) =
                match argument.Kind with
                | MirPass(index, Change, _, _, passed) -> index, addressOf functionState passed
                | MirPass(index, _, _, _, passed) -> index, emitValue functionState passed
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
                | MirPass(index, Change, _, _, passed) -> index, addressOf functionState passed
                | MirPass(index, _, _, _, passed) -> index, emitValue functionState passed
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

                    builder.BuildCall2(functionType, functionValue, physicalArguments |> List.toArray, callName)

                match returnStorage, plan.Return.Passing with
                | Some storage, Buk.Semantics.CAbiIndirect _ ->
                    builder.BuildLoad2(llvmType imported.ResultType, storage, "ffi_indirect_result")
                | None, Buk.Semantics.CAbiIgnore -> (llvmType value.Type).Undef
                | None, Buk.Semantics.CAbiDirect _ -> fromForeign imported.ResultType plan.Return called
                | _ -> invalidOp "ABI014 invalid foreign return plan"
            | _ -> builder.BuildCall2(functionType, functionValue, ordered |> List.toArray, "call")
        | MirInterfaceCall(subject, interfaceId, target, arguments, _) when erasedInterfaces.ContainsKey subject ->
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
                | MirPass(0, Look, _, _, passed) -> emitValue functionState passed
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
                LLVMTypeRef.CreateFunction(llvmType value.Type, pointerType :: tailTypes |> List.toArray, false)

            let tailArguments =
                ordered.Tail
                |> List.map (fun argument ->
                    match argument.Kind with
                    | MirPass(_, Change, _, _, passed) -> addressOf functionState passed
                    | MirPass(_, _, _, _, passed) -> emitValue functionState passed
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
                builder.BuildPointerCast(erasedThunks[(implementer, interfaceId)], pointerType, "erased_table"),
                1u,
                "erased_value"
            )
        | MirErasedPack _ -> invalidOp "verified erased interface pack has no stable local"
        | _ -> invalidOp "verified MIR value reached the wrong LLVM emission family"


    /// Emits the declared erased-interface adapters with their concrete receiver representation.
    let emitErasedThunks
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (mir: UncheckedMir)
        (llvmType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (pointerType: LLVMTypeRef)
        (interfaces: Map<InterfaceId, MirInterface>)
        (execution: FunctionId -> Buk.Semantics.ExecutionKind)
        (asyncInitializerTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        (asyncInitializerType: PassingMode list -> TypeId list -> LLVMTypeRef)
        =
        use builder = context.CreateBuilder()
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
                                invalidOp "erased direct interface thunk target has an incompatible control exit"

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

        erasedThunks
