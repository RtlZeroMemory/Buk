// What this file is:
// Shared raw physical layout, ABI and link-input data consumed by Codegen and LLVM.
// What it does:
// Records target sizes, field identities, storage paths, call exits and native contracts.
// Why and how:
// These records carry plans, not admission authority. ValueLayout centralizes admitted
// builtin widths; native thread scan-only records remain private to their planner.
namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

// What this type is: the linker identity observed at the host boundary.
// What it does: binds a loader-profile CodegenUnit to the immutable observation used to plan it.
// Why and how: its private case prevents raw plan consumers from manufacturing a mismatched fact.
type ToolchainObservation = private ToolchainObservation of string

// What this module is: the observation accessor owned by Codegen.
// What it does: exposes the identity only to the admission owner.
// Why and how: construction remains private so verification compares policy to the bound fact.
[<RequireQualifiedAccess>]
module internal ToolchainObservation =
    let internal create identity = ToolchainObservation identity

    let value (ToolchainObservation identity) = identity

// What this module is: ValueLayout is the shared builtin size table.
// What it does: Returns fixed layouts or target-specific C scalar layouts.
// Why and how: None delegates nominal layout to its owner; target errors remain errors.
[<RequireQualifiedAccess>]
module ValueLayout =
    // Admitted targets use three pointer words: invoke, environment, cleanup.
    let callable = 24, 8

    let tryBuiltin target (builtins: BuiltinTypes) typeId =
        let fixedLayout =
            match IntegerConversion.admitted builtins typeId with
            | Some(bits, _) -> Some(bits / 8, bits / 8)
            | None when typeId = builtins.Rune || typeId = builtins.AllocError -> Some(4, 4)
            | None when typeId = builtins.Bool -> Some(1, 1)
            | None when typeId = builtins.Unit || typeId = builtins.CVoid -> Some(0, 1)
            | None when typeId = builtins.StringView || typeId = builtins.Allocator -> Some(16, 8)
            | None when
                typeId = builtins.CChar
                || typeId = builtins.CSChar
                || typeId = builtins.CUChar
                || typeId = builtins.CBool
                ->
                Some(1, 1)
            | None when typeId = builtins.CShort || typeId = builtins.CUShort -> Some(2, 2)
            | None when
                typeId = builtins.CInt
                || typeId = builtins.CUInt
                || typeId = builtins.CFloat
                || typeId = builtins.F32
                ->
                Some(4, 4)
            | None when
                typeId = builtins.CLongLong
                || typeId = builtins.CULongLong
                || typeId = builtins.CSize
                || typeId = builtins.CSSize
                || typeId = builtins.CDouble
                || typeId = builtins.F64
                ->
                Some(8, 8)
            | None -> None

        match fixedLayout with
        | Some layout -> Ok(Some layout)
        | None ->
            let scalar =
                if typeId = builtins.CLong then Some CScalar.CLong
                elif typeId = builtins.CULong then Some CScalar.CULong
                elif typeId = builtins.CWChar then Some CScalar.CWChar
                else None

            match scalar with
            | None -> Ok None
            | Some scalar ->
                Ffi.scalarLayout target scalar
                |> Result.map (fun layout -> Some(layout.CSize, layout.CAlignment))

type PlannedField =
    { FieldId: FieldId
      ElementIndex: uint32
      Offset: int }

type PlannedCase =
    { CaseId: CaseId
      Tag: int64
      Fields: PlannedField list }

type PlannedTypeRepresentation =
    | PlannedAggregate
    | PlannedByteAggregate
    | PlannedPackedAggregate
    | PlannedCUnion of alignmentCarrier: TypeId * trailingBytes: uint64
    | PlannedFixedArray of TypeId * uint64
    | PlannedAddress of TypeId
    | PlannedAddressCount of TypeId
    | PlannedBoxOwner
    | PlannedListOwner
    | PlannedErasedInterface
    | PlannedCallable
    | PlannedInteger of TypeId

