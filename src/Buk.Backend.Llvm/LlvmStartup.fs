// What this file is:
// The native process-entry and teardown owner.
// What it does:
// Acquires process arguments, prepares System allocator state, calls the entry function and
// releases startup resources, then checks logical balance and the selected oracle canaries.
// Why and how:
// Argument backing and allocator accounting span the entry call so teardown can check outstanding storage. Library emission removes the transient startup function.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmStartup =
    let emit
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        emitStartup
        (mir: UncheckedMir)
        usesSystemAllocator
        (allocatorType: LLVMTypeRef)
        (systemContextType: LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (tagValue: PlannedFunctionExit -> byte -> LLVMValueRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        (processArguments: ProcessArgumentsPlan)
        (processArgumentCount: LLVMValueRef)
        (processArgumentValues: LLVMValueRef)
        acquireArguments
        usesProcessHeap
        (getProcessHeapType: LLVMTypeRef)
        getProcessHeap
        (zero64: LLVMValueRef)
        systemProvider
        (mirFunctions: Map<FunctionId, MirFunction>)
        =
        use builder = context.CreateBuilder()

        let processExit =
            unit.Abi.ProcessExitSymbol
            |> Option.map (fun symbol ->
                let exitType =
                    LLVMTypeRef.CreateFunction(context.VoidType, [| context.Int32Type |], false)

                let exitFunction =
                    let existing = llvmModule.GetNamedFunction symbol

                    if existing.Handle = IntPtr.Zero then
                        llvmModule.AddFunction(symbol, exitType)
                    else
                        existing

                exitType, exitFunction)

        let finishStartup (builder: LLVMBuilderRef) result =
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
                    if usesProcessHeap then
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
                    builder.BuildStructGEP2(systemContextType, allocatorContext, 1u, "system_outstanding_address")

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

                (finishStartup builder) (
                    LLVMValueRef.CreateConstInt(context.Int32Type, uint64 processArguments.FailureExitCode, false)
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
        | Some(_, _, _, _, freeType, free) -> builder.BuildCall2(freeType, free, [| argumentValues |], "") |> ignore
        | None -> ()

        (finishStartup builder) (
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
                        builder.BuildPtrToInt(allocatorContext, context.Int64Type, "system_allocator_context_word"))
                    |> Option.defaultValue zero64

                let captured =
                    builder.BuildInsertValue(
                        allocatorType.Undef,
                        builder.BuildPtrToInt(systemProvider, context.Int64Type, "system_allocator_provider_word"),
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
            | Some(_, (mainFunction, mainType)) -> builder.BuildCall2(mainType, mainFunction, startupArguments, "main")
            | None -> LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

        let statusAddress = builder.BuildAlloca(context.Int32Type, "process_status")
        let teardown = context.AppendBasicBlock(startup, "teardown")

        let complete status =
            builder.BuildStore(status, statusAddress) |> ignore
            builder.BuildBr teardown |> ignore

        let status code =
            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 code), false)

        let declare (symbol: string) (functionType: LLVMTypeRef) =
            let existing = llvmModule.GetNamedFunction symbol

            if existing.Handle = IntPtr.Zero then
                llvmModule.AddFunction(symbol, functionType)
            else
                existing

        let reportTypeName (plan: StartupFailurePlan) =
            let bytes = System.Text.Encoding.UTF8.GetBytes("error: " + plan.TypeName + "\n")
            let arrayType = LLVMTypeRef.CreateArray2(context.Int8Type, uint64 bytes.Length)
            let mutable literal = llvmModule.AddGlobal(arrayType, "__buk_startup_error")
            literal.Linkage <- LLVMLinkage.LLVMPrivateLinkage
            literal.IsGlobalConstant <- true

            literal.Initializer <-
                LLVMValueRef.CreateConstArray(
                    context.Int8Type,
                    bytes
                    |> Array.map (fun byte -> LLVMValueRef.CreateConstInt(context.Int8Type, uint64 byte, false))
                )

            let zero = status 0

            let address =
                LLVMValueRef.CreateConstInBoundsGEP2(arrayType, literal, [| zero; zero |])

            match plan.Sink with
            | WindowsErrorSink(getName, writeName) ->
                let getType =
                    LLVMTypeRef.CreateFunction(pointerType, [| context.Int32Type |], false)

                let handle =
                    builder.BuildCall2(getType, declare getName getType, [| status -12 |], "stderr_handle")

                let writeType =
                    LLVMTypeRef.CreateFunction(
                        context.Int32Type,
                        [| pointerType; pointerType; context.Int32Type; pointerType; pointerType |],
                        false
                    )

                let written = builder.BuildAlloca(context.Int32Type, "stderr_written")

                builder.BuildCall2(
                    writeType,
                    declare writeName writeType,
                    [| handle
                       address
                       status bytes.Length
                       written
                       LLVMValueRef.CreateConstNull pointerType |],
                    "stderr_write"
                )
                |> ignore
            | PosixErrorSink writeName ->
                let writeType =
                    LLVMTypeRef.CreateFunction(
                        context.Int64Type,
                        [| context.Int32Type; pointerType; context.Int64Type |],
                        false
                    )

                builder.BuildCall2(
                    writeType,
                    declare writeName writeType,
                    [| status 2
                       address
                       LLVMValueRef.CreateConstInt(context.Int64Type, uint64 bytes.Length, false) |],
                    "stderr_write"
                )
                |> ignore

        let invokeOwned target (failure: LLVMValueRef) =
            let targetFunction, targetType = functions[target]

            let argument =
                match unit.Abi.ParameterPassing[target] with
                | [ PassByValue ] -> failure
                | [ PassByAddress ] ->
                    let address = builder.BuildAlloca(failure.TypeOf, "escaped_failure")
                    builder.BuildStore(failure, address) |> ignore
                    address
                | _ -> invalidOp "verified startup reporter has an invalid signature"

            let outcome =
                builder.BuildCall2(targetType, targetFunction, [| argument |], "failure_discharge")

            let exit = exits[target]

            if exit.MayPanic then
                let reported = context.AppendBasicBlock(startup, "reported")
                let panicked = context.AppendBasicBlock(startup, "report_panicked")
                let tag = builder.BuildExtractValue(outcome, 0u, "report_tag")

                builder.BuildCondBr(
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        tag,
                        tagValue exit exit.SuccessTag,
                        "report_succeeded"
                    ),
                    reported,
                    panicked
                )
                |> ignore

                builder.PositionAtEnd panicked
                complete (status unit.Abi.PanicExitCode)
                builder.PositionAtEnd reported

        match main with
        | Some(mainFunctionId, _) when
            emitStartup
            && (exits[mainFunctionId].MayPanic || exits[mainFunctionId].FailureType.IsSome)
            ->
            let mainExit = exits[mainFunctionId]
            let success = context.AppendBasicBlock(startup, "success")
            let escaped = context.AppendBasicBlock(startup, "escaped")
            let tag = builder.BuildExtractValue(result, 0u, "main_tag")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    tag,
                    tagValue mainExit mainExit.SuccessTag,
                    "main_succeeded"
                ),
                success,
                escaped
            )
            |> ignore

            builder.PositionAtEnd success

            complete (
                if mainExit.SuccessType = unit.Builtins.Unit then
                    status 0
                else
                    builder.BuildExtractValue(result, 1u, "main_success")
            )

            builder.PositionAtEnd escaped

            match unit.Abi.StartupFailure with
            | Some plan ->
                let failed = context.AppendBasicBlock(startup, "failed")
                let panicked = context.AppendBasicBlock(startup, "panicked")

                builder.BuildCondBr(
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        tag,
                        tagValue mainExit mainExit.FailureTag.Value,
                        "main_failed"
                    ),
                    failed,
                    panicked
                )
                |> ignore

                builder.PositionAtEnd panicked
                complete (status unit.Abi.PanicExitCode)
                builder.PositionAtEnd failed
                let failure = builder.BuildExtractValue(result, 2u, "main_failure")

                if not plan.Formatted then
                    reportTypeName plan

                match plan.Reporter with
                | Some reporter -> invokeOwned reporter failure
                | None -> plan.Cleanup |> Option.iter (fun target -> invokeOwned target failure)

                complete (status 1)
            | None -> complete (status unit.Abi.PanicExitCode)
        | _ -> complete result

        builder.PositionAtEnd teardown

        match acquireArguments with
        | Some(_, _, _, _, freeType, free) -> builder.BuildCall2(freeType, free, [| argumentValues |], "") |> ignore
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

        if LlvmStorage.oracleEnabled unit then LlvmStorage.sweepOracle context builder
        finishStartup builder (builder.BuildLoad2(context.Int32Type, statusAddress, "process_status_value"))
        startup
