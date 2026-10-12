// What this file is:
// The native state records shared by LLVM emission owners.
// What it does:
// Separates module/type tables, per-function placement and locals, and generated-helper caches,
// and names generated helpers and literals: HelperNaming carries the package key, the codegen
// policy identity, the literal COMDAT selection and the stable keys of functions and types;
// siteHelperName and keyedHelperName spell helper names (NativeSymbols), literalConstant adds
// content-named linkonce_odr literals, and addUniqueFunction/addUniqueGlobal refuse a duplicate.
// Why and how:
// Builders and local maps travel with their owning function; module caches share symbols without making function placement ambient.
// No helper name derives from a dense ID or a module-wide counter (decision CS-NATIVE2): a keyed
// helper is named by its whole cache identity in stable keys, a per-site helper by its owner's
// symbol, role and per-owner ordinal; LLVM's silent renaming of a duplicate is an invariant failure.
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

    // Names of generated helpers and literals (NativeSymbols): the package key, the codegen
    // policy identity and literal COMDAT selection, stable keys of functions and types, and
    // each owner's per-role helper count in emission order.
    type HelperNaming =
        { Package: string
          PolicyIdentity: string
          LiteralComdat: LiteralComdatSelection
          FunctionIdentity: FunctionId -> string
          TypeKey: TypeId -> Buk.Semantics.StableKey
          Ordinals: Dictionary<string * string, int> }

    type HelperCaches =
        { Naming: HelperNaming
          CallableAdapters: Dictionary<FunctionId * TypeId, LLVMValueRef>
          StructuredEventDischarges: Dictionary<TypeId, LLVMValueRef>
          StringLiterals: Dictionary<string, LLVMValueRef>
          // The reclaim routine of each storage-recursive cleanup component, by component Id
          // (RS4); one per module, created on first use.
          RecursiveReclaimRoutines: Dictionary<int, LLVMValueRef * LLVMTypeRef> }

    // Request-local actual emission charges. Definition names are stable symbols, including
    // generated helpers; the plan counts an equal shared definition exactly once.
    type CleanupState =
        { mutable EmissionWork: int
          TypeKey: TypeId -> Buk.Semantics.StableKey
          Owners: ResizeArray<string>
          Operations: Dictionary<string, ResizeArray<CleanupWorkOperation>> }

    let cleanupReceipt (state: CleanupState) : CleanupWorkReceipt =
        state.Owners
        |> Seq.map (fun owner ->
            { Owner = owner
              Operations = List.ofSeq state.Operations[owner] })
        |> Seq.toList

    /// Adds a module function under a name no other symbol of the module holds: LLVM would
    /// silently rename a duplicate, so one is an invariant failure.
    let addUniqueFunction (llvmModule: LLVMModuleRef) (name: string) (functionType: LLVMTypeRef) =
        if
            llvmModule.GetNamedFunction(name).Handle <> IntPtr.Zero
            || llvmModule.GetNamedGlobal(name).Handle <> IntPtr.Zero
        then
            invalidOp $"native symbol '{name}' is already defined in this module"

        llvmModule.AddFunction(name, functionType)

    /// Adds a module global under a name no other symbol of the module holds.
    let addUniqueGlobal (llvmModule: LLVMModuleRef) (name: string) (globalType: LLVMTypeRef) =
        if
            llvmModule.GetNamedFunction(name).Handle <> IntPtr.Zero
            || llvmModule.GetNamedGlobal(name).Handle <> IntPtr.Zero
        then
            invalidOp $"native symbol '{name}' is already defined in this module"

        llvmModule.AddGlobal(globalType, name)

    /// The name of a helper generated for one site inside the function the builder is emitting:
    /// the owner's symbol, the role and the owner's count of that role so far.
    let siteHelperName (naming: HelperNaming) (builder: LLVMBuilderRef) (role: string) =
        let owner = builder.InsertBlock.Parent.Name

        let ordinal =
            match naming.Ordinals.TryGetValue((owner, role)) with
            | true, value -> value
            | _ -> 0

        naming.Ordinals[(owner, role)] <- ordinal + 1
        NativeSymbols.helper naming.Package owner role (naming.PolicyIdentity + ":" + string ordinal)

    /// The name of a module-cached helper from its cache identity in stable keys.
    let keyedHelperName (naming: HelperNaming) (role: string) (identity: string list) =
        NativeSymbols.helper
            naming.Package
            ""
            role
            (naming.PolicyIdentity :: identity
             |> List.map (fun part -> $"{part.Length}:{part}")
             |> String.concat "")

    /// Duplicable helpers have one content-named COMDAT, like literals. Definition-local
    /// receipt equality is checked before any partition is admitted for publication.
    let shareHelper (naming: HelperNaming) (llvmModule: LLVMModuleRef) (value: LLVMValueRef) =
        let mutable value = value
        value.Linkage <- LLVMLinkage.LLVMLinkOnceODRLinkage
        use name = new MarshaledString(value.Name)
        let comdat = LLVM.GetOrInsertComdat(llvmModule, name.Value)

        LLVM.SetComdatSelectionKind(
            comdat,
            match naming.LiteralComdat with
            | ExactMatchSelection -> LLVMComdatSelectionKind.LLVMExactMatchComdatSelectionKind
            | AnySelection -> LLVMComdatSelectionKind.LLVMAnyComdatSelectionKind
        )

        LLVM.SetComdat(value, comdat)

    /// A content-named constant (`__buk_lit_<64 hex>`): `linkonce_odr` in a COMDAT of its own
    /// name, selected per target; one name per module, created on first use.
    let literalConstant
        (llvmModule: LLVMModuleRef)
        (naming: HelperNaming)
        (kind: string)
        (arrayType: LLVMTypeRef)
        (alignment: uint32)
        (bytes: byte array)
        (initializer: unit -> LLVMValueRef)
        =
        let name =
            NativeSymbols.literal naming.PolicyIdentity kind (arrayType.PrintToString()) alignment bytes

        let existing = llvmModule.GetNamedGlobal name

        if existing.Handle <> IntPtr.Zero then
            existing
        else
            let mutable value = llvmModule.AddGlobal(arrayType, name)
            value.Linkage <- LLVMLinkage.LLVMLinkOnceODRLinkage
            value.IsGlobalConstant <- true
            value.Alignment <- alignment
            value.Initializer <- initializer ()
            use comdatName = new MarshaledString(name)
            let comdat = LLVM.GetOrInsertComdat(llvmModule, comdatName.Value)

            LLVM.SetComdatSelectionKind(
                comdat,
                match naming.LiteralComdat with
                | ExactMatchSelection -> LLVMComdatSelectionKind.LLVMExactMatchComdatSelectionKind
                | AnySelection -> LLVMComdatSelectionKind.LLVMAnyComdatSelectionKind
            )

            LLVM.SetComdat(value, comdat)
            value
