namespace Buk.Semantics

open Buk.Base

type BoundUnaryOperator =
    | BoundNegate
    | BoundNot
    | BoundUSizeFromU8
    | BoundUSizeFromU32
    | BoundU32TruncateUSize
    | BoundU16FromU8
    | BoundI32TruncateU32
    | BoundCSizeFromUSize
    | BoundUSizeTruncateI64
    | BoundNullPointer
    | BoundPointerNullable
    | BoundPointerIsNotNull
    | BoundViewRead
    | BoundPointerRead
    | BoundPointerTake
    | BoundOwnedArrayAsPointer
    | BoundPointerReinterpret
    | BoundViewFromRaw
    | BoundMutViewFromRaw
    | BoundAssumeNonNull
    | BoundOutTake
    | BoundAssumeInit
    | BoundUninitCreate
    | BoundStringByteCount
    | BoundStringAsBytes
    | BoundBoxGet
    | BoundBoxGetMut
    | BoundSharedGet
    | BoundSharedRetain
    | BoundSharedDowngrade
    | BoundSharedRelease
    | BoundWeakUpgrade
    | BoundWeakRelease
    | BoundSpanCount
    | BoundMutableSpanCount
    | BoundMutableSpanAsSpan
    | BoundSpanAsPointer
    | BoundMutableSpanAsPointer
    | BoundSpanUtf8View
    | BoundSpanIter
    | BoundMutableSpanIter
    | BoundMutableSpanMut
    | BoundSpanNext
    | BoundMutableSpanNext
    | BoundFixedArrayCount
    | BoundFixedArrayAsSpan
    | BoundFixedArrayAsMutableSpan
    | BoundListCount
    | BoundListCapacity
    | BoundListIsEmpty
    | BoundListAsSpan
    | BoundListAsMutableSpan
    | BoundListIntoIter
    | BoundListNext
    | BoundListDischargeRemaining
    | BoundOwnedArrayFromList
    | BoundSmallListCreate
    | BoundSmallListDischargeRemaining
    | BoundSmallListCount
    | BoundSmallListCapacity
    | BoundSmallListClear
    | BoundSmallListIntoIter
    | BoundSmallListAsSpan
    | BoundSmallListAsMutableSpan
    | BoundThreadSpawn of FunctionId
    | BoundThreadJoin of FunctionId

type BoundFailureConversion =
    | BoundFailureIdentity
    | BoundFailureFrom of FunctionId

type BoundCallFailure =
    | BoundPropagate of BoundFailureConversion
    | BoundCapture

type TakeFailureDisposition =
    | Returned
    | Transferred of TypeId
    | Discharged of FunctionId
    | EnvironmentDischarged of TypeId
    | Committed of FunctionId
    | Invoked of TypeId

type AtomicOperation =
    | AtomicCreate
    | AtomicIsAlwaysLockFree
    | AtomicLoad
    | AtomicStore
    | AtomicExchange
    | AtomicFetchAdd
    | AtomicCompareExchange
    | AtomicCompareExchangeWeak

type BoundBinaryOperator =
    | BoundAdd
    | BoundSubtract
    | BoundMultiply
    | BoundDivide
    | BoundRemainder
    | BoundEqual
    | BoundNotEqual
    | BoundLess
    | BoundLessEqual
    | BoundGreater
    | BoundGreaterEqual
    | BoundPointerWrite
    | BoundPointerOffset
    | BoundStringGetByteChecked
    | BoundSpanPrefix
    | BoundSpanFromRaw
    | BoundMutableSpanFromRaw
    | BoundSpanGetChecked
    | BoundMutableSpanGetChecked
    | BoundMutableSpanGetMutChecked
    | BoundFixedArrayGetChecked
    | BoundFixedArrayGetMutChecked
    | BoundFixedArrayIndex
    | BoundFixedArrayIntoIter
    | BoundListGetChecked
    | BoundListAddReserved
    | BoundSmallListRemove
    | BoundSmallListDrain
    | BoundScopeSpawn of FunctionId
    | BoundThreadScopeSpawn of FunctionId

type BoundPattern =
    | BoundWildcard
    | BoundBinding of LocalId
    | BoundInt32Pattern of int32
    | BoundInt32RangePattern of int32 * int32 * bool
    | BoundBooleanPattern of bool
    | BoundCasePattern of TypeId * CaseId * BoundPattern list
    | BoundProductPattern of TypeId * (FieldId * BoundPattern) list

type BoundMatchArm =
    { Pattern: BoundPattern
      Condition: BoundExpression option
      Value: BoundExpression
      Origin: TextRange }

