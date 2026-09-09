// What this file is:
// The native allocator-provider ABI and System backing-storage implementation.
// What it does:
// Emits provider authentication, allocation/resize/reclaim calls, native imports and System accounting helpers.
// Why and how:
// Owners retain their provider and context for later reclamation. Provider calls check required ABI words and operation pointers; System accounting belongs to its implementation rather than all allocators.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmStorage =
    let allocateHeap
        (context: LLVMContextRef)
        usesProcessHeap
        (heapAllocateType: LLVMTypeRef)
        heapAllocate
        (builder: LLVMBuilderRef)
        heap
        bytes
        name
        =
        let flags = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

        builder.BuildCall2(
            heapAllocateType,
            heapAllocate,
            (if usesProcessHeap then
                 [| heap; flags; bytes |]
             else
                 [| bytes |]),
            name
        )

    let resizeHeap
        (context: LLVMContextRef)
        usesProcessHeap
        (heapResizeType: LLVMTypeRef)
        heapResize
        (builder: LLVMBuilderRef)
        heap
        backing
        bytes
        name
        =
        let flags = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

        builder.BuildCall2(
            heapResizeType,
            heapResize,
            (if usesProcessHeap then
                 [| heap; flags; backing; bytes |]
             else
                 [| backing; bytes |]),
            name
        )

    let freeHeap
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        usesProcessHeap
        (heapFreeType: LLVMTypeRef)
        heapFree
        (builder: LLVMBuilderRef)
        heap
        backing
        =
        let flags = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)

        let released =
            builder.BuildCall2(
                heapFreeType,
                heapFree,
                (if usesProcessHeap then
                     [| heap; flags; backing |]
                 else
                     [| backing |]),
                (if usesProcessHeap then "heap_released" else "")
            )

        if usesProcessHeap then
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


    let authenticatedAllocatorProvider
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        system
        (zero64: LLVMValueRef)
        (allocatorProviderType: LLVMTypeRef)
        (builder: LLVMBuilderRef)
        provider
        contextWord
        prefix
        =
        let accepted =
            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_authenticated")

        let rejected =
            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_rejected")

        builder.BuildCondBr(
            builder.BuildAnd(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, provider, zero64, $"{prefix}_allocator_provider_present"),
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, contextWord, zero64, $"{prefix}_allocator_context_valid"),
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
                builder.BuildStructGEP2(allocatorProviderType, table, 0u, $"{prefix}_allocator_abi_address"),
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

    let allocatorOperation
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (pointerType: LLVMTypeRef)
        (allocatorProviderType: LLVMTypeRef)
        (builder: LLVMBuilderRef)
        table
        index
        prefix
        =
        let operation =
            builder.BuildLoad2(
                pointerType,
                builder.BuildStructGEP2(allocatorProviderType, table, index, $"{prefix}_allocator_operation_address"),
                $"{prefix}_allocator_operation"
            )

        let present =
            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_operation_present")

        let missing =
            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_operation_missing")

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

    let allocatorAllocate
        (allocatorAllocateType: LLVMTypeRef)
        authenticatedAllocatorProvider
        allocatorOperation
        (builder: LLVMBuilderRef)
        provider
        contextWord
        bytes
        prefix
        =
        let table = (authenticatedAllocatorProvider builder) provider contextWord prefix

        builder.BuildCall2(
            allocatorAllocateType,
            (allocatorOperation builder) table 1u prefix,
            [| contextWord; bytes |],
            $"{prefix}_backing"
        )

    let allocatorResize
        (allocatorResizeType: LLVMTypeRef)
        authenticatedAllocatorProvider
        allocatorOperation
        (builder: LLVMBuilderRef)
        provider
        contextWord
        backing
        bytes
        prefix
        =
        let table = (authenticatedAllocatorProvider builder) provider contextWord prefix

        builder.BuildCall2(
            allocatorResizeType,
            (allocatorOperation builder) table 2u prefix,
            [| contextWord; backing; bytes |],
            $"{prefix}_resized"
        )

    let allocatorReclaim
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        (allocatorReclaimType: LLVMTypeRef)
        authenticatedAllocatorProvider
        allocatorOperation
        (builder: LLVMBuilderRef)
        provider
        contextWord
        backing
        prefix
        =
        let table = (authenticatedAllocatorProvider builder) provider contextWord prefix

        let reclaimed =
            builder.BuildCall2(
                allocatorReclaimType,
                (allocatorOperation builder) table 3u prefix,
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

    let unsignedChecked
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (overflowIntrinsics: Dictionary<string, LLVMValueRef * LLVMTypeRef>)
        (builder: LLVMBuilderRef)
        intrinsicName
        left
        right
        prefix
        =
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

    let incrementSystemOutstanding
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        unsignedChecked
        (builder: LLVMBuilderRef)
        outstandingAddress
        prefix
        =
        let count =
            builder.BuildLoad2(context.Int64Type, outstandingAddress, $"{prefix}_allocator_outstanding")

        let next, overflow =
            (unsignedChecked builder)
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

    let freeSystemBacking
        (context: LLVMContextRef)
        (trapType: LLVMTypeRef)
        (trapFunction: LLVMValueRef)
        freeHeap
        (zero64: LLVMValueRef)
        (builder: LLVMBuilderRef)
        heap
        outstandingAddress
        backing
        prefix
        =
        let count =
            builder.BuildLoad2(context.Int64Type, outstandingAddress, $"{prefix}_allocator_outstanding")

        let counted =
            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_counted")

        let unbalanced =
            context.AppendBasicBlock(builder.InsertBlock.Parent, $"{prefix}_allocator_unbalanced")

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, count, zero64, $"{prefix}_allocator_has_outstanding"),
            counted,
            unbalanced
        )
        |> ignore

        builder.PositionAtEnd unbalanced
        builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore
        builder.BuildUnreachable() |> ignore
        builder.PositionAtEnd counted

        (freeHeap builder) heap backing

        builder.BuildStore(
            builder.BuildSub(
                count,
                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                $"{prefix}_allocator_outstanding_next"
            ),
            outstandingAddress
        )
        |> ignore

    let systemAllocatorContext
        (systemContextType: LLVMTypeRef)
        (pointerType: LLVMTypeRef)
        (systemContextPointerType: LLVMTypeRef)
        (builder: LLVMBuilderRef)
        (contextWord: LLVMValueRef)
        prefix
        =
        let allocatorContext =
            builder.BuildIntToPtr(contextWord, systemContextPointerType, $"{prefix}_context")

        let heap =
            builder.BuildLoad2(
                pointerType,
                builder.BuildStructGEP2(systemContextType, allocatorContext, 0u, $"{prefix}_heap_address"),
                $"{prefix}_heap"
            )

        let outstandingAddress =
            builder.BuildStructGEP2(systemContextType, allocatorContext, 1u, $"{prefix}_outstanding_address")

        heap, outstandingAddress


    /// Declares provider types, native allocation imports and System allocator globals.
    let declareStorage
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        emitStartup
        (systemContextType: LLVMTypeRef)
        =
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
        let usesProcessHeap = system.CallShape = ProcessHeapCalls

        let getProcessHeapType = LLVMTypeRef.CreateFunction(pointerType, Array.empty, false)

        let getProcessHeap =
            if usesProcessHeap then
                llvmModule.AddFunction(system.GetProcessHeapSymbol, getProcessHeapType)
            else
                Unchecked.defaultof<LLVMValueRef>

        let heapAllocateType =
            LLVMTypeRef.CreateFunction(
                pointerType,
                (if usesProcessHeap then
                     [| pointerType; context.Int32Type; context.Int64Type |]
                 else
                     [| context.Int64Type |]),
                false
            )

        let heapAllocate = llvmModule.AddFunction(system.AllocateSymbol, heapAllocateType)

        let heapResizeType =
            LLVMTypeRef.CreateFunction(
                pointerType,
                (if usesProcessHeap then
                     [| pointerType; context.Int32Type; pointerType; context.Int64Type |]
                 else
                     [| pointerType; context.Int64Type |]),
                false
            )

        let heapResize = llvmModule.AddFunction(system.ResizeSymbol, heapResizeType)

        let heapFreeType =
            LLVMTypeRef.CreateFunction(
                (if usesProcessHeap then
                     context.Int32Type
                 else
                     context.VoidType),
                (if usesProcessHeap then
                     [| pointerType; context.Int32Type; pointerType |]
                 else
                     [| pointerType |]),
                false
            )

        let heapFree = llvmModule.AddFunction(system.FreeSymbol, heapFreeType)

        let allocateHeap =
            allocateHeap context usesProcessHeap heapAllocateType heapAllocate

        let resizeHeap = resizeHeap context usesProcessHeap heapResizeType heapResize

        let freeHeap =
            freeHeap context trapType trapFunction usesProcessHeap heapFreeType heapFree

        let zero32 = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)
        let zero1 = LLVMValueRef.CreateConstInt(context.Int1Type, 0UL, false)
        let zero64 = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

        let allocatorAllocateType =
            LLVMTypeRef.CreateFunction(pointerType, [| context.Int64Type; context.Int64Type |], false)

        let allocatorResizeType =
            LLVMTypeRef.CreateFunction(pointerType, [| context.Int64Type; pointerType; context.Int64Type |], false)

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

        let authenticatedAllocatorProvider =
            authenticatedAllocatorProvider context trapType trapFunction pointerType system zero64 allocatorProviderType

        let allocatorOperation =
            allocatorOperation context trapType trapFunction pointerType allocatorProviderType

        let allocatorAllocate =
            allocatorAllocate allocatorAllocateType authenticatedAllocatorProvider allocatorOperation

        let allocatorResize =
            allocatorResize allocatorResizeType authenticatedAllocatorProvider allocatorOperation

        let allocatorReclaim =
            allocatorReclaim
                context
                trapType
                trapFunction
                allocatorReclaimType
                authenticatedAllocatorProvider
                allocatorOperation

        trapType,
        trapFunction,
        pointerType,
        systemContextPointerType,
        processArguments,
        processArgumentCount,
        processArgumentValues,
        nativeLengthType,
        nativeLength,
        acquireArguments,
        usesProcessHeap,
        getProcessHeapType,
        getProcessHeap,
        allocateHeap,
        resizeHeap,
        freeHeap,
        zero32,
        zero64,
        systemAllocate,
        systemResize,
        systemReclaim,
        systemProvider,
        allocatorAllocate,
        allocatorResize,
        allocatorReclaim

    /// Emits the System provider operations and their outstanding-storage accounting.
    let emitSystemAllocator
        (context: LLVMContextRef)
        usesSystemAllocator
        (pointerType: LLVMTypeRef)
        allocateHeap
        resizeHeap
        systemAllocate
        systemResize
        systemReclaim
        incrementSystemOutstanding
        freeSystemBacking
        systemAllocatorContext
        =
        use builder = context.CreateBuilder()

        if usesSystemAllocator then
            let systemAllocateEntry = context.AppendBasicBlock(systemAllocate, "entry")
            builder.PositionAtEnd systemAllocateEntry

            let systemAllocateHeap, systemAllocateOutstanding =
                (systemAllocatorContext builder) (systemAllocate.GetParam(0u)) "system_allocate"

            let systemBacking =
                (allocateHeap builder) systemAllocateHeap (systemAllocate.GetParam(1u)) "system_allocate_backing"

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
            (incrementSystemOutstanding builder) systemAllocateOutstanding "system_allocate"
            builder.BuildRet(systemBacking) |> ignore
            builder.PositionAtEnd systemAllocateRejected
            builder.BuildRet(systemBacking) |> ignore

            let systemResizeEntry = context.AppendBasicBlock(systemResize, "entry")
            builder.PositionAtEnd systemResizeEntry

            let systemResizeHeap, systemResizeOutstanding =
                (systemAllocatorContext builder) (systemResize.GetParam(0u)) "system_resize"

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
                (resizeHeap builder)
                    systemResizeHeap
                    (systemResize.GetParam(1u))
                    (systemResize.GetParam(2u))
                    "system_resize_backing"
            )
            |> ignore

            builder.PositionAtEnd systemResizeMissing

            let systemResizeAllocated =
                (allocateHeap builder) systemResizeHeap (systemResize.GetParam(2u)) "system_resize_allocated"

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
            (incrementSystemOutstanding builder) systemResizeOutstanding "system_resize_allocate"
            builder.BuildRet(systemResizeAllocated) |> ignore
            builder.PositionAtEnd systemResizeRejected
            builder.BuildRet(systemResizeAllocated) |> ignore

            let systemReclaimEntry = context.AppendBasicBlock(systemReclaim, "entry")
            builder.PositionAtEnd systemReclaimEntry

            let systemReclaimHeap, systemReclaimOutstanding =
                (systemAllocatorContext builder) (systemReclaim.GetParam(0u)) "system_reclaim"

            (freeSystemBacking builder)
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

        ()