type PlannedTypeLayout =
    { TypeId: TypeId
      Representation: PlannedTypeRepresentation
      Size: int
      Alignment: int
      Elements: TypeId list
      TagElementIndex: uint32 option
      TagOffset: int option
      Fields: PlannedField list
      Cases: PlannedCase list }

type CapturedCapabilityLayout =
    { TypeId: TypeId
      Size: int
      Alignment: int
      ProviderWordIndex: uint32
      ContextWordIndex: uint32 }

type StorageOwnerLayout =
    { TypeId: TypeId
      FieldPath: uint32 list
      BackingPointerIndex: uint32
      CountIndex: uint32 option
      CapacityIndex: uint32 option
      ProviderWordIndex: uint32
      ContextWordIndex: uint32
      DischargeWordIndex: uint32 option
      CursorIndex: uint32 option }

// These two admitted call shapes include argument order, heap acquisition and
// the Free result convention. They are selected with the target-owned symbols.
type SystemAllocatorCallShape =
    | ProcessHeapCalls
    | CAllocatorCalls

type SystemAllocatorPlan =
    { CallShape: SystemAllocatorCallShape
      ProviderWord: uint64
      Library: string
      GetProcessHeapSymbol: string
      AllocateSymbol: string
      ResizeSymbol: string
      FreeSymbol: string }

type SharedControlBlockPlan =
    { PayloadType: TypeId
      Size: int
      Alignment: int
      StrongCountIndex: uint32
      WeakCountIndex: uint32
      ProviderWordIndex: uint32
      ContextWordIndex: uint32
      PayloadIndex: uint32 }

type NativeThreadOutcomePlan =
    { OutcomeType: TypeId
      FailureType: TypeId
      CompletedCase: CaseId
      CompletedValueField: FieldId
      FailedCase: CaseId
      FailedErrorField: FieldId
      PanickedCase: CaseId
      PanickedReportField: FieldId
      PanickedReportType: TypeId }

type NativeThreadHandlePlan =
    { HandleType: TypeId
      HandleStorageField: FieldId
      StorageType: TypeId
      NativeField: FieldId
      StateField: FieldId
      Outcome: NativeThreadOutcomePlan }

type NativeThreadSpawnPlan =
    { SpawnType: TypeId
      WorkType: TypeId
      StartedCase: CaseId
      StartedHandleField: FieldId
      NotStartedCase: CaseId
      NotStartedFailureField: FieldId
      FailureType: TypeId
      FailureWorkField: FieldId
      FailureErrorField: FieldId
      StartErrorType: TypeId
      AllocationErrorCase: CaseId
      AllocationErrorField: FieldId
      PlatformErrorCase: CaseId
      PlatformErrorField: FieldId
      HandleType: TypeId }

type StructuredScopePlan =
    { ResultType: TypeId
      RepresentationType: TypeId
      RepresentationField: FieldId
      EventType: TypeId
      BodyEventCase: CaseId
      BodyEventField: FieldId
      ChildEventCase: CaseId
      ChildEventField: FieldId
      ChildRecordType: TypeId
      ChildIndexField: FieldId
      ChildOutcomeField: FieldId
      RejectedEventCase: CaseId
      RejectedEventField: FieldId
      RejectedRecordType: TypeId
      RejectedIndexField: FieldId
      RejectedErrorField: FieldId
      StartErrorType: TypeId
      AllocationErrorCase: CaseId
      AllocationErrorField: FieldId
      PlatformErrorCase: CaseId
      PlatformErrorField: FieldId
      ScopeType: TypeId
      ScopeCapacityField: FieldId
      ScopeAcceptedField: FieldId
      ScopeStateField: FieldId
      Outcome: NativeThreadOutcomePlan }

type StructuredChildPlan =
    { SpawnType: TypeId
      StartedCase: CaseId
      NotStartedCase: CaseId
      NotStartedField: FieldId
      NotStartedType: TypeId
      NotStartedWorkField: FieldId
      NotStartedErrorField: FieldId
      CapacityCase: CaseId
      CapacityField: FieldId
      CapacityType: TypeId
      CapacityWorkField: FieldId }



