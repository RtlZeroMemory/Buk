// What this file is:
// The runtime physical-plan and executable-program schema.
// What it does:
// Defines exact physical fields, typed runtime operations, carrier plans and
// async frame/entry/cancellation facts consumed by planning and LLVM translation.
// Why and how:
// The schema precedes CodegenModel and both program owners. Its one internal
// RuntimePlanFailure carrier lets the independent verifier preserve the planner's
// existing error payload without introducing an upward dependency or new catch;
// RuntimePlanInvariant carries a verified MIR fact the planner finds broken
// (CodegenFailure.CodegenInvariant).
namespace Buk.Codegen

open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics

exception internal RuntimePlanFailure of string
exception internal RuntimePlanInvariant of string

/// Why codegen planning refused a verified unit. A rejection is the planner's own policy or
/// limit (CGN*, ABI*). An invariant is a fact of verified MIR the planner reads and finds
/// broken: a compiler defect the host reports as an internal compiler error, like a verifier
/// rejection, never a property of the source (PERF-VERIFY-001 FINAL-FACTS F2).
type CodegenFailure =
    | CodegenRejected of string
    | CodegenInvariant of string

[<RequireQualifiedAccess>]
module CodegenFailure =
    let message =
        function
        | CodegenRejected message
        | CodegenInvariant message -> message

type RuntimePhysicalType =
    | RuntimeVoid
    | RuntimeBool
    | RuntimeByte
    | RuntimeI32
    | RuntimeI64
    | RuntimePointer
    | RuntimeValue of TypeId
    | RuntimeFunctionExit of FunctionId
    | RuntimeBytes of int
    | RuntimeArray of element: RuntimePhysicalType * count: int
    | RuntimeStruct of RuntimePhysicalType list
    | RuntimeOverlay of int * RuntimePhysicalType list

type RuntimeHeaderRole =
    | FrameOccupied
    | ResumeState
    | ResumeEntry
    | CancelEntry
    | ParentFrame
    | ParentSuccessState
    | ParentFailureState
    | ParentPanicState
    | SuccessDestination
    | FailureDestination
    | ChildFrame
    | PendingState
    | CancellationRequested
    | QueueMembership

type RuntimeSchedulerRole =
    | FramePool
    | FrameCapacity
    | FrameStride
    | ReadyQueue
    | QueueCapacity
    | QueueHead
    | QueueTail
    | QueueCount
    | RootTerminalTag
    | CapacityKind
    | CancelRequested
    | FreeHead

type RuntimeConfigRole =
    | WorkerCount
    | ConfigQueueCapacity
    | ConfigFrameCapacity
    | ConfigFrameBytes

type RuntimePhysicalField =
    { Index: uint32
      Offset: int
      Size: int
      Alignment: int
      Type: RuntimePhysicalType }

type RuntimeHeaderField =
    { Role: RuntimeHeaderRole
      Field: RuntimePhysicalField }

type RuntimeSchedulerField =
    { Role: RuntimeSchedulerRole
      Field: RuntimePhysicalField }

type AsyncFrameFieldRole =
    | RetainedLocal of LocalId
    | ClosureEnvironment of MirClosureSite
    | ResultArea

type AsyncFrameField =
    { Role: AsyncFrameFieldRole
      Field: RuntimePhysicalField }

type AsyncStateRole =
    | PrimitiveInitialState
    | LogicalState of BlockId

type AsyncStateEncoding =
    { Role: AsyncStateRole
      Encoding: int32 }

type AsyncResultSlot = { Block: BlockId; FieldIndex: uint32 }

type AsyncInitializerQueryMode = NullFrameReturnsRequiredSize
type AsyncCallingConvention = BukContinuationCallingConvention
type AsyncLinkage = DigestBoundCompanionLinkage

type AsyncEntryAbi =
    { InitializerParameters: RuntimePhysicalType list
      InitializerResult: RuntimePhysicalType
      InitializerQueryMode: AsyncInitializerQueryMode
      ResumeParameters: RuntimePhysicalType list
      ResumeResult: RuntimePhysicalType
      CancelParameters: RuntimePhysicalType list
      CancelResult: RuntimePhysicalType
      CallingConvention: AsyncCallingConvention
      Linkage: AsyncLinkage }