and BoundExpressionKind =
    | BoundInt32Constant of int32
    | BoundInt64Constant of int64
    | BoundUnsignedConstant of uint64
    | BoundStringConstant of byte array
    | BoundBooleanConstant of bool
    | BoundUnitConstant
    | BoundLocal of LocalId
    | BoundFunctionAddress of FunctionId
    | BoundTransfer of bool * CleanupId option * BoundExpression
    | BoundPass of int * PassingMode * bool * CleanupId option * BoundExpression
    | BoundCall of FunctionId * TypeId option * BoundCallFailure option * BoundExpression list
    | BoundCallableCall of BoundExpression * TypeId option * BoundCallFailure option * BoundExpression list
    | BoundClosedThunk of FunctionId * (FieldId * BoundExpression) list * TypeId * TypeId option
    | BoundBoxCreate of TypeId * BoundCallFailure * BoundExpression list
    | BoundListReserve of BoundExpression * BoundExpression * BoundCallFailure
    | BoundListAdd of bool * BoundExpression * BoundExpression * TypeId * FieldId * FieldId * BoundCallFailure
    | BoundSmallListSet of
        BoundExpression *
        BoundExpression *
        BoundExpression *
        TypeId *
        FieldId *
        FieldId *
        BoundCallFailure
    | BoundInterfaceCall of
        TypeId *
        InterfaceId *
        FunctionId *
        TypeId option *
        BoundCallFailure option *
        BoundExpression list *
        TypeId list
    | BoundOpaquePack of TypeId * BoundExpression
    | BoundErasedPack of TypeId * InterfaceId * BoundExpression
    | BoundUnary of BoundUnaryOperator * BoundExpression
    | BoundBinary of BoundExpression * BoundBinaryOperator * BoundExpression
    | BoundAtomicOperation of AtomicOperation * BoundExpression list
    | BoundProduct of TypeId * (FieldId * BoundExpression) list
    | BoundFixedArray of BoundExpression list
    | BoundFixedArrayRepeat of BoundExpression * uint64
    | BoundField of BoundExpression * FieldId
    | BoundSumCase of TypeId * CaseId * BoundExpression list
    | BoundMatch of BoundExpression * LocalId * BoundMatchArm list * LocalId
    | BoundIs of BoundExpression * LocalId * BoundPattern * LocalId
    | BoundFail of LocalId * BoundExpression * TypeId * BoundCallFailure
    | BoundCatch of BoundExpression * LocalId * BoundExpression * LocalId
    | BoundAttempt of BoundExpression * CaseId * CaseId * LocalId * LocalId
    | BoundTryResult of BoundExpression * CaseId * FieldId * CaseId * FieldId * LocalId * TypeId * BoundCallFailure
    | BoundAwait of AwaitSite * BoundExpression
    | BoundPanic
    | BoundTrap

and BoundExpression =
    { Kind: BoundExpressionKind
      Type: TypeId
      Origin: TextRange }

type CleanupTarget =
    | StaticCleanupTarget of FunctionId
    | CallableEnvironmentCleanupTarget of TypeId

[<RequireQualifiedAccess>]
module CleanupTarget =
    let functionId =
        function
        | StaticCleanupTarget target -> Some target
        | CallableEnvironmentCleanupTarget _ -> None

    let typeId =
        function
        | StaticCleanupTarget _ -> None
        | CallableEnvironmentCleanupTarget typeId -> Some typeId

type BoundStatement =
    | BoundLocalDeclaration of LocalId * bool * BoundExpression * TextRange
    | BoundAssignment of LocalId * BoundExpression * TextRange
    | BoundFieldAssignment of BoundExpression * BoundExpression * TextRange
    | BoundExpressionStatement of BoundExpression * TextRange
    | BoundReturn of LocalId * BoundExpression * TextRange
    | BoundIf of BoundExpression * BoundStatement list * BoundStatement list * TextRange
    | BoundWhile of BoundExpression * BoundStatement list * TextRange
    | BoundLoop of BoundStatement list * TextRange
    | BoundBreak of TextRange
    | BoundContinue of TextRange
    | BoundDefer of CleanupId * FunctionId * (LocalId * PassingMode * TypeId * CleanupId option) list * TextRange
    | BoundUse of CleanupId * LocalId * CleanupTarget * BoundExpression * TextRange
    | BoundAwaitFor of BoundStatement list * TextRange
    | BoundBlock of BoundStatement list * TextRange

type BoundParameter =
    { LocalId: LocalId
      Name: string
      Role: ParameterRole
      Mode: PassingMode
      Type: TypeId
      Origin: TextRange }

