// What this file is:
// The native state records shared by LLVM emission owners.
// What it does:
// Separates module/type tables, per-function placement and locals, and generated-helper caches.
// Why and how:
// Builders and local maps travel with their owning function; module caches share symbols without making function placement ambient.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

module internal LlvmState =
    type ModuleState =
        { Context: LLVMContextRef
          Module: LLVMModuleRef
          Unit: CodegenUnit }

    type TypeState =
        { UserTypes: Dictionary<TypeId, LLVMTypeRef>
          AllocatorType: LLVMTypeRef
          SystemContextType: LLVMTypeRef
          UnitType: LLVMTypeRef
          StringViewType: LLVMTypeRef
          LayoutsByType: Map<TypeId, PlannedTypeLayout>
          MirTypes: Map<TypeId, MirTypeDefinition>
          FieldIndexes: Dictionary<FieldId, uint32>
          Cases: Dictionary<CaseId, PlannedCase>
          CaseTags: Dictionary<CaseId, int64>
          TagIndexes: Dictionary<TypeId, uint32>
          SharedControlTypes: Dictionary<TypeId, LLVMTypeRef> }

    /// Where one function's closure expressions place their environments, by occurrence
    /// (reference identity): a frame field for one that stays live across a suspension, or
    /// one entry slot for a single-instance site (MirClosureEnvironments). A closure
    /// expression without a slot gets fresh stack storage where it is evaluated. `Used`
    /// records the slots emission consumed, so a frame slot that no emitted closure used is
    /// an invariant failure instead of a silently resume-local environment.
    type ClosureEnvironmentSlots =
        { Slots: Dictionary<MirValue, LLVMValueRef>
          Used: HashSet<MirValue> }

    type FunctionState =
        { Builder: LLVMBuilderRef
          FunctionId: FunctionId option
          Locals: Dictionary<LocalId, LLVMValueRef>
          Blocks: Dictionary<BlockId, LLVMBasicBlockRef>
          InvokeSlots: Dictionary<BlockId, LLVMValueRef * LLVMValueRef>
          ScratchSlots: Dictionary<LocalId, LLVMValueRef * LLVMValueRef * uint64>
          ScratchPanicFlag: LLVMValueRef option
          ClosureEnvironments: ClosureEnvironmentSlots
          CheckedRefCountPanic: LLVMBasicBlockRef option }

    let noClosureEnvironmentSlots () =
        { Slots = Dictionary<MirValue, LLVMValueRef>(HashIdentity.Reference)
          Used = HashSet<MirValue>(HashIdentity.Reference) }

    /// The planned environment slot of one closure expression occurrence, if it has one.
    let closureEnvironmentSlot (state: FunctionState) (thunk: MirValue) =
        match state.ClosureEnvironments.Slots.TryGetValue thunk with
        | true, slot ->
            state.ClosureEnvironments.Used.Add thunk |> ignore
            Some slot
        | _ -> None

    /// A stack slot for a temporary that lives within one statement (an argument passed by
    /// address, a coerced FFI value, a reclaim cursor): placed in the entry block of the
    /// function being emitted, so executing the statement again, in a loop, reuses it
    /// instead of growing the stack (A23).
    let entryAlloca (builder: LLVMBuilderRef) (typeRef: LLVMTypeRef) (name: string) =
        let entry = builder.InsertBlock.Parent.EntryBasicBlock
        use entryBuilder = typeRef.Context.CreateBuilder()

        match entry.FirstInstruction with
        | first when first.Handle <> IntPtr.Zero -> entryBuilder.PositionBefore first
        | _ -> entryBuilder.PositionAtEnd entry

        entryBuilder.BuildAlloca(typeRef, name)

    type AddressOf = FunctionState -> MirValue -> LLVMValueRef
    type EmitValue = FunctionState -> MirValue -> LLVMValueRef
    // Stores one MIR value into a place of its type (a local slot or a field address); the
    // place's address is computed when the store needs it.
    type StoreValue = FunctionState -> MirValue -> (unit -> LLVMValueRef) -> unit
    // Emits one MirPass argument with the callee's planned physical passing.
    type PassArgument = FunctionState -> MirParameterPassing -> MirValue -> LLVMValueRef

    type HelperCaches =
        { mutable NativeThreadThunkIndex: int
          CallableAdapters: Dictionary<FunctionId * TypeId, LLVMValueRef>
          StructuredEventDischarges: Dictionary<TypeId, LLVMValueRef>
          StringLiterals: Dictionary<string, LLVMValueRef>
          // The reclaim routine of each storage-recursive cleanup component, by component Id
          // (RS4); one per module, created on first use.
          RecursiveReclaimRoutines: Dictionary<int, LLVMValueRef * LLVMTypeRef> }

    type CleanupState = { mutable EmissionWork: int }