type AsyncCompletionPlan =
    { Success: byte
      Failure: byte
      Panic: byte }

type AsyncCancellationPlan =
    { States: int list
      CleanupCounts: (int * int) list
      Transitions: AsyncCancellationTransition list
      CancelsActiveChild: bool
      DrainsActiveChild: bool }

and AsyncCancellationTransition =
    { SuspensionPoint: int
      RequestedEncoding: int32
      DrainingEncoding: int32
      CleanupCount: int
      CancelsActiveChild: bool
      DrainsActiveChild: bool }

type RuntimeWorkerPolicy = SingleWorkerNonReentrant
type RuntimeFramePoolPolicy = IntrusiveFreeList
type RuntimeReadyQueuePolicy = BoundedFifo

type RuntimeSchedulerPolicy =
    { Workers: RuntimeWorkerPolicy
      FramePool: RuntimeFramePoolPolicy
      ReadyQueue: RuntimeReadyQueuePolicy
      PendingTerminal: byte
      CapacityTerminal: byte
      FrameSlotsExhausted: byte
      FrameTooLarge: byte
      TrapOnStall: bool }

[<Struct>]
type RuntimeProgramValueId = RuntimeProgramValueId of int

[<Struct>]
type RuntimeProgramBlockId = RuntimeProgramBlockId of int

type RuntimeProgramRole =
    | HostRunProgram of FunctionId
    | EnqueueProgram
    | AllocateFrameProgram
    | ReleaseFrameProgram

type RuntimeProgramInputRole =
    | SchedulerInput
    | FrameInput
    | ConfigInput
    | BodyInput
    | BodyDischargeInput
    | StorageInput
    | BodyInitializerInput
    | BodyEnvironmentInput
    | SuccessDestinationInput
    | FailureDestinationInput
    | BodyArgumentInput of int

type RuntimeProgramLocationKind =
    | ConfigFieldLocation of RuntimeProgramValueId * RuntimeConfigRole
    | SchedulerFieldLocation of RuntimeProgramValueId * RuntimeSchedulerRole
    | HeaderFieldLocation of RuntimeProgramValueId * RuntimeHeaderRole
    | FreeLinkLocation of RuntimeProgramValueId
    | QueueElementLocation of RuntimeProgramValueId * RuntimeProgramValueId
    | FrameSlotLocation of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | ScratchLocation of int

and RuntimeProgramLocation =
    { LocationKind: RuntimeProgramLocationKind
      PhysicalType: RuntimePhysicalType }