type BoundBody =
    { ResultType: TypeId
      FailureType: TypeId option
      Parameters: BoundParameter list
      Statements: BoundStatement list }

type ConcurrencyPrimitive =
    | RuntimeHostRun
    | RuntimeScopeSpawn
    | MutexAcquire
    | MutexScopedAcquire
    | RwLockReadAcquire
    | RwLockWriteAcquire
    | RwLockScopedReadAcquire
    | RwLockScopedWriteAcquire
    | LockGuardRelease
    | NativeThreadSpawn
    | NativeThreadJoin
    | NativeThreadScope
    | NativeThreadScopeSpawn

type RuntimeLinkRole =
    | NativeThreadStartSupport
    | NativeThreadJoinSupport

type CompilerPrimitive =
    | SuspendExecution
    | DriveExecution

[<RequireQualifiedAccess>]
module CompilerPrimitive =
    let execution =
        function
        | SuspendExecution -> Suspending
        | DriveExecution -> Direct

type BoundFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      CExported: bool
      UnsafeCallerObligation: bool
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      OwnerTypeId: TypeId option
      ConformanceId: ConformanceId option
      IsCleanup: bool
      HasReceiver: bool
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      CompilerPrimitive: CompilerPrimitive option
      ActualExecution: ExecutionKind
      PublishedExecution: ExecutionKind
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      Parameters: BoundParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Body: BoundBody
      Origin: TextRange }

type FfiResultProvenance =
    { BackingParameter: int
      LengthParameter: int }

type ImportedFfiBoundary =
    { Convention: CCallingConvention
      NativeDependency: string
      RawFfiAuthenticated: bool
      Blocking: BlockingPolicy
      TreatyIdentity: string option
      ResultProvenance: FfiResultProvenance option }

type UnsafeOperation =
    { Category: UnsafeCategory
      Reason: string
      EnclosingDeclaration: string
      Authority: string option
      Origin: TextRange }

type ImportedFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      DeclarationKey: string
      LinkName: string
      Ffi: ImportedFfiBoundary option
      UnsafeCallerObligation: bool
      OwnerTypeId: TypeId option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      IsCleanup: bool
      HasReceiver: bool
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      MayPanic: bool
      MayTrap: bool
      ActualExecution: ExecutionKind
      Execution: ExecutionKind
      Relations: RelationDescriptor
      LockOrder: LockOrderSummary
      AccessSummary: AccessSummary }

type CallableContract =
    { UnsafeCallerObligation: bool
      Scoped: bool
      Escaping: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      NoPanic: bool
      NoTrap: bool
      Invocation: PassingMode
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Execution: ExecutionKind }

type SemanticTypeKind =
    | StructType
    | ViewStructType
    | EnumType
    | FlagsEnumType
    | UnionType
    | TupleType of TypeId list
    | OpaqueType of TypeId
    | ErasedInterfaceType of InterfaceId
    | BoxType of TypeId
    | ViewType of TypeId
    | MutViewType of TypeId
    | SpanType of TypeId
    | MutableSpanType of TypeId
    | ListType of TypeId
    | SmallListType of TypeId * TypeId * uint64
    | OwnedArrayType of TypeId
    | SharedType of TypeId
    | WeakType of TypeId
    | AtomicType of TypeId
    | RawPointerType of CPointerKind * TypeId
    | CFunctionPointerType of CCallingConvention * TypeId list * TypeId
    | CallableType of CallableContract

type SemanticField =
    { FieldId: FieldId
      Name: string
      Type: TypeId
      Origin: TextRange }

type SemanticTypeDefinition =
    { TypeId: TypeId
      Name: string
      Exported: bool
      Kind: SemanticTypeKind
      Representation: CRepresentation option
      MoveOnlyRoot: bool
      MustDropRoot: bool
      NoSendRoot: bool
      NoSuspendRoot: bool
      Fields: SemanticField list
      Cases: SemanticCase list
      Origin: TextRange }

and SemanticCase =
    { CaseId: CaseId
      Name: string
      Fields: SemanticField list
      Origin: TextRange }

type SemanticGenericKind =
    | ConcreteTypeKind
    | ConstructorKind of int
    | ConstKind of TypeId

type SemanticGenericParameter =
    { TypeId: TypeId
      Name: string
      Kind: SemanticGenericKind }

type SemanticTypeConstructor =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      HoleCount: int
      Arguments: TypeId option list }

type SemanticTypeAlias =
    { Name: string
      Exported: bool
      Imported: bool
      Parameters: SemanticGenericParameter list
      TargetTypeId: TypeId }

