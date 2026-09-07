namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

[<RequireQualifiedAccess>]
module ValueLayout =
    // Admitted targets use three pointer words: invoke, environment, cleanup.
    let callable = 24, 8

    let tryBuiltin target (builtins: BuiltinTypes) typeId =
        let fixedLayout =
            if typeId = builtins.I32 || typeId = builtins.U32 || typeId = builtins.AllocError then
                Some(4, 4)
            elif typeId = builtins.I64 || typeId = builtins.USize then
                Some(8, 8)
            elif typeId = builtins.U16 then
                Some(2, 2)
            elif typeId = builtins.U8 || typeId = builtins.Bool then
                Some(1, 1)
            elif typeId = builtins.Unit then
                Some(0, 1)
            elif typeId = builtins.StringView || typeId = builtins.Allocator then
                Some(16, 8)
            elif
                typeId = builtins.CChar
                || typeId = builtins.CSChar
                || typeId = builtins.CUChar
                || typeId = builtins.CBool
            then
                Some(1, 1)
            elif typeId = builtins.CShort || typeId = builtins.CUShort then
                Some(2, 2)
            elif typeId = builtins.CInt || typeId = builtins.CUInt || typeId = builtins.CFloat then
                Some(4, 4)
            elif
                typeId = builtins.CLongLong
                || typeId = builtins.CULongLong
                || typeId = builtins.CSize
                || typeId = builtins.CSSize
                || typeId = builtins.CDouble
            then
                Some(8, 8)
            elif typeId = builtins.CVoid then
                Some(0, 1)
            else
                None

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
      Tag: int32
      Fields: PlannedField list }

type PlannedTypeRepresentation =
    | PlannedAggregate
    | PlannedPackedAggregate
    | PlannedCUnion of alignmentCarrier: TypeId * trailingBytes: uint64
    | PlannedFixedArray of TypeId * uint64
    | PlannedAddress of TypeId
    | PlannedAddressCount of TypeId
    | PlannedBoxOwner
    | PlannedListOwner
    | PlannedErasedInterface
    | PlannedCallable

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

type SystemAllocatorPlan =
    { ProviderWord: uint64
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

type NativeThreadRuntimePlan =
    { AbiDigest: string
      StartFunctionId: FunctionId
      JoinFunctionId: FunctionId
      NativeHandleType: TypeId
      StartResultType: TypeId
      StartedCase: CaseId
      StartedHandleField: FieldId
      FailedCase: CaseId
      FailedErrorField: FieldId
      Handles: Map<TypeId, NativeThreadHandlePlan>
      Spawns: Map<TypeId, NativeThreadSpawnPlan> }

type private RuntimeLinkFunction =
    { Role: RuntimeLinkRole
      FunctionId: FunctionId
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      UnsafeCallerObligation: bool
      CompilerPrimitive: CompilerPrimitive option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      Ffi: bool
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Execution: ExecutionKind }

type private NativeThreadUse =
    | NativeSpawnUse of spawnType: TypeId * workType: TypeId * resultType: TypeId * failureType: TypeId option
    | NativeJoinUse of handleType: TypeId * outcomeType: TypeId * cleanupJoin: bool
    | NativeStructuredUse
    | InvalidNativeThreadUse

type LayoutPlan =
    { TypeName: string
      Size: int
      Alignment: int
      Target: TargetIdentity
      CapturedCapabilities: CapturedCapabilityLayout list
      StorageOwners: StorageOwnerLayout list
      SharedControlBlocks: SharedControlBlockPlan list
      SystemAllocator: SystemAllocatorPlan
      Types: PlannedTypeLayout list }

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

type AbiPlan =
    { Symbol: string
      ReturnType: string
      CallingConvention: string
      PanicExitCode: int32
      ProcessExitSymbol: string option
      ProcessArguments: ProcessArgumentsPlan
      NativeThread: NativeThreadRuntimePlan option
      FunctionExits: PlannedFunctionExit list
      ForeignFunctions: PlannedForeignFunction list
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
      Return: CAbiClassification }

type CodegenUnit =
    { ModuleName: string
      Mir: VerifiedCodegenReady
      Builtins: BuiltinTypes
      CExports: Map<FunctionId, string>
      Layout: LayoutPlan
      Abi: AbiPlan
      Runtime: RuntimePrimitivePlan }

type NativeInputKind =
    | SystemLibrary
    | StaticArchive
    | ImportLibrary
    | DynamicLibrary
    | ObjectFile
    | AppleFramework

type NativeLinkInput =
    { Dependency: string
      Id: string
      Kind: NativeInputKind
      Path: string option
      SdkName: string option
      Identity: ContentHash }

type NativeLinkItem =
    | NativeInput of string
    | NativeGroup of string list
    | NativeWholeArchive of string
