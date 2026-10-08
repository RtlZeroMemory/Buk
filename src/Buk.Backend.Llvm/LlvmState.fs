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

    type FunctionState =
        { Builder: LLVMBuilderRef
          FunctionId: FunctionId option
          Locals: Dictionary<LocalId, LLVMValueRef>
          Blocks: Dictionary<BlockId, LLVMBasicBlockRef>
          InvokeSlots: Dictionary<BlockId, LLVMValueRef * LLVMValueRef>
          ScratchSlots: Dictionary<LocalId, LLVMValueRef * LLVMValueRef * uint64>
          ScratchPanicFlag: LLVMValueRef option
          ClosureEnvironment: LLVMValueRef option
          CheckedRefCountPanic: LLVMBasicBlockRef option }

    type AddressOf = FunctionState -> MirValue -> LLVMValueRef
    type EmitValue = FunctionState -> MirValue -> LLVMValueRef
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