type RuntimeProgramOperation =
    | ProgramInput of RuntimeProgramValueId * RuntimeProgramInputRole * RuntimePhysicalType
    | ConstantBool of RuntimeProgramValueId * bool
    | ConstantI32 of RuntimeProgramValueId * int32
    | ConstantSemanticI32 of RuntimeProgramValueId * TypeId * int32
    | ConstantU64 of RuntimeProgramValueId * uint64
    | ConstantByte of RuntimeProgramValueId * byte
    | NullPointer of RuntimeProgramValueId
    | ZeroValue of RuntimeProgramValueId * RuntimePhysicalType
    | Load of RuntimeProgramValueId * RuntimeProgramLocation
    | LoadIndirect of RuntimeProgramValueId * RuntimeProgramValueId * RuntimePhysicalType
    | Store of RuntimeProgramLocation * RuntimeProgramValueId
    | CheckedAddU64 of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | CheckedMultiplyU64 of
        RuntimeProgramValueId *
        RuntimeProgramValueId *
        RuntimeProgramValueId *
        RuntimeProgramValueId
    | AddU64 of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | MultiplyU64 of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | SubtractU64 of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | DivideU64 of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | RemainderU64 of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | Equal of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | NotEqual of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | UnsignedLessThan of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | UnsignedLessOrEqual of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | BooleanAnd of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | BooleanOr of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | PointerToU64 of RuntimeProgramValueId * RuntimeProgramValueId
    | U64ToPointer of RuntimeProgramValueId * RuntimeProgramValueId
    | AlignPointer of RuntimeProgramValueId * RuntimeProgramValueId * int
    | PointerOffset of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | AddressOf of RuntimeProgramValueId * RuntimeProgramLocation
    | AllocateScheduler of RuntimeProgramValueId
    | AllocateStorage of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId
    | ReclaimStorage of RuntimeProgramValueId * RuntimeProgramValueId
    | CallRuntimeProgram of RuntimeProgramValueId option * RuntimeProgramRole * RuntimeProgramValueId list
    | ContinuationQuery of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId list
    | ContinuationInitialize of RuntimeProgramValueId * RuntimeProgramValueId * RuntimeProgramValueId list
    | ContinuationResume of RuntimeProgramValueId * RuntimeProgramValueId
    | InvokeBodyDischarge of RuntimeProgramValueId * RuntimeProgramValueId
    | ConstructCase of RuntimeProgramValueId * TypeId * CaseId * RuntimeProgramValueId list
    | ConstructFunctionExit of RuntimeProgramValueId * FunctionId * RuntimeProgramExitRole * RuntimeProgramValueId

and RuntimeProgramExitRole =
    | RuntimeProgramSuccess
    | RuntimeProgramFailure

type RuntimeProgramReturn =
    | ReturnVoid
    | ReturnValue of RuntimeProgramValueId

type RuntimeProgramTerminator =
    | Jump of RuntimeProgramBlockId
    | Branch of RuntimeProgramValueId * RuntimeProgramBlockId * RuntimeProgramBlockId
    | Switch of RuntimeProgramValueId * (uint64 * RuntimeProgramBlockId) list * RuntimeProgramBlockId
    | Return of RuntimeProgramReturn
    | Trap

type RuntimeProgramBlock =
    { Id: RuntimeProgramBlockId
      Operations: RuntimeProgramOperation list
      Terminator: RuntimeProgramTerminator }

type RuntimeProgram =
    { Role: RuntimeProgramRole
      Inputs: (RuntimeProgramInputRole * RuntimePhysicalType) list
      Result: RuntimePhysicalType
      Entry: RuntimeProgramBlockId
      ProgramBlocks: RuntimeProgramBlock list }

type RuntimeAllocationPlan =
    { FrameBaseAlignment: int
      AlignmentSlack: int }

type RuntimeRunErrorRole =
    | StartError
    | BodyError
    | CapacityError
    | PanicError

type RuntimeCapacityErrorRole =
    | FrameSlotsExhaustedError
    | FrameTooLargeError

type RuntimeConfigFieldPlan =
    { Role: RuntimeConfigRole
      FieldId: FieldId }

type RuntimeRunErrorCasePlan =
    { Role: RuntimeRunErrorRole
      CaseId: CaseId
      PayloadField: FieldId
      PayloadType: TypeId }

type RuntimeCapacityErrorCasePlan =
    { Role: RuntimeCapacityErrorRole
      CaseId: CaseId }

type OptionCarrierPlan =
    { TypeId: TypeId
      PayloadType: TypeId
      NoneCase: CaseId
      SomeCase: CaseId
      SomeField: FieldId }

type RuntimeHostFunctionPlan =
    { FunctionId: FunctionId
      ConfigParameter: LocalId
      BodyParameter: LocalId
      BodyDischargeParameter: LocalId
      StorageParameter: LocalId
      BodyDischargeLocal: LocalId
      BodyDischargeType: TypeId
      BodyDischargeTarget: FunctionId
      BodyCallableType: TypeId
      BodyParameterModes: PassingMode list
      BodyParameterPassing: MirParameterPassing list
      BodyParameterTypes: TypeId list
      BodyInvokeBlock: BlockId
      BodySuccessBlock: BlockId
      BodyFailureBlock: BlockId option
      BodyPanicBlock: BlockId option
      ConfigType: TypeId
      ConfigRepresentationType: TypeId
      ConfigRepresentationField: FieldId
      ConfigFields: RuntimeConfigFieldPlan list
      RunErrorType: TypeId
      RunErrorCases: RuntimeRunErrorCasePlan list
      CapacityErrorType: TypeId
      CapacityErrorCases: RuntimeCapacityErrorCasePlan list
      Program: RuntimeProgram }

