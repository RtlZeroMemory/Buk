// What this file is:
// The lowering of MIR control transfers and checked operations.
// What it does:
// Prepares invoke result storage and emits returns, invokes, branches and checked allocation/arithmetic outcomes.
// Why and how:
// Storage preparation precedes block emission. The explicit owning LLVM function supplies return parameters and new blocks, while FunctionState supplies that function's builder and local maps.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open LLVMSharp.Interop

open LlvmState

module internal LlvmTerminators =
    // The driver positions this allocation pass before dispatch or ordinary block emission so every use is dominated.
    let prepareInvokeSlots
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (llvmType: TypeId -> LLVMTypeRef)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (interfaces: Map<InterfaceId, MirInterface>)
        (erasedInterfaces: Map<TypeId, MirErasedInterface>)
        (execution: FunctionId -> Buk.Semantics.ExecutionKind)
        (suspending: bool)
        (function': MirFunction)
        (functionState: FunctionState)
        =
        let builder = functionState.Builder

        for block in function'.Blocks do
            match block.Terminator with
            | Some(MirInvoke(target, _, _, _)) when not suspending || execution target <> Buk.Semantics.Suspending ->
                let target = exits[target]

                functionState.InvokeSlots.Add(
                    block.Id,
                    (builder.BuildAlloca(llvmType target.SuccessType, $"invoke_success_{BlockId.value block.Id}"),
                     builder.BuildAlloca(
                         llvmType (target.FailureType |> Option.get),
                         $"invoke_failure_{BlockId.value block.Id}"
                     ))
                )
            | Some(MirInvokePanic(target, _, _, _)) when not suspending || execution target <> Buk.Semantics.Suspending ->
                let target = exits[target]

                let success =
                    builder.BuildAlloca(llvmType target.SuccessType, $"invoke_success_{BlockId.value block.Id}")

                functionState.InvokeSlots.Add(block.Id, (success, success))
            | Some(MirInvokeNoPanic(target, _, _)) when not suspending || execution target <> Buk.Semantics.Suspending ->
                let target = exits[target]

                let success =
                    builder.BuildAlloca(llvmType target.SuccessType, $"invoke_success_{BlockId.value block.Id}")

                functionState.InvokeSlots.Add(block.Id, (success, success))
            | Some(MirInvokeFailurePanic(target, _, _, _, _)) when
                not suspending || execution target <> Buk.Semantics.Suspending
                ->
                let target = exits[target]

                functionState.InvokeSlots.Add(
                    block.Id,
                    (builder.BuildAlloca(llvmType target.SuccessType, $"invoke_success_{BlockId.value block.Id}"),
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
                        builder.BuildAlloca(llvmType contract.ResultType, $"invoke_success_{BlockId.value block.Id}")

                    let failure =
                        match failure, contract.FailureType with
                        | Some _, Some failureType ->
                            builder.BuildAlloca(llvmType failureType, $"invoke_failure_{BlockId.value block.Id}")
                        | None, None -> success
                        | _ -> invalidOp "verified callable invoke has inconsistent failure edge"

                    functionState.InvokeSlots.Add(block.Id, (success, failure))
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
            | Some(MirInterfaceInvokeFailurePanic _) -> invalidOp "interface panic invoke reached LLVM emission"
            | Some(MirSystemBoxAllocate(_, boxType, _, _, _, _)) ->
                functionState.InvokeSlots.Add(
                    block.Id,
                    (builder.BuildAlloca(llvmType boxType, $"invoke_success_{BlockId.value block.Id}"),
                     builder.BuildAlloca(llvmType unit.Builtins.AllocError, $"invoke_failure_{BlockId.value block.Id}"))
                )
            | Some(MirSystemListReserve(_, _, _, _)) ->
                functionState.InvokeSlots.Add(
                    block.Id,
                    (builder.BuildAlloca(unitType, $"invoke_success_{BlockId.value block.Id}"),
                     builder.BuildAlloca(llvmType unit.Builtins.AllocError, $"invoke_failure_{BlockId.value block.Id}"))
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
                    builder.BuildAlloca(llvmType payloadType, $"invoke_success_{BlockId.value block.Id}")

                functionState.InvokeSlots.Add(block.Id, (success, success))
            | Some(MirCheckedBinary(_, _, _, resultType, _, _)) ->
                let success =
                    builder.BuildAlloca(llvmType resultType, $"checked_success_{BlockId.value block.Id}")

                functionState.InvokeSlots.Add(block.Id, (success, success))
            | Some(MirCheckedBinaryFailure(_, _, _, resultType, failureType, _, _, _, _, _, _)) ->
                functionState.InvokeSlots.Add(
                    block.Id,
                    (builder.BuildAlloca(llvmType resultType, $"checked_success_{BlockId.value block.Id}"),
                     builder.BuildAlloca(llvmType failureType, $"checked_failure_{BlockId.value block.Id}"))
                )
            | Some(MirCheckedRefCount(_, _, resultType, _, _)) ->
                let success =
                    builder.BuildAlloca(llvmType resultType, $"refcount_success_{BlockId.value block.Id}")

                functionState.InvokeSlots.Add(block.Id, (success, success))
            | _ -> ()

    let emit
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (layoutsByType: Map<TypeId, PlannedTypeLayout>)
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
        scratchProvider
        allocatorAllocate
        allocatorResize
        allocatorReclaim
        reclaimValue
        dischargeOwnedValue
        (sizeOf: TypeId -> uint64)
        (callableExitTypes: Dictionary<TypeId, LLVMTypeRef>)
        (execution: FunctionId -> Buk.Semantics.ExecutionKind)
        (plannedHosts: Map<FunctionId, LLVMTypeRef * LLVMValueRef>)
        (foreignType: TypeId -> Buk.Semantics.CAbiClassification -> LLVMTypeRef)
        (asyncInitializerType: MirParameterPassing list -> TypeId list -> LLVMTypeRef)
        (suspending: bool)
        (asyncCompletion: AsyncCompletionPlan)
        (exportedPlan: PlannedForeignFunction option)
        completeAsync
        startAsyncChild
        startAsyncInvoke
        startAsyncInterfaceInvoke
        (functionValue: LLVMValueRef)
        (function': MirFunction)
        (block: MirBlock)
        (functionState: FunctionState)
        (addressOf: AddressOf)
        (emitValue: EmitValue)
        (passArgument: PassArgument)
        =
        let builder = functionState.Builder
        let locals = functionState.Locals
        let blocks = functionState.Blocks
        let terminator = block.Terminator

        let passArgumentsWith passing (arguments: MirValue list) =
            arguments
            |> List.map (fun argument ->
                match argument.Kind with
                | MirPass(index, _, _, _, _) -> index, passArgument functionState (List.item index passing) argument
                | _ -> invalidOp "verified invoke argument has no passing mode")
            |> List.sortBy fst
            |> List.map snd
            |> List.toArray

        let passArguments target arguments =
            passArgumentsWith unit.Abi.ParameterPassing[target] arguments

        match terminator with
        | Some(MirReturn value) ->
            let returned = emitValue functionState value

            if LlvmStorage.oracleEnabled unit then
                let scratchContextType =
                    context.GetStructType([| pointerType; context.Int64Type; context.Int64Type |], false)

                LlvmStorage.endOracleFunctionScratch context scratchContextType functionState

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
                        builder.BuildInsertValue(exitType.Undef, tagValue exit exit.SuccessTag, 0u, "success_tag")

                    builder.BuildRet(builder.BuildInsertValue(tagged, returned, 1u, "success"))
                    |> ignore
        | Some(MirFail value) ->
            let emitFailure () =
                let failure = emitValue functionState value

                if LlvmStorage.oracleEnabled unit then
                    let scratchContextType =
                        context.GetStructType([| pointerType; context.Int64Type; context.Int64Type |], false)

                    LlvmStorage.endOracleFunctionScratch context scratchContextType functionState

                if suspending then
                    completeAsync asyncCompletion.Failure (Some failure)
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

                    builder.BuildRet(builder.BuildInsertValue(tagged, failure, 2u, "failure"))
                    |> ignore

            match functionState.ScratchPanicFlag with
            | Some flag when exits[function'.FunctionId].MayPanic ->
                let failureBlock = context.AppendBasicBlock(functionValue, "typed_failure")
                let panicBlock = context.AppendBasicBlock(functionValue, "scratch_capacity_panic")

                builder.BuildCondBr(
                    builder.BuildLoad2(context.Int1Type, flag, "scratch_panicked"),
                    panicBlock,
                    failureBlock
                )
                |> ignore

                builder.PositionAtEnd panicBlock

                if LlvmStorage.oracleEnabled unit then
                    let scratchContextType =
                        context.GetStructType([| pointerType; context.Int64Type; context.Int64Type |], false)

                    LlvmStorage.endOracleFunctionScratch context scratchContextType functionState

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
                builder.PositionAtEnd failureBlock
                emitFailure ()
            | _ -> emitFailure ()
        | Some MirPanic ->
            if LlvmStorage.oracleEnabled unit then
                let scratchContextType =
                    context.GetStructType([| pointerType; context.Int64Type; context.Int64Type |], false)

                LlvmStorage.endOracleFunctionScratch context scratchContextType functionState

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
        | Some(MirInvoke(target, arguments, success, failure)) when execution target = Buk.Semantics.Suspending ->
            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]

            startAsyncInvoke block.Id target arguments success (Some failure) None successSlot (Some failureSlot)
        | Some(MirInvoke(target, arguments, success, failure)) ->
            let functionValue, functionType = functions[target]

            let outcome =
                builder.BuildCall2(functionType, functionValue, passArguments target arguments, "invoke")

            let targetExit = exits[target]
            let tag = builder.BuildExtractValue(outcome, 0u, "invoke_tag")

            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]

            builder.BuildStore(builder.BuildExtractValue(outcome, 1u, "invoke_success"), successSlot)
            |> ignore

            builder.BuildStore(builder.BuildExtractValue(outcome, 2u, "invoke_failure"), failureSlot)
            |> ignore

            let succeeded =
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    tag,
                    tagValue targetExit targetExit.SuccessTag,
                    "invoke_succeeded"
                )

            builder.BuildCondBr(succeeded, blocks[success], blocks[failure]) |> ignore
        | Some(MirInvokePanic(target, arguments, success, panic)) when execution target = Buk.Semantics.Suspending ->
            let successSlot, _ = functionState.InvokeSlots[block.Id]
            startAsyncInvoke block.Id target arguments success None (Some panic) successSlot None
        | Some(MirInvokePanic(target, arguments, success, panic)) ->
            let targetFunction, functionType = functions[target]
            let targetExit = exits[target]

            let outcome =
                builder.BuildCall2(functionType, targetFunction, passArguments target arguments, "invoke_panic")

            let tag = builder.BuildExtractValue(outcome, 0u, "invoke_tag")
            let successSlot, _ = functionState.InvokeSlots[block.Id]

            builder.BuildStore(builder.BuildExtractValue(outcome, 1u, "invoke_success"), successSlot)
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
                let successSlot, _ = functionState.InvokeSlots[block.Id]
                startAsyncInvoke block.Id target arguments success None None successSlot None
            else
                let targetFunction, functionType = functions[target]

                let outcome =
                    builder.BuildCall2(functionType, targetFunction, passArguments target arguments, "invoke_no_panic")

                let successSlot, _ = functionState.InvokeSlots[block.Id]
                builder.BuildStore(outcome, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
        | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) when
            execution target = Buk.Semantics.Suspending
            ->
            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]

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

            let outcome =
                builder.BuildCall2(functionType, targetFunction, passArguments target arguments, "invoke_failure_panic")

            let tag = builder.BuildExtractValue(outcome, 0u, "invoke_tag")
            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]

            builder.BuildStore(builder.BuildExtractValue(outcome, 1u, "invoke_success"), successSlot)
            |> ignore

            builder.BuildStore(builder.BuildExtractValue(outcome, 2u, "invoke_failure"), failureSlot)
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

            let callableValue = emitValue functionState callable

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
                passArgumentsWith runtimeHostPlan.BodyParameterPassing arguments |> Array.toList

            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]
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
                       builder.BuildPointerCast(successSlot, pointerType, "runtime_success_destination")
                       builder.BuildPointerCast(failureSlot, pointerType, "runtime_failure_destination")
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

            let callableValue = emitValue functionState callable

            let initializer =
                builder.BuildExtractValue(callableValue, 0u, "async_callable_initializer")

            let environment =
                builder.BuildExtractValue(callableValue, 1u, "async_callable_environment")

            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]

            startAsyncChild
                block.Id
                (builder.BuildPointerCast(initializer, pointerType, "async_callable_start"))
                (asyncInitializerType unit.Abi.CallablePassing[callable.Type] contract.ParameterTypes)
                environment
                unit.Abi.CallablePassing[callable.Type]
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

            let callableValue = emitValue functionState callable

            let functionPointer =
                builder.BuildExtractValue(callableValue, 0u, "callable_function")

            let environment =
                builder.BuildExtractValue(callableValue, 1u, "callable_environment")

            let callablePassing = unit.Abi.CallablePassing[callable.Type]

            let callableType =
                LLVMTypeRef.CreateFunction(
                    callableExitTypes[callable.Type],
                    [| yield pointerType
                       yield!
                           List.map2
                               (LlvmCallables.physicalParameter llvmType pointerType)
                               callablePassing
                               contract.ParameterTypes |],
                    false
                )

            let ordered = passArgumentsWith callablePassing arguments

            let outcome =
                builder.BuildCall2(
                    callableType,
                    builder.BuildPointerCast(functionPointer, pointerType, "callable_target"),
                    [| yield environment; yield! ordered |],
                    "callable_invoke"
                )

            let tag = builder.BuildExtractValue(outcome, 0u, "callable_invoke_tag")
            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]

            builder.BuildStore(builder.BuildExtractValue(outcome, 1u, "callable_invoke_success"), successSlot)
            |> ignore

            match failure with
            | Some failureBlock ->
                builder.BuildStore(builder.BuildExtractValue(outcome, 2u, "callable_invoke_failure"), failureSlot)
                |> ignore

                let dispatch =
                    context.AppendBasicBlock(functionValue, $"callable_dispatch_{BlockId.value block.Id}")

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
            startAsyncInterfaceInvoke block.Id subject interfaceId slot arguments success (Some failure) None
        | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, slot, arguments, success, _)) ->
            startAsyncInterfaceInvoke block.Id subject interfaceId slot arguments success None None
        | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic, _)) ->
            startAsyncInterfaceInvoke block.Id subject interfaceId slot arguments success None (Some panic)
        | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, slot, arguments, success, failure, panic, _)) ->
            startAsyncInterfaceInvoke block.Id subject interfaceId slot arguments success (Some failure) (Some panic)
        | Some(MirBoxCreate _) -> invalidOp "semantic Box.Create reached LLVM emission"
        | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure, initialization)) ->
            let passed index =
                arguments
                |> List.find (fun value ->
                    match value.Kind with
                    | MirPass(candidate, _, _, _, _) -> candidate = index
                    | _ -> false)

            let first = emitValue functionState (passed 0)
            let allocator = emitValue functionState (passed 1)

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
                            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, bytes, zero64, "list_zero_capacity"),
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
                                 LLVMValueRef.CreateConstInt(context.Int64Type, UInt64.MaxValue / elementBytes, false),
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

            let backing =
                let alignment =
                    if shared then
                        (sharedControlPlan payloadType).Alignment
                    else
                        Map.tryFind payloadType layoutsByType
                        |> Option.map _.Alignment
                        |> Option.defaultValue (int (min 8UL (max 1UL (sizeOf payloadType))))

                (allocatorAllocate builder)
                    provider
                    contextWord
                    allocationBytes
                    (LLVMValueRef.CreateConstInt(context.Int64Type, uint64 alignment, false))
                    "allocate"

            functionState.ScratchPanicFlag
            |> Option.iter (fun flag ->
                let isScratch =
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        provider,
                        builder.BuildPtrToInt(scratchProvider, context.Int64Type, "scratch_provider"),
                        "allocate_uses_scratch"
                    )

                let failed =
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        backing,
                        LLVMValueRef.CreateConstNull(pointerType),
                        "allocate_exhausted"
                    )

                builder.BuildStore(builder.BuildAnd(isScratch, failed, "scratch_capacity_exhausted"), flag)
                |> ignore)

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
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, first, zero64, "owned_array_empty"),
                    initialized,
                    loop
                )
                |> ignore

                builder.PositionAtEnd loop
                let index = builder.BuildPhi(context.Int64Type, "owned_array_initialize_index")
                index.AddIncoming([| zero64 |], [| allocated |], 1u)

                let captureArgument passing (capture: MirValue) =
                    match capture.Kind with
                    | MirPass _ -> passArgument functionState passing capture
                    | _ -> invalidOp "verified OwnedArray.Create capture has no passing mode"

                let capturePassing = unit.Abi.ParameterPassing[target] |> List.take captures.Length

                let outcome =
                    builder.BuildCall2(
                        targetType,
                        targetFunction,
                        [| yield! List.map2 captureArgument capturePassing captures; yield index |],
                        "owned_array_initialize_value"
                    )

                let value =
                    if targetExit.MayPanic then
                        let succeeded =
                            context.AppendBasicBlock(functionValue, "owned_array_initialize_succeeded")

                        let panicked =
                            context.AppendBasicBlock(functionValue, "owned_array_initialize_panicked")

                        let tag = builder.BuildExtractValue(outcome, 0u, "owned_array_initialize_tag")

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
                        let dispatchWord = emitValue functionState (passed 2)

                        let cleanup = context.AppendBasicBlock(functionValue, "owned_array_partial_cleanup")

                        let release = context.AppendBasicBlock(functionValue, "owned_array_partial_release")

                        // The initialized prefix is disposed like any collection element (K46 (B),
                        // site 4 of `LlvmCleanup.reclaimsElementStorage`): a MustDrop payload only
                        // through its captured policy, whose zero word traps; an obligation-free
                        // payload that owns storage through the policy, or by StorageReclaim when
                        // the word is the no-op; any other payload only through a nonzero policy.
                        let mustDropPayload = unit.Layout.Cleanup.MustDropTypes.Contains payloadType

                        let payloadOwnsStorage = LlvmCleanup.reclaimsElementStorage unit payloadType

                        let cleanupRequired =
                            if payloadOwnsStorage || mustDropPayload then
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

                        let remaining = builder.BuildPhi(context.Int64Type, "owned_array_partial_remaining")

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

                        if mustDropPayload then
                            LlvmCleanup.requirePolicyWord
                                context
                                trapType
                                trapFunction
                                builder
                                dispatchWord
                                "owned_array_partial"

                        if payloadOwnsStorage then
                            let reclaim = context.AppendBasicBlock(functionValue, "owned_array_partial_reclaim")

                            let discharge =
                                context.AppendBasicBlock(functionValue, "owned_array_partial_discharge")

                            let cleaned = context.AppendBasicBlock(functionValue, "owned_array_partial_cleaned")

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
                            (reclaimValue builder) payloadType element
                            builder.BuildBr(cleaned) |> ignore

                            builder.PositionAtEnd discharge

                            let dispatchType =
                                LLVMTypeRef.CreateFunction(unitType, [| llvmType payloadType |], false)

                            builder.BuildCall2(
                                dispatchType,
                                builder.BuildIntToPtr(dispatchWord, pointerType, "owned_array_partial_discharge_target"),
                                [| element |],
                                ""
                            )
                            |> ignore

                            builder.BuildBr(cleaned) |> ignore
                            builder.PositionAtEnd cleaned
                        else
                            let dispatchType =
                                LLVMTypeRef.CreateFunction(unitType, [| llvmType payloadType |], false)

                            builder.BuildCall2(
                                dispatchType,
                                builder.BuildIntToPtr(dispatchWord, pointerType, "owned_array_partial_discharge"),
                                [| element |],
                                ""
                            )
                            |> ignore

                        let cleanupTail = builder.InsertBlock

                        builder.BuildCondBr(
                            builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, next, zero64, "owned_array_partial_complete"),
                            release,
                            cleanup
                        )
                        |> ignore

                        remaining.AddIncoming([| next |], [| cleanupTail |], 1u)
                        builder.PositionAtEnd release

                        (allocatorReclaim builder) provider contextWord backing "owned_array_partial"

                        builder.BuildBr blocks[plan.Panic.Value] |> ignore
                        builder.PositionAtEnd succeeded
                        builder.BuildExtractValue(outcome, 1u, "owned_array_initialized_value")
                    else
                        outcome

                builder.BuildStore(
                    value,
                    builder.BuildGEP2(llvmType payloadType, backing, [| index |], "owned_array_initialize_address")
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
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, next, first, "owned_array_initialize_more"),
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
                        builder.BuildPointerCast(backing, LLVMTypeRef.CreatePointer(controlType, 0u), "shared_control")

                    let store (index: uint32) (value: LLVMValueRef) (name: string) =
                        builder.BuildStore(value, builder.BuildStructGEP2(controlType, control, index, name))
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
                            |> fun value -> builder.BuildInsertValue(value, first, capacityIndex, "list_capacity_value")
                        | _ -> value
                    |> fun value ->
                        builder.BuildInsertValue(value, provider, owner.ProviderWordIndex, "storage_provider_value")
                    |> fun value ->
                        builder.BuildInsertValue(value, contextWord, owner.ContextWordIndex, "storage_context_value")
                    |> fun value ->
                        match owner.DischargeWordIndex with
                        | Some index ->
                            builder.BuildInsertValue(
                                value,
                                emitValue functionState (passed 2),
                                index,
                                "list_discharge_value"
                            )
                        | None -> value
                    |> fun value ->
                        match owner.CursorIndex with
                        | Some index -> builder.BuildInsertValue(value, zero64, index, "list_cursor_value")
                        | None -> value

            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]
            builder.BuildStore(box, successSlot) |> ignore
            builder.BuildBr(blocks[success]) |> ignore

            builder.PositionAtEnd exhausted

            match mirTypes[boxType].Kind with
            | MirBox payload
            | MirShared payload when payload = payloadType -> (dischargeOwnedValue builder) payloadType first
            | _ -> ()

            builder.BuildStore(LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false), failureSlot)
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

            let listAddress = addressOf functionState receiver

            let listValue =
                builder.BuildLoad2(llvmType receiver.Type, listAddress, "list_reserve_owner")

            // The live window ends at cursor + count; the consumed prefix still
            // occupies backing slots, so growth is measured from the window's end.
            let liveEnd = LlvmStorage.listLiveEnd builder owner listValue "list_reserve"

            let capacity =
                builder.BuildExtractValue(listValue, owner.CapacityIndex.Value, "list_reserve_capacity")

            let additional = emitValue functionState additional
            let required = builder.BuildAdd(liveEnd, additional, "list_reserve_required")

            let countOverflow =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, required, liveEnd, "list_reserve_count_overflow")

            let enough =
                builder.BuildICmp(LLVMIntPredicate.LLVMIntUGE, capacity, required, "list_reserve_enough")

            let complete = context.AppendBasicBlock(functionValue, "list_reserve_complete")
            let grow = context.AppendBasicBlock(functionValue, "list_reserve_grow")
            let exhausted = context.AppendBasicBlock(functionValue, "list_reserve_failed")
            builder.BuildCondBr(countOverflow, exhausted, complete) |> ignore

            builder.PositionAtEnd complete
            let noGrowth = context.AppendBasicBlock(functionValue, "list_reserve_no_growth")
            builder.BuildCondBr(enough, noGrowth, grow) |> ignore

            builder.PositionAtEnd noGrowth
            let successSlot, failureSlot = functionState.InvokeSlots[block.Id]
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
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntUGT, grown, required, "list_reserve_use_growth"),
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
                builder.BuildExtractValue(listValue, owner.ProviderWordIndex, "list_reserve_provider")

            let contextWord =
                builder.BuildExtractValue(listValue, owner.ContextWordIndex, "list_reserve_context")

            let backing =
                builder.BuildExtractValue(listValue, owner.BackingPointerIndex, "list_reserve_backing")

            let resized =
                (allocatorResize builder)
                    provider
                    contextWord
                    backing
                    (builder.BuildMul(
                        capacity,
                        LLVMValueRef.CreateConstInt(context.Int64Type, elementBytes, false),
                        "list_existing_bytes"
                    ))
                    (builder.BuildMul(
                        desired,
                        LLVMValueRef.CreateConstInt(context.Int64Type, elementBytes, false),
                        "list_reserve_bytes"
                    ))
                    (LLVMValueRef.CreateConstInt(
                        context.Int64Type,
                        uint64 (
                            Map.tryFind payloadType layoutsByType
                            |> Option.map _.Alignment
                            |> Option.defaultValue (int (min 8UL (max 1UL (sizeOf payloadType))))
                        ),
                        false
                    ))
                    "list_reserve"

            functionState.ScratchPanicFlag
            |> Option.iter (fun flag ->
                let isScratch =
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        provider,
                        builder.BuildPtrToInt(scratchProvider, context.Int64Type, "scratch_provider"),
                        "resize_uses_scratch"
                    )

                let failed =
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        resized,
                        LLVMValueRef.CreateConstNull(pointerType),
                        "resize_exhausted"
                    )

                builder.BuildStore(builder.BuildAnd(isScratch, failed, "scratch_capacity_exhausted"), flag)
                |> ignore)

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

            builder.BuildStore(LLVMValueRef.CreateConstInt(context.Int32Type, 1UL, false), failureSlot)
            |> ignore

            builder.BuildBr(blocks[failure]) |> ignore
        | Some(MirSmallListAdd(receiver, payload, success, failure)) ->
            let payloadType, storageType, capacity =
                match mirTypes[receiver.Type].Kind with
                | MirSmallList(payloadType, storageType, KnownExtent capacity) -> payloadType, storageType, capacity
                | _ -> invalidOp "verified SmallList.Add receiver is not a SmallList"

            let receiverAddress = addressOf functionState receiver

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
                builder.BuildStructGEP2(llvmType receiver.Type, receiverAddress, 0u, "small_list_add_storage")

            let elements =
                builder.BuildStructGEP2(llvmType storageType, storage, 0u, "small_list_add_elements")

            builder.BuildStore(
                emitValue functionState payload,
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
                builder.BuildStructGEP2(llvmType receiver.Type, receiverAddress, 1u, "small_list_add_count_address")
            )
            |> ignore

            builder.BuildBr(blocks[success]) |> ignore
        | Some(MirSmallListSet(receiver, index, replacement, success, failure)) ->
            let payloadType =
                match mirTypes[receiver.Type].Kind with
                | MirSmallList(payloadType, _, _)
                | MirOwnedArray payloadType -> payloadType
                | _ -> invalidOp "verified collection Set receiver is not replaceable"

            let receiverAddress = addressOf functionState receiver

            let receiverValue =
                builder.BuildLoad2(llvmType receiver.Type, receiverAddress, "small_list_set_owner")

            let count = builder.BuildExtractValue(receiverValue, 1u, "small_list_set_count")
            let accepted = context.AppendBasicBlock(functionValue, "small_list_set_accepted")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntULT,
                    emitValue functionState index,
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
                | MirSmallList(_, storageType, KnownExtent capacity) ->
                    let storage =
                        builder.BuildStructGEP2(llvmType receiver.Type, receiverAddress, 0u, "small_list_set_storage")

                    let elements =
                        builder.BuildStructGEP2(llvmType storageType, storage, 0u, "small_list_set_elements")

                    builder.BuildGEP2(
                        LLVMTypeRef.CreateArray2(llvmType payloadType, capacity),
                        elements,
                        [| zero64; emitValue functionState index |],
                        "small_list_set_element"
                    )
                | MirOwnedArray _ ->
                    let owner =
                        unit.Layout.StorageOwners
                        |> List.find (fun owner -> owner.TypeId = receiver.Type)

                    builder.BuildGEP2(
                        llvmType payloadType,
                        LlvmStorage.listLiveElements
                            builder
                            owner
                            receiverValue
                            (llvmType payloadType)
                            "owned_array_set_address",
                        [| emitValue functionState index |],
                        "owned_array_set_element"
                    )
                | _ -> invalidOp "verified collection Set receiver is not replaceable"

            builder.BuildStore(
                builder.BuildLoad2(llvmType payloadType, element, "small_list_set_replaced"),
                fst functionState.InvokeSlots[block.Id]
            )
            |> ignore

            builder.BuildStore(emitValue functionState replacement, element) |> ignore
            builder.BuildBr(blocks[success]) |> ignore
        | Some(MirCheckedBinary(list, MirListAddReserved, payload, _, success, panic)) ->
            let owner =
                unit.Layout.StorageOwners |> List.find (fun owner -> owner.TypeId = list.Type)

            let listAddress = addressOf functionState list

            let listValue =
                builder.BuildLoad2(llvmType list.Type, listAddress, "list_add_owner")

            let count =
                builder.BuildExtractValue(listValue, owner.CountIndex.Value, "list_add_count")

            // The new element goes right after the live window (cursor + count),
            // never over an element a consuming iterator has not yet moved out.
            let liveEnd = LlvmStorage.listLiveEnd builder owner listValue "list_add"

            let capacity =
                builder.BuildExtractValue(listValue, owner.CapacityIndex.Value, "list_add_capacity")

            let payloadValue = emitValue functionState payload

            let inBounds =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_in_bounds")

            let overflow =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_overflow")

            let discharge =
                context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_discharge")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, liveEnd, capacity, "list_add_reserved"),
                inBounds,
                overflow
            )
            |> ignore

            builder.PositionAtEnd overflow

            let dispatchWord =
                builder.BuildExtractValue(listValue, owner.DischargeWordIndex.Value, "list_add_dispatch")

            // RS7: a zero dispatch word is the no-op policy of an obligation-free payload;
            // a payload that owns storage still has that storage reclaimed before the Panic
            // edge (StorageReclaim, through the recursive reclaim routine where one applies).
            // A MustDrop payload always has its policy (K46 (B), site 3 of
            // `LlvmCleanup.reclaimsElementStorage`): no reclaim is emitted, and a zero word
            // traps rather than skip the element's disposal.
            if unit.Layout.Cleanup.MustDropTypes.Contains payload.Type then
                LlvmCleanup.requirePolicyWord context trapType trapFunction builder dispatchWord "list_add"
                builder.BuildBr discharge |> ignore
            else
                let storageOnly =
                    if LlvmCleanup.reclaimsElementStorage unit payload.Type then
                        let reclaim =
                            context.AppendBasicBlock(builder.InsertBlock.Parent, "list_add_reclaim")

                        let current = builder.InsertBlock
                        builder.PositionAtEnd reclaim
                        (reclaimValue builder) payload.Type payloadValue
                        builder.BuildBr blocks[panic] |> ignore
                        builder.PositionAtEnd current
                        reclaim
                    else
                        blocks[panic]

                builder.BuildCondBr(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, dispatchWord, zero64, "list_add_trivial"),
                    storageOnly,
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
                builder.BuildGEP2(llvmType payload.Type, address, [| liveEnd |], "list_add_element")
            )
            |> ignore

            builder.BuildStore(
                builder.BuildAdd(count, LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false), "list_add_next"),
                builder.BuildStructGEP2(
                    llvmType list.Type,
                    listAddress,
                    owner.CountIndex.Value,
                    "list_add_count_address"
                )
            )
            |> ignore

            let successSlot, _ = functionState.InvokeSlots[block.Id]

            builder.BuildStore(LLVMValueRef.CreateConstNamedStruct(unitType, [||]), successSlot)
            |> ignore

            builder.BuildBr blocks[success] |> ignore
        | Some(MirCheckedBinaryFailure(left,
                                       MirMutableSpanGetDisjointMut,
                                       right,
                                       resultType,
                                       _,
                                       _,
                                       _,
                                       success,
                                       _,
                                       bounds,
                                       distinct)) ->
            let leftValue, rightValue =
                emitValue functionState left, emitValue functionState right

            let address = builder.BuildExtractValue(leftValue, 0u, "span_disjoint_address")

            let payload =
                match mirTypes[left.Type].Kind with
                | MirMutableSpan payload -> payload
                | _ -> invalidOp "verified MutableSpan.GetDisjointMut lacks mutable span input"

            let resultPayload, length =
                match layoutsByType[resultType].Representation with
                | PlannedFixedArray(payload, length) -> payload, length
                | _ -> invalidOp "verified disjoint span result lacks fixed-array layout"

            match mirTypes[resultPayload].Kind with
            | MirMutView resultViewPayload when resultViewPayload = payload -> ()
            | _ -> invalidOp "verified disjoint span result has mismatched mutable-view payload"

            let indices =
                let inner = builder.BuildExtractValue(rightValue, 0u, "span_disjoint_indices")

                (if length = 0UL then [] else [ 0UL .. length - 1UL ])
                |> List.map (fun index -> builder.BuildExtractValue(inner, uint32 index, "span_disjoint_index"))

            match bounds, distinct with
            | None, None
            | Some _, Some _ -> ()
            | _ -> invalidOp "verified disjoint span validation predicates are not paired"

            let successSlot, _ = functionState.InvokeSlots[block.Id]

            let views =
                indices
                |> List.mapi (fun index element ->
                    let view =
                        builder.BuildGEP2(llvmType payload, address, [| element |], "span_disjoint_view")

                    uint32 index, view)
                |> List.fold
                    (fun result (index, view) -> builder.BuildInsertValue(result, view, index, "span_disjoint_item"))
                    (LLVMTypeRef.CreateArray2(llvmType resultPayload, length).Undef)

            let result =
                builder.BuildInsertValue((llvmType resultType).Undef, views, 0u, "span_disjoint_result")

            builder.BuildStore(result, successSlot) |> ignore
            builder.BuildBr(blocks[success]) |> ignore
        | Some(MirCheckedBinary(left, operation, right, resultType, success, panic)) ->
            let unsigned =
                IntegerConversion.admitted unit.Builtins left.Type
                |> Option.exists (fun (_, signed) -> not signed)

            let leftValue, rightValue =
                emitValue functionState left, emitValue functionState right

            let successSlot, _ = functionState.InvokeSlots[block.Id]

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
                    match IntegerConversion.admitted unit.Builtins left.Type with
                    | Some(width, _) -> width
                    | None -> invalidOp "checked arithmetic has no admitted integer width"

                let prefix = if unsigned then "u" else "s"
                let name = $"llvm.{prefix}{stem}.with.overflow.i{width}"

                let intrinsic, intrinsicType =
                    match overflowIntrinsics.TryGetValue name with
                    | true, value -> value
                    | false, _ ->
                        let resultType =
                            context.GetStructType([| llvmType left.Type; context.Int1Type |], false)

                        let functionType =
                            LLVMTypeRef.CreateFunction(resultType, [| llvmType left.Type; llvmType right.Type |], false)

                        let value = llvmModule.AddFunction(name, functionType), functionType
                        overflowIntrinsics.Add(name, value)
                        value

                let outcome =
                    builder.BuildCall2(intrinsicType, intrinsic, [| leftValue; rightValue |], $"checked_{stem}")

                builder.BuildStore(builder.BuildExtractValue(outcome, 0u, $"checked_{stem}_value"), successSlot)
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
                        let width =
                            match IntegerConversion.admitted unit.Builtins left.Type with
                            | Some(width, true) -> width
                            | _ -> invalidOp "checked signed division has no admitted integer width"

                        let minimum = 1UL <<< (width - 1)

                        // All ones at the operand width, stated exactly for every width.
                        let negativeOne =
                            if width = 64 then
                                UInt64.MaxValue
                            else
                                (1UL <<< width) - 1UL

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
                                    LLVMValueRef.CreateConstInt(llvmType right.Type, negativeOne, false),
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
                    | MirRemainder, true -> builder.BuildURem(leftValue, rightValue, "checked_remainder")
                    | MirRemainder, false -> builder.BuildSRem(leftValue, rightValue, "checked_remainder")
                    | _ -> invalidOp "unreachable checked division"

                builder.BuildStore(result, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
            | MirSpanPrefix
            | MirSpanSuffix ->
                let count = builder.BuildExtractValue(leftValue, 1u, "span_prefix_source_count")
                let valid = context.AppendBasicBlock(functionValue, "span_prefix_in_bounds")

                builder.BuildCondBr(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULE, rightValue, count, "span_prefix_valid"),
                    valid,
                    blocks[panic]
                )
                |> ignore

                builder.PositionAtEnd valid

                // Bounds precede address arithmetic. Suffix retains the same backing
                // and advances in elements, including an empty one-past view.
                let address = builder.BuildExtractValue(leftValue, 0u, "span_partition_address")

                let address, length =
                    if operation = MirSpanSuffix then
                        let payload =
                            match mirTypes[left.Type].Kind with
                            | MirSpan payload
                            | MirMutableSpan payload -> payload
                            | _ -> invalidOp "verified Span.Suffix lacks span input"

                        builder.BuildGEP2(llvmType payload, address, [| rightValue |], "span_suffix_address"),
                        builder.BuildSub(count, rightValue, "span_suffix_count")
                    else
                        address, rightValue

                let prefix =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue((llvmType resultType).Undef, address, 0u, "span_prefix_address"),
                        length,
                        1u,
                        "span_prefix_count"
                    )

                builder.BuildStore(prefix, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
            | MirSpanSlice
            | MirMutableSpanSlice ->
                let count = builder.BuildExtractValue(leftValue, 1u, "span_slice_source_count")
                let start = builder.BuildExtractValue(rightValue, 0u, "span_slice_start")
                let finish = builder.BuildExtractValue(rightValue, 1u, "span_slice_end")

                let ordered =
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULE, start, finish, "span_slice_ordered")

                let inBounds =
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULE, finish, count, "span_slice_end_in_bounds")

                let valid = context.AppendBasicBlock(functionValue, "span_slice_in_bounds")

                builder.BuildCondBr(builder.BuildAnd(ordered, inBounds, "span_slice_valid"), valid, blocks[panic])
                |> ignore

                builder.PositionAtEnd valid

                let address = builder.BuildExtractValue(leftValue, 0u, "span_slice_address")

                let payload =
                    match mirTypes[left.Type].Kind with
                    | MirSpan payload
                    | MirMutableSpan payload -> payload
                    | _ -> invalidOp "verified slice lacks span input"

                let sliced =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue(
                            (llvmType resultType).Undef,
                            builder.BuildGEP2(llvmType payload, address, [| start |], "span_slice_start_address"),
                            0u,
                            "span_slice_result_address"
                        ),
                        builder.BuildSub(finish, start, "span_slice_count"),
                        1u,
                        "span_slice_result_count"
                    )

                builder.BuildStore(sliced, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
            | MirMutableSpanSplitAt ->
                let count = builder.BuildExtractValue(leftValue, 1u, "span_split_source_count")
                let valid = context.AppendBasicBlock(functionValue, "span_split_in_bounds")

                builder.BuildCondBr(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULE, rightValue, count, "span_split_valid"),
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
                    builder.BuildGEP2(llvmType payload, address, [| rightValue |], "span_split_right_address")

                let spanType = llvmType left.Type

                let leftSpan =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue(spanType.Undef, address, 0u, "span_split_left_address"),
                        rightValue,
                        1u,
                        "span_split_left_count"
                    )

                let rightSpan =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue(spanType.Undef, rightAddress, 0u, "span_split_right_address"),
                        builder.BuildSub(count, rightValue, "span_split_right_count"),
                        1u,
                        "span_split_right_count"
                    )

                let split =
                    builder.BuildInsertValue(
                        builder.BuildInsertValue((llvmType resultType).Undef, leftSpan, 0u, "span_split_left"),
                        rightSpan,
                        1u,
                        "span_split_right"
                    )

                builder.BuildStore(split, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
            | MirMutableSpanGetDisjointMut ->
                invalidOp "untyped MutableSpan.GetDisjointMut reached LLVM; typed failure lowering is required"
            | MirFixedArrayIndex ->
                let arrayType, backing =
                    match mirTypes.TryGetValue left.Type with
                    | true, { Kind = MirView payload }
                    | true, { Kind = MirMutView payload } -> payload, leftValue
                    | _ -> left.Type, addressOf functionState left

                let payload, count, elementAddress =
                    match mirTypes.TryGetValue arrayType with
                    | true, { Kind = MirSpan payload }
                    | true, { Kind = MirMutableSpan payload } ->
                        let descriptor =
                            if arrayType = left.Type then
                                leftValue
                            else
                                builder.BuildLoad2(llvmType arrayType, backing, "indexed_span_descriptor")

                        let address = builder.BuildExtractValue(descriptor, 0u, "span_index_address")
                        let count = builder.BuildExtractValue(descriptor, 1u, "span_index_count")

                        payload,
                        count,
                        (fun () ->
                            builder.BuildGEP2(llvmType payload, address, [| rightValue |], "span_element_address"))
                    | _ ->
                        match layoutsByType[arrayType].Representation with
                        | PlannedFixedArray(payload, length) ->
                            let count = LLVMValueRef.CreateConstInt(context.Int64Type, length, false)

                            payload,
                            count,
                            (fun () ->
                                let innerType = LLVMTypeRef.CreateArray2(llvmType payload, length)

                                let storage =
                                    builder.BuildStructGEP2(llvmType arrayType, backing, 0u, "array_storage")

                                builder.BuildGEP2(
                                    innerType,
                                    storage,
                                    [| zero64; rightValue |],
                                    "array_element_address"
                                ))
                        | _ -> invalidOp "verified element index lacks contiguous storage"

                let valid = context.AppendBasicBlock(functionValue, "element_index_in_bounds")

                builder.BuildCondBr(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, rightValue, count, "element_index_valid"),
                    valid,
                    blocks[panic]
                )
                |> ignore

                builder.PositionAtEnd valid
                let address = elementAddress ()

                let indexed =
                    match mirTypes.TryGetValue resultType with
                    | true, { Kind = MirView viewed }
                    | true, { Kind = MirMutView viewed } when viewed = payload -> address
                    | _ -> builder.BuildLoad2(llvmType payload, address, "indexed_element")

                builder.BuildStore(indexed, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
            | MirShiftLeft
            | MirShiftRight ->
                let width =
                    match IntegerConversion.admitted unit.Builtins left.Type with
                    | Some(width, _) -> width
                    | None -> invalidOp "checked shift has no admitted integer width"

                let countLimit =
                    LLVMValueRef.CreateConstInt(llvmType right.Type, uint64 width, false)

                let invalid =
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntUGE, rightValue, countLimit, "shift_count_oob")

                let valid = context.AppendBasicBlock(functionValue, "checked_shift_valid")
                builder.BuildCondBr(invalid, blocks[panic], valid) |> ignore
                builder.PositionAtEnd valid

                let countType = llvmType left.Type

                let count =
                    if width = 32 then
                        rightValue
                    elif width < 32 then
                        builder.BuildTrunc(rightValue, countType, "shift_count")
                    else
                        builder.BuildZExt(rightValue, countType, "shift_count")

                let result =
                    match operation, unsigned with
                    | MirShiftLeft, _ -> builder.BuildShl(leftValue, count, "shift_left")
                    | MirShiftRight, true -> builder.BuildLShr(leftValue, count, "shift_right")
                    | MirShiftRight, false -> builder.BuildAShr(leftValue, count, "shift_right")
                    | _ -> invalidOp "unreachable checked shift"

                builder.BuildStore(result, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
            | MirRangeIterStepBy ->
                let zero = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

                let invalid =
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, rightValue, zero, "range_step_is_zero")

                let valid = context.AppendBasicBlock(functionValue, "range_step_nonzero")
                builder.BuildCondBr(invalid, blocks[panic], valid) |> ignore
                builder.PositionAtEnd valid

                let definition = mirTypes[left.Type]

                let fieldIndex name =
                    let field = definition.Fields |> List.find (fun field -> field.Name = name)

                    layoutsByType[left.Type].Fields
                    |> List.find (fun planned -> planned.FieldId = field.FieldId)
                    |> _.ElementIndex

                let extract name =
                    builder.BuildExtractValue(leftValue, fieldIndex name, $"range_step_{name}")

                let insert product name fieldValue =
                    builder.BuildInsertValue(product, fieldValue, fieldIndex name, $"range_step_set_{name}")

                let nextValue = extract "NextValue"
                let stop = extract "Stop"
                let step = extract "Step"
                let exhausted = extract "Exhausted"
                let name = "llvm.umul.with.overflow.i64"
                let usizeType = llvmType unit.Builtins.USize

                let intrinsic, intrinsicType =
                    match overflowIntrinsics.TryGetValue name with
                    | true, value -> value
                    | false, _ ->
                        let resultType = context.GetStructType([| usizeType; context.Int1Type |], false)

                        let functionType =
                            LLVMTypeRef.CreateFunction(resultType, [| usizeType; usizeType |], false)

                        let value = llvmModule.AddFunction(name, functionType), functionType
                        overflowIntrinsics.Add(name, value)
                        value

                let outcome =
                    builder.BuildCall2(intrinsicType, intrinsic, [| step; rightValue |], "range_step_mul")

                let product = builder.BuildExtractValue(outcome, 0u, "range_step_product")
                let overflowed = builder.BuildExtractValue(outcome, 1u, "range_step_overflow")
                let chosenStep = builder.BuildSelect(overflowed, step, product, "range_step_value")

                let overflowStop =
                    builder.BuildSelect(overflowed, nextValue, stop, "range_step_stop")

                let updated = insert (insert leftValue "Step" chosenStep) "Stop" overflowStop

                let result = builder.BuildSelect(exhausted, leftValue, updated, "range_step_by")
                builder.BuildStore(result, successSlot) |> ignore
                builder.BuildBr(blocks[success]) |> ignore
            | _ -> invalidOp "unsupported operator reached checked binary terminator"
        | Some(MirCheckedBinaryFailure _) -> invalidOp "unsupported typed checked binary terminator"
        | Some(MirCheckedRefCount(operation, operand, resultType, success, panic)) ->

            let result =
                emitValue
                    { functionState with
                        CheckedRefCountPanic = Some blocks[panic] }
                    { Kind = MirUnary(operation, operand)
                      Type = resultType }

            builder.BuildStore(result, fst functionState.InvokeSlots[block.Id]) |> ignore
            builder.BuildBr(blocks[success]) |> ignore
        | Some(MirTryResult(result, okCase, success, _, failure)) ->
            let condition =
                { Kind = MirCaseTest(result, okCase)
                  Type = unit.Builtins.Bool }

            builder.BuildCondBr(emitValue functionState condition, blocks[success], blocks[failure])
            |> ignore
        | Some(MirGoto target) -> builder.BuildBr(blocks[target]) |> ignore
        | Some(MirBranch(condition, whenTrue, whenFalse)) ->
            builder.BuildCondBr(emitValue functionState condition, blocks[whenTrue], blocks[whenFalse])
            |> ignore
        | Some MirUnreachable -> builder.BuildUnreachable() |> ignore
        | None -> invalidOp "verified CodegenReady MIR block has no terminator"
