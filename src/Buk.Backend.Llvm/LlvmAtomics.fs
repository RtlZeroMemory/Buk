// What this file is:
// The native lowering of MIR atomic operations.
// What it does:
// Emits loads, stores, read-modify-write and compare-exchange using the operation's memory-order contract.
// Why and how:
// Logical Bool values use byte-sized atomic storage and convert at the boundary. Address and value lowering remain explicit so the selected operation controls operand evaluation.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmAtomics =
    let emit
        (context: LLVMContextRef)
        (unit: CodegenUnit)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (unitType: LLVMTypeRef)
        (layoutsByType: Map<TypeId, PlannedTypeLayout>)
        (fieldIndexes: Dictionary<FieldId, uint32>)
        (caseTags: Dictionary<CaseId, int32>)
        (tagIndexes: Dictionary<TypeId, uint32>)
        (llvmType: TypeId -> LLVMTypeRef)
        (addressOf: AddressOf)
        (emitValue: EmitValue)
        (functionState: FunctionState)
        (value: MirValue)
        =
        let builder = functionState.Builder
        let locals = functionState.Locals

        match value.Kind with
        | MirAtomicOperation(operation, plan, operands) ->
            let ordering =
                function
                | Buk.Semantics.AtomicRelaxed -> LLVMAtomicOrdering.LLVMAtomicOrderingMonotonic
                | Buk.Semantics.AtomicAcquire -> LLVMAtomicOrdering.LLVMAtomicOrderingAcquire
                | Buk.Semantics.AtomicRelease -> LLVMAtomicOrdering.LLVMAtomicOrderingRelease
                | Buk.Semantics.AtomicAcquireRelease -> LLVMAtomicOrdering.LLVMAtomicOrderingAcquireRelease
                | Buk.Semantics.AtomicSequentiallyConsistent ->
                    LLVMAtomicOrdering.LLVMAtomicOrderingSequentiallyConsistent

            let atomicAddress (receiver: MirValue) =
                match layoutsByType[receiver.Type].Representation with
                | PlannedAddress payload ->
                    builder.BuildStructGEP2(
                        llvmType payload,
                        emitValue functionState receiver,
                        0u,
                        "atomic_value_address"
                    )
                | _ ->
                    builder.BuildStructGEP2(
                        llvmType receiver.Type,
                        addressOf functionState receiver,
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
                let emitted = emitValue functionState value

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
                        LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[case.CaseId]), false),
                        tagIndexes[value.Type],
                        "atomic_result_tag"
                    ),
                    payload,
                    fieldIndexes[case.Fields.Head.FieldId],
                    "atomic_result_payload"
                )

            match operation, operands with
            | Buk.Semantics.AtomicIsAlwaysLockFree, [] -> LLVMValueRef.CreateConstInt(context.Int1Type, 1UL, false)
            | Buk.Semantics.AtomicCreate, [ initial ] ->
                let payload = atomicPayload value.Type

                builder.BuildInsertValue((llvmType value.Type).Undef, toAtomic payload initial, 0u, "atomic_create")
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
                    emitValue functionState increment,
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
        | _ -> invalidOp "verified MIR value reached the wrong LLVM emission family"