type AsyncSuspensionEdge =
    { InvokeBlock: BlockId
      SuspensionPoint: int }

type AsyncFunctionPlan =
    { FunctionId: FunctionId
      FrameSize: int
      FrameAlignment: int
      Fields: AsyncFrameField list
      ResultSlots: AsyncResultSlot list
      States: AsyncStateEncoding list
      SuspensionPoints: int list
      SuspensionEdges: AsyncSuspensionEdge list
      CancellationCleanupCounts: (int * int) list
      Completion: AsyncCompletionPlan
      Cancellation: AsyncCancellationPlan
      EntryAbi: AsyncEntryAbi
      AsyncAbiDigest: string }

// Exact physical structured storage. Zero-length typed arrays retain alignment;
// ordered capture environments retain the producer's root-expression discovery order.
type StructuredSlotPlan =
    { ScopeType: TypeId
      OutcomeType: TypeId
      WorkType: TypeId option
      Environment: RuntimePhysicalType
      CaptureEnvironments: RuntimePhysicalType list
      CaptureBytes: int
      Slot: RuntimePhysicalType
      SlotFields: RuntimePhysicalField list
      SlotSize: int
      SlotAlignment: int
      Header: RuntimePhysicalType
      HeaderFields: RuntimePhysicalField list
      HeaderSize: int
      HeaderAlignment: int
      EventType: TypeId
      EventSize: int
      EventAlignment: int
      StateIndex: uint32
      NativeIndex: uint32
      EnvironmentIndex: uint32
      CaptureIndex: uint32
      HeaderEventsIndex: uint32
      HeaderSlotsIndex: uint32
      OutcomeIndex: uint32
      WorkIndex: uint32 }

// Exact carrier identities for synchronous Runtime Scope.Spawn. This route does
// not require the native Thread runtime and must remain independently planned.
type RuntimeScopeSpawnPlan =
    { CapacityField: FieldId
      AcceptedField: FieldId
      StartedCase: CaseId
      StartedField: FieldId
      CapacityCase: CaseId
      CapacityWorkField: FieldId
      ChildType: TypeId
      ChildOutcomeField: FieldId
      OutcomeType: TypeId
      CompletedCase: CaseId
      CompletedField: FieldId
      FailedCase: CaseId
      FailedField: FieldId
      PanickedCase: CaseId
      PanickedField: FieldId
      PanicReportType: TypeId }

type RuntimePrimitivePlan =
    { SchemaVersion: string
      CompilerCohort: string
      TargetIdentity: TargetIdentity
      TargetLayoutIdentity: string
      AsyncAbiDigest: string
      AsyncAbiSymbol: string
      FrameAlignment: int
      Allocation: RuntimeAllocationPlan
      Completion: AsyncCompletionPlan
      Policy: RuntimeSchedulerPolicy
      EnqueueProgram: RuntimeProgram
      AllocateFrameProgram: RuntimeProgram
      ReleaseFrameProgram: RuntimeProgram
      Header: RuntimeHeaderField list
      FreeLink: RuntimePhysicalField
      Scheduler: RuntimeSchedulerField list
      ReadyQueueEntry: RuntimePhysicalField
      OptionCarriers: Map<TypeId, OptionCarrierPlan>
      RuntimeHosts: Map<FunctionId, RuntimeHostFunctionPlan>
      AsyncFunctions: Map<FunctionId, AsyncFunctionPlan>
      StructuredSlots: Map<TypeId, StructuredSlotPlan>
      RuntimeScopes: Map<TypeId * TypeId * FunctionId, RuntimeScopeSpawnPlan> }