type NativeThreadRuntimePlan =
    { AbiDigest: string
      // Callback return storage is i32 on the Windows ABI and a pointer on SysV.
      CallbackReturnsI32: bool
      StartFunctionId: FunctionId
      JoinFunctionId: FunctionId
      NativeHandleType: TypeId
      StartResultType: TypeId
      StartedCase: CaseId
      StartedHandleField: FieldId
      FailedCase: CaseId
      FailedErrorField: FieldId
      Handles: Map<TypeId, NativeThreadHandlePlan>
      Spawns: Map<TypeId, NativeThreadSpawnPlan>
      StructuredScopes: Map<TypeId * TypeId, StructuredScopePlan>
      StructuredScopeOwners: Map<TypeId, StructuredScopePlan>
      StructuredChildren: Map<TypeId * TypeId * TypeId, StructuredChildPlan>
      StructuredWork: Map<TypeId, TypeId * CallableContract>
      StructuredBodies: Map<TypeId * TypeId, CallableContract> }

// One strongly connected component of the cleanup graph whose cycles all pass through a
// storage owner's payload (RS4). Its StorageReclaim is one emitted reclaim routine; its
// owners (the Box, List and OwnedArray members) are where emission cuts to that routine.
// A blocked component reaches a cleanup obligation: no routine is planned for it, and any
// emission that reaches one of its owners fails closed (LLVM003).
type RecursiveCleanupComponent =
    { Id: int
      Members: TypeId list
      Owners: TypeId list
      Blocked: bool }

type RecursiveCleanupPlan =
    { Components: RecursiveCleanupComponent list
      OwnerComponent: Map<TypeId, int>
      // RS2's backstop: the types that reach a cleanup obligation root (a MustDrop root, a
      // Shared or Weak claim, an erased interface owner other than the builtin Allocator).
      // A component with such a member is blocked, and the reclaim routine never visits one.
      ObligationTypes: Set<TypeId> }

// Exact cleanup target identities, transitive storage/discharge membership and the
// recursive storage components. Raw records gain authority only through the complete
// Codegen admission check.
type CleanupDependencyPlan =
    { Targets: Map<TypeId, FunctionId>
      StorageTypes: Set<TypeId>
      DischargeTypes: Set<TypeId>
      // The types that reach a MustDrop root (an exact `@cleanup` target, a `@must_drop`
      // type, a Shared or Weak claim). A collection disposes such an element only through
      // its captured Discharge policy, which the binder requires for a MustDrop payload;
      // the backend never emits storage reclaim for one (coordinator ruling K46 (B)).
      MustDropTypes: Set<TypeId>
      Recursive: RecursiveCleanupPlan }

type LayoutPlan =
    { TypeName: string
      Size: int
      Alignment: int
      Target: TargetIdentity
      CapturedCapabilities: CapturedCapabilityLayout list
      StorageOwners: StorageOwnerLayout list
      SharedControlBlocks: SharedControlBlockPlan list
      Cleanup: CleanupDependencyPlan
      SystemAllocator: SystemAllocatorPlan
      Types: PlannedTypeLayout list
      CScalarLayouts: (TypeId * CValueLayout) list }

type ProcessArgumentAcquisition =
    | WindowsCommandLine of getCommandLine: string * parseCommandLine: string * freeArguments: string
    | NativeEntryArguments

type ProcessArgumentsPlan =
    { CountSymbol: string
      ValuesSymbol: string
      LengthSymbol: string
      LengthBits: int
      FailureExitCode: int32
      Acquisition: ProcessArgumentAcquisition }

// Physical C call carriers are selected by Codegen from the admitted C classification.
// LLVM creates these exact integer lanes without inferring aggregate register classes.
type PlannedForeignRepresentation =
    | ForeignIgnored
    | ForeignIndirect
    | ForeignLogical
    | ForeignIntegerLanes of uint32 list

type PlannedForeignType =
    { TypeId: TypeId
      Classification: CAbiClassification
      Representation: PlannedForeignRepresentation }

type ProcessErrorSink =
    | WindowsErrorSink of getStandardHandle: string * writeFile: string
    | PosixErrorSink of write: string