type SemanticTypeTemplate =
    { Definition: SemanticTypeDefinition
      Parameters: SemanticGenericParameter list }

type SemanticTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type SemanticFixedArray =
    { TypeId: TypeId
      ElementTypeId: TypeId
      Length: uint64 }

type SemanticConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

type ImportedGenericFunction =
    { Function: ImportedFunction
      GenericParameters: SemanticGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy }

type SemanticFunctionTemplate =
    { Function: BoundFunction
      Parameters: SemanticGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list }

type SemanticFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      Arguments: TypeId list
      GenerativeDomain: TypeId option
      LocalIds: (LocalId * LocalId) list
      Concrete: bool }

type SemanticInterfaceMethod =
    { FunctionId: FunctionId
      Name: string
      HasReceiver: bool
      GenericParameters: SemanticGenericParameter list
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      NoPanic: bool
      NoTrap: bool
      Execution: ExecutionKind
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      RelationApplications: AssociatedRelationApplication list
      HasDefault: bool }

type SemanticInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Exported: bool
      DefaultNoop: bool
      Parameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      AssociatedTypes: (string * TypeId * TypeId option) list
      AssociatedConstructors: (string * SemanticGenericParameter * TypeId option) list
      AssociatedConsts: (string * TypeId * BoundExpression option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: SemanticInterfaceMethod list }

type SemanticConformance =
    { ConformanceId: ConformanceId
      ParentConformanceId: ConformanceId option
      Parameters: SemanticGenericParameter list
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: (string * TypeId) list
      AssociatedConstructors: (string * TypeId) list
      AssociatedConsts: (string * BoundExpression) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      MethodBindings: (FunctionId * FunctionId) list }

type SemanticOpaqueInterface =
    { TypeId: TypeId
      FunctionId: FunctionId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      ImplementerTypeId: TypeId }

type SemanticErasedInterface =
    { TypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list }

type BoundModule =
    { ModuleId: ModuleId
      Context: SemanticContext
      Name: string
      FileId: SourceFileId
      CExports: (FunctionId * string) list
      NativeDependencies: string list
      UnsafeOperations: UnsafeOperation list
      Types: SemanticTypeDefinition list
      TypeTemplates: SemanticTypeTemplate list
      TypeApplications: SemanticTypeApplication list
      TypeConstructors: SemanticTypeConstructor list
      TypeAliases: SemanticTypeAlias list
      FixedArrays: SemanticFixedArray list
      Functions: BoundFunction list
      FunctionTemplates: SemanticFunctionTemplate list
      FunctionApplications: SemanticFunctionApplication list
      ImportedFunctions: ImportedFunction list
      ImportedFunctionTemplates: ImportedFunction list
      Interfaces: SemanticInterface list
      Conformances: SemanticConformance list
      OpaqueInterfaces: SemanticOpaqueInterface list
      ErasedInterfaces: SemanticErasedInterface list
      CanonicalFixCandidates: CanonicalFixCandidate list }

type ExecutableProgram =
    { Module: BoundModule
      Main: BoundFunction option }

type CompilerPrimitiveFunctionContract<'typeIdentity when 'typeIdentity: equality> =
    { GenericArity: int
      OwnerType: 'typeIdentity option
      IsCleanup: bool
      HasReceiver: bool
      UnsafeCallerObligation: bool
      CExported: bool
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: 'typeIdentity list
      ResultType: 'typeIdentity
      FailureType: 'typeIdentity option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      ActualExecution: ExecutionKind
      PublishedExecution: ExecutionKind
      HasBody: bool }

type DriveExecutionCallableContract<'typeIdentity when 'typeIdentity: equality> =
    { UnsafeCallerObligation: bool
      Scoped: bool
      Escaping: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      NoPanic: bool
      NoTrap: bool
      Invocation: PassingMode
      ParameterModes: PassingMode list
      ParameterTypes: 'typeIdentity list
      ResultType: 'typeIdentity
      FailureType: 'typeIdentity option
      Execution: ExecutionKind }

type DriveExecutionStructuralContract<'typeIdentity when 'typeIdentity: equality> =
    { Header: CompilerPrimitiveFunctionContract<'typeIdentity>
      AllocatorIdentity: 'typeIdentity
      AllocErrorIdentity: 'typeIdentity
      I32Identity: 'typeIdentity
      USizeIdentity: 'typeIdentity
      UnitIdentity: 'typeIdentity
      ConfigRepresentation: 'typeIdentity option
      ConfigFields: 'typeIdentity list option
      ConfigStorageFields: 'typeIdentity list option
      RuntimeRepresentation: 'typeIdentity option
      RuntimeFields: 'typeIdentity list option
      FailureCasePayloads: 'typeIdentity list list option
      CapacityCasePayloads: 'typeIdentity list list option
      BodyCallable: DriveExecutionCallableContract<'typeIdentity> option
      DischargeCallable: DriveExecutionCallableContract<'typeIdentity> option
      InvokedFailureParameterType: 'typeIdentity option
      BodyExecutionValid: bool }

