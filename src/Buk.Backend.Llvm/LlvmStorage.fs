// What this file is:
// The native allocator-provider ABI and System backing-storage implementation.
// What it does:
// Emits provider authentication, allocation/resize/reclaim calls, native imports and System accounting helpers,
// owns the live element window of List and OwnedArray owners (cursor-relative addressing),
// and emits the admitted native test oracle's process-wide poison/quarantine reservations.
// Why and how:
// Owners retain their provider and context for later reclamation. Provider calls check required
// ABI words and operation pointers; System accounting belongs to its implementation. Oracle
// physical retention does not change logical accounting. Scratch uses retained parent/child
// reservations with the same bounded cursor, so quarantine never holds a dead stack address.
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


    /// Emits the ABI-planned process error write; startup and oracle violations share
    /// this sink, including the target's existing native imports and handle convention.
    let writeProcessError
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        sink
        (builder: LLVMBuilderRef)
        address
        bytes
        =
        let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)

        let status n =
            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 n), false)

        let declare (symbol: string) (ty: LLVMTypeRef) =
            let existing = llvmModule.GetNamedFunction symbol

            if existing.Handle = IntPtr.Zero then
                llvmModule.AddFunction(symbol, ty)
            else
                existing

        match sink with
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
                   status bytes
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
                   LLVMValueRef.CreateConstInt(context.Int64Type, uint64 bytes, false) |],
                "stderr_write"
            )
            |> ignore

    // One process-wide native oracle owns physical reservations. Library objects declare
    // these symbols; the executable defines them, so source-free dependencies share the
    // same quarantine. Metadata is outside usable storage and no dead stack address survives.
    // Every record is on the quarantine list (the process-exit sweep), on one bucket chain of a
    // fixed lock-free address index, and, when a region owns it, on that region's child chain.
    // Lookup scans one bucket instead of the whole quarantine (deep teardown was quadratic,
    // BP-R20); a region end checks the canaries of and retires only its own records instead of
    // sweeping the whole quarantine at every scratch exit (BP-R23). Retired storage stays
    // quarantined and is verified (poison and canaries) by the sweep at process exit.
    // The trap handler (declared first) and the oracle share one sweep declaration.
    let private oracleSweepFunction (llvmModule: LLVMModuleRef) (trapType: LLVMTypeRef) =
        let existing = llvmModule.GetNamedFunction "buk_oracle_sweep_v1"

        if existing.Handle = IntPtr.Zero then
            llvmModule.AddFunction("buk_oracle_sweep_v1", trapType)
        else
            existing

    let private declareOracle
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        emitStartup
        (pointerType: LLVMTypeRef)
        usesProcessHeap
        getProcessHeapType
        getProcessHeap
        rawAllocate
        (trapType: LLVMTypeRef)
        trapFunction
        =
        let u64 n =
            LLVMValueRef.CreateConstInt(context.Int64Type, n, false)

        let nullPointer = LLVMValueRef.CreateConstNull(pointerType)

        let nodeType =
            context.GetStructType(
                [| pointerType
                   pointerType
                   context.Int64Type
                   context.Int64Type
                   pointerType
                   pointerType
                   pointerType
                   pointerType |],
                false
            )

        // Node fields: 0 quarantine next, 1 usable backing, 2 bytes, 3 state, 4 region parent
        // (its usable backing), 5 index-bucket next, 6 first region child, 7 next region sibling.
        // The 64-byte record precedes the two front guards at 64 and 72; usable storage starts
        // at 80 and is followed by the 8-byte tail guard.
        let header = 80UL
        let overhead = header + 8UL
        let frontGuards = [ 64UL; 72UL ]
        let indexBits = 20
        let indexType = LLVMTypeRef.CreateArray2(pointerType, 1UL <<< indexBits)

        let allocType =
            LLVMTypeRef.CreateFunction(pointerType, [| pointerType; context.Int64Type |], false)

        let retireType =
            LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

        let childType =
            LLVMTypeRef.CreateFunction(pointerType, [| pointerType; context.Int64Type |], false)

        let resizeType =
            LLVMTypeRef.CreateFunction(pointerType, [| pointerType; pointerType; context.Int64Type |], false)

        let regionType =
            LLVMTypeRef.CreateFunction(pointerType, [| context.Int64Type |], false)

        let findType = LLVMTypeRef.CreateFunction(pointerType, [| pointerType |], false)
        let allocate = llvmModule.AddFunction("buk_oracle_allocate_v1", allocType)
        let retire = llvmModule.AddFunction("buk_oracle_retire_v1", retireType)
        let child = llvmModule.AddFunction("buk_oracle_region_child_v1", childType)
        let endRegion = llvmModule.AddFunction("buk_oracle_region_end_v1", retireType)
        let resize = llvmModule.AddFunction("buk_oracle_resize_v1", resizeType)
        let region = llvmModule.AddFunction("buk_oracle_region_enter_v1", regionType)
        let sweep = oracleSweepFunction llvmModule trapType
        let fail = llvmModule.AddFunction("buk_oracle_violation_v1", trapType)
        let find = llvmModule.AddFunction("buk_oracle_find_v1", findType)
        let mutable head = llvmModule.AddGlobal(pointerType, "buk_oracle_quarantine_v1")

        let index =
            if emitStartup then
                let mutable table = llvmModule.AddGlobal(indexType, "buk_oracle_index_v1")
                table.Linkage <- LLVMLinkage.LLVMInternalLinkage
                table.Initializer <- LLVMValueRef.CreateConstNull indexType
                table
            else
                nullPointer

        let guard = 0xBADC0FFEE0DDF00DUL
        let poison = LLVMValueRef.CreateConstInt(context.Int8Type, 0xDDUL, false)

        let offset (builder: LLVMBuilderRef) address bytes name =
            builder.BuildGEP2(context.Int8Type, address, [| bytes |], name)

        let field (builder: LLVMBuilderRef) node index =
            builder.BuildStructGEP2(nodeType, node, index, "oracle_field")

        let load (builder: LLVMBuilderRef) node index ty =
            let value = builder.BuildLoad2(ty, field builder node index, "oracle_metadata")

            if index = 3u then
                LLVM.SetOrdering(value, LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent)

            value

        let atomicLoad (builder: LLVMBuilderRef) address =
            let value = builder.BuildLoad2(pointerType, address, "oracle_head")
            LLVM.SetOrdering(value, LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent)
            value

        let check (builder: LLVMBuilderRef) condition (name: string) =
            let okay = context.AppendBasicBlock(builder.InsertBlock.Parent, name)
            let bad = context.AppendBasicBlock(builder.InsertBlock.Parent, "oracle_violation")
            builder.BuildCondBr(condition, okay, bad) |> ignore
            builder.PositionAtEnd bad
            builder.BuildCall2(trapType, fail, Array.empty, "") |> ignore
            builder.BuildUnreachable() |> ignore
            builder.PositionAtEnd okay

        let bytesLoop (builder: LLVMBuilderRef) bytes action =
            let before = builder.InsertBlock
            let loop = context.AppendBasicBlock(before.Parent, "oracle_bytes")
            let body = context.AppendBasicBlock(before.Parent, "oracle_byte")
            let done' = context.AppendBasicBlock(before.Parent, "oracle_bytes_done")
            builder.BuildBr loop |> ignore
            builder.PositionAtEnd loop
            let index = builder.BuildPhi(context.Int64Type, "oracle_index")
            index.AddIncoming([| u64 0UL |], [| before |], 1u)

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, bytes, "oracle_more"),
                body,
                done'
            )
            |> ignore

            builder.PositionAtEnd body
            action index
            let next = builder.BuildAdd(index, u64 1UL, "oracle_next")
            let tail = builder.InsertBlock
            builder.BuildBr loop |> ignore
            index.AddIncoming([| next |], [| tail |], 1u)
            builder.PositionAtEnd done'

        let fill builder backing bytes =
            bytesLoop builder bytes (fun index ->
                let store =
                    builder.BuildStore(poison, offset builder backing index "oracle_poison_address")

                LLVM.SetVolatile(store, 1))

        // Fibonacci hashing of the usable address selects one bucket of the address index.
        let bucket (builder: LLVMBuilderRef) address =
            let bits = builder.BuildPtrToInt(address, context.Int64Type, "oracle_address_bits")

            let mixed = builder.BuildMul(bits, u64 0x9E3779B97F4A7C15UL, "oracle_address_mixed")

            let slot =
                builder.BuildLShr(mixed, u64 (uint64 (64 - indexBits)), "oracle_bucket_index")

            builder.BuildInBoundsGEP2(indexType, index, [| u64 0UL; slot |], "oracle_bucket")

        // Lock-free push of a fully initialised record onto one list (link field `link`).
        let push (builder: LLVMBuilderRef) list node link (name: string) =
            let loop = context.AppendBasicBlock(builder.InsertBlock.Parent, name)

            let done' = context.AppendBasicBlock(builder.InsertBlock.Parent, name + "_done")

            builder.BuildBr loop |> ignore
            builder.PositionAtEnd loop
            let previous = atomicLoad builder list
            builder.BuildStore(previous, field builder node link) |> ignore

            let exchanged: LLVMValueRef =
                LLVM.BuildAtomicCmpXchg(
                    LLVMBuilderRef.op_Implicit builder,
                    LLVMValueRef.op_Implicit list,
                    LLVMValueRef.op_Implicit previous,
                    LLVMValueRef.op_Implicit node,
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                    0
                )
                |> LLVMValueRef.op_Implicit

            builder.BuildCondBr(builder.BuildExtractValue(exchanged, 1u, "oracle_registered"), done', loop)
            |> ignore

            builder.PositionAtEnd done'

        let register (builder: LLVMBuilderRef) node backing =
            push builder (bucket builder backing) node 5u "oracle_index"
            push builder head node 0u "oracle_register"

        // Front and tail canaries of one record; a broken canary is a violation.
        let checkGuards (builder: LLVMBuilderRef) node backing bytes =
            for position in frontGuards do
                let actual =
                    builder.BuildLoad2(
                        context.Int64Type,
                        offset builder node (u64 position) "oracle_guard",
                        "oracle_guard_value"
                    )

                LLVM.SetVolatile(actual, 1)

                check
                    builder
                    (builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, actual, u64 guard, "oracle_guard_intact"))
                    "oracle_guard_valid"

            let actual =
                builder.BuildLoad2(context.Int64Type, offset builder backing bytes "oracle_tail", "oracle_tail_value")

            LLVM.SetAlignment(actual, 1u)
            LLVM.SetVolatile(actual, 1)

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, actual, u64 guard, "oracle_tail_intact"))
                "oracle_tail_valid"

        let heap (builder: LLVMBuilderRef) =
            if usesProcessHeap then
                builder.BuildCall2(getProcessHeapType, getProcessHeap, Array.empty, "oracle_heap")
            else
                LLVMValueRef.CreateConstIntToPtr(u64 1UL, pointerType)

        if emitStartup then
            head.Initializer <- nullPointer
            use builder = context.CreateBuilder()

            let entry fn =
                builder.PositionAtEnd(context.AppendBasicBlock(fn, "entry"))

            entry fail

            let bytes =
                Text.Encoding.UTF8.GetBytes(RuntimeInstrumentation.violationMarker + "\n")

            let ty = LLVMTypeRef.CreateArray2(context.Int8Type, uint64 bytes.Length)
            let mutable message = llvmModule.AddGlobal(ty, "__buk_oracle_violation_message")
            message.Linkage <- LLVMLinkage.LLVMPrivateLinkage
            message.IsGlobalConstant <- true

            message.Initializer <-
                LLVMValueRef.CreateConstArray(
                    context.Int8Type,
                    bytes
                    |> Array.map (fun byte -> LLVMValueRef.CreateConstInt(context.Int8Type, uint64 byte, false))
                )

            let zero = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)
            let address = LLVMValueRef.CreateConstInBoundsGEP2(ty, message, [| zero; zero |])
            writeProcessError context llvmModule unit.Abi.ProcessErrorSink builder address bytes.Length

            match unit.Abi.ProcessExitSymbol with
            | Some symbol ->
                let exitType =
                    LLVMTypeRef.CreateFunction(context.VoidType, [| context.Int32Type |], false)

                builder.BuildCall2(
                    exitType,
                    llvmModule.GetNamedFunction symbol,
                    [| LLVMValueRef.CreateConstInt(context.Int32Type, 125UL, false) |],
                    ""
                )
                |> ignore
            | None -> builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore

            builder.BuildUnreachable() |> ignore

            entry find
            let start = builder.InsertBlock
            let loop = context.AppendBasicBlock(find, "find")
            let inspect = context.AppendBasicBlock(find, "inspect")
            let nextBlock = context.AppendBasicBlock(find, "next")
            let found = context.AppendBasicBlock(find, "found")
            let missing = context.AppendBasicBlock(find, "missing")
            let first = atomicLoad builder (bucket builder (find.GetParam(0u)))
            builder.BuildBr loop |> ignore
            builder.PositionAtEnd loop
            let current = builder.BuildPhi(pointerType, "oracle_node")
            current.AddIncoming([| first |], [| start |], 1u)

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, current, nullPointer, "oracle_node_present"),
                inspect,
                missing
            )
            |> ignore

            builder.PositionAtEnd inspect
            let actual = load builder current 1u pointerType

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, actual, find.GetParam(0u), "oracle_pointer_matches"),
                found,
                nextBlock
            )
            |> ignore

            builder.PositionAtEnd nextBlock
            let next = load builder current 5u pointerType
            builder.BuildBr loop |> ignore
            current.AddIncoming([| next |], [| nextBlock |], 1u)
            builder.PositionAtEnd found
            builder.BuildRet current |> ignore
            builder.PositionAtEnd missing
            builder.BuildRet nullPointer |> ignore

            entry allocate
            let bytes = allocate.GetParam(1u)
            let fits = context.AppendBasicBlock(allocate, "fits")
            let failed = context.AppendBasicBlock(allocate, "failed")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntULE,
                    bytes,
                    u64 (UInt64.MaxValue - overhead),
                    "oracle_size_fits"
                ),
                fits,
                failed
            )
            |> ignore

            builder.PositionAtEnd fits

            let node =
                rawAllocate
                    builder
                    (allocate.GetParam(0u))
                    (builder.BuildAdd(bytes, u64 overhead, "oracle_physical_bytes"))
                    "oracle_reservation"

            let accepted = context.AppendBasicBlock(allocate, "accepted")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, node, nullPointer, "oracle_allocated"),
                accepted,
                failed
            )
            |> ignore

            builder.PositionAtEnd accepted
            let backing = offset builder node (u64 header) "oracle_usable"
            builder.BuildStore(backing, field builder node 1u) |> ignore
            builder.BuildStore(bytes, field builder node 2u) |> ignore
            builder.BuildStore(u64 0UL, field builder node 3u) |> ignore
            builder.BuildStore(nullPointer, field builder node 4u) |> ignore
            builder.BuildStore(nullPointer, field builder node 5u) |> ignore
            builder.BuildStore(nullPointer, field builder node 6u) |> ignore
            builder.BuildStore(nullPointer, field builder node 7u) |> ignore

            for position in frontGuards do
                builder.BuildStore(u64 guard, offset builder node (u64 position) "oracle_front_guard")
                |> ignore

            let tail =
                builder.BuildStore(u64 guard, offset builder backing bytes "oracle_tail_guard")

            LLVM.SetAlignment(tail, 1u)
            register builder node backing
            builder.BuildRet backing |> ignore
            builder.PositionAtEnd failed
            builder.BuildRet nullPointer |> ignore

            entry sweep
            let start = builder.InsertBlock
            let first = atomicLoad builder head
            let loop = context.AppendBasicBlock(sweep, "sweep")
            let inspect = context.AppendBasicBlock(sweep, "inspect")
            let guards = context.AppendBasicBlock(sweep, "guards")
            let payload = context.AppendBasicBlock(sweep, "payload")
            let poisoned = context.AppendBasicBlock(sweep, "poisoned")
            let nextBlock = context.AppendBasicBlock(sweep, "next")
            let complete = context.AppendBasicBlock(sweep, "complete")
            builder.BuildBr loop |> ignore
            builder.PositionAtEnd loop
            let node = builder.BuildPhi(pointerType, "oracle_node")
            node.AddIncoming([| first |], [| start |], 1u)

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, node, nullPointer, "oracle_node_present"),
                inspect,
                complete
            )
            |> ignore

            builder.PositionAtEnd inspect
            let backing = load builder node 1u pointerType
            let bytes = load builder node 2u context.Int64Type
            let flags = load builder node 3u context.Int64Type
            builder.BuildBr guards |> ignore
            builder.PositionAtEnd guards

            checkGuards builder node backing bytes

            builder.BuildBr payload |> ignore
            builder.PositionAtEnd payload

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, flags, u64 1UL, "oracle_retired"),
                poisoned,
                nextBlock
            )
            |> ignore

            builder.PositionAtEnd poisoned

            bytesLoop builder bytes (fun index ->
                let actual =
                    builder.BuildLoad2(
                        context.Int8Type,
                        offset builder backing index "oracle_poison_byte",
                        "oracle_poison_value"
                    )

                LLVM.SetVolatile(actual, 1)

                check
                    builder
                    (builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, actual, poison, "oracle_poison_intact"))
                    "oracle_poison_valid")

            builder.BuildBr nextBlock |> ignore
            builder.PositionAtEnd nextBlock
            let next = load builder node 0u pointerType
            builder.BuildBr loop |> ignore
            node.AddIncoming([| next |], [| nextBlock |], 1u)
            builder.PositionAtEnd complete
            builder.BuildRetVoid() |> ignore

            entry retire
            let present = context.AppendBasicBlock(retire, "present")
            let complete = context.AppendBasicBlock(retire, "complete")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    retire.GetParam(0u),
                    nullPointer,
                    "oracle_pointer_present"
                ),
                present,
                complete
            )
            |> ignore

            builder.PositionAtEnd present

            let node =
                builder.BuildCall2(findType, find, [| retire.GetParam(0u) |], "oracle_owner")

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, node, nullPointer, "oracle_known_pointer"))
                "oracle_known"

            let previous =
                builder.BuildAtomicRMW(
                    LLVMAtomicRMWBinOp.LLVMAtomicRMWBinOpXchg,
                    field builder node 3u,
                    u64 3UL,
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent,
                    false
                )

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, previous, u64 0UL, "oracle_first_retirement"))
                "oracle_live"

            fill builder (retire.GetParam(0u)) (load builder node 2u context.Int64Type)
            let retired = builder.BuildStore(u64 1UL, field builder node 3u)
            LLVM.SetOrdering(retired, LLVMAtomicOrdering.LLVMAtomicOrderingRelease)
            builder.BuildBr complete |> ignore
            builder.PositionAtEnd complete
            builder.BuildRetVoid() |> ignore

            entry child

            let parent =
                builder.BuildCall2(findType, find, [| child.GetParam(0u) |], "oracle_parent")

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, parent, nullPointer, "oracle_parent_known"))
                "oracle_parent_present"

            check
                builder
                (builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    load builder parent 3u context.Int64Type,
                    u64 0UL,
                    "oracle_parent_live"
                ))
                "oracle_parent_active"

            let backing =
                builder.BuildCall2(allocType, allocate, [| heap builder; child.GetParam(1u) |], "oracle_child")

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, backing, nullPointer, "oracle_child_reserved"))
                "oracle_child_ready"

            let node = builder.BuildCall2(findType, find, [| backing |], "oracle_child_record")
            builder.BuildStore(child.GetParam(0u), field builder node 4u) |> ignore
            push builder (field builder parent 6u) node 7u "oracle_adopt"
            builder.BuildRet backing |> ignore

            entry endRegion
            let present = context.AppendBasicBlock(endRegion, "present")
            let complete = context.AppendBasicBlock(endRegion, "complete")

            builder.BuildCondBr(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    endRegion.GetParam(0u),
                    nullPointer,
                    "oracle_region_entered"
                ),
                present,
                complete
            )
            |> ignore

            builder.PositionAtEnd present

            let owner =
                builder.BuildCall2(findType, find, [| endRegion.GetParam(0u) |], "oracle_region_record")

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, owner, nullPointer, "oracle_region_known"))
                "oracle_region_present"

            checkGuards builder owner (endRegion.GetParam(0u)) (load builder owner 2u context.Int64Type)
            let start = builder.InsertBlock
            let first = atomicLoad builder (field builder owner 6u)
            let loop = context.AppendBasicBlock(endRegion, "children")
            let inspect = context.AppendBasicBlock(endRegion, "inspect_child")
            let invalidate = context.AppendBasicBlock(endRegion, "end_child")
            let nextBlock = context.AppendBasicBlock(endRegion, "next_child")
            let finish = context.AppendBasicBlock(endRegion, "end_parent")
            builder.BuildBr loop |> ignore
            builder.PositionAtEnd loop
            let node = builder.BuildPhi(pointerType, "oracle_child_node")
            node.AddIncoming([| first |], [| start |], 1u)

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, node, nullPointer, "oracle_child_present"),
                inspect,
                finish
            )
            |> ignore

            builder.PositionAtEnd inspect
            let parent = load builder node 4u pointerType
            let flags = load builder node 3u context.Int64Type

            builder.BuildCondBr(
                builder.BuildAnd(
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntEQ,
                        parent,
                        endRegion.GetParam(0u),
                        "oracle_child_of_parent"
                    ),
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, flags, u64 0UL, "oracle_child_active"),
                    "oracle_end_child"
                ),
                invalidate,
                nextBlock
            )
            |> ignore

            builder.PositionAtEnd invalidate

            builder.BuildCall2(retireType, endRegion, [| load builder node 1u pointerType |], "")
            |> ignore

            builder.BuildBr nextBlock |> ignore
            builder.PositionAtEnd nextBlock
            let next = load builder node 7u pointerType
            builder.BuildBr loop |> ignore
            node.AddIncoming([| next |], [| nextBlock |], 1u)
            builder.PositionAtEnd finish

            builder.BuildCall2(retireType, retire, [| endRegion.GetParam(0u) |], "")
            |> ignore

            builder.BuildBr complete |> ignore
            builder.PositionAtEnd complete
            builder.BuildRetVoid() |> ignore

            entry resize

            let node =
                builder.BuildCall2(findType, find, [| resize.GetParam(1u) |], "oracle_resize_owner")

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, node, nullPointer, "oracle_resize_known"))
                "oracle_resize_present"

            check
                builder
                (builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    load builder node 3u context.Int64Type,
                    u64 0UL,
                    "oracle_resize_live"
                ))
                "oracle_resize_active"

            let oldBytes = load builder node 2u context.Int64Type
            let newBytes = resize.GetParam(2u)

            let selectedHeap =
                builder.BuildSelect(
                    builder.BuildICmp(
                        LLVMIntPredicate.LLVMIntNE,
                        resize.GetParam(0u),
                        nullPointer,
                        "oracle_heap_supplied"
                    ),
                    resize.GetParam(0u),
                    heap builder,
                    "oracle_resize_heap"
                )

            let replacement =
                builder.BuildCall2(allocType, allocate, [| selectedHeap; newBytes |], "oracle_replacement")

            let copied = context.AppendBasicBlock(resize, "copied")
            let failed = context.AppendBasicBlock(resize, "failed")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, replacement, nullPointer, "oracle_resize_succeeded"),
                copied,
                failed
            )
            |> ignore

            builder.PositionAtEnd copied

            let replacementNode =
                builder.BuildCall2(findType, find, [| replacement |], "oracle_replacement_record")

            let parent = load builder node 4u pointerType
            builder.BuildStore(parent, field builder replacementNode 4u) |> ignore
            let adopted = context.AppendBasicBlock(resize, "adopted")
            let adopt = context.AppendBasicBlock(resize, "adopt")

            builder.BuildCondBr(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, parent, nullPointer, "oracle_resize_child"),
                adopt,
                adopted
            )
            |> ignore

            builder.PositionAtEnd adopt

            let parentNode =
                builder.BuildCall2(findType, find, [| parent |], "oracle_resize_parent")

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, parentNode, nullPointer, "oracle_resize_parent_known"))
                "oracle_resize_parent_present"

            push builder (field builder parentNode 6u) replacementNode 7u "oracle_readopt"
            builder.BuildBr adopted |> ignore
            builder.PositionAtEnd adopted

            let bytes =
                builder.BuildSelect(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, oldBytes, newBytes, "oracle_copy_old"),
                    oldBytes,
                    newBytes,
                    "oracle_copy_bytes"
                )

            bytesLoop builder bytes (fun index ->
                builder.BuildStore(
                    builder.BuildLoad2(
                        context.Int8Type,
                        offset builder (resize.GetParam(1u)) index "oracle_copy_source",
                        "oracle_copy_byte"
                    ),
                    offset builder replacement index "oracle_copy_destination"
                )
                |> ignore)

            builder.BuildCall2(retireType, retire, [| resize.GetParam(1u) |], "") |> ignore
            builder.BuildRet replacement |> ignore
            builder.PositionAtEnd failed
            builder.BuildRet nullPointer |> ignore

            entry region

            let reservation =
                builder.BuildCall2(allocType, allocate, [| heap builder; region.GetParam(0u) |], "oracle_region")

            check
                builder
                (builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, reservation, nullPointer, "oracle_region_reserved"))
                "oracle_region_ready"

            builder.BuildRet reservation |> ignore

        let allocateHeap (builder: LLVMBuilderRef) heap bytes name =
            builder.BuildCall2(allocType, allocate, [| heap; bytes |], name)

        let resizeHeap (builder: LLVMBuilderRef) heap backing bytes name =
            builder.BuildCall2(resizeType, resize, [| heap; backing; bytes |], name)

        let freeHeap (builder: LLVMBuilderRef) _ backing =
            builder.BuildCall2(retireType, retire, [| backing |], "") |> ignore

        allocateHeap, resizeHeap, freeHeap

    let oracleEnabled (unit: CodegenUnit) =
        unit.Policy.Instrumentation = RuntimeInstrumentation.poisonQuarantine

    /// The byte the stack-lifetime oracle writes over a dead stack slot (the heap oracle's is 0xDD).
    let stackPoisonByte = 0xDBUL

    /// The stack-lifetime oracle (BORROW-CLOSEOUT-002 C10b; the heap-only limit of T5.6): in an
    /// oracle build, after the pass pipeline, every stack slot that survived optimization and whose
    /// address escapes its in-place uses (`escapes`) is overwritten with stackPoisonByte when its
    /// frame dies, so a view that outlives its stack
    /// slot reads poison and its program's exit diverges, as a dangling heap view does. A frame
    /// dies at each `ret` of its function (every function exit the backend emits, success and
    /// failure returns alike, is a `ret`; traps and process exits end the process) and, for a
    /// callee inlined by the pipeline, at each `llvm.lifetime.end` of its slots (a slot under a
    /// lifetime marker is poisoned only there, so its live range, and stack colouring, are kept). The markers stay,
    /// so the oracle frame keeps the Production frame's size and stack colouring (removing them
    /// overflows deep recursions that Production runs, CO-R104). The stores are volatile, so no
    /// later code-generation pass removes them as dead. Production builds never run this pass.
    /// Limits: a stack slot the code generator reuses after a lifetime end may overwrite its
    /// poison, and a dangling read is then detected only if the reused value diverges; a view of
    /// a block-scoped local read later in the same (not inlined) function is not poisoned (no
    /// scope-end marker exists before inlining); reads are detected only by value divergence.
    let poisonDeadFrames (llvmModule: LLVMModuleRef) =
        let context = llvmModule.Context
        let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)

        let memsetType =
            LLVMTypeRef.CreateFunction(
                context.VoidType,
                [| pointerType; context.Int8Type; context.Int64Type; context.Int1Type |],
                false
            )

        let memset =
            match llvmModule.GetNamedFunction "llvm.memset.p0.i64" with
            | existing when existing.Handle <> IntPtr.Zero -> existing
            | _ -> llvmModule.AddFunction("llvm.memset.p0.i64", memsetType)

        let targetData = LLVMTargetDataRef.FromStringRepresentation llvmModule.DataLayout
        use builder = context.CreateBuilder()
        let poison = LLVMValueRef.CreateConstInt(context.Int8Type, stackPoisonByte, false)
        let isVolatile = LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false)

        let fill (before: LLVMValueRef) (address: LLVMValueRef) (bytes: uint64) =
            if bytes > 0UL then
                builder.PositionBefore before

                builder.BuildCall2(
                    memsetType,
                    memset,
                    [| address
                       poison
                       LLVMValueRef.CreateConstInt(context.Int64Type, bytes, false)
                       isVolatile |],
                    ""
                )
                |> ignore

        // The bytes of a static slot (a constant element count), or None for a dynamic one.
        let slotBytes (slot: LLVMValueRef) =
            let count = slot.GetOperand 0u

            if count.IsAConstantInt.Handle = IntPtr.Zero then
                None
            else
                let allocated: LLVMTypeRef =
                    LLVMTypeRef.op_Implicit (LLVM.GetAllocatedType(LLVMValueRef.op_Implicit slot))

                Some(targetData.ABISizeOfType allocated * count.ConstIntZExt)

        let lifetimeEnd (instruction: LLVMValueRef) =
            if instruction.IsACallInst.Handle = IntPtr.Zero then
                false
            else
                let callee: LLVMValueRef =
                    LLVMValueRef.op_Implicit (LLVM.GetCalledValue(LLVMValueRef.op_Implicit instruction))

                let name =
                    if callee.IsAFunction.Handle = IntPtr.Zero then
                        ""
                    else
                        callee.Name

                name.StartsWith("llvm.lifetime.end", StringComparison.Ordinal)

        // A slot under a lifetime marker (an inlined callee's) dies at its lifetime end; poisoning
        // it again at `ret` would extend its live range and defeat stack colouring.
        let lifetimeMarked (instruction: LLVMValueRef) =
            if instruction.IsACallInst.Handle = IntPtr.Zero then
                None
            else
                let callee: LLVMValueRef =
                    LLVMValueRef.op_Implicit (LLVM.GetCalledValue(LLVMValueRef.op_Implicit instruction))

                if
                    callee.IsAFunction.Handle <> IntPtr.Zero
                    && callee.Name.StartsWith("llvm.lifetime.", StringComparison.Ordinal)
                then
                    Some (instruction.GetOperand 1u).Handle
                else
                    None

        let users (value: LLVMValueRef) =
            let result = ResizeArray<LLVMValueRef>()
            let mutable used = value.FirstUse

            while used.Handle <> IntPtr.Zero do
                result.Add(LLVMValueRef.op_Implicit (LLVM.GetUser(LLVMUseRef.op_Implicit used)))
                used <- LLVMUseRef.op_Implicit (LLVM.GetNextUse(LLVMUseRef.op_Implicit used))

            result

        // Whether a slot's address can outlive the instructions that use it in place: only a
        // pointer that leaves load, store-address, address-arithmetic and memory-intrinsic
        // operands (passed, stored, returned, merged) can be read after the frame dies, so a slot
        // used only in place needs no poison and keeps the instrumented frame close to Production.
        let rec escapes (pointer: LLVMValueRef) =
            users pointer
            |> Seq.exists (fun user ->
                if user.IsALoadInst.Handle <> IntPtr.Zero then
                    false
                elif user.IsAStoreInst.Handle <> IntPtr.Zero then
                    (user.GetOperand 0u).Handle = pointer.Handle
                elif user.IsAGetElementPtrInst.Handle <> IntPtr.Zero then
                    escapes user
                elif user.IsAMemIntrinsic.Handle <> IntPtr.Zero then
                    false
                else
                    (lifetimeMarked user).IsNone)

        try
            let mutable function' = llvmModule.FirstFunction

            while function'.Handle <> IntPtr.Zero do
                if function'.BasicBlocksCount > 0u then
                    let instructions = ResizeArray<LLVMValueRef>()
                    let mutable block = function'.FirstBasicBlock

                    while block.Handle <> IntPtr.Zero do
                        let mutable instruction = block.FirstInstruction

                        while instruction.Handle <> IntPtr.Zero do
                            instructions.Add instruction
                            instruction <- instruction.NextInstruction

                        block <- block.Next

                    // Entry-block slots dominate every return; a slot elsewhere is dynamic.
                    let entry = function'.EntryBasicBlock

                    let marked = instructions |> Seq.choose lifetimeMarked |> HashSet

                    let slots =
                        instructions
                        |> Seq.filter (fun instruction ->
                            instruction.IsAAllocaInst.Handle <> IntPtr.Zero
                            && instruction.InstructionParent.Handle = entry.Handle
                            && not (marked.Contains instruction.Handle)
                            && escapes instruction)
                        |> Seq.choose (fun slot -> slotBytes slot |> Option.map (fun bytes -> slot, bytes))
                        |> Seq.toList

                    for instruction in instructions do
                        if instruction.IsAReturnInst.Handle <> IntPtr.Zero then
                            for slot, bytes in slots do
                                fill instruction slot bytes
                        elif lifetimeEnd instruction then
                            let size = instruction.GetOperand 0u
                            let address = instruction.GetOperand 1u

                            let bytes =
                                match size.ConstIntSExt with
                                | known when known >= 0L -> Some(uint64 known)
                                | _ when address.IsAAllocaInst.Handle <> IntPtr.Zero -> slotBytes address
                                | _ -> None

                            if address.IsAAllocaInst.Handle = IntPtr.Zero || escapes address then
                                bytes |> Option.iter (fill instruction address)

                function' <- function'.NextFunction
        finally
            LLVM.DisposeTargetData targetData

    /// The startup's logical-leak trap: the leak verdict takes precedence over a canary verdict,
    /// so under the oracle it exits with the trap status without the handler's sweep.
    let leakTrap (context: LLVMContextRef) (builder: LLVMBuilderRef) (unit: CodegenUnit) trapType trapFunction =
        match unit.Abi.ProcessExitSymbol with
        | Some symbol when oracleEnabled unit ->
            let exitType =
                LLVMTypeRef.CreateFunction(context.VoidType, [| context.Int32Type |], false)

            builder.BuildCall2(
                exitType,
                builder.InsertBlock.Parent.GlobalParent.GetNamedFunction symbol,
                [| LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 (unit.Abi.PanicExitCode + 2)), false) |],
                ""
            )
            |> ignore
        | _ -> builder.BuildCall2(trapType, trapFunction, Array.empty, "") |> ignore

    let sweepOracle (context: LLVMContextRef) (builder: LLVMBuilderRef) =
        let ty = LLVMTypeRef.CreateFunction(context.VoidType, Array.empty, false)

        builder.BuildCall2(
            ty,
            builder.InsertBlock.Parent.GlobalParent.GetNamedFunction("buk_oracle_sweep_v1"),
            Array.empty,
            ""
        )
        |> ignore

    let enterOracleScratch (context: LLVMContextRef) (builder: LLVMBuilderRef) capacity =
        let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
        let ty = LLVMTypeRef.CreateFunction(pointerType, [| context.Int64Type |], false)

        builder.BuildCall2(
            ty,
            builder.InsertBlock.Parent.GlobalParent.GetNamedFunction("buk_oracle_region_enter_v1"),
            [| LLVMValueRef.CreateConstInt(context.Int64Type, capacity, false) |],
            "scratch_physical_reservation"
        )

    /// The one layout of a lexical scratch context: { reservation pointer, cursor, capacity }.
    let scratchContextType (context: LLVMContextRef) =
        context.GetStructType(
            [| LLVMTypeRef.CreatePointer(context.Int8Type, 0u)
               context.Int64Type
               context.Int64Type |],
            false
        )

    let endOracleScratch (context: LLVMContextRef) (state: FunctionState) local =
        match state.ScratchSlots.TryGetValue local with
        | false, _ -> ()
        | true, (slot, _, _) ->
            let builder = state.Builder
            let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)

            let address =
                builder.BuildStructGEP2(scratchContextType context, slot, 0u, "scratch_end_address")

            let backing = builder.BuildLoad2(pointerType, address, "scratch_ended_reservation")
            let ty = LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

            builder.BuildCall2(
                ty,
                builder.InsertBlock.Parent.GlobalParent.GetNamedFunction("buk_oracle_region_end_v1"),
                [| backing |],
                ""
            )
            |> ignore

            builder.BuildStore(LLVMValueRef.CreateConstNull(pointerType), address) |> ignore

    let endOracleFunctionScratch context (state: FunctionState) =
        for local in state.ScratchSlots.Keys do
            endOracleScratch context state local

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
        alignment
        prefix
        =
        let table = (authenticatedAllocatorProvider builder) provider contextWord prefix

        builder.BuildCall2(
            allocatorAllocateType,
            (allocatorOperation builder) table 1u prefix,
            [| contextWord; bytes; alignment |],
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
        oldBytes
        newBytes
        alignment
        prefix
        =
        let table = (authenticatedAllocatorProvider builder) provider contextWord prefix

        builder.BuildCall2(
            allocatorResizeType,
            (allocatorOperation builder) table 2u prefix,
            [| contextWord; backing; oldBytes; newBytes; alignment |],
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
        ownsSupport
        (naming: HelperNaming)
        (systemContextType: LLVMTypeRef)
        =
        let trapType = LLVMTypeRef.CreateFunction(context.VoidType, Array.empty, false)

        let trapFunction =
            match unit.Abi.ProcessExitSymbol with
            | Some processExitSymbol ->
                let exitType =
                    LLVMTypeRef.CreateFunction(context.VoidType, [| context.Int32Type |], false)

                let exitFunction =
                    let existing = llvmModule.GetNamedFunction processExitSymbol

                    if existing.Handle = IntPtr.Zero then
                        llvmModule.AddFunction(processExitSymbol, exitType)
                    else
                        existing

                let trap = llvmModule.AddFunction("buk.trap", trapType)

                if emitStartup then
                    let block = context.AppendBasicBlock(trap, "entry")

                    use builder = context.CreateBuilder()
                    builder.PositionAtEnd block

                    // An abnormal exit through the runtime's handler verifies the quarantine
                    // like a normal exit does (BP-R25); a violation exits through the oracle.
                    if unit.Policy.Instrumentation = RuntimeInstrumentation.poisonQuarantine then
                        builder.BuildCall2(trapType, oracleSweepFunction llvmModule trapType, Array.empty, "")
                        |> ignore

                    builder.BuildCall2(
                        exitType,
                        exitFunction,
                        [| LLVMValueRef.CreateConstInt(
                               context.Int32Type,
                               uint64 (uint32 (unit.Abi.PanicExitCode + 2)),
                               false
                           ) |],
                        ""
                    )
                    |> ignore

                    builder.BuildUnreachable() |> ignore

                trap
            | None -> llvmModule.AddFunction("llvm.trap", trapType)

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

        let rawAllocateHeap =
            allocateHeap context usesProcessHeap heapAllocateType heapAllocate

        let resizeHeap = resizeHeap context usesProcessHeap heapResizeType heapResize

        let rawFreeHeap =
            freeHeap context trapType trapFunction usesProcessHeap heapFreeType heapFree

        let allocateHeap, resizeHeap, freeHeap =
            if oracleEnabled unit then
                declareOracle
                    context
                    llvmModule
                    unit
                    emitStartup
                    pointerType
                    usesProcessHeap
                    getProcessHeapType
                    getProcessHeap
                    rawAllocateHeap
                    trapType
                    trapFunction
            else
                rawAllocateHeap, resizeHeap, rawFreeHeap

        let zero32 = LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false)
        let zero64 = LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false)

        let allocatorAllocateType =
            LLVMTypeRef.CreateFunction(
                pointerType,
                [| context.Int64Type; context.Int64Type; context.Int64Type |],
                false
            )

        let allocatorResizeType =
            LLVMTypeRef.CreateFunction(
                pointerType,
                [| context.Int64Type
                   pointerType
                   context.Int64Type
                   context.Int64Type
                   context.Int64Type |],
                false
            )

        let allocatorReclaimType =
            LLVMTypeRef.CreateFunction(context.Int1Type, [| context.Int64Type; pointerType |], false)

        let mutable systemAllocate =
            llvmModule.AddFunction(
                (NativeSymbols.helper naming.Package "support" "buk_system_allocator_allocate" naming.PolicyIdentity),
                allocatorAllocateType
            )

        let mutable systemResize =
            llvmModule.AddFunction(
                (NativeSymbols.helper naming.Package "support" "buk_system_allocator_resize" naming.PolicyIdentity),
                allocatorResizeType
            )

        let mutable systemReclaim =
            llvmModule.AddFunction(
                (NativeSymbols.helper naming.Package "support" "buk_system_allocator_reclaim" naming.PolicyIdentity),
                allocatorReclaimType
            )

        let scratchContextType = scratchContextType context

        let mutable scratchAllocate =
            llvmModule.AddFunction(
                (NativeSymbols.helper naming.Package "support" "buk_scratch_allocator_allocate" naming.PolicyIdentity),
                allocatorAllocateType
            )

        let mutable scratchResize =
            llvmModule.AddFunction(
                (NativeSymbols.helper naming.Package "support" "buk_scratch_allocator_resize" naming.PolicyIdentity),
                allocatorResizeType
            )

        let mutable scratchReclaim =
            llvmModule.AddFunction(
                (NativeSymbols.helper naming.Package "support" "buk_scratch_allocator_reclaim" naming.PolicyIdentity),
                allocatorReclaimType
            )

        systemAllocate.Linkage <- LLVMLinkage.LLVMExternalLinkage
        systemResize.Linkage <- LLVMLinkage.LLVMExternalLinkage
        systemReclaim.Linkage <- LLVMLinkage.LLVMExternalLinkage
        scratchAllocate.Linkage <- LLVMLinkage.LLVMExternalLinkage
        scratchResize.Linkage <- LLVMLinkage.LLVMExternalLinkage
        scratchReclaim.Linkage <- LLVMLinkage.LLVMExternalLinkage

        // Allocator keeps the provider table address and its opaque context in its two words.
        // The leading ABI word authenticates the table shape without selecting System: every
        // admitted provider implements this exact operation contract and owns its own context.
        let allocatorProviderType =
            context.GetStructType([| context.Int64Type; pointerType; pointerType; pointerType |], false)

        let mutable systemProvider =
            llvmModule.AddGlobal(
                allocatorProviderType,
                (NativeSymbols.helper naming.Package "support" "buk_system_allocator_provider" naming.PolicyIdentity)
            )

        systemProvider.Linkage <- LLVMLinkage.LLVMExternalLinkage
        systemProvider.IsGlobalConstant <- true

        if ownsSupport then
            systemProvider.Initializer <-
                LLVMValueRef.CreateConstNamedStruct(
                    allocatorProviderType,
                    [| LLVMValueRef.CreateConstInt(context.Int64Type, system.ProviderWord, false)
                       systemAllocate
                       systemResize
                       systemReclaim |]
                )

        let mutable scratchProvider =
            llvmModule.AddGlobal(
                allocatorProviderType,
                (NativeSymbols.helper naming.Package "support" "buk_scratch_allocator_provider" naming.PolicyIdentity)
            )

        scratchProvider.Linkage <- LLVMLinkage.LLVMExternalLinkage
        scratchProvider.IsGlobalConstant <- true

        if ownsSupport then
            scratchProvider.Initializer <-
                LLVMValueRef.CreateConstNamedStruct(
                    allocatorProviderType,
                    [| LLVMValueRef.CreateConstInt(context.Int64Type, system.ProviderWord, false)
                       scratchAllocate
                       scratchResize
                       scratchReclaim |]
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
        scratchContextType,
        scratchAllocate,
        scratchResize,
        scratchReclaim,
        scratchProvider,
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
                    (systemResize.GetParam(3u))
                    "system_resize_backing"
            )
            |> ignore

            builder.PositionAtEnd systemResizeMissing

            let systemResizeAllocated =
                (allocateHeap builder) systemResizeHeap (systemResize.GetParam(3u)) "system_resize_allocated"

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

    /// Emits the bounded monotonic scratch provider. Context metadata is separate
    /// from usable bytes; reclaim deliberately does not move the cursor backward.
    let emitScratchAllocator
        (context: LLVMContextRef)
        (pointerType: LLVMTypeRef)
        (scratchContextType: LLVMTypeRef)
        scratchAllocate
        scratchResize
        scratchReclaim
        oracle
        =
        use builder = context.CreateBuilder()
        let contextPointerType = LLVMTypeRef.CreatePointer(scratchContextType, 0u)
        let nullPointer = LLVMValueRef.CreateConstNull(pointerType)

        let allocatorAllocateType =
            LLVMTypeRef.CreateFunction(
                pointerType,
                [| context.Int64Type; context.Int64Type; context.Int64Type |],
                false
            )

        let entry = context.AppendBasicBlock(scratchAllocate, "entry")
        let accepted = context.AppendBasicBlock(scratchAllocate, "accepted")
        let rejected = context.AppendBasicBlock(scratchAllocate, "rejected")
        builder.PositionAtEnd entry

        let scratch =
            builder.BuildIntToPtr(scratchAllocate.GetParam(0u), contextPointerType, "scratch_context")

        let baseAddress =
            builder.BuildStructGEP2(scratchContextType, scratch, 0u, "scratch_base_address")

        let capacityAddress =
            builder.BuildStructGEP2(scratchContextType, scratch, 1u, "scratch_capacity_address")

        let cursorAddress =
            builder.BuildStructGEP2(scratchContextType, scratch, 2u, "scratch_cursor_address")

        let capacity =
            builder.BuildLoad2(context.Int64Type, capacityAddress, "scratch_capacity")

        let cursor = builder.BuildLoad2(context.Int64Type, cursorAddress, "scratch_cursor")
        let alignment = scratchAllocate.GetParam(2u)

        let mask =
            builder.BuildSub(
                alignment,
                LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false),
                "scratch_alignment_mask"
            )

        let aligned =
            builder.BuildAnd(
                builder.BuildAdd(cursor, mask, "scratch_alignment_sum"),
                builder.BuildNot(mask, "scratch_alignment_inverse"),
                "scratch_aligned_cursor"
            )

        let finish =
            builder.BuildAdd(aligned, scratchAllocate.GetParam(1u), "scratch_finish")

        let validAlignment =
            builder.BuildAnd(
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntNE,
                    alignment,
                    LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                    "scratch_alignment_present"
                ),
                builder.BuildICmp(
                    LLVMIntPredicate.LLVMIntEQ,
                    builder.BuildAnd(alignment, mask, "scratch_alignment_power_bits"),
                    LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false),
                    "scratch_alignment_power"
                ),
                "scratch_alignment_valid"
            )

        let fits =
            builder.BuildAnd(
                builder.BuildICmp(LLVMIntPredicate.LLVMIntUGE, aligned, cursor, "scratch_alignment_no_overflow"),
                builder.BuildAnd(
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntUGE, finish, aligned, "scratch_size_no_overflow"),
                    builder.BuildICmp(LLVMIntPredicate.LLVMIntULE, finish, capacity, "scratch_capacity_fits"),
                    "scratch_range_valid"
                ),
                "scratch_allocation_fits"
            )

        builder.BuildCondBr(builder.BuildAnd(validAlignment, fits, "scratch_request_valid"), accepted, rejected)
        |> ignore

        builder.PositionAtEnd accepted
        builder.BuildStore(finish, cursorAddress) |> ignore
        let basePointer = builder.BuildLoad2(pointerType, baseAddress, "scratch_base")

        let backing =
            if oracle then
                let ty =
                    LLVMTypeRef.CreateFunction(pointerType, [| pointerType; context.Int64Type |], false)

                builder.BuildCall2(
                    ty,
                    builder.InsertBlock.Parent.GlobalParent.GetNamedFunction("buk_oracle_region_child_v1"),
                    [| basePointer; scratchAllocate.GetParam(1u) |],
                    "scratch_child_backing"
                )
            else
                builder.BuildInBoundsGEP2(context.Int8Type, basePointer, [| aligned |], "scratch_backing")

        builder.BuildRet backing |> ignore

        builder.PositionAtEnd rejected
        builder.BuildRet(nullPointer) |> ignore

        let resizeEntry = context.AppendBasicBlock(scratchResize, "entry")
        let reuse = context.AppendBasicBlock(scratchResize, "reuse")
        let replace = context.AppendBasicBlock(scratchResize, "replace")
        builder.PositionAtEnd resizeEntry

        builder.BuildCondBr(
            builder.BuildICmp(
                LLVMIntPredicate.LLVMIntULE,
                scratchResize.GetParam(3u),
                scratchResize.GetParam(2u),
                "scratch_resize_reuses"
            ),
            reuse,
            replace
        )
        |> ignore

        builder.PositionAtEnd reuse

        if oracle then
            let ty =
                LLVMTypeRef.CreateFunction(pointerType, [| pointerType; pointerType; context.Int64Type |], false)

            let result =
                builder.BuildCall2(
                    ty,
                    builder.InsertBlock.Parent.GlobalParent.GetNamedFunction("buk_oracle_resize_v1"),
                    [| LLVMValueRef.CreateConstNull(pointerType)
                       scratchResize.GetParam(1u)
                       scratchResize.GetParam(3u) |],
                    "scratch_moved_backing"
                )

            builder.BuildRet result |> ignore
        else
            builder.BuildRet(scratchResize.GetParam(1u)) |> ignore

        builder.PositionAtEnd replace

        let replacement =
            builder.BuildCall2(
                allocatorAllocateType,
                scratchAllocate,
                [| scratchResize.GetParam(0u)
                   scratchResize.GetParam(3u)
                   scratchResize.GetParam(4u) |],
                "scratch_resize_backing"
            )

        let copied = context.AppendBasicBlock(scratchResize, "copy")
        let failed = context.AppendBasicBlock(scratchResize, "failed")

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, replacement, nullPointer, "scratch_resize_succeeded"),
            copied,
            failed
        )
        |> ignore

        builder.PositionAtEnd copied
        let copyBody = context.AppendBasicBlock(scratchResize, "copy_body")
        let copyDone = context.AppendBasicBlock(scratchResize, "copy_done")
        let index = builder.BuildPhi(context.Int64Type, "scratch_copy_index")
        index.AddIncoming([| LLVMValueRef.CreateConstInt(context.Int64Type, 0UL, false) |], [| replace |], 1u)

        builder.BuildCondBr(
            builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, index, scratchResize.GetParam(2u), "scratch_copy_more"),
            copyBody,
            copyDone
        )
        |> ignore

        builder.PositionAtEnd copyBody

        let source =
            builder.BuildInBoundsGEP2(context.Int8Type, scratchResize.GetParam(1u), [| index |], "scratch_copy_source")

        let destination =
            builder.BuildInBoundsGEP2(context.Int8Type, replacement, [| index |], "scratch_copy_destination")

        builder.BuildStore(builder.BuildLoad2(context.Int8Type, source, "scratch_copy_byte"), destination)
        |> ignore

        let next =
            builder.BuildAdd(index, LLVMValueRef.CreateConstInt(context.Int64Type, 1UL, false), "scratch_copy_next")

        builder.BuildBr(copied) |> ignore
        index.AddIncoming([| next |], [| copyBody |], 1u)
        builder.PositionAtEnd copyDone

        if oracle then
            let ty = LLVMTypeRef.CreateFunction(context.VoidType, [| pointerType |], false)

            builder.BuildCall2(
                ty,
                builder.InsertBlock.Parent.GlobalParent.GetNamedFunction("buk_oracle_retire_v1"),
                [| scratchResize.GetParam(1u) |],
                ""
            )
            |> ignore

        builder.BuildRet(replacement) |> ignore
        builder.PositionAtEnd failed
        builder.BuildRet(nullPointer) |> ignore

        builder.PositionAtEnd(context.AppendBasicBlock(scratchReclaim, "entry"))

        builder.BuildRet(LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false))
        |> ignore

    // The live window of a List or OwnedArray is backing[cursor .. cursor + count].
    // A consuming iterator is the same owner value: Next moves the element at the
    // cursor out, advances the cursor and decrements Count. Every element address,
    // view, growth bound and capacity therefore measures from the cursor, so no
    // primitive exposes or overwrites an element already moved out.
    let listCursor (builder: LLVMBuilderRef) (owner: StorageOwnerLayout) (ownerValue: LLVMValueRef) name =
        match owner.CursorIndex with
        | Some index -> builder.BuildExtractValue(ownerValue, index, $"{name}_cursor")
        | None -> invalidOp "verified list-shaped owner lacks a cursor word"

    let listLiveElements
        (builder: LLVMBuilderRef)
        (owner: StorageOwnerLayout)
        (ownerValue: LLVMValueRef)
        (payload: LLVMTypeRef)
        name
        =
        builder.BuildGEP2(
            payload,
            builder.BuildExtractValue(ownerValue, owner.BackingPointerIndex, $"{name}_backing"),
            [| listCursor builder owner ownerValue name |],
            $"{name}_live"
        )

    // The first backing slot past the live window: where AddReserved writes and
    // what Reserve must keep within capacity.
    let listLiveEnd (builder: LLVMBuilderRef) (owner: StorageOwnerLayout) (ownerValue: LLVMValueRef) name =
        builder.BuildAdd(
            listCursor builder owner ownerValue name,
            builder.BuildExtractValue(ownerValue, owner.CountIndex.Value, $"{name}_count"),
            $"{name}_end"
        )