type StartupFailurePlan =
    { FailureType: TypeId
      TypeName: string
      Cleanup: FunctionId option
      Reporter: FunctionId option
      Formatted: bool }

type AbiPlan =
    { Symbol: string
      ReturnType: string
      CallingConvention: string
      PanicExitCode: int32
      ProcessExitSymbol: string option
      ProcessErrorSink: ProcessErrorSink
      ProcessArguments: ProcessArgumentsPlan
      StartupFailure: StartupFailurePlan option
      NativeThread: NativeThreadRuntimePlan option
      FunctionExits: PlannedFunctionExit list
      // Physical passing of every local and imported function's parameters, in mode
      // order. MirParameterPassing owns the rule; C boundaries keep the C convention.
      ParameterPassing: Map<FunctionId, MirParameterPassing list>
      // Physical passing of every callable type's parameters (a dynamic boundary).
      CallablePassing: Map<TypeId, MirParameterPassing list>
      ForeignFunctions: PlannedForeignFunction list
      ForeignTypes: PlannedForeignType list
      Target: TargetIdentity }

and PlannedFunctionExit =
    { FunctionId: FunctionId
      SuccessType: TypeId
      FailureType: TypeId option
      MayPanic: bool
      TagBits: int
      SuccessTag: byte
      FailureTag: byte option
      PanicTag: byte option }

and PlannedForeignFunction =
    { FunctionId: FunctionId
      Symbol: string
      Convention: CCallingConvention
      NativeDependency: string option
      Parameters: CAbiClassification list
      // SysV memory arguments are copies on the caller stack, not pointer arguments.
      IndirectByValueParameters: int list
      Return: CAbiClassification }

type CodegenUnit =
    { ModuleName: string
      Mir: VerifiedCodegenReady
      Builtins: BuiltinTypes
      CExports: Map<FunctionId, string>
      Layout: LayoutPlan
      Abi: AbiPlan
      Runtime: RuntimePrimitivePlan
      Policy: CodegenPolicy
      ToolchainObservation: ToolchainObservation option }

and OptimizationProfile =
    | Baseline
    | Development
    | O2
    | O3
    | Size
    | SizeAggressive

and CodegenPolicy =
    { Profile: OptimizationProfile
      Target: TargetIdentity
      PassPipeline: string option
      TargetCpu: string
      TargetFeatures: string
      CodegenOptLevel: string
      RelocationModel: string
      SectionPolicy: string
      CodeModel: string
      DebugInfo: string
      Instrumentation: string
      ToolchainIdentity: string }

// What this module is:
// The closed native instrumentation identity and violation protocol.
// What it does:
// Names the policy/anchor and the exact process-error marker consumed by test verdicts.
// Why and how:
// BuildRequest selects a mode; Codegen admits it and native consumers prove that same mode.
[<RequireQualifiedAccess>]
module RuntimeInstrumentation =
    let poisonQuarantine = "poison-quarantine-v1"
    let violationMarker = "BUK_RUNTIME_ORACLE_VIOLATION_V1"

    let anchor (mode: string) =
        "__buk_runtime_instrumentation_" + mode.Replace('-', '_')

    let isAdmitted mode =
        mode = "none" || mode = poisonQuarantine

[<RequireQualifiedAccess>]
module CodegenPolicy =
    let identity policy =
        [ match policy.Profile with
          | Baseline -> "baseline"
          | Development -> "development"
          | O2 -> "o2"
          | O3 -> "o3"
          | Size -> "size"
          | SizeAggressive -> "size-aggressive"
          policy.Target.Triple
          policy.Target.DataLayout
          policy.Target.LinkerKind
          policy.PassPipeline |> Option.defaultValue "none"
          policy.TargetCpu
          policy.TargetFeatures
          policy.CodegenOptLevel
          policy.RelocationModel
          policy.SectionPolicy
          policy.CodeModel
          policy.DebugInfo
          policy.Instrumentation
          policy.ToolchainIdentity ]
        |> String.concat "|"