[<RequireQualifiedAccess>]
module CompilerPrimitiveContract =
    let validSuspendExecution i32 (contract': CompilerPrimitiveFunctionContract<_>) =
        contract'.GenericArity = 0
        && contract'.OwnerType.IsNone
        && not contract'.IsCleanup
        && not contract'.HasReceiver
        && not contract'.UnsafeCallerObligation
        && not contract'.CExported
        && contract'.ParameterRoles = [ Ordinary ]
        && contract'.ParameterModes = [ Look ]
        && contract'.ParameterTypes = [ i32 ]
        && contract'.ResultType = i32
        && contract'.FailureType.IsNone
        && contract'.Pure
        && contract'.NoAlloc
        && contract'.NonBlocking
        && contract'.Effects.IsEmpty
        && contract'.Blocking = NonBlocking
        && contract'.ActualExecution = Suspending
        && contract'.PublishedExecution = Suspending
        && contract'.HasBody

    let validDriveExecution (contract': CompilerPrimitiveFunctionContract<_>) =
        contract'.GenericArity = 3
        && contract'.OwnerType.IsNone
        && not contract'.IsCleanup
        && not contract'.HasReceiver
        && not contract'.UnsafeCallerObligation
        && not contract'.CExported
        && contract'.ParameterRoles = [ Ordinary; Ordinary; Ordinary; Ordinary; StorageDestination ]
        && contract'.ParameterModes = [ Look; Look; Take; Look; Look ]
        && contract'.ParameterTypes.Length = 5
        && contract'.FailureType.IsSome
        && not contract'.Pure
        && not contract'.NoAlloc
        && not contract'.NonBlocking
        && contract'.Effects = (EffectDomain.all |> List.map fst |> Set.ofList)
        && contract'.Blocking = BlockingUnknown
        && contract'.ActualExecution = Direct
        && contract'.PublishedExecution = Selectable
        && contract'.HasBody

    let validDriveExecutionStructure (contract': DriveExecutionStructuralContract<_>) =
        match contract'.Header.ParameterTypes, contract'.Header.FailureType with
        | [ config; runtime; body; discharge; allocator ], Some failure ->
            validDriveExecution contract'.Header
            && allocator = contract'.AllocatorIdentity
            && contract'.ConfigRepresentation.IsSome
            && contract'.ConfigFields = Some []
            && contract'.ConfigStorageFields = Some(List.replicate 4 contract'.USizeIdentity)
            && contract'.RuntimeRepresentation = Some config
            && contract'.RuntimeFields = Some []
            && (match contract'.FailureCasePayloads with
                | Some [ [ start ]; [ failed ]; [ capacity ]; [ panicked ] ] ->
                    start = contract'.AllocErrorIdentity
                    && panicked = contract'.I32Identity
                    && contract'.CapacityCasePayloads = Some [ []; [] ]
                    && contract'.InvokedFailureParameterType = Some body
                    && contract'.BodyExecutionValid
                    && contract'.BodyCallable = Some
                        { UnsafeCallerObligation = false
                          Scoped = true
                          Escaping = false
                          NoAlloc = false
                          NonBlocking = false
                          Effects = EffectDomain.all |> List.map fst |> Set.ofList
                          Blocking = BlockingUnknown
                          NoPanic = false
                          NoTrap = false
                          Invocation = Take
                          ParameterModes = [ Look ]
                          ParameterTypes = [ runtime ]
                          ResultType = contract'.Header.ResultType
                          FailureType = Some failed
                          Execution =
                            contract'.BodyCallable
                            |> Option.map _.Execution
                            |> Option.defaultValue Selectable }
                    && contract'.DischargeCallable = Some
                        { UnsafeCallerObligation = false
                          Scoped = true
                          Escaping = false
                          NoAlloc = true
                          NonBlocking = false
                          Effects = EffectDomain.all |> List.map fst |> Set.ofList
                          Blocking = BlockingUnknown
                          NoPanic = true
                          NoTrap = true
                          Invocation = Look
                          ParameterModes = [ Take ]
                          ParameterTypes = [ body ]
                          ResultType = contract'.UnitIdentity
                          FailureType = None
                          Execution = Direct }
                | _ -> false)
        | _ -> false
