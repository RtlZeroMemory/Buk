// What this file is:
// HIR data and the Hir lowering, verification and inspection implementation.
// What it does:
// Lowers executable semantics and checks raw HIR before producing VerifiedHir;
// exposes body facts, fingerprints and dumps used by later compiler phases.
// Why and how:
// Verification builds indexed type/function facts and checks their relationships
// before admitting bodies. Primitive authority remains a separate input; raw
// metadata does not certify itself. Query state lives within each verification.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type HirUnaryOperator =
    | HirNegate
    | HirNot
    | HirUSizeFromU8
    | HirUSizeFromU32
    | HirU32TruncateUSize
    | HirU16FromU8
    | HirI32TruncateU32
    | HirCSizeFromUSize
    | HirUSizeTruncateI64
    | HirNullPointer
    | HirPointerNullable
    | HirPointerIsNotNull
    | HirViewRead
    | HirPointerRead
    | HirPointerTake
    | HirOwnedArrayAsPointer
    | HirPointerReinterpret
    | HirViewFromRaw of UnsafeReconstructionEvidence
    | HirMutViewFromRaw of UnsafeReconstructionEvidence
    | HirAssumeNonNull
    | HirOutTake
    | HirAssumeInit
    | HirUninitCreate
    | HirStringByteCount
    | HirStringAsBytes
    | HirBoxGet
    | HirBoxGetMut
    | HirSharedGet
    | HirSharedRetain
    | HirSharedDowngrade
    | HirSharedRelease
    | HirWeakUpgrade
    | HirWeakRelease
    | HirSpanCount
    | HirMutableSpanCount
    | HirMutableSpanAsSpan
    | HirSpanAsPointer
    | HirMutableSpanAsPointer
    | HirSpanUtf8View
    | HirSpanIter
    | HirMutableSpanIter
    | HirMutableSpanMut
    | HirSpanNext
    | HirMutableSpanNext
    | HirFixedArrayCount
    | HirFixedArrayAsSpan
    | HirFixedArrayAsMutableSpan
    | HirListCount
    | HirListCapacity
    | HirListIsEmpty
    | HirListAsSpan
    | HirListAsMutableSpan
    | HirListIntoIter
    | HirListNext
    | HirListDischargeRemaining
    | HirOwnedArrayFromList
    | HirSmallListCreate
    | HirSmallListDischargeRemaining
    | HirSmallListCount
    | HirSmallListCapacity
    | HirSmallListClear
    | HirSmallListIntoIter
    | HirSmallListAsSpan
    | HirSmallListAsMutableSpan
    | HirRetainedCallbackFinish of FunctionId
    | HirProcessArgumentCount of FunctionId
    | HirProcessArgument of FunctionId

type HirFailureConversion =
    | HirFailureIdentity
    | HirFailureFrom of FunctionId

type HirCallFailure =
    | HirPropagate of HirFailureConversion
    | HirCapture

type HirBinaryOperator =
    | HirAnd
    | HirOr
    | HirAdd
    | HirSubtract
    | HirMultiply
    | HirDivide
    | HirRemainder
    | HirEqual
    | HirNotEqual
    | HirLess
    | HirLessEqual
    | HirGreater
    | HirGreaterEqual
    | HirPointerWrite
    | HirPointerOffset
    | HirStringGetByteChecked
    | HirSpanPrefix
    | HirMutableSpanSplitAt
    | HirSpanFromRaw of UnsafeReconstructionEvidence
    | HirMutableSpanFromRaw of UnsafeReconstructionEvidence
    | HirSpanGetChecked
    | HirMutableSpanGetChecked
    | HirMutableSpanGetMutChecked
    | HirFixedArrayGetChecked
    | HirFixedArrayGetMutChecked
    | HirFixedArrayIndex
    | HirFixedArrayIntoIter
    | HirListGetChecked
    | HirListAddReserved
    | HirSmallListRemove
    | HirSmallListDrain
    | HirRetainedCallbackStart of FunctionId
    | HirScopeSpawn of FunctionId
    | HirStructuredChildStart of FunctionId

type HirPattern =
    | HirWildcard
    | HirBinding of LocalId
    | HirInt32Pattern of int32
    | HirInt32RangePattern of int32 * int32 * bool
    | HirBooleanPattern of bool
    | HirCasePattern of TypeId * CaseId * HirPattern list
    | HirProductPattern of TypeId * (FieldId * HirPattern) list

type HirMatchArm =
    { Pattern: HirPattern
      Condition: HirExpression option
      Value: HirExpression
      Origin: TextRange }

and HirExpressionKind =
    | HirInt32Constant of int32
    | HirInt64Constant of int64
    | HirUnsignedConstant of uint64
    | HirStringConstant of byte array
    | HirBooleanConstant of bool
    | HirUnitConstant
    | HirLocal of LocalId
    | HirFunctionAddress of FunctionId
    | HirTransfer of bool * CleanupId option * HirExpression
    | HirPass of int * PassingMode * bool * CleanupId option * HirExpression
    | HirCall of FunctionId * TypeId option * HirCallFailure option * HirExpression list
    | HirCallableCall of HirExpression * TypeId option * HirCallFailure option * HirExpression list
    | HirClosedThunk of FunctionId * (FieldId * HirExpression) list * TypeId * TypeId option
    | HirBoxCreate of TypeId * HirCallFailure * HirExpression list
    | HirListReserve of HirExpression * HirExpression * HirCallFailure
    | HirListAdd of bool * HirExpression * HirExpression * TypeId * FieldId * FieldId * HirCallFailure
    | HirSmallListSet of HirExpression * HirExpression * HirExpression * TypeId * FieldId * FieldId * HirCallFailure
    | HirInterfaceCall of
        TypeId *
        InterfaceId *
        FunctionId *
        TypeId option *
        HirCallFailure option *
        HirExpression list *
        TypeId list
    | HirOpaquePack of TypeId * HirExpression
    | HirErasedPack of TypeId * InterfaceId * HirExpression
    | HirUnary of HirUnaryOperator * HirExpression
    | HirBinary of HirExpression * HirBinaryOperator * HirExpression
    | HirAtomicOperation of AtomicOperation * AtomicSemanticPlan * HirExpression list
    | HirStructuredCallbackScope of FunctionId * HirExpression list
    | HirProduct of TypeId * (FieldId * HirExpression) list
    | HirFixedArray of HirExpression list
    | HirFixedArrayRepeat of HirExpression * uint64
    | HirField of HirExpression * FieldId
    | HirSumCase of TypeId * CaseId * HirExpression list
    | HirMatch of HirExpression * LocalId * HirMatchArm list * LocalId
    | HirIs of HirExpression * LocalId * HirPattern * LocalId
    | HirFail of LocalId * HirExpression * TypeId * HirCallFailure
    | HirCatch of HirExpression * LocalId * HirExpression * LocalId
    | HirAttempt of HirExpression * CaseId * CaseId * LocalId * LocalId
    | HirTryResult of HirExpression * CaseId * FieldId * CaseId * FieldId * LocalId * TypeId * HirCallFailure
    | HirAwait of AwaitSite * HirExpression
    | HirPanic
    | HirTrap

and HirExpression =
    { Kind: HirExpressionKind
      Type: TypeId
      Origin: TextRange }

type HirUnsafeCallTarget =
    | HirUnsafeFunction of FunctionId
    | HirUnsafeCallable of TypeId

type HirUnsafeCallSite =
    { Target: HirUnsafeCallTarget
      Origin: TextRange
      Reason: string }

// What this module is:
// HirExpression is the structural child view of raw HIR expressions.
// What it does:
// Returns immediate expression operands in their existing source/operation order.
// Why and how:
// Shared collectors use one explicit case split without assigning new identities
// or interpreting calls, ownership or effects.
[<RequireQualifiedAccess>]
module internal HirExpression =
    let children (expression: HirExpression) =
        match expression.Kind with
        | HirTransfer(_, _, value)
        | HirPass(_, _, _, _, value)
        | HirOpaquePack(_, value)
        | HirErasedPack(_, _, value)
        | HirUnary(_, value)
        | HirFixedArrayRepeat(value, _)
        | HirField(value, _)
        | HirIs(value, _, _, _)
        | HirFail(_, value, _, _)
        | HirAwait(_, value) -> [ value ]
        | HirCall(_, _, _, values)
        | HirStructuredCallbackScope(_, values)
        | HirBoxCreate(_, _, values)
        | HirInterfaceCall(_, _, _, _, _, values, _)
        | HirAtomicOperation(_, _, values)
        | HirFixedArray values
        | HirSumCase(_, _, values) -> values
        | HirCallableCall(callable, _, _, values) -> callable :: values
        | HirClosedThunk(_, captures, _, _)
        | HirProduct(_, captures) -> captures |> List.map snd
        | HirListReserve(left, right, _)
        | HirBinary(left, _, right) -> [ left; right ]
        | HirListAdd(_, first, second, _, _, _, _) -> [ first; second ]
        | HirSmallListSet(first, second, third, _, _, _, _) -> [ first; second; third ]
        | HirMatch(subject, _, arms, _) ->
            subject
            :: (arms |> List.collect (fun arm -> Option.toList arm.Condition @ [ arm.Value ]))
        | HirCatch(value, _, handler, _) -> [ value; handler ]
        | HirAttempt(value, _, _, _, _) -> [ value ]
        | HirTryResult(value, _, _, _, _, _, _, _) -> [ value ]
        | _ -> []

type HirStatement =
    | HirLocalDeclaration of LocalId * bool * HirExpression * TextRange
    | HirAssignment of LocalId * HirExpression * TextRange
    | HirFieldAssignment of HirExpression * HirExpression * TextRange
    | HirExpressionStatement of HirExpression * TextRange
    | HirReturn of LocalId * HirExpression * TextRange
    | HirIf of HirExpression * HirStatement list * HirStatement list * TextRange
    | HirWhile of HirExpression * HirStatement list * TextRange
    | HirLoop of HirStatement list * TextRange
    | HirBreak of TextRange
    | HirContinue of TextRange
    | HirDefer of CleanupId * FunctionId * (LocalId * PassingMode * TypeId * CleanupId option) list * TextRange
    | HirUse of CleanupId * LocalId * CleanupTarget * HirExpression * TextRange
    | HirAwaitFor of HirStatement list * TextRange
    | HirBlock of HirStatement list * TextRange

type HirParameter =
    { LocalId: LocalId
      Role: ParameterRole
      Mode: PassingMode
      Type: TypeId
      Origin: TextRange }

type HirBody =
    { BodyId: BodyId
      FunctionId: FunctionId
      ModuleName: string
      Name: string
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      UnsafeCallerObligation: bool
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      CompilerPrimitive: CompilerPrimitive option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      ActualExecution: ExecutionKind
      PublishedExecution: ExecutionKind
      EntersRuntimeHost: bool
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      Parameters: HirParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      UnsafeCalls: HirUnsafeCallSite list
      Statements: HirStatement list
      Origin: TextRange }

type HirFieldDefinition =
    { FieldId: FieldId
      Name: string
      Type: TypeId }

type HirTypeKind =
    | HirStruct
    | HirViewStruct
    | HirEnum
    | HirFlagsEnum
    | HirUnion
    | HirTuple of TypeId list
    | HirOpaque of TypeId
    | HirErasedInterface of InterfaceId
    | HirBox of TypeId
    | HirView of TypeId
    | HirMutView of TypeId
    | HirSpan of TypeId
    | HirMutableSpan of TypeId
    | HirList of TypeId
    | HirSmallList of TypeId * TypeId * uint64
    | HirSmallListIterator of TypeId
    | HirOwnedArray of TypeId
    | HirShared of TypeId
    | HirWeak of TypeId
    | HirAtomic of TypeId
    | HirRawPointer of CPointerKind * TypeId
    | HirCFunctionPointer of CCallingConvention * TypeId list * TypeId
    | HirCallable of CallableContract

type HirCaseDefinition =
    { CaseId: CaseId
      Name: string
      Fields: HirFieldDefinition list }

type HirTypeDefinition =
    { TypeId: TypeId
      Name: string
      Kind: HirTypeKind
      Representation: CRepresentation option
      MoveOnlyRoot: bool
      MustDropRoot: bool
      NoSendRoot: bool
      NoSuspendRoot: bool
      Fields: HirFieldDefinition list
      Cases: HirCaseDefinition list }

type HirGenericParameter =
    { TypeId: TypeId
      Kind: SemanticGenericKind }

type HirTypeTemplate =
    { Definition: HirTypeDefinition
      Parameters: HirGenericParameter list }

type HirTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type HirFixedArray =
    { TypeId: TypeId
      ElementTypeId: TypeId
      Length: uint64 }

type HirFunctionTemplate =
    { Body: HirBody
      Parameters: HirGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list }

type HirFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      Arguments: TypeId list
      GenerativeDomain: TypeId option
      LocalIds: (LocalId * LocalId) list
      Concrete: bool }

type HirConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

type HirInterfaceMethod =
    { FunctionId: FunctionId
      HasReceiver: bool
      Parameters: HirGenericParameter list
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
      EntersRuntimeHost: bool
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      RelationApplications: AssociatedRelationApplication list
      HasDefault: bool }

type HirInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      FailureConversion: bool
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list
      AssociatedTypes: (TypeId * TypeId option) list
      AssociatedConstructors: (HirGenericParameter * TypeId option) list
      AssociatedConsts: (TypeId * HirExpression option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: HirInterfaceMethod list }

type HirConformance =
    { ConformanceId: ConformanceId
      ParentConformanceId: ConformanceId option
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: TypeId list
      AssociatedConstructors: TypeId list
      AssociatedConsts: HirExpression list
      AssociatedRelations: (string * AssociatedRelationValue) list
      MethodBindings: (FunctionId * FunctionId) list }

type HirOpaqueInterface =
    { TypeId: TypeId
      FunctionId: FunctionId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      ImplementerTypeId: TypeId }

type HirErasedInterface =
    { TypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list }

type HirImportedFunction =
    { FunctionId: FunctionId
      Name: string
      LinkName: string
      Ffi: ImportedFfiBoundary option
      UnsafeCallerObligation: bool
      OwnerTypeId: TypeId option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      IsCleanup: bool
      HasReceiver: bool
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
      EntersRuntimeHost: bool
      AsyncAbiDigest: string option
      Relations: RelationDescriptor
      AccessSummary: AccessSummary }

type HirPrimitiveAuthority =
    private | HirPrimitiveAuthority of
        primitives: Map<FunctionId, CompilerPrimitive> *
        concurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive> *
        runtimeLinks: Map<FunctionId, RuntimeLinkRole> *
        cExports: Map<FunctionId, string> *
        bodyPresence: Map<FunctionId, bool> *
        runtimeHosts: Map<FunctionId, RuntimeHostSemanticRoles> *
        options: Map<TypeId, OptionSemanticRoles> *
        authenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId> *
        authenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId> *
        importedFunctions: Map<FunctionId, HirImportedFunction> *
        importedFunctionTemplates: Map<FunctionId, HirImportedFunction> *
        interfaceMethods: Map<FunctionId, AccessSummary * (int * TakeFailureDisposition list) list>

// What this module is:
// HirPrimitiveAuthority exposes the authenticated authority facts carried into HIR.
// What it does:
// Constructs the internal authority value and returns its exact stored role maps.
// Why and how:
// Keeping these facts separate from raw program metadata lets verification compare
// claimed roles with supplied authority rather than trusting declarations alone.
[<RequireQualifiedAccess>]
module HirPrimitiveAuthority =
    let internal create
        primitives
        concurrencyPrimitives
        runtimeLinks
        cExports
        bodyPresence
        runtimeHosts
        options
        authenticatedTypes
        authenticatedProtocols
        importedFunctions
        importedFunctionTemplates
        interfaceMethods
        =
        HirPrimitiveAuthority(
            primitives,
            concurrencyPrimitives,
            runtimeLinks,
            cExports,
            bodyPresence,
            runtimeHosts,
            options,
            authenticatedTypes,
            authenticatedProtocols,
            importedFunctions,
            importedFunctionTemplates,
            interfaceMethods
        )

    let primitives (HirPrimitiveAuthority(primitives, _, _, _, _, _, _, _, _, _, _, _)) = primitives
    let concurrencyPrimitives (HirPrimitiveAuthority(_, primitives, _, _, _, _, _, _, _, _, _, _)) = primitives
    let runtimeLinks (HirPrimitiveAuthority(_, _, links, _, _, _, _, _, _, _, _, _)) = links
    let cExports (HirPrimitiveAuthority(_, _, _, cExports, _, _, _, _, _, _, _, _)) = cExports
    let bodyPresence (HirPrimitiveAuthority(_, _, _, _, bodyPresence, _, _, _, _, _, _, _)) = bodyPresence
    let runtimeHosts (HirPrimitiveAuthority(_, _, _, _, _, runtimeHosts, _, _, _, _, _, _)) = runtimeHosts
    let options (HirPrimitiveAuthority(_, _, _, _, _, _, options, _, _, _, _, _)) = options
    let authenticatedTypes (HirPrimitiveAuthority(_, _, _, _, _, _, _, types, _, _, _, _)) = types
    let authenticatedProtocols (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, protocols, _, _, _)) = protocols
    let importedFunctions (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, imports, _, _)) = imports
    let importedFunctionTemplates (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, imports, _)) = imports
    let interfaceMethods (HirPrimitiveAuthority(_, _, _, _, _, _, _, _, _, _, _, methods)) = methods

type HirProgram =
    { ModuleName: string
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      MainFunctionId: FunctionId option
      CExports: (FunctionId * string) list
      Types: HirTypeDefinition list
      TypeTemplates: HirTypeTemplate list
      TypeApplications: HirTypeApplication list
      TypeConstructors: SemanticTypeConstructor list
      TypeAliases: SemanticTypeAlias list
      FixedArrays: HirFixedArray list
      FunctionTemplates: HirFunctionTemplate list
      FunctionApplications: HirFunctionApplication list
      ImportedFunctions: HirImportedFunction list
      ImportedFunctionTemplates: HirImportedFunction list
      Interfaces: HirInterface list
      Conformances: HirConformance list
      OpaqueInterfaces: HirOpaqueInterface list
      ErasedInterfaces: HirErasedInterface list
      PrimitiveAuthority: HirPrimitiveAuthority
      Bodies: HirBody list }

type VerifiedHir = private VerifiedHir of bool * HirProgram

// What this module is:
// Hir owns lowering and admission of the HIR model defined in this file.
// What it does:
// Builds raw programs, verifies executable/library contracts and exposes admitted
// body/exit facts, fingerprints and dumps to subsequent compiler phases.
// Why and how:
// Verification assembles type and callable facts before checking bodies, retaining
// separate executable-entry policy and trusted primitive authority. Mutable work
// tables remain within the current lowering or verification invocation.
[<RequireQualifiedAccess>]
module Hir =
    let closureEnvironmentTypes fieldOwner (applicationTemplates: (TypeId * TypeId) list) (bodies: HirBody list) =
        let rec expression (value: HirExpression) =
            let nested = HirExpression.children value |> List.collect expression

            match value.Kind with
            | HirClosedThunk(_, (field, _) :: _, _, _) -> (fieldOwner field |> Option.toList) @ nested
            | _ -> nested

        let rec statements values =
            values
            |> List.collect (function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> expression value
                | HirFieldAssignment(target, value, _) -> expression target @ expression value
                | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
                | HirWhile(condition, body, _) -> expression condition @ statements body
                | HirAwaitFor(body, _)
                | HirLoop(body, _)
                | HirBlock(body, _) -> statements body
                | _ -> [])

        let owners = bodies |> List.collect (_.Statements >> statements) |> Set.ofList

        let environmentTemplates =
            applicationTemplates
            |> List.choose (fun (owner, template) -> if owners.Contains owner then Some template else None)
            |> Set.ofList

        applicationTemplates
        |> List.fold
            (fun known (owner, template) ->
                if environmentTemplates.Contains template then
                    Set.add owner known
                else
                    known)
            owners

    let rec expressionStops (expression: HirExpression) =
        match expression.Kind with
        | HirFail _
        | HirPanic
        | HirTrap -> true
        | HirTransfer(_, _, operand)
        | HirOpaquePack(_, operand)
        | HirErasedPack(_, _, operand)
        | HirPass(_, _, _, _, operand)
        | HirUnary(_, operand)
        | HirField(operand, _)
        | HirIs(operand, _, _, _)
        | HirAwait(_, operand) -> expressionStops operand
        | HirBinary(left, (HirAnd | HirOr), _) -> expressionStops left
        | HirBinary(left, _, right) -> expressionStops left || expressionStops right
        | HirCall(_, _, _, arguments)
        | HirBoxCreate(_, _, arguments)
        | HirInterfaceCall(_, _, _, _, _, arguments, _)
        | HirSumCase(_, _, arguments) -> arguments |> List.exists expressionStops
        | HirCallableCall(callable, _, _, arguments) ->
            expressionStops callable || (arguments |> List.exists expressionStops)
        | HirProduct(_, fields) -> fields |> List.exists (snd >> expressionStops)
        | HirFixedArray values -> values |> List.exists expressionStops
        | HirFixedArrayRepeat(value, _) -> expressionStops value
        | HirMatch(subject, _, arms, _) ->
            expressionStops subject
            || (arms |> List.forall (fun arm -> expressionStops arm.Value))
        | HirCatch(value, _, handler, _) -> expressionStops value && expressionStops handler
        | HirAttempt _
        | HirTryResult _ -> false
        | _ -> false


    let rec private conditionCanReturn expected (value: HirExpression) =
        match value.Kind with
        | HirBooleanConstant actual -> actual = expected
        | HirUnary(HirNot, operand) -> conditionCanReturn (not expected) operand
        | HirBinary(left, HirAnd, right) ->
            if expected then
                conditionCanReturn true left && conditionCanReturn true right
            else
                conditionCanReturn false left
                || (conditionCanReturn true left && conditionCanReturn false right)
        | HirBinary(left, HirOr, right) ->
            if expected then
                conditionCanReturn true left
                || (conditionCanReturn false left && conditionCanReturn true right)
            else
                conditionCanReturn false left && conditionCanReturn false right
        | _ -> not (expressionStops value)

    let private capturePrimitiveAuthority (program: HirProgram) =
        let bodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let types =
            program.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let templates =
            program.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            program.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let materializedDefinition typeId =
            Map.tryFind typeId types
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId applications
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateTypeId templates
                    |> Option.map (fun template ->
                        let fieldIds = application.FieldIds |> Map.ofList
                        let caseIds = application.CaseIds |> Map.ofList

                        { template.Definition with
                            TypeId = application.TypeId
                            Fields =
                                template.Definition.Fields
                                |> List.map (fun field ->
                                    { field with
                                        FieldId =
                                            Map.tryFind field.FieldId fieldIds |> Option.defaultValue field.FieldId })
                            Cases =
                                template.Definition.Cases
                                |> List.map (fun case' ->
                                    { case' with
                                        CaseId =
                                            Map.tryFind case'.CaseId caseIds |> Option.defaultValue case'.CaseId
                                        Fields =
                                            case'.Fields
                                            |> List.map (fun field ->
                                                { field with
                                                    FieldId =
                                                        Map.tryFind field.FieldId fieldIds
                                                        |> Option.defaultValue field.FieldId }) }) })))

        let runtimeHost functionId concurrencyPrimitive parameterTypes failureType =
            if
                concurrencyPrimitive <> Some RuntimeHostEntry
                || parameterTypes |> List.length <> 4
            then
                None
            else
                let configType = parameterTypes[0]

                match materializedDefinition configType, failureType with
                | Some { Kind = HirOpaque representation
                         Fields = [ representationField ] },
                  Some runErrorType when representationField.Type = representation ->
                    match materializedDefinition representation, materializedDefinition runErrorType with
                    | Some { Kind = HirStruct
                             Fields = configFields },
                      Some { Kind = HirUnion
                             Cases = runErrorCases } ->
                        runErrorCases
                        |> List.choose (fun case' ->
                            match case'.Fields with
                            | [ field ] ->
                                materializedDefinition field.Type
                                |> Option.bind (fun capacity ->
                                    match capacity.Kind with
                                    | HirEnum ->
                                        RuntimeHostSemanticRoles.tryCreate
                                            configType
                                            representation
                                            representationField.FieldId
                                            (configFields |> List.map (fun field -> field.Name, field.FieldId))
                                            runErrorType
                                            (runErrorCases
                                             |> List.map (fun case' ->
                                                 case'.Name,
                                                 case'.CaseId,
                                                 (match case'.Fields with
                                                  | [ field ] -> Some(field.FieldId, field.Type)
                                                  | _ -> None)))
                                            (capacity.Cases
                                             |> List.map (fun case' -> case'.Name, case'.CaseId, case'.Fields.IsEmpty))
                                    | _ -> None)
                            | _ -> None)
                        |> List.distinct
                        |> List.tryExactlyOne
                        |> Option.map (fun roles -> functionId, roles)
                    | _ -> None
                | _ -> None

        let runtimeHosts =
            [ yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      runtimeHost
                          function'.FunctionId
                          function'.ConcurrencyPrimitive
                          function'.ParameterTypes
                          function'.FailureType)
              yield!
                  bodies
                  |> List.choose (fun body ->
                      runtimeHost
                          body.FunctionId
                          body.ConcurrencyPrimitive
                          (body.Parameters |> List.map _.Type)
                          body.FailureType) ]
            |> Map.ofList

        let options =
            Map.tryFind OptionType program.AuthenticatedTypes
            |> Option.map (fun templateType ->
                program.TypeApplications
                |> List.choose (fun application ->
                    if application.TemplateTypeId <> templateType then
                        None
                    else
                        match materializedDefinition application.TypeId with
                        | Some { Cases = cases } ->
                            OptionSemanticRoles.tryCreate
                                application.TypeId
                                (cases
                                 |> List.map (fun case' ->
                                     case'.Name,
                                     case'.CaseId,
                                     (match case'.Fields with
                                      | [ field ] -> Some field.FieldId
                                      | _ -> None)))
                            |> Option.map (fun roles -> application.TypeId, roles)
                        | _ -> None)
                |> Map.ofList)
            |> Option.defaultValue Map.empty

        let bodyPrimitives =
            bodies
            |> List.choose (fun body ->
                body.CompilerPrimitive
                |> Option.map (fun primitive -> body.FunctionId, primitive))
            |> Map.ofList

        let bodyRuntimeLinks =
            [ yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role))
              yield!
                  bodies
                  |> List.choose (fun body -> body.RuntimeLinkRole |> Option.map (fun role -> body.FunctionId, role)) ]
            |> Map.ofList

        HirPrimitiveAuthority.create
            (program.FunctionApplications
             |> List.fold
                 (fun rows application ->
                     Map.tryFind application.TemplateFunctionId bodyPrimitives
                     |> Option.map (fun primitive -> Map.add application.FunctionId primitive rows)
                     |> Option.defaultValue rows)
                 bodyPrimitives)
            ([ yield!
                   bodies
                   |> List.choose (fun body ->
                       body.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> body.FunctionId, primitive))
               yield!
                   program.ImportedFunctions
                   |> List.choose (fun function' ->
                       function'.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> function'.FunctionId, primitive))
               yield!
                   program.ImportedFunctionTemplates
                   |> List.choose (fun function' ->
                       function'.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> function'.FunctionId, primitive))
               yield!
                   program.FunctionApplications
                   |> List.choose (fun application ->
                       application.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> application.FunctionId, primitive)) ]
             |> Map.ofList)
            ([ yield! bodyRuntimeLinks |> Map.toList
               yield!
                   program.ImportedFunctions
                   |> List.choose (fun function' ->
                       function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role)) ]
             |> Map.ofList
             |> fun rows ->
                 program.FunctionApplications
                 |> List.fold
                     (fun rows application ->
                         Map.tryFind application.TemplateFunctionId bodyRuntimeLinks
                         |> Option.map (fun role -> Map.add application.FunctionId role rows)
                         |> Option.defaultValue rows)
                     rows)
            (program.CExports |> Map.ofList)
            (bodies
             |> List.choose (fun body ->
                 body.CompilerPrimitive
                 |> Option.map (fun _ -> body.FunctionId, not body.Statements.IsEmpty))
             |> Map.ofList)
            runtimeHosts
            options
            program.AuthenticatedTypes
            program.AuthenticatedProtocols
            (program.ImportedFunctions
             |> List.map (fun imported -> imported.FunctionId, imported)
             |> Map.ofList)
            (program.ImportedFunctionTemplates
             |> List.map (fun imported -> imported.FunctionId, imported)
             |> Map.ofList)
            (program.Interfaces
             |> List.collect _.Methods
             |> List.map (fun method' -> method'.FunctionId, (method'.AccessSummary, method'.TakeFailureDispositions))
             |> Map.ofList)

    let internal sealPrimitiveAuthority program =
        { program with
            PrimitiveAuthority = capturePrimitiveAuthority program }

    let extendPrimitiveAuthority program =
        let current = program.PrimitiveAuthority
        let candidate = capturePrimitiveAuthority program

        let extendApplications rows select =
            program.FunctionApplications
            |> List.fold
                (fun rows application ->
                    Map.tryFind application.TemplateFunctionId rows
                    |> Option.map (fun value -> Map.add application.FunctionId (select application value) rows)
                    |> Option.defaultValue rows)
                rows

        let expectedPrimitives =
            extendApplications (HirPrimitiveAuthority.primitives current) (fun _ primitive -> primitive)

        let currentConcurrency = HirPrimitiveAuthority.concurrencyPrimitives current

        let expectedConcurrency =
            extendApplications currentConcurrency (fun _ primitive -> primitive)

        let expectedRuntimeLinks =
            extendApplications (HirPrimitiveAuthority.runtimeLinks current) (fun _ role -> role)

        let optionApplicationIds =
            program.TypeApplications |> List.map _.TypeId |> Set.ofList

        let candidateOptions = HirPrimitiveAuthority.options candidate

        let optionsExtendCurrent =
            HirPrimitiveAuthority.options current
            |> Map.forall (fun typeId roles -> Map.tryFind typeId candidateOptions = Some roles)

        let optionsUseApplications =
            candidateOptions
            |> Map.forall (fun typeId _ ->
                HirPrimitiveAuthority.options current |> Map.containsKey typeId
                || optionApplicationIds.Contains typeId)

        let importedTemplateHeaders =
            program.ImportedFunctionTemplates
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let importedTemplateSignatureProblems =
            program.FunctionTemplates
            |> List.choose (fun template ->
                match Map.tryFind template.Body.FunctionId importedTemplateHeaders with
                | None -> None
                | Some header ->
                    let body = template.Body

                    [ if not header.Ffi.IsNone then
                          "FFI"
                      if not body.CompilerPrimitive.IsNone then
                          "compiler primitive"
                      if body.OwnerTypeId <> header.OwnerTypeId then
                          "owner"
                      if body.IsCleanup <> header.IsCleanup then
                          "cleanup"
                      if body.HasReceiver <> header.HasReceiver then
                          "receiver"
                      if body.UnsafeCallerObligation <> header.UnsafeCallerObligation then
                          "unsafe"
                      if body.ConcurrencyPrimitive <> header.ConcurrencyPrimitive then
                          "concurrency"
                      if body.RuntimeLinkRole <> header.RuntimeLinkRole then
                          "runtime link"
                      if (body.Parameters |> List.map _.Role) <> header.ParameterRoles then
                          "parameter roles"
                      if (body.Parameters |> List.map _.Mode) <> header.ParameterModes then
                          "parameter modes"
                      if (body.Parameters |> List.map _.Type) <> header.ParameterTypes then
                          "parameter types"
                      if body.ResultType <> header.ResultType then
                          "result"
                      if body.FailureType <> header.FailureType then
                          "failure"
                      if body.Pure <> header.Pure then
                          "pure"
                      if body.NoAlloc <> header.NoAlloc then
                          "noalloc"
                      if body.NonBlocking <> header.NonBlocking then
                          "nonblocking"
                      if body.Effects <> header.Effects then
                          "effects"
                      if body.Blocking <> header.Blocking then
                          "blocking"
                      if body.ActualExecution <> header.ActualExecution then
                          "actual execution"
                      if body.PublishedExecution <> header.Execution then
                          "published execution"
                      if body.EntersRuntimeHost <> header.EntersRuntimeHost then
                          "runtime entry"
                      if body.Relations <> header.Relations then
                          "relations"
                      if body.AccessSummary <> header.AccessSummary then
                          "access"
                      if body.TakeFailureDispositions <> header.TakeFailureDispositions then
                          "take failure dispositions" ]
                    |> function
                        | [] -> None
                        | fields ->
                            let detail = String.concat "+" fields
                            Some $"{FunctionId.value body.FunctionId}({detail})")

        let mismatches =
            [ if HirPrimitiveAuthority.primitives candidate <> expectedPrimitives then
                  "compiler primitives"
              if HirPrimitiveAuthority.concurrencyPrimitives candidate <> expectedConcurrency then
                  "concurrency primitives"
              if HirPrimitiveAuthority.runtimeLinks candidate <> expectedRuntimeLinks then
                  "runtime links"
              if
                  HirPrimitiveAuthority.cExports candidate
                  <> HirPrimitiveAuthority.cExports current
              then
                  "C exports"
              if
                  HirPrimitiveAuthority.bodyPresence candidate
                  <> HirPrimitiveAuthority.bodyPresence current
              then
                  "primitive body presence"
              if
                  HirPrimitiveAuthority.runtimeHosts candidate
                  <> HirPrimitiveAuthority.runtimeHosts current
              then
                  "runtime host roles"
              if not optionsExtendCurrent || not optionsUseApplications then
                  "Option roles"
              if
                  HirPrimitiveAuthority.authenticatedTypes candidate
                  <> HirPrimitiveAuthority.authenticatedTypes current
              then
                  "authenticated types"
              if
                  HirPrimitiveAuthority.authenticatedProtocols candidate
                  <> HirPrimitiveAuthority.authenticatedProtocols current
              then
                  "authenticated protocols"
              if
                  HirPrimitiveAuthority.importedFunctions candidate
                  <> HirPrimitiveAuthority.importedFunctions current
              then
                  "imported functions"
              if
                  HirPrimitiveAuthority.importedFunctionTemplates candidate
                  <> HirPrimitiveAuthority.importedFunctionTemplates current
              then
                  "imported function templates"
              if
                  HirPrimitiveAuthority.interfaceMethods candidate
                  <> HirPrimitiveAuthority.interfaceMethods current
              then
                  "interface method metadata"
              if not importedTemplateSignatureProblems.IsEmpty then
                  let detail = String.concat ";" importedTemplateSignatureProblems
                  $"imported template signatures {detail}" ]

        if mismatches.IsEmpty then
            Ok
                { program with
                    PrimitiveAuthority = candidate }
        else
            let detail = String.concat ", " mismatches
            Error $"HIR055 primitive authority extension mismatch: {detail}"

    let private lowerConversion conversion =
        match conversion with
        | BoundFailureIdentity -> HirFailureIdentity
        | BoundFailureFrom functionId -> HirFailureFrom functionId

    let private lowerCallFailure failure =
        match failure with
        | BoundPropagate conversion -> HirPropagate(lowerConversion conversion)
        | BoundCapture -> HirCapture

    let rec private lowerPattern pattern =
        match pattern with
        | BoundWildcard -> HirWildcard
        | BoundBinding local -> HirBinding local
        | BoundInt32Pattern value -> HirInt32Pattern value
        | BoundInt32RangePattern(lower, upper, inclusive) -> HirInt32RangePattern(lower, upper, inclusive)
        | BoundBooleanPattern value -> HirBooleanPattern value
        | BoundCasePattern(typeId, caseId, payload) -> HirCasePattern(typeId, caseId, payload |> List.map lowerPattern)
        | BoundProductPattern(typeId, fields) ->
            HirProductPattern(typeId, fields |> List.map (fun (field, pattern) -> field, lowerPattern pattern))

    let rec private lowerExpression (expression: BoundExpression) : HirExpression =
        let kind =
            match expression.Kind with
            | BoundInt32Constant value -> HirInt32Constant value
            | BoundInt64Constant value -> HirInt64Constant value
            | BoundUnsignedConstant value -> HirUnsignedConstant value
            | BoundStringConstant value -> HirStringConstant value
            | BoundBooleanConstant value -> HirBooleanConstant value
            | BoundUnitConstant -> HirUnitConstant
            | BoundLocal local -> HirLocal local
            | BoundFunctionAddress target -> HirFunctionAddress target
            | BoundTransfer(retires, disarm, value) -> HirTransfer(retires, disarm, lowerExpression value)
            | BoundPass(index, mode, retires, disarm, value) ->
                HirPass(index, mode, retires, disarm, lowerExpression value)
            | BoundCall(target, failureType, failure, arguments) ->
                HirCall(
                    target,
                    failureType,
                    failure |> Option.map lowerCallFailure,
                    arguments |> List.map lowerExpression
                )
            | BoundCallableCall(callable, failureType, failure, arguments) ->
                HirCallableCall(
                    lowerExpression callable,
                    failureType,
                    failure |> Option.map lowerCallFailure,
                    arguments |> List.map lowerExpression
                )
            | BoundClosedThunk(target, captures, resultType, failureType) ->
                HirClosedThunk(
                    target,
                    captures |> List.map (fun (field, value) -> field, lowerExpression value),
                    resultType,
                    failureType
                )
            | BoundBoxCreate(payloadType, failure, arguments) ->
                HirBoxCreate(payloadType, lowerCallFailure failure, arguments |> List.map lowerExpression)
            | BoundListReserve(receiver, additional, failure) ->
                HirListReserve(lowerExpression receiver, lowerExpression additional, lowerCallFailure failure)
            | BoundListAdd(smallList, receiver, value, rejectedType, valueField, errorField, failure) ->
                HirListAdd(
                    smallList,
                    lowerExpression receiver,
                    lowerExpression value,
                    rejectedType,
                    valueField,
                    errorField,
                    lowerCallFailure failure
                )
            | BoundSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure) ->
                HirSmallListSet(
                    lowerExpression receiver,
                    lowerExpression index,
                    lowerExpression value,
                    rejectedType,
                    valueField,
                    errorField,
                    lowerCallFailure failure
                )
            | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, arguments, interfaceArguments) ->
                HirInterfaceCall(
                    subject,
                    interfaceId,
                    target,
                    failureType,
                    failure |> Option.map lowerCallFailure,
                    arguments |> List.map lowerExpression,
                    interfaceArguments
                )
            | BoundOpaquePack(implementer, value) -> HirOpaquePack(implementer, lowerExpression value)
            | BoundErasedPack(implementer, interfaceId, value) ->
                HirErasedPack(implementer, interfaceId, lowerExpression value)
            | BoundUnary(BoundNegate, operand) -> HirUnary(HirNegate, lowerExpression operand)
            | BoundUnary(BoundNot, operand) -> HirUnary(HirNot, lowerExpression operand)
            | BoundUnary(BoundUSizeFromU8, operand) -> HirUnary(HirUSizeFromU8, lowerExpression operand)
            | BoundUnary(BoundUSizeFromU32, operand) -> HirUnary(HirUSizeFromU32, lowerExpression operand)
            | BoundUnary(BoundU32TruncateUSize, operand) -> HirUnary(HirU32TruncateUSize, lowerExpression operand)
            | BoundUnary(BoundU16FromU8, operand) -> HirUnary(HirU16FromU8, lowerExpression operand)
            | BoundUnary(BoundI32TruncateU32, operand) -> HirUnary(HirI32TruncateU32, lowerExpression operand)
            | BoundUnary(BoundCSizeFromUSize, operand) -> HirUnary(HirCSizeFromUSize, lowerExpression operand)
            | BoundUnary(BoundUSizeTruncateI64, operand) -> HirUnary(HirUSizeTruncateI64, lowerExpression operand)
            | BoundUnary(BoundNullPointer, operand) -> HirUnary(HirNullPointer, lowerExpression operand)
            | BoundUnary(BoundPointerNullable, operand) -> HirUnary(HirPointerNullable, lowerExpression operand)
            | BoundUnary(BoundPointerIsNotNull, operand) -> HirUnary(HirPointerIsNotNull, lowerExpression operand)
            | BoundUnary(BoundViewRead, operand) -> HirUnary(HirViewRead, lowerExpression operand)
            | BoundUnary(BoundPointerRead, operand) -> HirUnary(HirPointerRead, lowerExpression operand)
            | BoundUnary(BoundPointerTake, operand) -> HirUnary(HirPointerTake, lowerExpression operand)
            | BoundUnary(BoundOwnedArrayAsPointer, operand) -> HirUnary(HirOwnedArrayAsPointer, lowerExpression operand)
            | BoundUnary(BoundPointerReinterpret, operand) -> HirUnary(HirPointerReinterpret, lowerExpression operand)
            | BoundUnary(BoundViewFromRaw evidence, operand) ->
                HirUnary(HirViewFromRaw evidence, lowerExpression operand)
            | BoundUnary(BoundMutViewFromRaw evidence, operand) ->
                HirUnary(HirMutViewFromRaw evidence, lowerExpression operand)
            | BoundUnary(BoundAssumeNonNull, operand) -> HirUnary(HirAssumeNonNull, lowerExpression operand)
            | BoundUnary(BoundOutTake, operand) -> HirUnary(HirOutTake, lowerExpression operand)
            | BoundUnary(BoundAssumeInit, operand) -> HirUnary(HirAssumeInit, lowerExpression operand)
            | BoundUnary(BoundUninitCreate, operand) -> HirUnary(HirUninitCreate, lowerExpression operand)
            | BoundUnary(BoundStringByteCount, operand) -> HirUnary(HirStringByteCount, lowerExpression operand)
            | BoundUnary(BoundStringAsBytes, operand) -> HirUnary(HirStringAsBytes, lowerExpression operand)
            | BoundUnary(BoundBoxGet, operand) -> HirUnary(HirBoxGet, lowerExpression operand)
            | BoundUnary(BoundBoxGetMut, operand) -> HirUnary(HirBoxGetMut, lowerExpression operand)
            | BoundUnary(BoundSharedGet, operand) -> HirUnary(HirSharedGet, lowerExpression operand)
            | BoundUnary(BoundSharedRetain, operand) -> HirUnary(HirSharedRetain, lowerExpression operand)
            | BoundUnary(BoundSharedDowngrade, operand) -> HirUnary(HirSharedDowngrade, lowerExpression operand)
            | BoundUnary(BoundSharedRelease, operand) -> HirUnary(HirSharedRelease, lowerExpression operand)
            | BoundUnary(BoundWeakUpgrade, operand) -> HirUnary(HirWeakUpgrade, lowerExpression operand)
            | BoundUnary(BoundWeakRelease, operand) -> HirUnary(HirWeakRelease, lowerExpression operand)
            | BoundUnary(BoundSpanCount, operand) -> HirUnary(HirSpanCount, lowerExpression operand)
            | BoundUnary(BoundMutableSpanCount, operand) -> HirUnary(HirMutableSpanCount, lowerExpression operand)
            | BoundUnary(BoundMutableSpanAsSpan, operand) -> HirUnary(HirMutableSpanAsSpan, lowerExpression operand)
            | BoundUnary(BoundSpanAsPointer, operand) -> HirUnary(HirSpanAsPointer, lowerExpression operand)
            | BoundUnary(BoundMutableSpanAsPointer, operand) ->
                HirUnary(HirMutableSpanAsPointer, lowerExpression operand)
            | BoundUnary(BoundSpanUtf8View, operand) -> HirUnary(HirSpanUtf8View, lowerExpression operand)
            | BoundUnary(BoundSpanIter, operand) -> HirUnary(HirSpanIter, lowerExpression operand)
            | BoundUnary(BoundMutableSpanIter, operand) -> HirUnary(HirMutableSpanIter, lowerExpression operand)
            | BoundUnary(BoundMutableSpanMut, operand) -> HirUnary(HirMutableSpanMut, lowerExpression operand)
            | BoundUnary(BoundSpanNext, operand) -> HirUnary(HirSpanNext, lowerExpression operand)
            | BoundUnary(BoundMutableSpanNext, operand) -> HirUnary(HirMutableSpanNext, lowerExpression operand)
            | BoundUnary(BoundFixedArrayCount, operand) -> HirUnary(HirFixedArrayCount, lowerExpression operand)
            | BoundUnary(BoundFixedArrayAsSpan, operand) -> HirUnary(HirFixedArrayAsSpan, lowerExpression operand)
            | BoundUnary(BoundFixedArrayAsMutableSpan, operand) ->
                HirUnary(HirFixedArrayAsMutableSpan, lowerExpression operand)
            | BoundUnary(BoundListCount, operand) -> HirUnary(HirListCount, lowerExpression operand)
            | BoundUnary(BoundListCapacity, operand) -> HirUnary(HirListCapacity, lowerExpression operand)
            | BoundUnary(BoundListIsEmpty, operand) -> HirUnary(HirListIsEmpty, lowerExpression operand)
            | BoundUnary(BoundListAsSpan, operand) -> HirUnary(HirListAsSpan, lowerExpression operand)
            | BoundUnary(BoundListAsMutableSpan, operand) -> HirUnary(HirListAsMutableSpan, lowerExpression operand)
            | BoundUnary(BoundListIntoIter, operand) -> HirUnary(HirListIntoIter, lowerExpression operand)
            | BoundUnary(BoundListNext, operand) -> HirUnary(HirListNext, lowerExpression operand)
            | BoundUnary(BoundOwnedArrayFromList, operand) -> HirUnary(HirOwnedArrayFromList, lowerExpression operand)
            | BoundUnary(BoundSmallListCreate, operand) -> HirUnary(HirSmallListCreate, lowerExpression operand)
            | BoundUnary(BoundSmallListDischargeRemaining, operand) ->
                HirUnary(HirSmallListDischargeRemaining, lowerExpression operand)
            | BoundUnary(BoundListDischargeRemaining, operand) ->
                HirUnary(HirListDischargeRemaining, lowerExpression operand)
            | BoundUnary(BoundSmallListCount, operand) -> HirUnary(HirSmallListCount, lowerExpression operand)
            | BoundUnary(BoundSmallListCapacity, operand) -> HirUnary(HirSmallListCapacity, lowerExpression operand)
            | BoundUnary(BoundSmallListClear, operand) -> HirUnary(HirSmallListClear, lowerExpression operand)
            | BoundUnary(BoundSmallListIntoIter, operand) -> HirUnary(HirSmallListIntoIter, lowerExpression operand)
            | BoundUnary(BoundSmallListAsSpan, operand) -> HirUnary(HirSmallListAsSpan, lowerExpression operand)
            | BoundUnary(BoundSmallListAsMutableSpan, operand) ->
                HirUnary(HirSmallListAsMutableSpan, lowerExpression operand)
            | BoundUnary(BoundRetainedCallbackFinish target, operand) ->
                HirUnary(HirRetainedCallbackFinish target, lowerExpression operand)
            | BoundUnary(BoundProcessArgumentCount target, operand) ->
                HirUnary(HirProcessArgumentCount target, lowerExpression operand)
            | BoundUnary(BoundProcessArgument target, operand) ->
                HirUnary(HirProcessArgument target, lowerExpression operand)
            | BoundAtomicOperation(operation, plan, operands) ->
                HirAtomicOperation(operation, plan, operands |> List.map lowerExpression)
            | BoundStructuredCallbackScope(target, operands) ->
                HirStructuredCallbackScope(target, operands |> List.map lowerExpression)
            | BoundBinary(left, operation, right) ->
                let operation =
                    match operation with
                    | BoundAnd -> HirAnd
                    | BoundOr -> HirOr
                    | BoundAdd -> HirAdd
                    | BoundSubtract -> HirSubtract
                    | BoundMultiply -> HirMultiply
                    | BoundDivide -> HirDivide
                    | BoundRemainder -> HirRemainder
                    | BoundEqual -> HirEqual
                    | BoundNotEqual -> HirNotEqual
                    | BoundLess -> HirLess
                    | BoundLessEqual -> HirLessEqual
                    | BoundGreater -> HirGreater
                    | BoundGreaterEqual -> HirGreaterEqual
                    | BoundPointerWrite -> HirPointerWrite
                    | BoundPointerOffset -> HirPointerOffset
                    | BoundStringGetByteChecked -> HirStringGetByteChecked
                    | BoundSpanPrefix -> HirSpanPrefix
                    | BoundMutableSpanSplitAt -> HirMutableSpanSplitAt
                    | BoundSpanFromRaw evidence -> HirSpanFromRaw evidence
                    | BoundMutableSpanFromRaw evidence -> HirMutableSpanFromRaw evidence
                    | BoundSpanGetChecked -> HirSpanGetChecked
                    | BoundMutableSpanGetChecked -> HirMutableSpanGetChecked
                    | BoundMutableSpanGetMutChecked -> HirMutableSpanGetMutChecked
                    | BoundFixedArrayGetChecked -> HirFixedArrayGetChecked
                    | BoundFixedArrayGetMutChecked -> HirFixedArrayGetMutChecked
                    | BoundFixedArrayIndex -> HirFixedArrayIndex
                    | BoundFixedArrayIntoIter -> HirFixedArrayIntoIter
                    | BoundListGetChecked -> HirListGetChecked
                    | BoundListAddReserved -> HirListAddReserved
                    | BoundSmallListRemove -> HirSmallListRemove
                    | BoundSmallListDrain -> HirSmallListDrain
                    | BoundRetainedCallbackStart target -> HirRetainedCallbackStart target
                    | BoundScopeSpawn target -> HirScopeSpawn target
                    | BoundStructuredChildStart target -> HirStructuredChildStart target

                HirBinary(lowerExpression left, operation, lowerExpression right)
            | BoundProduct(typeId, fields) ->
                HirProduct(typeId, fields |> List.map (fun (field, value) -> field, lowerExpression value))
            | BoundFixedArray values -> HirFixedArray(values |> List.map lowerExpression)
            | BoundFixedArrayRepeat(value, length) -> HirFixedArrayRepeat(lowerExpression value, length)
            | BoundField(receiver, field) -> HirField(lowerExpression receiver, field)
            | BoundSumCase(typeId, caseId, payload) -> HirSumCase(typeId, caseId, payload |> List.map lowerExpression)
            | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                HirMatch(
                    lowerExpression subject,
                    subjectLocal,
                    arms
                    |> List.map (fun arm ->
                        { Pattern = lowerPattern arm.Pattern
                          Condition = arm.Condition |> Option.map lowerExpression
                          Value = lowerExpression arm.Value
                          Origin = arm.Origin }),
                    resultLocal
                )
            | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                HirIs(lowerExpression subject, subjectLocal, lowerPattern pattern, resultLocal)
            | BoundFail(local, value, failureType, failure) ->
                HirFail(local, lowerExpression value, failureType, lowerCallFailure failure)
            | BoundPanic -> HirPanic
            | BoundTrap -> HirTrap
            | BoundCatch(value, errorLocal, handler, resultLocal) ->
                HirCatch(lowerExpression value, errorLocal, lowerExpression handler, resultLocal)
            | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                HirAttempt(lowerExpression value, okCase, errorCase, resultLocal, errorLocal)
            | BoundTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                HirTryResult(
                    lowerExpression value,
                    okCase,
                    okField,
                    errorCase,
                    errorField,
                    resultLocal,
                    failureType,
                    lowerCallFailure failure
                )
            | BoundAwait(site, value) -> HirAwait(site, lowerExpression value)

        { Kind = kind
          Type = expression.Type
          Origin = expression.Origin }

    let rec private lowerStatement (statement: BoundStatement) : HirStatement =
        match statement with
        | BoundLocalDeclaration(local, mutable', value, origin) ->
            HirLocalDeclaration(local, mutable', lowerExpression value, origin)
        | BoundAssignment(local, value, origin) -> HirAssignment(local, lowerExpression value, origin)
        | BoundFieldAssignment(target, value, origin) ->
            HirFieldAssignment(lowerExpression target, lowerExpression value, origin)
        | BoundExpressionStatement(value, origin) -> HirExpressionStatement(lowerExpression value, origin)
        | BoundReturn(local, value, origin) -> HirReturn(local, lowerExpression value, origin)
        | BoundIf(condition, whenTrue, whenFalse, origin) ->
            HirIf(
                lowerExpression condition,
                List.map lowerStatement whenTrue,
                List.map lowerStatement whenFalse,
                origin
            )
        | BoundWhile(condition, body, origin) ->
            HirWhile(lowerExpression condition, List.map lowerStatement body, origin)
        | BoundLoop(body, origin) -> HirLoop(List.map lowerStatement body, origin)
        | BoundBreak origin -> HirBreak origin
        | BoundContinue origin -> HirContinue origin
        | BoundDefer(cleanupId, target, captures, origin) -> HirDefer(cleanupId, target, captures, origin)
        | BoundUse(cleanupId, local, target, value, origin) ->
            HirUse(cleanupId, local, target, lowerExpression value, origin)
        | BoundAwaitFor(body, origin) -> HirAwaitFor(List.map lowerStatement body, origin)
        | BoundBlock(body, origin) -> HirBlock(List.map lowerStatement body, origin)

    let private lowerTypeDefinition (definition: SemanticTypeDefinition) =
        { TypeId = definition.TypeId
          Name = definition.Name
          Representation = definition.Representation
          MoveOnlyRoot = definition.MoveOnlyRoot
          MustDropRoot = definition.MustDropRoot
          NoSendRoot = definition.NoSendRoot
          NoSuspendRoot = definition.NoSuspendRoot
          Kind =
            match definition.Kind with
            | StructType -> HirStruct
            | ViewStructType -> HirViewStruct
            | TupleType elements -> HirTuple elements
            | EnumType -> HirEnum
            | FlagsEnumType -> HirFlagsEnum
            | UnionType -> HirUnion
            | OpaqueType representation -> HirOpaque representation
            | ErasedInterfaceType interfaceId -> HirErasedInterface interfaceId
            | BoxType payload -> HirBox payload
            | ViewType payload -> HirView payload
            | MutViewType payload -> HirMutView payload
            | SpanType payload -> HirSpan payload
            | MutableSpanType payload -> HirMutableSpan payload
            | ListType payload -> HirList payload
            | SmallListType(payload, storage, capacity) -> HirSmallList(payload, storage, capacity)
            | SmallListIteratorType owner -> HirSmallListIterator owner
            | OwnedArrayType payload -> HirOwnedArray payload
            | SharedType payload -> HirShared payload
            | WeakType payload -> HirWeak payload
            | AtomicType payload -> HirAtomic payload
            | RawPointerType(kind, payload) -> HirRawPointer(kind, payload)
            | CFunctionPointerType(convention, parameters, result) ->
                HirCFunctionPointer(convention, parameters, result)
            | CallableType contract -> HirCallable contract
          Fields =
            definition.Fields
            |> List.map (fun field ->
                { FieldId = field.FieldId
                  Name = field.Name
                  Type = field.Type })
          Cases =
            definition.Cases
            |> List.map (fun case ->
                { CaseId = case.CaseId
                  Name = case.Name
                  Fields =
                    case.Fields
                    |> List.map (fun field ->
                        { FieldId = field.FieldId
                          Name = field.Name
                          Type = field.Type }) }) }

    let lower (program: ExecutableProgram) : HirProgram =
        let applicationEffects =
            [ yield!
                  program.Module.FunctionTemplates
                  |> List.map (fun template ->
                      template.Function.FunctionId, (template.Function.Effects, template.Function.Blocking))
              yield!
                  program.Module.ImportedFunctionTemplates
                  |> List.map (fun template -> template.FunctionId, (template.Effects, template.Blocking))
              yield!
                  program.Module.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, (method'.Effects, method'.Blocking)) ]
            |> Map.ofList

        let unsafeCallSites statements =
            let reasons = Dictionary<TextRange, string>()

            program.Module.UnsafeOperations
            |> List.iter (fun operation ->
                if operation.Category = UnsafeCall then
                    reasons[operation.Origin] <- operation.Reason)

            let rec statementExpressions =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> [ value ]
                | HirFieldAssignment(target, value, _) -> [ target; value ]
                | HirIf(condition, whenTrue, whenFalse, _) ->
                    condition
                    :: (List.collect statementExpressions whenTrue
                        @ List.collect statementExpressions whenFalse)
                | HirWhile(condition, body, _) -> condition :: List.collect statementExpressions body
                | HirLoop(body, _)
                | HirAwaitFor(body, _)
                | HirBlock(body, _) -> List.collect statementExpressions body
                | _ -> []

            let pending = Stack<HirExpression>()
            let sites = ResizeArray<HirUnsafeCallSite>()
            statements |> List.collect statementExpressions |> List.iter pending.Push

            while pending.Count > 0 do
                let expression = pending.Pop()

                match reasons.TryGetValue expression.Origin, expression.Kind with
                | (true, reason), HirFunctionAddress target
                | (true, reason), HirCall(target, _, _, _) ->
                    sites.Add
                        { Target = HirUnsafeFunction target
                          Origin = expression.Origin
                          Reason = reason }
                | (true, reason), HirCallableCall(callable, _, _, _) ->
                    sites.Add
                        { Target = HirUnsafeCallable callable.Type
                          Origin = expression.Origin
                          Reason = reason }
                | _ -> ()

                HirExpression.children expression |> List.iter pending.Push

            sites |> Seq.toList

        let lowerBody (function': BoundFunction) =
            let statements = function'.Body.Statements |> List.map lowerStatement

            { BodyId = function'.BodyId
              FunctionId = function'.FunctionId
              ModuleName = program.Module.Name
              Name = function'.Name
              OwnerTypeId = function'.OwnerTypeId
              HasReceiver = function'.HasReceiver
              IsCleanup = function'.IsCleanup
              UnsafeCallerObligation = function'.UnsafeCallerObligation
              Pure = function'.Pure
              NoAlloc = function'.NoAlloc
              NonBlocking = function'.NonBlocking
              Effects = function'.Effects
              Blocking = function'.Blocking
              CompilerPrimitive = function'.CompilerPrimitive
              ConcurrencyPrimitive = function'.ConcurrencyPrimitive
              RuntimeLinkRole = function'.RuntimeLinkRole
              ActualExecution = function'.ActualExecution
              PublishedExecution = function'.PublishedExecution
              EntersRuntimeHost = function'.EntersRuntimeHost
              Relations = function'.Relations
              AccessSummary = function'.AccessSummary
              Parameters =
                function'.Parameters
                |> List.map (fun parameter ->
                    { LocalId = parameter.LocalId
                      Role = parameter.Role
                      Mode = parameter.Mode
                      Type = parameter.Type
                      Origin = parameter.Origin })
              TakeFailureDispositions = function'.TakeFailureDispositions
              ResultType = function'.ResultType
              FailureType = function'.FailureType
              UnsafeCalls = unsafeCallSites statements
              Statements = statements
              Origin = function'.Origin }

        let applicationConcurrencyPrimitives =
            [ yield!
                  program.Module.FunctionTemplates
                  |> List.map (fun template -> template.Function.FunctionId, template.Function.ConcurrencyPrimitive)
              yield!
                  program.Module.ImportedFunctionTemplates
                  |> List.map (fun function' -> function'.FunctionId, function'.ConcurrencyPrimitive) ]
            |> Map.ofList

        let lowerImportedFunction (import: ImportedFunction) : HirImportedFunction =
            { FunctionId = import.FunctionId
              Name = import.Name
              LinkName = import.LinkName
              Ffi = import.Ffi
              UnsafeCallerObligation = import.UnsafeCallerObligation
              OwnerTypeId = import.OwnerTypeId
              ConcurrencyPrimitive = import.ConcurrencyPrimitive
              RuntimeLinkRole = import.RuntimeLinkRole
              IsCleanup = import.IsCleanup
              HasReceiver = import.HasReceiver
              ParameterRoles = import.ParameterRoles
              ParameterModes = import.ParameterModes
              ParameterTypes = import.ParameterTypes
              TakeFailureDispositions = import.TakeFailureDispositions
              ResultType = import.ResultType
              FailureType = import.FailureType
              Pure = import.Pure
              NoAlloc = import.NoAlloc
              NonBlocking = import.NonBlocking
              Effects = import.Effects
              Blocking = import.Blocking
              MayPanic = import.MayPanic
              MayTrap = import.MayTrap
              ActualExecution = import.ActualExecution
              Execution = import.Execution
              EntersRuntimeHost = import.EntersRuntimeHost
              AsyncAbiDigest = import.AsyncAbiDigest
              Relations = import.Relations
              AccessSummary = import.AccessSummary }

        { ModuleName = program.Module.Name
          AuthenticatedTypes = program.Module.AuthenticatedTypes
          AuthenticatedProtocols = program.Module.AuthenticatedProtocols
          MainFunctionId = program.Main |> Option.map _.FunctionId
          CExports = program.Module.CExports
          Types = program.Module.Types |> List.map lowerTypeDefinition
          TypeTemplates =
            program.Module.TypeTemplates
            |> List.map (fun template ->
                { Definition = lowerTypeDefinition template.Definition
                  Parameters =
                    template.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind }) })
          TypeApplications =
            program.Module.TypeApplications
            |> List.map (fun application ->
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments
                  FieldIds = application.FieldIds
                  CaseIds = application.CaseIds
                  Concrete = application.Concrete })
          TypeConstructors = program.Module.TypeConstructors
          TypeAliases = program.Module.TypeAliases
          FixedArrays =
            program.Module.FixedArrays
            |> List.map (fun array ->
                { TypeId = array.TypeId
                  ElementTypeId = array.ElementTypeId
                  Length = array.Length })
          FunctionTemplates =
            program.Module.FunctionTemplates
            |> List.map (fun template ->
                { Body = lowerBody template.Function
                  Parameters =
                    template.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind })
                  GenerativeParameter = template.GenerativeParameter
                  Constraints = template.Constraints })
          FunctionApplications =
            program.Module.FunctionApplications
            |> List.map (fun application ->
                { FunctionId = application.FunctionId
                  BodyId = application.BodyId
                  TemplateFunctionId = application.TemplateFunctionId
                  ConcurrencyPrimitive =
                    Map.tryFind application.TemplateFunctionId applicationConcurrencyPrimitives
                    |> Option.defaultValue None
                  Effects =
                    Map.tryFind application.TemplateFunctionId applicationEffects
                    |> Option.map fst
                    |> Option.defaultValue Set.empty
                  Blocking =
                    Map.tryFind application.TemplateFunctionId applicationEffects
                    |> Option.map snd
                    |> Option.defaultValue BlockingUnknown
                  Arguments = application.Arguments
                  GenerativeDomain = application.GenerativeDomain
                  LocalIds = application.LocalIds
                  Concrete = application.Concrete })
          ImportedFunctions = program.Module.ImportedFunctions |> List.map lowerImportedFunction
          ImportedFunctionTemplates = program.Module.ImportedFunctionTemplates |> List.map lowerImportedFunction
          Interfaces =
            program.Module.Interfaces
            |> List.map (fun interface' ->
                { InterfaceId = interface'.InterfaceId
                  SelfTypeId = interface'.SelfTypeId
                  SelfKind = interface'.SelfKind
                  FailureConversion =
                    Map.tryFind FromProtocol program.Module.AuthenticatedProtocols = Some interface'.InterfaceId
                    && interface'.Parameters.Length = 1
                  Parameters =
                    interface'.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind })
                  Constraints =
                    interface'.Constraints
                    |> List.map (fun constraint' ->
                        { Subject = constraint'.Subject
                          InterfaceId = constraint'.InterfaceId
                          Arguments = constraint'.Arguments })
                  AssociatedTypes =
                    interface'.AssociatedTypes
                    |> List.map (fun (_, identity, defaultType) -> identity, defaultType)
                  AssociatedConstructors =
                    interface'.AssociatedConstructors
                    |> List.map (fun (_, parameter, defaultType) ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind },
                        defaultType)
                  AssociatedConsts =
                    interface'.AssociatedConsts
                    |> List.map (fun (_, typeId, value) -> typeId, (value |> Option.map lowerExpression))
                  AssociatedRelations = interface'.AssociatedRelations
                  Methods =
                    interface'.Methods
                    |> List.map (fun method' ->
                        { FunctionId = method'.FunctionId
                          HasReceiver = method'.HasReceiver
                          Parameters =
                            method'.GenericParameters
                            |> List.map (fun parameter ->
                                { TypeId = parameter.TypeId
                                  Kind = parameter.Kind })
                          ParameterNames = method'.ParameterNames
                          ParameterRoles = method'.ParameterRoles
                          ParameterModes = method'.ParameterModes
                          ParameterTypes = method'.ParameterTypes
                          TakeFailureDispositions = method'.TakeFailureDispositions
                          ResultType = method'.ResultType
                          FailureType = method'.FailureType
                          Pure = method'.Pure
                          NoAlloc = method'.NoAlloc
                          NonBlocking = method'.NonBlocking
                          Effects = method'.Effects
                          Blocking = method'.Blocking
                          NoPanic = method'.NoPanic
                          NoTrap = method'.NoTrap
                          Execution = method'.Execution
                          EntersRuntimeHost = method'.EntersRuntimeHost
                          Relations = method'.Relations
                          AccessSummary = method'.AccessSummary
                          RelationApplications = method'.RelationApplications
                          HasDefault = method'.HasDefault }) })
          Conformances =
            program.Module.Conformances
            |> List.map (fun conformance ->
                { ConformanceId = conformance.ConformanceId
                  ParentConformanceId = conformance.ParentConformanceId
                  Parameters =
                    conformance.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind })
                  TargetTypeId = conformance.TargetTypeId
                  Constraints =
                    conformance.Constraints
                    |> List.map (fun value ->
                        { Subject = value.Subject
                          InterfaceId = value.InterfaceId
                          Arguments = value.Arguments })
                  InterfaceId = conformance.InterfaceId
                  InterfaceArguments = conformance.InterfaceArguments
                  AssociatedTypes = conformance.AssociatedTypes |> List.map snd
                  AssociatedConstructors = conformance.AssociatedConstructors |> List.map snd
                  AssociatedConsts = conformance.AssociatedConsts |> List.map (snd >> lowerExpression)
                  AssociatedRelations = conformance.AssociatedRelations
                  MethodBindings = conformance.MethodBindings })
          OpaqueInterfaces =
            program.Module.OpaqueInterfaces
            |> List.map (fun opaque ->
                { TypeId = opaque.TypeId
                  FunctionId = opaque.FunctionId
                  InterfaceId = opaque.InterfaceId
                  InterfaceArguments = opaque.InterfaceArguments
                  ImplementerTypeId = opaque.ImplementerTypeId })
          ErasedInterfaces =
            program.Module.ErasedInterfaces
            |> List.map (fun erased ->
                { TypeId = erased.TypeId
                  InterfaceId = erased.InterfaceId
                  InterfaceArguments = erased.InterfaceArguments })
          PrimitiveAuthority =
            HirPrimitiveAuthority.create
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
          Bodies = program.Module.Functions |> List.map lowerBody }
        |> sealPrimitiveAuthority

    let createUnchecked moduleName main types bodies =
        { ModuleName = moduleName
          AuthenticatedTypes = Map.empty
          AuthenticatedProtocols = Map.empty
          MainFunctionId = Some main
          CExports = []
          Types = types
          TypeTemplates = []
          TypeApplications = []
          TypeConstructors = []
          TypeAliases = []
          FixedArrays = []
          FunctionTemplates = []
          FunctionApplications = []
          ImportedFunctions = []
          ImportedFunctionTemplates = []
          Interfaces = []
          Conformances = []
          OpaqueInterfaces = []
          ErasedInterfaces = []
          PrimitiveAuthority =
            HirPrimitiveAuthority.create
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
          Bodies = bodies }

    let bodyLocals (body: HirBody) =
        let rec pattern =
            function
            | HirBinding local -> [ local ]
            | HirCasePattern(_, _, values) -> values |> List.collect pattern
            | HirProductPattern(_, fields) -> fields |> List.collect (snd >> pattern)
            | _ -> []

        let rec expression (value: HirExpression) =
            let many values = values |> List.collect expression

            match value.Kind with
            | HirLocal local -> [ local ]
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirAwait(_, nested) -> expression nested
            | HirStructuredCallbackScope(_, arguments) -> many arguments
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirAtomicOperation(_, _, values)
            | HirSumCase(_, _, values)
            | HirFixedArray values -> many values
            | HirCallableCall(callable, _, _, values) -> many (callable :: values)
            | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
            | HirListReserve(left, right, _)
            | HirBinary(left, _, right) -> many [ left; right ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirFixedArrayRepeat(value, _) -> expression value
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                subjectLocal :: resultLocal :: expression subject
                @ (arms
                   |> List.collect (fun arm ->
                       pattern arm.Pattern
                       @ (arm.Condition |> Option.map expression |> Option.defaultValue [])
                       @ expression arm.Value))
            | HirIs(subject, subjectLocal, valuePattern, resultLocal) ->
                subjectLocal :: resultLocal :: expression subject @ pattern valuePattern
            | HirFail(local, nested, _, _) -> local :: expression nested
            | HirCatch(value, local, handler, resultLocal) -> local :: resultLocal :: many [ value; handler ]
            | HirAttempt(value, _, _, payloadLocal, resultLocal) -> payloadLocal :: resultLocal :: expression value
            | HirTryResult(value, _, _, _, _, payloadLocal, _, _) -> payloadLocal :: expression value
            | _ -> []

        let rec statements values =
            values
            |> List.collect (function
                | HirLocalDeclaration(local, _, value, _)
                | HirAssignment(local, value, _)
                | HirReturn(local, value, _) -> local :: expression value
                | HirFieldAssignment(target, value, _) -> expression target @ expression value
                | HirExpressionStatement(value, _) -> expression value
                | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
                | HirWhile(condition, nested, _) -> expression condition @ statements nested
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> statements nested
                | HirDefer(_, _, captures, _) -> captures |> List.map (fun (local, _, _, _) -> local)
                | HirUse(_, local, _, value, _) -> local :: expression value
                | _ -> [])

        (body.Parameters |> List.map _.LocalId) @ statements body.Statements
        |> List.distinct

    let private verifyCore requireExecutableEntry (builtins: BuiltinTypes) program =
        let allBodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let bodyPrimitiveRows =
            allBodies
            |> List.choose (fun body ->
                body.CompilerPrimitive
                |> Option.map (fun primitive -> body.FunctionId, primitive))
            |> Map.ofList

        let primitiveRows =
            program.FunctionApplications
            |> List.fold
                (fun rows application ->
                    Map.tryFind application.TemplateFunctionId bodyPrimitiveRows
                    |> Option.map (fun primitive -> Map.add application.FunctionId primitive rows)
                    |> Option.defaultValue rows)
                bodyPrimitiveRows

        let invalidPrimitiveAuthority =
            primitiveRows <> HirPrimitiveAuthority.primitives program.PrimitiveAuthority

        let invalidAuthenticatedIdentityAuthority =
            program.AuthenticatedTypes
            <> HirPrimitiveAuthority.authenticatedTypes program.PrimitiveAuthority
            || program.AuthenticatedProtocols
               <> HirPrimitiveAuthority.authenticatedProtocols program.PrimitiveAuthority
            || (program.ImportedFunctions
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList)
               <> HirPrimitiveAuthority.importedFunctions program.PrimitiveAuthority
            || (program.ImportedFunctionTemplates
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList)
               <> HirPrimitiveAuthority.importedFunctionTemplates program.PrimitiveAuthority
            || (program.Interfaces
                |> List.collect _.Methods
                |> List.map (fun method' ->
                    method'.FunctionId, (method'.AccessSummary, method'.TakeFailureDispositions))
                |> Map.ofList)
               <> HirPrimitiveAuthority.interfaceMethods program.PrimitiveAuthority

        let concurrencyPrimitiveRows =
            [ yield!
                  allBodies
                  |> List.choose (fun body ->
                      body.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> body.FunctionId, primitive))
              yield!
                  program.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  program.FunctionApplications
                  |> List.choose (fun application ->
                      application.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> application.FunctionId, primitive)) ]
            |> Map.ofList

        let invalidConcurrencyPrimitiveAuthority =
            concurrencyPrimitiveRows
            <> HirPrimitiveAuthority.concurrencyPrimitives program.PrimitiveAuthority

        let bodyRuntimeLinkRows =
            [ yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role))
              yield!
                  allBodies
                  |> List.choose (fun body -> body.RuntimeLinkRole |> Option.map (fun role -> body.FunctionId, role)) ]
            |> Map.ofList

        let runtimeLinkRows =
            [ yield! bodyRuntimeLinkRows |> Map.toList
              yield!
                  program.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role)) ]
            |> Map.ofList
            |> fun rows ->
                program.FunctionApplications
                |> List.fold
                    (fun rows application ->
                        Map.tryFind application.TemplateFunctionId bodyRuntimeLinkRows
                        |> Option.map (fun role -> Map.add application.FunctionId role rows)
                        |> Option.defaultValue rows)
                    rows

        let invalidRuntimeLinkAuthority =
            runtimeLinkRows <> HirPrimitiveAuthority.runtimeLinks program.PrimitiveAuthority

        let cExports = program.CExports |> Map.ofList

        let invalidCExportAuthority =
            cExports.Count <> program.CExports.Length
            || cExports <> HirPrimitiveAuthority.cExports program.PrimitiveAuthority

        let primitiveTemplateIds =
            program.FunctionTemplates |> List.map _.Body.FunctionId |> Set.ofList

        let primitiveApplicationIds =
            program.FunctionApplications
            |> List.choose (fun application ->
                if primitiveTemplateIds.Contains application.TemplateFunctionId then
                    Some application.FunctionId
                else
                    None)
            |> Set.ofList

        let primitiveGenericArities =
            let templateArities =
                program.FunctionTemplates
                |> List.map (fun template -> template.Body.FunctionId, template.Parameters.Length)
                |> Map.ofList

            program.FunctionApplications
            |> List.fold
                (fun arities application ->
                    Map.tryFind application.TemplateFunctionId templateArities
                    |> Option.map (fun arity -> Map.add application.FunctionId arity arities)
                    |> Option.defaultValue arities)
                templateArities

        let invalidConcurrencyPrimitiveShape =
            let runtimeHostRoles = HirPrimitiveAuthority.runtimeHosts program.PrimitiveAuthority

            let bodyShape (body: HirBody) =
                let direct =
                    body.CompilerPrimitive.IsNone
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && not (cExports.ContainsKey body.FunctionId)

                match body.ConcurrencyPrimitive with
                | Some RuntimeHostEntry ->
                    body.CompilerPrimitive.IsNone
                    && runtimeHostRoles.ContainsKey body.FunctionId
                    && primitiveTemplateIds.Contains body.FunctionId
                    && body.OwnerTypeId.IsSome
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && not (cExports.ContainsKey body.FunctionId)
                | Some RuntimeScopeSpawn ->
                    direct
                    && primitiveTemplateIds.Contains body.FunctionId
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Change; Take ]
                | Some MutexAcquire
                | Some MutexScopedAcquire
                | Some RwLockReadAcquire
                | Some RwLockWriteAcquire
                | Some RwLockScopedReadAcquire
                | Some RwLockScopedWriteAcquire ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters
                        |> List.tryHead
                        |> Option.exists (fun parameter -> parameter.Mode = Change))
                | Some LockGuardRelease ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Take ]
                    && body.ResultType = builtins.Unit
                    && body.FailureType.IsNone
                | Some RetainedCallbackStart ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Take; Look ]
                | Some RetainedCallbackFinish ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && (body.Parameters |> List.map _.Mode) = [ Take ]
                    && (not body.IsCleanup
                        || (body.ResultType = builtins.Unit && body.FailureType.IsNone))
                | Some StructuredCallbackScope ->
                    direct
                    && primitiveTemplateIds.Contains body.FunctionId
                    && body.OwnerTypeId.IsNone
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Look; Take; Take; Look ]
                | Some StructuredChildStart ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Change; Take ]
                | None -> true

            let importedShape (function': HirImportedFunction) =
                match function'.ConcurrencyPrimitive with
                | Some RetainedCallbackStart ->
                    function'.OwnerTypeId.IsSome
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.ParameterModes = [ Take; Look ]
                | Some RetainedCallbackFinish ->
                    function'.OwnerTypeId.IsSome
                    && function'.HasReceiver
                    && function'.ParameterModes = [ Take ]
                    && (not function'.IsCleanup
                        || (function'.ResultType = builtins.Unit && function'.FailureType.IsNone))
                | Some StructuredCallbackScope ->
                    function'.OwnerTypeId.IsNone
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.ParameterModes = [ Look; Take; Take; Look ]
                | Some StructuredChildStart ->
                    function'.OwnerTypeId.IsSome
                    && function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.ParameterModes = [ Change; Take ]
                | Some _ -> function'.OwnerTypeId.IsSome && function'.HasReceiver
                | None -> true

            (allBodies |> List.exists (bodyShape >> not))
            || (program.ImportedFunctions |> List.exists (importedShape >> not))

        let invalidRuntimeLinkShape =
            let bodyShape (body: HirBody) =
                match body.RuntimeLinkRole with
                | None -> true
                | Some ForeignThreadStartSupport ->
                    body.CompilerPrimitive.IsNone
                    && body.ConcurrencyPrimitive.IsNone
                    && not (primitiveTemplateIds.Contains body.FunctionId)
                    && body.OwnerTypeId.IsNone
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && body.FailureType.IsNone
                    && (body.Parameters |> List.map _.Mode) = [ Look; Look ]
                    && not (cExports.ContainsKey body.FunctionId)
                | Some ForeignThreadJoinSupport ->
                    body.CompilerPrimitive.IsNone
                    && body.ConcurrencyPrimitive.IsNone
                    && not (primitiveTemplateIds.Contains body.FunctionId)
                    && body.OwnerTypeId.IsNone
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && body.FailureType.IsNone
                    && body.ResultType = builtins.Bool
                    && (body.Parameters |> List.map _.Mode) = [ Take ]
                    && not (cExports.ContainsKey body.FunctionId)

            let importedShape (function': HirImportedFunction) =
                match function'.RuntimeLinkRole with
                | None -> true
                | Some ForeignThreadStartSupport ->
                    function'.Ffi.IsNone
                    && function'.ConcurrencyPrimitive.IsNone
                    && function'.OwnerTypeId.IsNone
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.Execution = Direct
                    && function'.FailureType.IsNone
                    && function'.ParameterModes = [ Look; Look ]
                | Some ForeignThreadJoinSupport ->
                    function'.Ffi.IsNone
                    && function'.ConcurrencyPrimitive.IsNone
                    && function'.OwnerTypeId.IsNone
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.Execution = Direct
                    && function'.FailureType.IsNone
                    && function'.ResultType = builtins.Bool
                    && function'.ParameterModes = [ Take ]

            (allBodies |> List.exists (bodyShape >> not))
            || (program.ImportedFunctions |> List.exists (importedShape >> not))

        let invalidCExportContract =
            program.CExports
            |> List.exists (fun (functionId, _) ->
                allBodies
                |> List.tryFind (fun body -> body.FunctionId = functionId)
                |> Option.exists (fun body ->
                    body.ActualExecution <> Direct
                    || body.CompilerPrimitive.IsSome
                    || body.ConcurrencyPrimitive.IsSome))

        let functions =
            (allBodies |> List.map _.FunctionId)
            @ (program.FunctionApplications |> List.map _.FunctionId)
            @ (program.ImportedFunctions |> List.map _.FunctionId)
            @ (program.Interfaces
               |> List.collect (fun interface' -> interface'.Methods |> List.map _.FunctionId))
            |> Set.ofList

        let templates =
            program.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            program.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            program.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let constructors =
            program.TypeConstructors
            |> List.map (fun constructor -> constructor.TypeId, constructor)
            |> Map.ofList

        let constructorParameters =
            [ yield! program.TypeTemplates |> List.collect _.Parameters
              yield!
                  program.TypeAliases
                  |> List.collect (fun alias ->
                      alias.Parameters
                      |> List.map (fun parameter ->
                          { TypeId = parameter.TypeId
                            Kind = parameter.Kind }))
              yield! program.FunctionTemplates |> List.collect _.Parameters
              yield! program.Conformances |> List.collect _.Parameters
              yield!
                  program.Interfaces
                  |> List.collect (fun interface' ->
                      { TypeId = interface'.SelfTypeId
                        Kind = interface'.SelfKind }
                      :: (interface'.Parameters
                          @ (interface'.AssociatedConstructors |> List.map fst)
                          @ (interface'.Methods |> List.collect _.Parameters))) ]
            |> List.choose (fun parameter ->
                match parameter.Kind with
                | ConstructorKind arity -> Some(parameter.TypeId, arity)
                | _ -> None)
            |> Map.ofList

        let fixedArrays =
            program.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            program.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let associatedSlots =
            program.Interfaces
            |> List.collect (fun interface' ->
                interface'.AssociatedTypes
                |> List.mapi (fun index (slot, _) -> slot, (interface', index)))
            |> Map.ofList

        let associatedConstraints =
            (program.FunctionTemplates
             |> List.collect _.Constraints
             |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            @ (program.Conformances
               |> List.collect _.Constraints
               |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            |> Set.ofList

        let declaredRuntimeTypes = program.Types |> List.map _.TypeId |> Set.ofList

        let validApplicationMetadata =
            let validMapping expected mappings =
                List.length mappings = List.length expected
                && (mappings |> List.map fst |> Set.ofList) = (expected |> Set.ofList)
                && (mappings |> List.map snd |> Set.ofList |> Set.count) = List.length mappings

            constructors.Count = program.TypeConstructors.Length
            && (program.TypeConstructors
                |> List.forall (fun constructor ->
                    constructor.HoleCount > 0
                    && not (Map.containsKey constructor.TemplateTypeId associatedSlots)
                    && constructor.HoleCount = Hkt.constructorArity constructor.Arguments))
            && templates.Count = program.TypeTemplates.Length
            && applications.Count = program.TypeApplications.Length
            && applicationsByKey.Count = program.TypeApplications.Length
            && (program.TypeApplications
                |> List.forall (fun application ->
                    match Map.tryFind application.TemplateTypeId templates with
                    | None when Map.containsKey application.TemplateTypeId associatedSlots ->
                        let interface', _ = associatedSlots[application.TemplateTypeId]

                        application.Arguments.Length = interface'.Parameters.Length + 1
                        && not application.Concrete
                        && not (declaredRuntimeTypes.Contains application.TypeId)
                        && application.FieldIds.IsEmpty
                        && application.CaseIds.IsEmpty
                        && associatedConstraints.Contains(
                            application.Arguments.Head,
                            interface'.InterfaceId,
                            application.Arguments.Tail
                        )
                    | None when Map.containsKey application.TemplateTypeId constructorParameters ->
                        application.Arguments.Length = constructorParameters[application.TemplateTypeId]
                        && application.FieldIds.IsEmpty
                        && application.CaseIds.IsEmpty
                    | None when application.TemplateTypeId = builtins.Box ->
                        application.Arguments.Length = 1
                        && application.Arguments.Head <> builtins.Allocator
                        && (Map.tryFind application.Arguments.Head applications
                            |> Option.exists (fun nested -> nested.TemplateTypeId = builtins.Box)
                            |> not)
                        && application.FieldIds.IsEmpty
                        && application.CaseIds.IsEmpty
                    | None when
                        application.TemplateTypeId = builtins.View
                        || application.TemplateTypeId = builtins.MutView
                        || application.TemplateTypeId = builtins.Span
                        || application.TemplateTypeId = builtins.MutableSpan
                        || application.TemplateTypeId = builtins.List
                        || application.TemplateTypeId = builtins.SmallListIterator
                        || application.TemplateTypeId = builtins.OwnedArray
                        || application.TemplateTypeId = builtins.Shared
                        || application.TemplateTypeId = builtins.Weak
                        || application.TemplateTypeId = builtins.Atomic
                        || application.TemplateTypeId = builtins.Ptr
                        || application.TemplateTypeId = builtins.MutPtr
                        || application.TemplateTypeId = builtins.NullablePtr
                        || application.TemplateTypeId = builtins.NullableMutPtr
                        || application.TemplateTypeId = builtins.Out
                        || application.TemplateTypeId = builtins.OutPtr
                        || application.TemplateTypeId = builtins.Uninit
                        ->
                        application.Arguments.Length = 1
                        && application.FieldIds.IsEmpty
                        && application.CaseIds.IsEmpty
                    | None when application.TemplateTypeId = builtins.SmallList ->
                        application.Arguments.Length = 2
                        && (Map.tryFind application.Arguments[1] fixedArrays
                            |> Option.exists (fun storage -> storage.ElementTypeId = application.Arguments[0]))
                        && application.FieldIds.IsEmpty
                        && application.CaseIds.IsEmpty
                    | None -> false
                    | Some template ->
                        let fields =
                            template.Definition.Fields
                            @ (template.Definition.Cases |> List.collect _.Fields)
                            |> List.map _.FieldId

                        application.Arguments.Length = template.Parameters.Length
                        && not (List.contains builtins.Allocator application.Arguments)
                        && (application.Arguments
                            |> List.exists (fun typeId ->
                                Map.tryFind typeId applications
                                |> Option.exists (fun nested -> nested.TemplateTypeId = builtins.Box))
                            |> not)
                        && validMapping fields application.FieldIds
                        && validMapping (template.Definition.Cases |> List.map _.CaseId) application.CaseIds))

        let callableTypesById =
            program.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let callableTypesByShape =
            callableTypesById
            |> Map.toList
            |> List.map (fun (typeId, contract) -> contract, typeId)
            |> Map.ofList

        let tupleTypesById =
            program.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        let tupleTypesByShape =
            tupleTypesById
            |> Map.toList
            |> List.map (fun (typeId, elements) -> elements, typeId)
            |> Map.ofList

        let selectExactConformanceIn
            (typeDefinitions: Map<TypeId, HirTypeDefinition>)
            available
            (subject: TypeId)
            (interfaceId: InterfaceId)
            (interfaceArguments: TypeId list)
            =
            let matchConformance subject interfaceId (interfaceArguments: TypeId list) (conformance: HirConformance) =
                let parameters = conformance.Parameters |> List.map _.TypeId |> Set.ofList

                let rec matchType visiting bindings expected found =
                    if parameters.Contains expected then
                        match Map.tryFind expected bindings with
                        | Some bound when bound = found -> Some bindings
                        | Some _ -> None
                        | None -> Some(Map.add expected found bindings)
                    elif expected = found then
                        Some bindings
                    elif Set.contains (expected, found) visiting then
                        Some bindings
                    else
                        let visiting = Set.add (expected, found) visiting

                        match
                            Map.tryFind expected constructors,
                            Map.tryFind found constructors,
                            Map.tryFind expected applications,
                            Map.tryFind found applications
                        with
                        | Some left, Some right, _, _ when
                            left.TemplateTypeId = right.TemplateTypeId
                            && left.Arguments.Length = right.Arguments.Length
                            ->
                            List.zip left.Arguments right.Arguments
                            |> List.fold
                                (fun state (left, right) ->
                                    state
                                    |> Option.bind (fun current ->
                                        match left, right with
                                        | None, None -> Some current
                                        | Some left, Some right -> matchType visiting current left right
                                        | _ -> None))
                                (Some bindings)
                        | _, _, Some left, Some right when
                            left.TemplateTypeId = right.TemplateTypeId
                            && left.Arguments.Length = right.Arguments.Length
                            ->
                            List.zip left.Arguments right.Arguments
                            |> List.fold
                                (fun state (left, right) ->
                                    state |> Option.bind (fun current -> matchType visiting current left right))
                                (Some bindings)
                        | _ ->
                            match Map.tryFind expected typeDefinitions, Map.tryFind found typeDefinitions with
                            | Some { Kind = HirTuple left }, Some { Kind = HirTuple right } when
                                left.Length = right.Length
                                ->
                                List.zip left right
                                |> List.fold
                                    (fun state (left, right) ->
                                        state |> Option.bind (fun current -> matchType visiting current left right))
                                    (Some bindings)
                            | Some { Kind = HirCallable left }, Some { Kind = HirCallable right } when
                                left.UnsafeCallerObligation = right.UnsafeCallerObligation
                                && left.Scoped = right.Scoped
                                && left.Escaping = right.Escaping
                                && left.NoAlloc = right.NoAlloc
                                && left.NonBlocking = right.NonBlocking
                                && left.Effects = right.Effects
                                && left.Blocking = right.Blocking
                                && left.NoPanic = right.NoPanic
                                && left.NoTrap = right.NoTrap
                                && left.Invocation = right.Invocation
                                && left.ParameterModes = right.ParameterModes
                                && left.Execution = right.Execution
                                && left.ParameterTypes.Length = right.ParameterTypes.Length
                                ->
                                (Some bindings,
                                 (left.ResultType, right.ResultType)
                                 :: List.zip left.ParameterTypes right.ParameterTypes)
                                ||> List.fold (fun state (left, right) ->
                                    state |> Option.bind (fun current -> matchType visiting current left right))
                                |> Option.bind (fun current ->
                                    match left.FailureType, right.FailureType with
                                    | None, None -> Some current
                                    | Some left, Some right -> matchType visiting current left right
                                    | _ -> None)
                            | _ ->
                                match Map.tryFind expected fixedArrays, Map.tryFind found fixedArrays with
                                | Some(left: HirFixedArray), Some(right: HirFixedArray) when left.Length = right.Length ->
                                    matchType visiting bindings left.ElementTypeId right.ElementTypeId
                                | _ -> None

                if
                    conformance.InterfaceId <> interfaceId
                    || conformance.InterfaceArguments.Length <> interfaceArguments.Length
                then
                    None
                else
                    (Some Map.empty,
                     (conformance.TargetTypeId, subject)
                     :: List.zip conformance.InterfaceArguments interfaceArguments)
                    ||> List.fold (fun state (expected, found) ->
                        state
                        |> Option.bind (fun bindings -> matchType Set.empty bindings expected found))
                    |> Option.filter (fun bindings ->
                        parameters |> Set.forall (fun parameter -> Map.containsKey parameter bindings))

            let requirements bindings (constraints: HirConstraint list) =
                constraints
                |> List.map (fun value ->
                    Map.tryFind value.Subject bindings |> Option.defaultValue value.Subject,
                    value.InterfaceId,
                    value.Arguments
                    |> List.map (fun typeId -> Map.tryFind typeId bindings |> Option.defaultValue typeId))

            let prerequisitesSatisfied bindings constraints =
                let candidates (subject, requiredInterface, arguments) =
                    program.Conformances
                    |> List.choose (fun candidate ->
                        matchConformance subject requiredInterface arguments candidate
                        |> Option.map (fun bindings ->
                            candidate.ConformanceId,
                            candidate.ParentConformanceId,
                            requirements bindings candidate.Constraints))

                Specialization.provesPrerequisites
                    (fun requirement -> List.contains requirement available)
                    candidates
                    (requirements bindings constraints)

            let matching =
                program.Conformances
                |> List.choose (fun conformance ->
                    matchConformance subject interfaceId interfaceArguments conformance
                    |> Option.filter (fun bindings -> prerequisitesSatisfied bindings conformance.Constraints)
                    |> Option.map (fun bindings -> conformance, bindings))

            let matchingById =
                matching
                |> List.map (fun (conformance, bindings) -> conformance.ConformanceId, (conformance, bindings))
                |> Map.ofList

            Specialization.selectMostSpecific
                (fun conformanceId ->
                    Map.tryFind conformanceId matchingById
                    |> Option.bind (fst >> _.ParentConformanceId))
                (matchingById |> Map.keys |> Seq.toList)
            |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)

        let activeAssociatedSubstitutions =
            System.Collections.Generic.HashSet<TypeId * TypeId list>()

        let declaredTypeDefinitions =
            program.Types @ (program.TypeTemplates |> List.map _.Definition)
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rec substitute (substitution: Map<TypeId, TypeId>) (root: TypeId) =
            let resolved = System.Collections.Generic.Dictionary<TypeId, TypeId>()
            let active = System.Collections.Generic.HashSet<TypeId>()
            let pending = System.Collections.Generic.Stack<TypeId * bool>()
            pending.Push(root, false)

            let value typeId =
                match resolved.TryGetValue typeId with
                | true, replacement -> replacement
                | false, _ -> typeId

            while pending.Count > 0 do
                let typeId, expanded = pending.Pop()

                match Map.tryFind typeId substitution with
                | Some replacement -> resolved[typeId] <- replacement
                | None when resolved.ContainsKey typeId -> ()
                | None when expanded ->
                    active.Remove typeId |> ignore

                    match Map.tryFind typeId tupleTypesById, Map.tryFind typeId callableTypesById with
                    | Some elements, _ ->
                        let replacement = elements |> List.map value

                        resolved[typeId] <-
                            if replacement = elements then
                                typeId
                            else
                                Map.tryFind replacement tupleTypesByShape |> Option.defaultValue typeId
                    | _, Some original ->
                        let replacement =
                            { original with
                                ParameterTypes = original.ParameterTypes |> List.map value
                                ResultType = value original.ResultType
                                FailureType = original.FailureType |> Option.map value }

                        resolved[typeId] <-
                            if replacement = original then
                                typeId
                            else
                                Map.tryFind replacement callableTypesByShape |> Option.defaultValue typeId
                    | _ ->
                        match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                        | None, None -> resolved[typeId] <- typeId
                        | None, Some array ->
                            let element = value array.ElementTypeId

                            resolved[typeId] <-
                                if element = array.ElementTypeId then
                                    typeId
                                else
                                    Map.tryFind (element, array.Length) fixedArraysByKey
                                    |> Option.defaultValue typeId
                        | Some application, _ ->
                            let template = value application.TemplateTypeId
                            let arguments = application.Arguments |> List.map value

                            let template, arguments =
                                match Map.tryFind template constructors with
                                | Some constructor ->
                                    match Hkt.apply arguments constructor with
                                    | Ok applied -> constructor.TemplateTypeId, applied |> List.map value
                                    | Error _ -> template, arguments
                                | None -> template, arguments

                            let associated =
                                match Map.tryFind template associatedSlots, arguments with
                                | Some(interface', index), subject :: interfaceArguments when
                                    activeAssociatedSubstitutions.Add(template, arguments)
                                    ->
                                    try
                                        selectExactConformanceIn
                                            declaredTypeDefinitions
                                            []
                                            subject
                                            interface'.InterfaceId
                                            interfaceArguments
                                        |> Option.bind (fun (conformance, bindings) ->
                                            conformance.AssociatedTypes
                                            |> List.tryItem index
                                            |> Option.map (substitute bindings))
                                    finally
                                        activeAssociatedSubstitutions.Remove(template, arguments) |> ignore
                                | _ -> None

                            resolved[typeId] <-
                                if associated.IsSome then
                                    associated.Value
                                elif template = application.TemplateTypeId && arguments = application.Arguments then
                                    typeId
                                else
                                    applicationsByKey
                                    |> Map.tryFind (template, arguments)
                                    |> Option.map _.TypeId
                                    |> Option.defaultValue typeId
                | None when active.Add typeId ->
                    pending.Push(typeId, true)

                    match Map.tryFind typeId tupleTypesById, Map.tryFind typeId callableTypesById with
                    | Some elements, _ ->
                        elements
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | _, Some contract ->
                        (contract.ParameterTypes
                         @ [ contract.ResultType ]
                         @ (contract.FailureType |> Option.toList))
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | _ ->
                        match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                        | Some application, _ ->
                            (application.TemplateTypeId :: application.Arguments)
                            |> List.rev
                            |> List.iter (fun dependency -> pending.Push(dependency, false))
                        | None, Some array -> pending.Push(array.ElementTypeId, false)
                        | _ -> ()
                | None -> resolved[typeId] <- typeId

            value root

        let materializedApplications =
            (if validApplicationMetadata then
                 program.TypeApplications
             else
                 [])
            |> List.choose (fun application ->
                let builtin =
                    if application.TemplateTypeId = builtins.Box && application.Arguments.Length = 1 then
                        Some("Box", HirBox application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.View && application.Arguments.Length = 1 then
                        Some("View", HirView application.Arguments.Head, false)
                    elif
                        application.TemplateTypeId = builtins.MutView
                        && application.Arguments.Length = 1
                    then
                        Some("MutView", HirMutView application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.Span && application.Arguments.Length = 1 then
                        Some("Span", HirSpan application.Arguments.Head, false)
                    elif
                        application.TemplateTypeId = builtins.MutableSpan
                        && application.Arguments.Length = 1
                    then
                        Some("MutableSpan", HirMutableSpan application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.List && application.Arguments.Length = 1 then
                        Some("List", HirList application.Arguments.Head, true)
                    elif
                        application.TemplateTypeId = builtins.SmallListIterator
                        && application.Arguments.Length = 1
                    then
                        Some("<SmallList.IntoIter>", HirSmallListIterator application.Arguments.Head, true)
                    elif
                        application.TemplateTypeId = builtins.OwnedArray
                        && application.Arguments.Length = 1
                    then
                        Some("OwnedArray", HirOwnedArray application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.Shared && application.Arguments.Length = 1 then
                        Some("Shared", HirShared application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.Weak && application.Arguments.Length = 1 then
                        Some("Weak", HirWeak application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.Atomic && application.Arguments.Length = 1 then
                        Some("Atomic", HirAtomic application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.Ptr && application.Arguments.Length = 1 then
                        Some("Ptr", HirRawPointer(ReadPointer, application.Arguments.Head), false)
                    elif application.TemplateTypeId = builtins.MutPtr && application.Arguments.Length = 1 then
                        Some("MutPtr", HirRawPointer(MutablePointer, application.Arguments.Head), false)
                    elif
                        application.TemplateTypeId = builtins.NullablePtr
                        && application.Arguments.Length = 1
                    then
                        Some("NullablePtr", HirRawPointer(NullableReadPointer, application.Arguments.Head), false)
                    elif
                        application.TemplateTypeId = builtins.NullableMutPtr
                        && application.Arguments.Length = 1
                    then
                        Some(
                            "NullableMutPtr",
                            HirRawPointer(NullableMutablePointer, application.Arguments.Head),
                            false
                        )
                    elif application.TemplateTypeId = builtins.Out && application.Arguments.Length = 1 then
                        Some("Out", HirRawPointer(OutValue, application.Arguments.Head), true)
                    elif application.TemplateTypeId = builtins.OutPtr && application.Arguments.Length = 1 then
                        Some("OutPtr", HirRawPointer(OutPointer, application.Arguments.Head), true)
                    elif application.TemplateTypeId = builtins.Uninit && application.Arguments.Length = 1 then
                        Some("Uninit", HirRawPointer(Uninitialized, application.Arguments.Head), true)
                    elif
                        application.TemplateTypeId = builtins.SmallList
                        && application.Arguments.Length = 2
                    then
                        program.FixedArrays
                        |> List.tryFind (fun array -> array.TypeId = application.Arguments[1])
                        |> Option.map (fun storage ->
                            "SmallList", HirSmallList(application.Arguments[0], storage.TypeId, storage.Length), true)
                    else
                        None

                if builtin.IsSome then
                    let name, kind, moveOnly = builtin.Value

                    Some
                        { TypeId = application.TypeId
                          Name = name
                          Kind = kind
                          Representation = None
                          MoveOnlyRoot = moveOnly
                          MustDropRoot =
                            match kind with
                            | HirShared _
                            | HirWeak _ -> true
                            | _ -> false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = [] }
                else
                    templates
                    |> Map.tryFind application.TemplateTypeId
                    |> Option.map (fun template ->
                        let substitution =
                            List.zip template.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        let fieldIds = application.FieldIds |> Map.ofList
                        let caseIds = application.CaseIds |> Map.ofList

                        let lowerField (field: HirFieldDefinition) =
                            { field with
                                FieldId = fieldIds[field.FieldId]
                                Type = substitute substitution field.Type }

                        let definition =
                            { template.Definition with
                                TypeId = application.TypeId
                                Kind =
                                    match template.Definition.Kind with
                                    | HirOpaque representation -> HirOpaque(substitute substitution representation)
                                    | kind -> kind
                                Fields = template.Definition.Fields |> List.map lowerField
                                Cases =
                                    template.Definition.Cases
                                    |> List.map (fun case ->
                                        { case with
                                            CaseId = caseIds[case.CaseId]
                                            Fields = case.Fields |> List.map lowerField }) }

                        let definition =
                            match definition.Kind with
                            | HirCallable contract ->
                                { definition with
                                    MoveOnlyRoot = contract.Invocation = Take }
                            | _ -> definition

                        program.Types
                        |> List.tryFind (fun value -> value.TypeId = application.TypeId)
                        |> Option.map (fun value ->
                            { definition with
                                MoveOnlyRoot = value.MoveOnlyRoot
                                MustDropRoot = value.MustDropRoot
                                NoSendRoot = value.NoSendRoot
                                NoSuspendRoot = value.NoSuspendRoot })
                        |> Option.defaultValue definition))

        let rawProgramTypes = program.Types @ materializedApplications

        let rawTypeDefinitions =
            rawProgramTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rawTypeIds = Seq.append rawTypeDefinitions.Keys fixedArrays.Keys

        let structuralChildren (definitions: Map<TypeId, HirTypeDefinition>) typeId =
            match Map.tryFind typeId definitions with
            | Some { Kind = HirSmallList(payload, _, _) } -> [ payload ]
            | Some definition ->
                definition.Fields @ (definition.Cases |> List.collect _.Fields)
                |> List.map _.Type
            | None when fixedArrays.ContainsKey typeId && fixedArrays[typeId].Length <> 0UL ->
                [ fixedArrays[typeId].ElementTypeId ]
            | None -> []

        let moveOnlyTypes =
            SemanticTypeGraph.typesReaching
                rawTypeIds
                (structuralChildren rawTypeDefinitions)
                (rawProgramTypes
                 |> Seq.choose (fun definition ->
                     if
                         definition.MoveOnlyRoot
                         || (match definition.Kind with
                             | HirBox _
                             | HirMutView _
                             | HirMutableSpan _
                             | HirList _
                             | HirOwnedArray _ -> true
                             | HirCallable contract -> contract.Invocation = Take
                             | _ -> false)
                     then
                         Some definition.TypeId
                     else
                         None))

        let programTypes =
            rawProgramTypes
            |> List.map (fun definition ->
                if definition.MoveOnlyRoot || not (moveOnlyTypes.Contains definition.TypeId) then
                    definition
                else
                    { definition with MoveOnlyRoot = true })

        let typeDefinitions =
            programTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let selectExactConformance = selectExactConformanceIn typeDefinitions []

        let validCompilerPrimitiveContract primitive (body: HirBody) =
            let bodyPresenceValid =
                Map.tryFind body.FunctionId (HirPrimitiveAuthority.bodyPresence program.PrimitiveAuthority)
                |> Option.exists ((=) (not body.Statements.IsEmpty))

            let validate =
                match primitive with
                | SuspendExecution -> CompilerPrimitiveContract.validSuspendExecution builtins.I32
                | ProcessArgumentCount
                | ProcessArgument ->
                    CompilerPrimitiveContract.validProcessArguments primitive builtins.USize (fun typeId ->
                        programTypes
                        |> List.exists (fun definition ->
                            definition.TypeId = typeId
                            && match definition.Kind with
                               | HirSpan element -> element = builtins.U8 || element = builtins.U16
                               | _ -> false))

            validate
                { GenericArity =
                    if primitiveTemplateIds.Contains body.FunctionId then
                        1
                    else
                        0
                  OwnerType = body.OwnerTypeId
                  IsCleanup = body.IsCleanup
                  HasReceiver = body.HasReceiver
                  UnsafeCallerObligation = body.UnsafeCallerObligation
                  CExported = cExports.ContainsKey body.FunctionId
                  ParameterRoles = body.Parameters |> List.map _.Role
                  ParameterModes = body.Parameters |> List.map _.Mode
                  ParameterTypes = body.Parameters |> List.map _.Type
                  ResultType = body.ResultType
                  FailureType = body.FailureType
                  Pure = body.Pure
                  NoAlloc = body.NoAlloc
                  NonBlocking = body.NonBlocking
                  Effects = body.Effects
                  Blocking = body.Blocking
                  ActualExecution = body.ActualExecution
                  PublishedExecution = body.PublishedExecution
                  HasBody = bodyPresenceValid }

        let invalidPrimitiveShape =
            allBodies
            |> List.exists (fun body ->
                match body.CompilerPrimitive with
                | Some primitive -> not (validCompilerPrimitiveContract primitive body)
                | None -> false)

        let typeIds =
            Seq.append typeDefinitions.Keys fixedArrays.Keys
            |> Set.ofSeq
            |> Set.add builtins.StringView

        let relationChildren = structuralChildren typeDefinitions

        let viewTypes =
            SemanticTypeGraph.typesReaching
                typeIds
                relationChildren
                (seq {
                    yield builtins.StringView

                    for definition in programTypes do
                        if
                            definition.Kind = HirViewStruct
                            || (match definition.Kind with
                                | HirView _
                                | HirMutView _
                                | HirSpan _
                                | HirMutableSpan _ -> true
                                | _ -> false)
                            || (relationChildren definition.TypeId |> List.contains builtins.StringView)
                        then
                            yield definition.TypeId
                })

        let carriesView _ typeId =
            typeId = builtins.StringView || viewTypes.Contains typeId

        let relationTypes =
            SemanticTypeGraph.typesReaching
                typeIds
                (fun typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = HirOwnedArray payload } -> [ payload ]
                    | _ -> relationChildren typeId)
                (seq {
                    yield! viewTypes

                    for definition in programTypes do
                        match definition.Kind with
                        | HirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer), _) ->
                            yield definition.TypeId
                        | _ -> ()
                })

        let mayCarryRelation _ typeId = relationTypes.Contains typeId

        let fieldNames =
            programTypes
            |> List.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> List.map (fun field -> field.FieldId, field.Name)
            |> Map.ofList

        let cases =
            programTypes
            |> List.collect _.Cases
            |> List.map (fun case -> case.CaseId, case)
            |> Map.ofList

        let mutable invalidInferredRelations = false
        let invalidInferredRelationDetails = ResizeArray<string>()

        let pinnedFunctions =
            (program.Bodies |> List.map (fun body -> body.FunctionId, body.Relations))
            @ (program.FunctionTemplates
               |> List.map (fun template -> template.Body.FunctionId, template.Body.Relations))
            |> List.choose (fun (functionId, relations) ->
                if (RelationDescriptor.relations relations).IsEmpty then
                    None
                else
                    Some functionId)
            |> Set.ofList

        let interfaceMethods =
            program.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let ffiFunctions =
            program.ImportedFunctions
            |> List.choose (fun function' -> function'.Ffi |> Option.map (fun _ -> function'.FunctionId))
            |> Set.ofList

        let functionApplicationsById =
            program.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        let callableRelations (current: HirProgram) =
            let declared =
                (current.Bodies
                 |> List.map (fun body -> body.FunctionId, (body.HasReceiver, body.Relations)))
                @ (current.FunctionTemplates
                   |> List.map (fun template ->
                       template.Body.FunctionId, (template.Body.HasReceiver, template.Body.Relations)))
                |> Map.ofList

            current.FunctionApplications
            |> List.fold
                (fun relations application ->
                    Map.tryFind application.TemplateFunctionId declared
                    |> Option.map (fun relation -> Map.add application.FunctionId relation relations)
                    |> Option.defaultValue relations)
                declared

        let implementationMethods = callableRelations program

        let conformanceRelations =
            program.Conformances
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.choose (fun (slot, implementation) ->
                    Map.tryFind slot interfaceMethods
                    |> Option.bind (fun (owner, _, method') ->
                        if owner <> conformance.InterfaceId then
                            None
                        else
                            RelationDescriptor.instantiateAssociated
                                conformance.AssociatedRelations
                                method'.RelationApplications
                                method'.Relations
                            |> Result.toOption
                            |> Option.map (fun relations -> implementation, relations))))
            |> Map.ofList

        let effectiveInterfaceMethod subject interfaceId interfaceArguments target =
            Map.tryFind target interfaceMethods
            |> Option.bind (fun (owner, _, _) ->
                if owner <> interfaceId then
                    None
                else
                    selectExactConformance subject interfaceId interfaceArguments
                    |> Option.bind (fun (conformance, _) ->
                        conformance.MethodBindings
                        |> List.tryFind (fst >> (=) target)
                        |> Option.bind (snd >> fun implementation -> Map.tryFind implementation implementationMethods)))

        let inferRelations final pinned directMethods (body: HirBody) =
            if not (mayCarryRelation Set.empty body.ResultType) then
                body
            else
                let offset = if body.HasReceiver then 1 else 0

                let rec boundaryType typeId path =
                    match path, Map.tryFind typeId typeDefinitions with
                    | [], _ -> Some typeId
                    | name :: rest, Some definition ->
                        match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                        | Some field -> boundaryType field.Type rest
                        | None ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                            |> Option.bind (fun case ->
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    boundaryType case.Fields.Head.Type fieldRest
                                | _ -> boundaryType case.Fields.Head.Type rest)
                    | _ -> None

                let boundaryRootType place =
                    match place.Root with
                    | ResultRoot -> Some body.ResultType
                    | ReceiverRoot when body.HasReceiver -> body.Parameters |> List.tryHead |> Option.map _.Type
                    | ParameterRoot index when index >= 0 ->
                        body.Parameters |> List.tryItem (index + offset) |> Option.map _.Type
                    | _ -> None

                let boundaryPlaceType place =
                    boundaryRootType place
                    |> Option.bind (fun typeId -> boundaryType typeId place.Path)

                let rec publicPath typeId path =
                    match path, Map.tryFind typeId typeDefinitions with
                    | [], _ -> []
                    | _, Some { Kind = HirOpaque _ } -> []
                    | name :: rest, Some definition ->
                        match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                        | Some field -> name :: publicPath field.Type rest
                        | None ->
                            match
                                definition.Cases
                                |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                            with
                            | Some case ->
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    name :: fieldName :: publicPath case.Fields.Head.Type fieldRest
                                | _ -> name :: publicPath case.Fields.Head.Type rest
                            | None -> path
                    | _ -> path

                let normalizePlace place =
                    boundaryRootType place
                    |> Option.map (fun typeId ->
                        { place with
                            Path = publicPath typeId place.Path })
                    |> Option.defaultValue place

                let opaqueBoundary place =
                    boundaryPlaceType place
                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirOpaque _ -> true
                        | _ -> false)

                let mutable origins =
                    body.Parameters
                    |> List.indexed
                    |> List.map (fun (index, parameter) ->
                        let root =
                            if body.HasReceiver && index = 0 then
                                ReceiverRoot
                            else
                                ParameterRoot(index - offset)

                        parameter.LocalId, ({ Root = root; Path = [] }, AccessOrigin parameter.Mode))
                    |> Map.ofList

                let mutable localFacts =
                    Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list>

                let rec origin (expression: HirExpression) =
                    match expression.Kind with
                    | HirLocal local ->
                        Map.tryFind local origins
                        |> Option.orElseWith (fun () ->
                            Map.tryFind local localFacts
                            |> Option.bind (function
                                | [ ({ Root = ResultRoot; Path = [] }, source) ] -> Some source
                                | _ -> None))
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary((HirPointerReinterpret | HirPointerNullable | HirAssumeNonNull), value) -> origin value
                    | HirUnary((HirStringAsBytes | HirMutableSpanAsSpan | HirSpanAsPointer | HirSpanUtf8View | HirListAsSpan | HirFixedArrayAsSpan | HirSmallListAsSpan),
                               value) -> origin value |> Option.map (fun (place, _) -> place, AccessOrigin Look)
                    | HirUnary((HirMutableSpanAsPointer | HirOwnedArrayAsPointer | HirListAsMutableSpan | HirListIntoIter | HirSmallListIntoIter | HirFixedArrayAsMutableSpan | HirSmallListAsMutableSpan),
                               value) -> origin value
                    | HirBinary(value,
                                (HirSpanPrefix | HirMutableSpanSplitAt | HirFixedArrayIndex | HirPointerOffset),
                                _)
                    | HirBinary(value, (HirSpanFromRaw _ | HirMutableSpanFromRaw _), _) -> origin value
                    | HirField(value, field) ->
                        origin value
                        |> Option.bind (fun (place, mode) ->
                            Map.tryFind field fieldNames
                            |> Option.map (fun name ->
                                let projectedPath =
                                    match opaqueBoundary place, Map.tryFind value.Type typeDefinitions with
                                    | true, _ -> place.Path
                                    | false, Some { Kind = HirOpaque _ }
                                    | false, Some { Kind = HirView _ }
                                    | false, Some { Kind = HirMutView _ } -> place.Path
                                    | _ -> place.Path @ [ name ]

                                let mode =
                                    match Map.tryFind expression.Type typeDefinitions with
                                    | Some { Kind = HirView _ }
                                    | Some { Kind = HirSpan _ } -> AccessOrigin Look
                                    | Some { Kind = HirMutView _ }
                                    | Some { Kind = HirMutableSpan _ } -> AccessOrigin Change
                                    | _ when
                                        mode <> AccessOrigin Take
                                        && mayCarryRelation Set.empty expression.Type
                                        && not (carriesView Set.empty expression.Type)
                                        ->
                                        BackingOrigin
                                    | _ -> mode

                                { place with Path = projectedPath }, mode))
                    | HirCall(targetFunction, _, _, arguments) ->
                        if mayCarryRelation Set.empty expression.Type then
                            Map.tryFind targetFunction directMethods
                            |> Option.bind (fun (hasReceiver, relations) -> callOrigin hasReceiver relations arguments)
                        else
                            None
                    | HirInterfaceCall(subject, interfaceId, targetFunction, _, _, arguments, interfaceArguments) ->
                        if mayCarryRelation Set.empty expression.Type then
                            effectiveInterfaceMethod subject interfaceId interfaceArguments targetFunction
                            |> Option.bind (fun (hasReceiver, relations) -> callOrigin hasReceiver relations arguments)
                        else
                            None
                    | _ -> None

                and callOrigin hasReceiver relations arguments =
                    let source =
                        InferredBorrowOrigin.resultOrigins relations
                        |> List.choose (function
                            | { Path = [] }, Some([ source ], kind) -> Some(source, kind)
                            | _ -> None)

                    match source with
                    | [ boundary, borrowMode ] ->
                        let index =
                            match boundary.Root with
                            | ReceiverRoot when hasReceiver -> Some 0
                            | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                            | _ -> None

                        index
                        |> Option.bind (fun index -> List.tryItem index arguments)
                        |> Option.bind origin
                        |> Option.map (fun (place, kind) ->
                            { place with
                                Path = place.Path @ boundary.Path },
                            (match kind, borrowMode with
                             | BackingOrigin, _ -> BackingOrigin
                             | _, mode -> mode))
                    | _ -> None

                let mutable ownedLocals = Set.empty
                let mutable deferredLocals = Set.empty

                let rec independent (expression: HirExpression) =
                    match expression.Kind with
                    | HirInt32Constant _
                    | HirInt64Constant _
                    | HirUnsignedConstant _
                    | HirStringConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant -> true
                    | HirUnary((HirProcessArgumentCount _ | HirProcessArgument _), _) -> true
                    | HirUnary((HirStringByteCount | HirSpanCount | HirMutableSpanCount | HirFixedArrayCount | HirListCount | HirListCapacity | HirListIsEmpty),
                               _) -> true
                    | HirUnary((HirPointerRead | HirPointerTake | HirOutTake | HirAssumeInit), _) -> true
                    | HirLocal local -> Set.contains local ownedLocals
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value) -> independent value
                    | HirField(value, _) -> independent value
                    | HirBinary(left, _, right) -> independent left && independent right
                    | HirProduct(_, fields) -> fields |> List.forall (snd >> independent)
                    | HirFixedArray values -> values |> List.forall independent
                    | HirFixedArrayRepeat(value, _) -> independent value
                    | HirSumCase(_, _, values) -> values |> List.forall independent
                    | _ -> false

                let rec deferred (expression: HirExpression) =
                    match expression.Kind with
                    | HirCall _
                    | HirCallableCall _
                    | HirInterfaceCall _ -> true
                    | HirLocal local -> Set.contains local deferredLocals
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirAwait(_, value) -> deferred value
                    | _ -> false

                let rec changesExpression (expression: HirExpression) =
                    match expression.Kind with
                    | HirPass(_, Change, _, _, _) -> true
                    | HirClosedThunk(_, values, _, _) -> values |> List.map snd |> List.exists changesExpression
                    | HirCall(_, _, _, values)
                    | HirBoxCreate(_, _, values)
                    | HirInterfaceCall(_, _, _, _, _, values, _)
                    | HirAtomicOperation(_, _, values)
                    | HirStructuredCallbackScope(_, values)
                    | HirSumCase(_, _, values) -> values |> List.exists changesExpression
                    | HirCallableCall(callable, _, _, values) ->
                        changesExpression callable || (values |> List.exists changesExpression)
                    | HirListReserve(receiver, additional, _) ->
                        changesExpression receiver || changesExpression additional
                    | HirListAdd(_, receiver, value, _, _, _, _) ->
                        changesExpression receiver || changesExpression value
                    | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                        changesExpression receiver || changesExpression index || changesExpression value
                    | HirTransfer(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _) -> changesExpression value
                    | HirBinary(left, _, right) -> changesExpression left || changesExpression right
                    | HirProduct(_, fields) -> fields |> List.exists (snd >> changesExpression)
                    | HirFixedArray values -> values |> List.exists changesExpression
                    | HirFixedArrayRepeat(value, _) -> changesExpression value
                    | HirMatch(subject, _, arms, _) ->
                        changesExpression subject
                        || (arms
                            |> List.exists (fun arm ->
                                (arm.Condition |> Option.exists changesExpression)
                                || changesExpression arm.Value))
                    | HirIs(value, _, _, _)
                    | HirFail(_, value, _, _)
                    | HirAttempt(value, _, _, _, _)
                    | HirTryResult(value, _, _, _, _, _, _, _)
                    | HirAwait(_, value) -> changesExpression value
                    | HirCatch(value, _, handler, _) -> changesExpression value || changesExpression handler
                    | HirInt32Constant _
                    | HirInt64Constant _
                    | HirUnsignedConstant _
                    | HirStringConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant
                    | HirFunctionAddress _
                    | HirLocal _
                    | HirPanic
                    | HirTrap -> false

                let rec changes statements =
                    statements
                    |> List.exists (function
                        | HirAssignment _
                        | HirFieldAssignment _ -> true
                        | HirLocalDeclaration(_, _, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _) -> changesExpression value
                        | HirIf(condition, yes, no, _) -> changesExpression condition || changes yes || changes no
                        | HirWhile(condition, body, _) -> changesExpression condition || changes body
                        | HirLoop(body, _)
                        | HirAwaitFor(body, _)
                        | HirBlock(body, _) -> changes body
                        | HirDefer(_, _, captures, _) -> captures |> List.exists (fun (_, mode, _, _) -> mode = Change)
                        | HirUse(_, _, _, value, _) -> changesExpression value
                        | HirBreak _
                        | HirContinue _ -> false)

                let mutable scalarOrigins = origins |> Map.map (fun _ source -> [ source ])
                let mutable scalarAliases = Map.empty<LocalId, HirExpression>

                let rec outcome (expression: HirExpression) =
                    let strict values =
                        values
                        |> List.fold
                            (fun (prefixSuccess, failure) value ->
                                let success, nestedFailure = outcome value
                                prefixSuccess && success, failure || (prefixSuccess && nestedFailure))
                            (true, false)

                    match expression.Kind with
                    | HirInt32Constant _
                    | HirInt64Constant _
                    | HirUnsignedConstant _
                    | HirStringConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant
                    | HirFunctionAddress _
                    | HirLocal _ -> true, false
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> strict
                    | HirPanic
                    | HirTrap -> false, false
                    | HirTransfer(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _)
                    | HirIs(value, _, _, _)
                    | HirAwait(_, value) -> outcome value
                    | HirBinary(left, _, right) -> strict [ left; right ]
                    | HirAtomicOperation(_, _, values) -> strict values
                    | HirStructuredCallbackScope(_, values) -> strict values
                    | HirProduct(_, fields) -> fields |> List.map snd |> strict
                    | HirFixedArray values -> strict values
                    | HirFixedArrayRepeat(value, _) -> outcome value
                    | HirSumCase(_, _, values) -> strict values
                    | HirCall(_, _, failure, values) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || (success && failure.IsSome)
                    | HirCallableCall(callable, _, failure, values) ->
                        let success, argumentFailure = strict (callable :: values)
                        success, argumentFailure || (success && failure.IsSome)
                    | HirInterfaceCall(_, _, _, _, failure, values, _) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || (success && failure.IsSome)
                    | HirBoxCreate(_, _, values) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || success
                    | HirListReserve(receiver, additional, _) ->
                        let success, argumentFailure = strict [ receiver; additional ]
                        success, argumentFailure || success
                    | HirListAdd(_, receiver, value, _, _, _, _) ->
                        let success, argumentFailure = strict [ receiver; value ]
                        success, argumentFailure || success
                    | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                        let success, argumentFailure = strict [ receiver; index; value ]
                        success, argumentFailure || success
                    | HirFail(_, value, _, _) ->
                        let success, nestedFailure = outcome value
                        false, nestedFailure || success
                    | HirMatch(subject, _, arms, _) ->
                        let subjectSuccess, subjectFailure = outcome subject

                        let armOutcomes =
                            arms
                            |> List.map (fun arm ->
                                match arm.Condition with
                                | Some condition ->
                                    let conditionSuccess, conditionFailure = outcome condition
                                    let valueSuccess, valueFailure = outcome arm.Value

                                    conditionSuccess && valueSuccess,
                                    conditionFailure || (conditionSuccess && valueFailure)
                                | None -> outcome arm.Value)

                        subjectSuccess && (armOutcomes |> List.exists fst),
                        subjectFailure || (subjectSuccess && (armOutcomes |> List.exists snd))
                    | HirCatch(value, _, handler, _) ->
                        let valueSuccess, valueFailure = outcome value
                        let handlerSuccess, handlerFailure = outcome handler
                        valueSuccess || (valueFailure && handlerSuccess), valueFailure && handlerFailure
                    | HirAttempt(value, _, _, _, _) ->
                        let success, failure = outcome value
                        success || failure, false
                    | HirTryResult(value, _, _, _, _, _, _, _) ->
                        let success, failure = outcome value
                        success, failure || success

                let armCanSucceed arm =
                    (arm.Condition |> Option.forall (fun condition -> outcome condition |> fst))
                    && (outcome arm.Value |> fst)

                let rec scalarOriginAt visiting path (expression: HirExpression) =
                    let nested value = scalarOriginAt visiting path value

                    let appendPath sources =
                        sources
                        |> List.map (fun (source, mode) ->
                            { source with
                                Path = source.Path @ path },
                            mode)

                    match expression.Kind with
                    | HirLocal local ->
                        Map.tryFind local scalarOrigins
                        |> Option.map appendPath
                        |> Option.orElseWith (fun () ->
                            if Set.contains local visiting then
                                None
                            else
                                Map.tryFind local scalarAliases
                                |> Option.bind (scalarOriginAt (Set.add local visiting) path))
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value) -> nested value
                    | HirField(value, field) ->
                        Map.tryFind field fieldNames
                        |> Option.bind (fun name ->
                            let path =
                                match Map.tryFind value.Type typeDefinitions with
                                | Some { Kind = HirView _ }
                                | Some { Kind = HirMutView _ } -> path
                                | _ -> name :: path

                            scalarOriginAt visiting path value)
                    | HirProduct(_, fields) ->
                        match path with
                        | name :: rest ->
                            fields
                            |> List.tryPick (fun (field, value) ->
                                if Map.tryFind field fieldNames = Some name then
                                    Some(scalarOriginAt visiting rest value)
                                else
                                    None)
                            |> Option.flatten
                        | [] -> origin expression |> Option.map (List.singleton >> appendPath)
                    | HirSumCase(_, caseId, values) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            match path with
                            | caseName :: rest when caseName = case.Name && case.Fields.Length = 1 ->
                                values |> List.tryHead |> Option.bind (scalarOriginAt visiting rest)
                            | caseName :: fieldName :: rest when caseName = case.Name ->
                                List.zip case.Fields values
                                |> List.tryPick (fun (field, value) ->
                                    if field.Name = fieldName then
                                        Some(scalarOriginAt visiting rest value)
                                    else
                                        None)
                                |> Option.flatten
                            | _ -> None)
                    | HirMatch(_, _, arms, _) ->
                        arms
                        |> List.filter armCanSucceed
                        |> List.map (fun arm -> scalarOriginAt visiting path arm.Value)
                        |> List.fold (Option.map2 (@)) (Some [])
                        |> Option.map (List.distinct >> List.sort)
                    | HirCatch(value, _, handler, _) ->
                        let valueSuccess, valueFailure = outcome value

                        match valueSuccess, valueFailure with
                        | true, true ->
                            Option.map2 (@) (scalarOriginAt visiting path value) (scalarOriginAt visiting path handler)
                            |> Option.map (List.distinct >> List.sort)
                        | true, false -> scalarOriginAt visiting path value
                        | false, true -> scalarOriginAt visiting path handler
                        | false, false -> None
                    | _ -> origin expression |> Option.map (List.singleton >> appendPath)

                let scalarOrigin = scalarOriginAt Set.empty []

                let projectFacts
                    (path: string list)
                    (values: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list)
                    =
                    values
                    |> List.choose (fun (target, (source, mode)) ->
                        let shared = min target.Path.Length path.Length

                        if List.take shared target.Path <> List.take shared path then
                            None
                        elif target.Path.Length <= path.Length then
                            Some(
                                { Root = ResultRoot; Path = [] },
                                ({ source with
                                    Path = source.Path @ (path |> List.skip target.Path.Length) },
                                 mode)
                            )
                        else
                            Some(
                                { Root = ResultRoot
                                  Path = target.Path |> List.skip path.Length },
                                (source, mode)
                            ))
                    |> List.distinct
                    |> List.sort

                let noSuccess expression = outcome expression |> fst |> not

                let rec facts (target: BoundaryPlace) (expression: HirExpression) =
                    match expression.Kind with
                    | HirPass(_, _, _, _, nested)
                    | HirTransfer(_, _, nested) -> facts target nested
                    | HirLocal local ->
                        match Map.tryFind local localFacts with
                        | Some values ->
                            values
                            |> List.map (fun (localTarget: BoundaryPlace, source) ->
                                { target with
                                    Path = target.Path @ localTarget.Path },
                                source)
                            |> Some
                        | None -> factsCore target expression
                    | _ -> factsCore target expression

                and factsCore (target: BoundaryPlace) (expression: HirExpression) =
                    match expression.Kind with
                    | _ when not (mayCarryRelation Set.empty expression.Type) -> Some []
                    | HirBoxCreate(_, _, [ _; _; _; initializer ]) when
                        Map.tryFind expression.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirOwnedArray _ -> true
                            | _ -> false)
                        ->
                        facts target initializer
                    | HirCall(targetFunction, _, _, arguments) ->
                        match
                            Map.tryFind targetFunction directMethods
                            |> Option.bind (fun (hasReceiver, relations) ->
                                callFacts target hasReceiver relations arguments)
                        with
                        | Some facts -> Some facts
                        | None when Set.contains targetFunction ffiFunctions -> Some []
                        | None when not (mayCarryRelation Set.empty expression.Type) -> Some []
                        | None -> None
                    | HirInterfaceCall(subject, interfaceId, targetFunction, _, _, arguments, interfaceArguments) ->
                        effectiveInterfaceMethod subject interfaceId interfaceArguments targetFunction
                        |> Option.bind (fun (hasReceiver, relations) ->
                            callFacts target hasReceiver relations arguments)
                    | _ ->
                        match origin expression with
                        | Some source when mayCarryRelation Set.empty expression.Type -> Some [ target, source ]
                        | Some _ -> Some []
                        | None when independent expression -> Some []
                        | None -> compositeFacts target expression

                and compositeFacts target (expression: HirExpression) =
                    match expression.Kind with
                    | HirUnary((HirPointerNullable | HirAssumeNonNull | HirPointerReinterpret), source)
                    | HirBinary(source, HirPointerOffset, _) -> facts target source
                    | HirOpaquePack(_, value) ->
                        facts { Root = ResultRoot; Path = [] } value
                        |> Option.map (List.map (fun (_, source) -> target, source))
                    | HirProduct(_, fields) ->
                        fields
                        |> List.fold
                            (fun state (field, value) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    Map.tryFind field fieldNames
                                    |> Option.bind (fun name ->
                                        let target =
                                            if opaqueBoundary target then
                                                target
                                            else
                                                { target with
                                                    Path = target.Path @ [ name ] }

                                        facts target value |> Option.map (fun nested -> accumulated @ nested))))
                            (Some [])
                    | HirFixedArray values ->
                        values
                        |> List.fold (fun state value -> Option.map2 (@) state (facts target value)) (Some [])
                    | HirFixedArrayRepeat(value, _) -> facts target value
                    | HirSumCase(_, caseId, values) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            List.zip case.Fields values
                            |> List.fold
                                (fun state (field, value) ->
                                    state
                                    |> Option.bind (fun accumulated ->
                                        let nestedPath =
                                            if case.Fields.Length = 1 then
                                                target.Path @ [ case.Name ]
                                            else
                                                target.Path @ [ case.Name; field.Name ]

                                        facts { target with Path = nestedPath } value
                                        |> Option.map (fun nested -> accumulated @ nested)))
                                (Some []))
                    | HirMatch(_, _, arms, _) ->
                        arms
                        |> List.filter armCanSucceed
                        |> List.fold
                            (fun state arm ->
                                Option.map2
                                    (fun accumulated nested -> accumulated @ nested)
                                    state
                                    (facts target arm.Value))
                            (Some [])
                    | HirCatch(value, _, handler, _) ->
                        match outcome value with
                        | true, true ->
                            Option.map2
                                (fun success failure -> success @ failure)
                                (facts target value)
                                (facts target handler)
                        | true, false -> facts target value
                        | false, true -> facts target handler
                        | false, false -> None
                    | HirBinary(source, operation, _) when
                        operation = HirSpanGetChecked
                        || operation = HirMutableSpanGetChecked
                        || operation = HirMutableSpanGetMutChecked
                        || operation = HirListGetChecked
                        ->
                        origin source
                        |> Option.map (fun origin ->
                            [ { target with
                                  Path = target.Path @ OptionSemanticRoles.payloadPath },
                              origin ])
                    | HirUnary((HirSpanNext | HirMutableSpanNext | HirListNext), source) ->
                        origin source
                        |> Option.map (fun origin ->
                            [ { target with
                                  Path = target.Path @ OptionSemanticRoles.payloadPath },
                              origin ])
                    | _ -> None

                and callFacts target hasReceiver relations arguments =
                    let boundaryOrigins boundary =
                        let index =
                            match boundary.Root with
                            | ReceiverRoot when hasReceiver -> Some 0
                            | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                            | _ -> None

                        index
                        |> Option.bind (fun index -> List.tryItem index arguments)
                        |> Option.bind (fun argument ->
                            match
                                if mayCarryRelation Set.empty argument.Type then
                                    origin argument |> Option.map List.singleton
                                else
                                    scalarOrigin argument
                            with
                            | Some sources ->
                                sources
                                |> List.map (fun (source, mode) ->
                                    { source with
                                        Path = source.Path @ boundary.Path },
                                    mode)
                                |> Some
                            | None ->
                                facts { Root = ResultRoot; Path = [] } argument
                                |> Option.map (fun values ->
                                    values
                                    |> List.choose (fun (argumentTarget, (source, mode)) ->
                                        let shared = min argumentTarget.Path.Length boundary.Path.Length

                                        if List.take shared argumentTarget.Path = List.take shared boundary.Path then
                                            let suffix =
                                                if argumentTarget.Path.Length <= boundary.Path.Length then
                                                    boundary.Path |> List.skip argumentTarget.Path.Length
                                                else
                                                    []

                                            Some(
                                                { source with
                                                    Path = source.Path @ suffix },
                                                mode
                                            )
                                        else
                                            None)))

                    let resultRelations = InferredBorrowOrigin.resultOrigins relations

                    if resultRelations.IsEmpty then
                        None
                    else
                        resultRelations
                        |> List.fold
                            (fun state (result, origin) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    match origin with
                                    | None -> Some accumulated
                                    | Some(sources, kind) ->
                                        sources
                                        |> List.map boundaryOrigins
                                        |> List.fold
                                            (fun state mapped ->
                                                Option.map2
                                                    (fun current values ->
                                                        (values
                                                         |> List.map (fun (source, original) ->
                                                             { target with
                                                                 Path = target.Path @ result.Path },
                                                             (source, InferredBorrowOrigin.through kind original)))
                                                        @ current)
                                                    state
                                                    mapped)
                                            (Some accumulated)))
                            (Some [])

                let rec declarations statements =
                    statements
                    |> List.collect (function
                        | HirLocalDeclaration(local, mutable', value, _) -> [ local, mutable', value ]
                        | HirIf(_, yes, no, _) -> declarations yes @ declarations no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirBlock(body, _) -> declarations body
                        | _ -> [])

                let rec assignments statements =
                    statements
                    |> List.collect (function
                        | HirAssignment(local, _, _) -> [ local ]
                        | HirIf(_, yes, no, _) -> assignments yes @ assignments no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirBlock(body, _) -> assignments body
                        | _ -> [])

                let assigned = assignments body.Statements |> Set.ofList

                let aliases =
                    declarations body.Statements
                    |> List.choose (fun (local, _, value) ->
                        if not (assigned.Contains local) then
                            Some(local, value)
                        else
                            None)

                scalarAliases <- aliases |> Map.ofList

                let rec expressions (expression: HirExpression) =
                    expression
                    :: (match expression.Kind with
                        | HirCall(_, _, _, values)
                        | HirBoxCreate(_, _, values)
                        | HirInterfaceCall(_, _, _, _, _, values, _)
                        | HirSumCase(_, _, values) -> values |> List.collect expressions
                        | HirTransfer(_, _, value)
                        | HirPass(_, _, _, _, value)
                        | HirOpaquePack(_, value)
                        | HirErasedPack(_, _, value)
                        | HirUnary(_, value)
                        | HirField(value, _)
                        | HirIs(value, _, _, _)
                        | HirFail(_, value, _, _)
                        | HirAttempt(value, _, _, _, _)
                        | HirTryResult(value, _, _, _, _, _, _, _) -> expressions value
                        | HirBinary(left, _, right)
                        | HirCatch(left, _, right, _) -> expressions left @ expressions right
                        | HirProduct(_, fields) -> fields |> List.collect (snd >> expressions)
                        | HirFixedArray values -> values |> List.collect expressions
                        | HirFixedArrayRepeat(value, _) -> expressions value
                        | HirMatch(subject, _, arms, _) ->
                            expressions subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   (arm.Condition |> Option.map expressions |> Option.defaultValue [])
                                   @ expressions arm.Value))
                        | _ -> [])

                let rec statementExpressions statements =
                    statements
                    |> List.collect (function
                        | HirLocalDeclaration(_, _, value, _)
                        | HirAssignment(_, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _)
                        | HirUse(_, _, _, value, _) -> expressions value
                        | HirFieldAssignment(target, value, _) -> expressions target @ expressions value
                        | HirIf(condition, yes, no, _) ->
                            expressions condition @ statementExpressions yes @ statementExpressions no
                        | HirWhile(condition, nested, _) -> expressions condition @ statementExpressions nested
                        | HirLoop(nested, _)
                        | HirAwaitFor(nested, _)
                        | HirBlock(nested, _) -> statementExpressions nested
                        | _ -> [])

                let allExpressions = statementExpressions body.Statements

                let addLocalFacts local values =
                    let combined =
                        values @ (Map.tryFind local localFacts |> Option.defaultValue [])
                        |> List.distinct
                        |> List.sort

                    if Map.tryFind local localFacts <> Some combined then
                        localFacts <- Map.add local combined localFacts
                        true
                    else
                        false

                let rec addPatternFacts
                    (path: string list)
                    (values: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list)
                    (pattern: HirPattern)
                    =
                    match pattern with
                    | HirBinding local ->
                        let projected = projectFacts path values
                        let mutable changed = addLocalFacts local projected

                        match projected with
                        | [ ({ Root = ResultRoot; Path = [] }, source) ] when not (Map.containsKey local origins) ->
                            origins <- Map.add local source origins
                            changed <- true
                        | _ -> ()

                        changed
                    | HirCasePattern(_, caseId, patterns) ->
                        match Map.tryFind caseId cases with
                        | Some case ->
                            List.zip case.Fields patterns
                            |> List.fold
                                (fun changed (field, pattern) ->
                                    let nestedPath =
                                        if case.Fields.Length = 1 then
                                            path @ [ case.Name ]
                                        else
                                            path @ [ case.Name; field.Name ]

                                    addPatternFacts nestedPath values pattern || changed)
                                false
                        | None -> false
                    | HirProductPattern(_, fields) ->
                        fields
                        |> List.fold
                            (fun changed (field, pattern) ->
                                match Map.tryFind field fieldNames with
                                | Some name -> addPatternFacts (path @ [ name ]) values pattern || changed
                                | None -> changed)
                            false
                    | _ -> false

                let mutable changed = true
                let mutable passes = 0
                let passLimit = aliases.Length + allExpressions.Length + 1

                while changed && passes <= passLimit do
                    passes <- passes + 1
                    changed <- false

                    for expression in allExpressions do
                        match expression.Kind with
                        | HirMatch(subject, subjectLocal, arms, _) ->
                            match facts { Root = ResultRoot; Path = [] } subject with
                            | Some values ->
                                changed <- addLocalFacts subjectLocal values || changed

                                for arm in arms do
                                    changed <- addPatternFacts [] values arm.Pattern || changed
                            | None -> ()
                        | HirIs(subject, subjectLocal, pattern, _) ->
                            match facts { Root = ResultRoot; Path = [] } subject with
                            | Some values ->
                                changed <- addLocalFacts subjectLocal values || changed
                                changed <- addPatternFacts [] values pattern || changed
                            | None -> ()
                        | _ -> ()

                    for local, value in aliases do
                        if not (mayCarryRelation Set.empty value.Type) then
                            match scalarOrigin value with
                            | Some sources ->
                                let combined =
                                    sources @ (Map.tryFind local scalarOrigins |> Option.defaultValue [])
                                    |> List.distinct
                                    |> List.sort

                                if Map.tryFind local scalarOrigins <> Some combined then
                                    scalarOrigins <- Map.add local combined scalarOrigins
                                    changed <- true
                            | None -> ()

                        match facts { Root = ResultRoot; Path = [] } value with
                        | Some values -> changed <- addLocalFacts local values || changed
                        | None -> ()

                        if
                            not (Map.containsKey local origins)
                            && not (Set.contains local ownedLocals)
                            && not (Set.contains local deferredLocals)
                        then
                            match origin value with
                            | Some source ->
                                origins <- Map.add local source origins
                                changed <- true
                            | None when not (mayCarryRelation Set.empty value.Type) ->
                                ownedLocals <- Set.add local ownedLocals
                                changed <- true
                            | None when independent value ->
                                ownedLocals <- Set.add local ownedLocals
                                changed <- true
                            | None when deferred value ->
                                deferredLocals <- Set.add local deferredLocals
                                changed <- true
                            | None -> ()

                if changed then
                    invalidInferredRelations <- true

                    invalidInferredRelationDetails.Add(
                        $"function#{FunctionId.value body.FunctionId}: inference did not converge"
                    )

                let rec returns statements =
                    statements
                    |> List.collect (function
                        | HirReturn(_, value, _) -> [ value ]
                        | HirIf(_, yes, no, _) -> returns yes @ returns no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirBlock(body, _) -> returns body
                        | _ -> [])

                let returned = returns body.Statements |> List.filter (noSuccess >> not)

                let declaredDescriptor =
                    if (RelationDescriptor.relations body.Relations).IsEmpty then
                        Map.tryFind body.FunctionId conformanceRelations
                        |> Option.defaultValue body.Relations
                    else
                        body.Relations

                let declared = RelationDescriptor.relations declaredDescriptor
                let result = { Root = ResultRoot; Path = [] }

                let resolved = returned |> List.map (facts result)

                if returned.IsEmpty then
                    body
                elif resolved |> List.forall Option.isNone then
                    body
                elif final && not pinned && (resolved |> List.exists Option.isNone) then
                    invalidInferredRelations <- true

                    invalidInferredRelationDetails.Add(
                        $"function#{FunctionId.value body.FunctionId}@{body.Origin.Start}: unresolved return"
                    )

                    body
                else
                    let inferredFacts =
                        resolved
                        |> List.choose id
                        |> List.collect id
                        |> List.map (fun (target, (source, mode)) ->
                            normalizePlace target, (normalizePlace source, mode))
                        |> List.distinct

                    let addressBacked target =
                        match target.Root with
                        | ResultRoot ->
                            boundaryType body.ResultType target.Path
                            |> Option.exists (fun typeId ->
                                let rec backed visiting typeId =
                                    typeId = builtins.StringView
                                    || (not (Set.contains typeId visiting)
                                        && (Map.tryFind typeId typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | HirView _
                                                | HirMutView _
                                                | HirSpan _
                                                | HirMutableSpan _ -> true
                                                | HirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer),
                                                                _)
                                                | HirOpaque _ -> true
                                                | HirOwnedArray payload -> backed (Set.add typeId visiting) payload
                                                | _ -> false)))

                                backed Set.empty typeId)
                        | _ -> false

                    let inferred =
                        if inferredFacts.IsEmpty then
                            Some [ Owned result ]
                        else
                            inferredFacts
                            |> List.groupBy fst
                            |> List.fold
                                (fun relations (target, values) ->
                                    relations
                                    |> Option.bind (fun accumulated ->
                                        let sources = values |> List.map snd |> List.distinct

                                        if sources |> List.forall (snd >> (=) BackingOrigin) then
                                            Some(BackedBy(target, sources |> List.map fst) :: accumulated)
                                        elif sources |> List.forall (snd >> (=) (AccessOrigin Look)) then
                                            let places = sources |> List.map fst
                                            let borrow = SharedBorrow(target, places) :: accumulated

                                            Some(
                                                if addressBacked target then
                                                    BackedBy(target, places) :: borrow
                                                else
                                                    borrow
                                            )
                                        elif
                                            sources.Length = 1
                                            && snd sources.Head = AccessOrigin Change
                                            && (not (changes body.Statements)
                                                || (body.ConcurrencyPrimitive
                                                    |> Option.exists Concurrency.permitsChangedExclusiveReturn))
                                        then
                                            let source = fst sources.Head
                                            let borrow = ExclusiveBorrow(target, source) :: accumulated

                                            Some(
                                                if addressBacked target then
                                                    BackedBy(target, [ source ]) :: borrow
                                                else
                                                    borrow
                                            )
                                        elif sources |> List.forall (snd >> (=) (AccessOrigin Take)) then
                                            Some(Owned target :: accumulated)
                                        else
                                            None))
                                (Some [])

                    match inferred with
                    | None ->
                        if final then
                            invalidInferredRelations <- true

                            invalidInferredRelationDetails.Add(
                                $"function#{FunctionId.value body.FunctionId}: incompatible origins"
                            )

                        body
                    | Some relations ->
                        let covers broader narrower =
                            broader.Root = narrower.Root
                            && broader.Path.Length <= narrower.Path.Length
                            && List.take broader.Path.Length narrower.Path = broader.Path

                        let covered =
                            relations
                            |> List.forall (fun relation ->
                                match relation with
                                | Owned _ -> true
                                | _ ->
                                    declared
                                    |> List.exists (function
                                        | SharedBorrow(target, declaredSources) ->
                                            match relation with
                                            | SharedBorrow(inferredTarget, inferredSources) ->
                                                covers target inferredTarget
                                                && (inferredSources
                                                    |> List.forall (fun source ->
                                                        declaredSources
                                                        |> List.exists (fun declared -> covers declared source)))
                                            | _ -> false
                                        | ExclusiveBorrow(target, source) ->
                                            match relation with
                                            | ExclusiveBorrow(inferredTarget, inferredSource) ->
                                                covers target inferredTarget && covers source inferredSource
                                            | _ -> false
                                        | BackedBy(target, declaredSources) ->
                                            match relation with
                                            | BackedBy(inferredTarget, inferredSources) ->
                                                covers target inferredTarget
                                                && (inferredSources
                                                    |> List.forall (fun source ->
                                                        declaredSources
                                                        |> List.exists (fun declared -> covers declared source)))
                                            | _ -> false
                                        | _ -> false))

                        if not pinned then
                            if not declared.IsEmpty && covered then
                                { body with
                                    Relations = declaredDescriptor }
                            else
                                RelationDescriptor.create relations
                                |> Result.toOption
                                |> Option.map (fun relations -> { body with Relations = relations })
                                |> Option.defaultValue body
                        else
                            if final && not covered then
                                invalidInferredRelations <- true

                                invalidInferredRelationDetails.Add(
                                    $"function#{FunctionId.value body.FunctionId}: declared relations do not cover inference"
                                )

                            body

        let inferProgram final current =
            let directMethods = callableRelations current

            let verificationMethods =
                current.ImportedFunctions
                |> List.fold
                    (fun methods function' ->
                        Map.add function'.FunctionId (function'.HasReceiver, function'.Relations) methods)
                    directMethods

            { current with
                Bodies =
                    current.Bodies
                    |> List.map (fun body ->
                        inferRelations final (Set.contains body.FunctionId pinnedFunctions) verificationMethods body)
                FunctionTemplates =
                    current.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                inferRelations
                                    final
                                    (Set.contains template.Body.FunctionId pinnedFunctions)
                                    verificationMethods
                                    template.Body }) }

        let mutable program = program
        let mutable relationsChanged = true
        let callableCount = program.Bodies.Length + program.FunctionTemplates.Length

        let sourceCount =
            (program.Bodies |> List.sumBy (fun body -> body.Parameters.Length + 1))
            + (program.FunctionTemplates
               |> List.sumBy (fun template -> template.Body.Parameters.Length + 1))

        let relationPassLimit = max 1 (callableCount * sourceCount + 1)
        let mutable relationPasses = 0

        while relationsChanged && relationPasses <= relationPassLimit do
            relationPasses <- relationPasses + 1
            let inferred = inferProgram false program
            relationsChanged <- inferred <> program
            program <- inferred

        if relationsChanged then
            invalidInferredRelations <- true
            invalidInferredRelationDetails.Add("program relation inference did not converge")

        program <- inferProgram true program

        let incompleteExclusiveSummary (body: HirBody) =
            let relations = RelationDescriptor.relations body.Relations

            let exclusive =
                relations
                |> List.choose (function
                    | ExclusiveBorrow(target, source) -> Some(target, source)
                    | _ -> None)

            let boundaryOverlaps left right =
                left.Root = right.Root
                && (let shared = min left.Path.Length right.Path.Length
                    List.take shared left.Path = List.take shared right.Path)

            let declaredDisjoint left right =
                relations
                |> List.exists (function
                    | Disjoint(first, second) -> (first = left && second = right) || (first = right && second = left)
                    | _ -> false)

            exclusive
            |> List.indexed
            |> List.exists (fun (index, (leftTarget, leftSource)) ->
                exclusive
                |> List.skip (index + 1)
                |> List.exists (fun (rightTarget, rightSource) ->
                    boundaryOverlaps leftSource rightSource
                    && not (declaredDisjoint leftTarget rightTarget)))

        for body in program.Bodies @ (program.FunctionTemplates |> List.map _.Body) do
            if incompleteExclusiveSummary body then
                invalidInferredRelations <- true

                invalidInferredRelationDetails.Add(
                    $"function#{FunctionId.value body.FunctionId}: overlapping exclusive results lack Disjoint"
                )

        let functionsById =
            program.Bodies @ (program.FunctionTemplates |> List.map _.Body)
            |> List.map (fun body -> body.FunctionId, body)
            |> Map.ofList
            |> fun bodies ->
                program.FunctionApplications
                |> List.fold
                    (fun state application ->
                        match Map.tryFind application.TemplateFunctionId bodies with
                        | Some body -> Map.add application.FunctionId body state
                        | None -> state)
                    bodies

        let interfacesById =
            program.Interfaces
            |> List.map (fun interface' -> interface'.InterfaceId, interface')
            |> Map.ofList

        let expandInterfaceConstraints (available: (TypeId * InterfaceId * TypeId list) list) =
            Specialization.expandPrerequisites
                (fun (subject, interfaceId, arguments: TypeId list) ->
                    match Map.tryFind interfaceId interfacesById with
                    | Some interface' when interface'.Parameters.Length = arguments.Length ->
                        let bindings =
                            List.zip (interface'.Parameters |> List.map _.TypeId) arguments
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId subject

                        interface'.Constraints
                        |> List.map (fun value ->
                            substitute bindings value.Subject,
                            value.InterfaceId,
                            value.Arguments |> List.map (substitute bindings))
                    | _ -> [])
                available

        let normalizeAssociatedRelations (conformance: HirConformance) =
            let rec returnedExpressions (statements: HirStatement list) =
                statements
                |> List.collect (function
                    | HirReturn(_, value, _) -> [ value ]
                    | HirIf(_, yes, no, _) -> returnedExpressions yes @ returnedExpressions no
                    | HirWhile(_, body, _)
                    | HirLoop(body, _)
                    | HirBlock(body, _) -> returnedExpressions body
                    | _ -> [])

            let rec declarations (statements: HirStatement list) =
                statements
                |> List.collect (function
                    | HirLocalDeclaration(local, false, value, _) -> [ local, value ]
                    | HirIf(_, yes, no, _) -> declarations yes @ declarations no
                    | HirWhile(_, body, _)
                    | HirLoop(body, _)
                    | HirBlock(body, _) -> declarations body
                    | _ -> [])

            let authenticDescriptor (body: HirBody) expression =
                let offset = if body.HasReceiver then 1 else 0

                let parameters =
                    body.Parameters
                    |> List.indexed
                    |> List.map (fun (index, parameter) ->
                        parameter.LocalId,
                        { Root =
                            if body.HasReceiver && index = 0 then
                                ReceiverRoot
                            else
                                ParameterRoot(index - offset)
                          Path = [] })
                    |> Map.ofList

                let aliases = declarations body.Statements |> Map.ofList

                let rec origin visiting (value: HirExpression) =
                    match value.Kind with
                    | HirLocal local when not (Set.contains local visiting) ->
                        Map.tryFind local parameters
                        |> Option.orElseWith (fun () ->
                            Map.tryFind local aliases |> Option.bind (origin (Set.add local visiting)))
                    | HirPass(_, _, _, _, nested)
                    | HirTransfer(_, _, nested) -> origin visiting nested
                    | HirField(receiver, field) ->
                        origin visiting receiver
                        |> Option.bind (fun place ->
                            Map.tryFind field fieldNames
                            |> Option.map (fun name ->
                                { place with
                                    Path = place.Path @ [ name ] }))
                    | _ -> None

                let call signature relations arguments =
                    let hasReceiver = fst signature

                    let place value =
                        match value.Root with
                        | ResultRoot -> Some value
                        | ReceiverRoot when hasReceiver ->
                            arguments
                            |> List.tryHead
                            |> Option.bind (origin Set.empty)
                            |> Option.map (fun source ->
                                { source with
                                    Path = source.Path @ value.Path })
                        | ParameterRoot index when index >= 0 ->
                            arguments
                            |> List.tryItem (index + if hasReceiver then 1 else 0)
                            |> Option.bind (origin Set.empty)
                            |> Option.map (fun source ->
                                { source with
                                    Path = source.Path @ value.Path })
                        | _ -> None

                    let event =
                        function
                        | NextChange value -> place value |> Option.map NextChange
                        | Reset value -> place value |> Option.map Reset
                        | Rewind value -> place value |> Option.map Rewind
                        | Release value -> place value |> Option.map Release

                    let places values =
                        values
                        |> List.fold
                            (fun state value -> Option.map2 (fun mapped value -> value :: mapped) state (place value))
                            (Some [])
                        |> Option.map List.rev

                    RelationDescriptor.relations relations
                    |> List.fold
                        (fun state relation ->
                            state
                            |> Option.bind (fun mapped ->
                                let add value =
                                    value |> Option.map (fun value -> value :: mapped)

                                match relation with
                                | Owned value -> place value |> Option.map Owned |> add
                                | SharedBorrow(value, sources) ->
                                    Option.map2
                                        (fun value sources -> SharedBorrow(value, sources))
                                        (place value)
                                        (places sources)
                                    |> add
                                | ExclusiveBorrow(value, source) ->
                                    Option.map2
                                        (fun value source -> ExclusiveBorrow(value, source))
                                        (place value)
                                        (place source)
                                    |> add
                                | BackedBy(value, sources) ->
                                    Option.map2
                                        (fun value sources -> BackedBy(value, sources))
                                        (place value)
                                        (places sources)
                                    |> add
                                | InvalidatedBy(value, invalidator) ->
                                    Option.map2
                                        (fun value invalidator -> InvalidatedBy(value, invalidator))
                                        (place value)
                                        (event invalidator)
                                    |> add
                                | RetainedUntil(value, invalidator) ->
                                    Option.map2
                                        (fun value invalidator -> RetainedUntil(value, invalidator))
                                        (place value)
                                        (event invalidator)
                                    |> add
                                | GenerationBound(value, source) ->
                                    Option.map2
                                        (fun value source -> GenerationBound(value, source))
                                        (place value)
                                        (place source)
                                    |> add
                                | Disjoint(left, right) ->
                                    Option.map2 (fun left right -> Disjoint(left, right)) (place left) (place right)
                                    |> add
                                | NoSuspendWhileLive value -> place value |> Option.map NoSuspendWhileLive |> add
                                | CrossingRequirement(value, fact) ->
                                    place value |> Option.map (fun value -> CrossingRequirement(value, fact)) |> add))
                        (Some [])
                    |> Option.bind (List.rev >> RelationDescriptor.create >> Result.toOption)

                let rec descriptor visiting (value: HirExpression) =
                    match value.Kind with
                    | HirLocal local when not (Set.contains local visiting) ->
                        Map.tryFind local aliases |> Option.bind (descriptor (Set.add local visiting))
                    | HirPass(_, _, _, _, nested)
                    | HirTransfer(_, _, nested) -> descriptor visiting nested
                    | HirCall(target, _, _, arguments) ->
                        Map.tryFind target functionsById
                        |> Option.bind (fun callee ->
                            call (callee.HasReceiver, callee.ResultType) callee.Relations arguments)
                    | HirInterfaceCall(subject, interfaceId, target, _, _, arguments, _) ->
                        Map.tryFind interfaceId interfacesById
                        |> Option.bind (fun interface' ->
                            interface'.Methods
                            |> List.tryFind (fun method' -> method'.FunctionId = target)
                            |> Option.bind (fun method' ->
                                program.Conformances
                                |> List.tryFind (fun candidate ->
                                    candidate.TargetTypeId = subject && candidate.InterfaceId = interfaceId)
                                |> Option.bind (fun candidate ->
                                    RelationDescriptor.instantiateAssociated
                                        candidate.AssociatedRelations
                                        method'.RelationApplications
                                        method'.Relations
                                    |> Result.toOption
                                    |> Option.bind (fun relations ->
                                        call (method'.HasReceiver, method'.ResultType) relations arguments))))
                    | _ -> None

                descriptor Set.empty expression

            let authenticallyForwards (body: HirBody) =
                match returnedExpressions body.Statements with
                | [] -> false
                | returned ->
                    returned
                    |> List.map (authenticDescriptor body >> Option.map RelationDescriptor.relations)
                    |> List.fold (Option.map2 (@)) (Some [])
                    |> Option.bind (RelationDescriptor.create >> Result.toOption)
                    |> Option.exists ((=) body.Relations)

            let matches selected =
                conformance.MethodBindings
                |> List.forall (fun (slot, target) ->
                    match Map.tryFind conformance.InterfaceId interfacesById, Map.tryFind target functionsById with
                    | Some interface', Some targetBody ->
                        interface'.Methods
                        |> List.tryFind (fun method' -> method'.FunctionId = slot)
                        |> Option.bind (fun method' ->
                            RelationDescriptor.instantiateAssociated
                                selected
                                method'.RelationApplications
                                method'.Relations
                            |> Result.toOption
                            |> Option.bind (fun expected ->
                                if method'.HasReceiver && not targetBody.HasReceiver then
                                    RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                                else
                                    Some expected)
                            |> Option.map (fun expected -> RelationDescriptor.refines expected targetBody.Relations))
                        |> Option.defaultValue false
                    | _ -> false)

            let selected = conformance.AssociatedRelations |> Map.ofList

            let derive name =
                conformance.MethodBindings
                |> List.choose (fun (slot, target) ->
                    match Map.tryFind conformance.InterfaceId interfacesById, Map.tryFind target functionsById with
                    | Some interface', Some targetBody when
                        targetBody.Relations = RelationDescriptor.independent
                        || authenticallyForwards targetBody
                        ->
                        interface'.Methods
                        |> List.tryFind (fun method' -> method'.FunctionId = slot)
                        |> Option.bind (fun method' ->
                            match method'.RelationApplications |> List.filter (fun value -> value.Name = name) with
                            | [ application ] when
                                method'.RelationApplications
                                |> List.forall (fun candidate ->
                                    candidate.Name = name
                                    || Map.tryFind candidate.Name selected
                                       |> Option.exists (function
                                           | ExactRelation _ -> true
                                           | ForwardedRelation -> false))
                                ->
                                let knownApplications =
                                    method'.RelationApplications |> List.filter (fun value -> value.Name <> name)

                                RelationDescriptor.instantiateAssociated
                                    conformance.AssociatedRelations
                                    knownApplications
                                    method'.Relations
                                |> Result.bind (fun known ->
                                    (if method'.HasReceiver && not targetBody.HasReceiver then
                                         RelationDescriptor.firstParameterAsReceiver targetBody.Relations
                                     else
                                         Ok targetBody.Relations)
                                    |> Result.bind (fun actual ->
                                        RelationDescriptor.relations actual
                                        |> List.except (RelationDescriptor.relations known)
                                        |> RelationDescriptor.create))
                                |> Result.bind (RelationDescriptor.unapply application.Target application.Source)
                                |> Result.toOption
                            | _ -> None)
                    | _ -> None)
                |> List.distinct
                |> function
                    | [ descriptor ] -> Some descriptor
                    | _ -> None

            let normalized =
                conformance.AssociatedRelations
                |> List.map (fun (name, value) ->
                    match value with
                    | ExactRelation _ -> name, value
                    | ForwardedRelation ->
                        derive name
                        |> Option.orElseWith (fun () ->
                            [ RelationDescriptor.independent
                              RelationDescriptor.stableShared
                              RelationDescriptor.sharedLend
                              RelationDescriptor.exclusiveLend ]
                            |> List.filter (fun descriptor ->
                                selected |> Map.add name (ExactRelation descriptor) |> Map.toList |> matches)
                            |> List.distinct
                            |> function
                                | [ descriptor ] -> Some descriptor
                                | _ -> None)
                        |> Option.map (fun descriptor -> name, ExactRelation descriptor)
                        |> Option.defaultValue (name, value))

            if normalized |> List.exists (snd >> (=) ForwardedRelation) then
                conformance.AssociatedRelations
            elif matches normalized then
                normalized
            else
                conformance.AssociatedRelations

        program <-
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        Map.tryFind definition.TypeId typeDefinitions |> Option.defaultValue definition)
                TypeTemplates =
                    program.TypeTemplates
                    |> List.map (fun template ->
                        match template.Definition.Kind with
                        | HirCallable contract when contract.Invocation = Take ->
                            { template with
                                Definition =
                                    { template.Definition with
                                        MoveOnlyRoot = true } }
                        | _ -> template)
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedRelations = normalizeAssociatedRelations conformance }) }

        let allBodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let symbolicTypeApplications =
            program.TypeApplications
            |> List.map _.TypeId
            |> List.filter (typeDefinitions.ContainsKey >> not)

        let typeIdentities =
            (programTypes |> List.map _.TypeId)
            @ symbolicTypeApplications
            @ (program.FixedArrays |> List.map _.TypeId)
            @ (program.TypeTemplates |> List.map (fun template -> template.Definition.TypeId))
            @ (program.TypeTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (program.TypeAliases
               |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId))
            @ (program.FunctionTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (program.Conformances
               |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
            @ (program.Interfaces
               |> List.collect (fun interface' ->
                   interface'.SelfTypeId
                   :: ((interface'.Parameters |> List.map _.TypeId)
                       @ (interface'.AssociatedTypes |> List.map fst)
                       @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))

        let opaqueTypeIdentities = program.OpaqueInterfaces |> List.map _.TypeId

        let userTypes =
            Set.union (typeIdentities |> Set.ofList) (opaqueTypeIdentities |> Set.ofList)

        let mutable typeIdentityDeclarations: (string * TypeId) list = []

        let typeIdentityCount =
            let typeTemplateParameters =
                program.TypeTemplates
                |> List.map (fun template ->
                    template.Definition.TypeId, (template.Parameters |> List.map _.TypeId |> Set.ofList))
                |> Map.ofList

            let applicationTemplates =
                program.TypeApplications
                |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                |> Map.ofList

            let functionApplicationTemplates =
                program.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                |> Map.ofList

            let templateFunction functionId =
                Map.tryFind functionId functionApplicationTemplates
                |> Option.defaultValue functionId

            let ownerParameters owner =
                let template = Map.tryFind owner applicationTemplates |> Option.defaultValue owner
                Map.tryFind template typeTemplateParameters |> Option.defaultValue Set.empty

            let rec closedTargetsExpression (expression: HirExpression) =
                let many values =
                    values |> List.collect closedTargetsExpression

                match expression.Kind with
                | HirFunctionAddress target -> [ target ]
                | HirClosedThunk(target, captures, _, _) ->
                    target :: (captures |> List.collect (snd >> closedTargetsExpression))
                | HirCall(target, _, _, values) -> target :: many values
                | HirBoxCreate(_, _, values)
                | HirInterfaceCall(_, _, _, _, _, values, _)
                | HirSumCase(_, _, values)
                | HirFixedArray values -> many values
                | HirListReserve(left, right, _)
                | HirListAdd(_, left, right, _, _, _, _)
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirSmallListSet(first, second, third, _, _, _, _) -> many [ first; second; third ]
                | HirTransfer(_, _, value)
                | HirPass(_, _, _, _, value)
                | HirOpaquePack(_, value)
                | HirErasedPack(_, _, value)
                | HirUnary(_, value)
                | HirField(value, _)
                | HirIs(value, _, _, _)
                | HirFail(_, value, _, _)
                | HirAttempt(value, _, _, _, _)
                | HirTryResult(value, _, _, _, _, _, _, _)
                | HirAwait(_, value)
                | HirFixedArrayRepeat(value, _) -> closedTargetsExpression value
                | HirProduct(_, fields) -> fields |> List.collect (snd >> closedTargetsExpression)
                | HirMatch(subject, _, arms, _) ->
                    closedTargetsExpression subject
                    @ (arms
                       |> List.collect (fun arm ->
                           (arm.Condition |> Option.toList |> List.collect closedTargetsExpression)
                           @ closedTargetsExpression arm.Value))
                | _ -> []

            let rec deferredTargets statements =
                statements
                |> List.collect (function
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _)
                    | HirUse(_, _, _, value, _) -> closedTargetsExpression value
                    | HirFieldAssignment(left, right, _) -> closedTargetsExpression left @ closedTargetsExpression right
                    | HirIf(condition, yes, no, _) -> closedTargetsExpression condition @ deferredTargets (yes @ no)
                    | HirWhile(condition, body, _) -> closedTargetsExpression condition @ deferredTargets body
                    | HirDefer(_, target, _, _) -> [ target ]
                    | HirLoop(body, _)
                    | HirAwaitFor(body, _)
                    | HirBlock(body, _) -> deferredTargets body
                    | _ -> [])

            let deferredParents =
                program.FunctionTemplates
                |> List.collect (fun template ->
                    deferredTargets template.Body.Statements
                    |> List.map templateFunction
                    |> List.filter ((<>) template.Body.FunctionId)
                    |> List.map (fun target -> target, (template.Parameters |> List.map _.TypeId |> Set.ofList)))
                |> List.groupBy fst
                |> List.map (fun (target, parents) -> target, (parents |> List.map snd |> Set.unionMany))
                |> Map.ofList

            let conformanceParents =
                program.Conformances
                |> List.collect (fun conformance ->
                    conformance.MethodBindings
                    |> List.map (fun (_, implementation) ->
                        templateFunction implementation, (conformance.Parameters |> List.map _.TypeId |> Set.ofList)))
                |> Map.ofList

            let functionDeclarations =
                program.FunctionTemplates
                |> List.collect (fun template ->
                    let inherited =
                        (template.Body.OwnerTypeId
                         |> Option.map ownerParameters
                         |> Option.defaultValue Set.empty)
                        |> Set.union (
                            Map.tryFind template.Body.FunctionId deferredParents
                            |> Option.defaultValue Set.empty
                        )
                        |> Set.union (
                            Map.tryFind template.Body.FunctionId conformanceParents
                            |> Option.defaultValue Set.empty
                        )

                    template.Parameters
                    |> List.map (fun parameter -> template.Body.FunctionId, template.Body.Origin, parameter.TypeId)
                    |> List.filter (fun (_, _, parameter) -> not (inherited.Contains parameter)))

            let genericDeclarations =
                (program.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (program.TypeAliases
                   |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId))
                @ (functionDeclarations |> List.map (fun (_, _, parameter) -> parameter))
                @ (program.Conformances
                   |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                @ (program.Interfaces
                   |> List.collect (fun interface' ->
                       (interface'.Parameters |> List.map _.TypeId)
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))

            typeIdentityDeclarations <-
                [ yield! programTypes |> List.map (fun definition -> "type", definition.TypeId)
                  yield! symbolicTypeApplications |> List.map (fun typeId -> "application", typeId)
                  yield! program.FixedArrays |> List.map (fun array -> "array", array.TypeId)
                  yield!
                      program.TypeTemplates
                      |> List.map (fun template -> "template", template.Definition.TypeId)
                  yield!
                      program.TypeTemplates
                      |> List.collect (fun template ->
                          template.Parameters
                          |> List.map (fun parameter -> $"type-generic:{template.Definition.Name}", parameter.TypeId))
                  yield!
                      program.TypeAliases
                      |> List.collect (fun alias ->
                          alias.Parameters
                          |> List.map (fun parameter -> "alias-generic", parameter.TypeId))
                  yield!
                      functionDeclarations
                      |> List.map (fun (functionId, origin, parameter) ->
                          $"function-generic#{FunctionId.value functionId}@{origin.Start}/parents={Map.tryFind functionId deferredParents
                                                                                                   |> Option.defaultValue Set.empty
                                                                                                   |> Set.map TypeId.value}",
                          parameter)
                  yield!
                      program.Conformances
                      |> List.collect (fun conformance ->
                          conformance.Parameters
                          |> List.map (fun parameter ->
                              $"conformance-generic#{ConformanceId.value conformance.ConformanceId}/members={conformance.MethodBindings |> List.map (snd >> FunctionId.value)}",
                              parameter.TypeId))
                  yield!
                      program.Interfaces
                      |> List.collect (fun interface' ->
                          (interface'.Parameters
                           |> List.map (fun parameter -> "interface-generic", parameter.TypeId))
                          @ (interface'.Methods
                             |> List.collect (fun method' ->
                                 method'.Parameters
                                 |> List.map (fun parameter -> "method-generic", parameter.TypeId))))
                  yield!
                      program.Interfaces
                      |> List.collect (fun interface' ->
                          ("interface", interface'.SelfTypeId)
                          :: ((interface'.AssociatedTypes |> List.map (fun (typeId, _) -> "associated", typeId))
                              @ (interface'.AssociatedConstructors
                                 |> List.map (fun (constructor, _) -> "constructor", constructor.TypeId))))
                  yield! opaqueTypeIdentities |> List.map (fun typeId -> "opaque", typeId) ]

            typeIdentityDeclarations.Length

        let declaredTypeNames =
            (program.Types |> List.map _.Name)
            @ (program.TypeTemplates |> List.map _.Definition.Name)
            |> List.filter (fun name -> not (name.StartsWith("<", System.StringComparison.Ordinal)))

        let typeDefinitions =
            (programTypes @ (program.TypeTemplates |> List.map _.Definition))
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let boundaryApplicationTemplates =
            program.TypeApplications
            |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
            |> Map.ofList

        let boundaryDefinition typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId boundaryApplicationTemplates
                |> Option.bind (fun template -> Map.tryFind template typeDefinitions))

        let allocatorConstrainedTypes =
            program.FunctionTemplates
            |> List.collect _.Constraints
            |> List.choose (fun constraint' ->
                if
                    constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                    && constraint'.Arguments.IsEmpty
                then
                    Some constraint'.Subject
                else
                    None)
            |> Set.ofList

        let rec isAllocatorImplementation visiting typeId =
            if typeId = builtins.Allocator || allocatorConstrainedTypes.Contains typeId then
                true
            elif Set.contains typeId visiting then
                false
            else
                boundaryDefinition typeId
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | HirOpaque representation -> isAllocatorImplementation (Set.add typeId visiting) representation
                    | _ -> false)

        let rec validBoundaryPath typeId path =
            match path, boundaryDefinition typeId with
            | [], _ -> true
            | name :: rest, Some definition ->
                match definition.Kind with
                | HirView payload
                | HirMutView payload when payload <> typeId -> validBoundaryPath payload path
                | HirStruct
                | HirViewStruct
                | HirTuple _
                | HirOpaque _ ->
                    definition.Fields
                    |> List.tryFind (fun field -> field.Name = name)
                    |> Option.exists (fun field -> validBoundaryPath field.Type rest)
                | HirUnion
                | HirEnum ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.Name = name)
                    |> Option.exists (fun case ->
                        if case.Fields.Length = 1 then
                            match rest with
                            | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                validBoundaryPath case.Fields.Head.Type fieldRest
                            | _ -> validBoundaryPath case.Fields.Head.Type rest
                        else
                            match rest with
                            | [] -> true
                            | fieldName :: fieldRest ->
                                case.Fields
                                |> List.tryFind (fun field -> field.Name = fieldName)
                                |> Option.exists (fun field -> validBoundaryPath field.Type fieldRest))
                | _ -> false
            | _ -> false

        let validBoundaryDescriptor hasReceiver parameterTypes resultType descriptor =
            let offset = if hasReceiver then 1 else 0

            let rootType place =
                match place.Root with
                | ReceiverRoot when hasReceiver -> List.tryHead parameterTypes
                | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) parameterTypes
                | ResultRoot -> Some resultType
                | _ -> None

            descriptor
            |> RelationDescriptor.relations
            |> List.collect RelationDescriptor.places
            |> List.forall (fun place ->
                rootType place
                |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path))

        let isBox typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | HirBox _
                | HirList _
                | HirOwnedArray _ -> true
                | HirOpaque _ -> false
                | _ -> false)

        let requiresOwnedDisposition includeStorage typeId =
            OwnershipObligations.requiresCleanup
                (fun typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        Some(CleanupFixedArray(array.Length, array.ElementTypeId))
                    | None -> None
                    | Some definition ->
                        let representation =
                            match definition.Kind with
                            | HirList payload
                            | HirOwnedArray payload
                            | HirSmallList(payload, _, _) -> [ payload ]
                            | HirSmallListIterator representation
                            | HirOpaque representation -> [ representation ]
                            | _ -> []

                        Some(
                            CleanupAggregate(
                                definition.MustDropRoot
                                || (includeStorage
                                    && (match definition.Kind with
                                        | HirBox _
                                        | HirList _
                                        | HirOwnedArray _ -> true
                                        | _ -> false)),
                                representation
                                @ (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                   |> List.map _.Type)
                            )
                        ))
                typeId

        let isMustDrop _ typeId = requiresOwnedDisposition false typeId

        let validResultApplication typeId =
            match Map.tryFind typeId applications with
            | None -> false
            | Some application ->
                match Map.tryFind application.TemplateTypeId templates with
                | Some template when
                    Map.tryFind ResultType program.AuthenticatedTypes = Some template.Definition.TypeId
                    && template.Definition.Kind = HirUnion
                    && template.Definition.Fields.IsEmpty
                    && template.Parameters.Length = 2
                    ->
                    match template.Definition.Cases with
                    | [ ok; error ] ->
                        ok.Fields.Length = 1
                        && error.Fields.Length = 1
                        && ok.Fields.Head.Type = template.Parameters[0].TypeId
                        && error.Fields.Head.Type = template.Parameters[1].TypeId
                    | _ -> false
                | _ -> false

        let validOptionApplication payload typeId =
            match
                Map.tryFind OptionType program.AuthenticatedTypes,
                Map.tryFind typeId applications,
                Map.tryFind typeId typeDefinitions
            with
            | Some templateTypeId, Some application, Some definition when application.TemplateTypeId = templateTypeId ->
                match definition.Cases with
                | [ none; some ] -> none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                | _ -> false
            | _ -> false

        let fields =
            programTypes
            |> List.collect (fun definition ->
                (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
            |> Map.ofList

        let cases =
            programTypes
            |> List.collect (fun definition ->
                definition.Cases
                |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
            |> Map.ofList

        let validType type' =
            type' = builtins.I32
            || type' = builtins.I64
            || type' = builtins.U8
            || type' = builtins.U16
            || type' = builtins.U32
            || type' = builtins.USize
            || type' = builtins.Bool
            || type' = builtins.Unit
            || type' = builtins.StringView
            || type' = builtins.Allocator
            || type' = builtins.AllocError
            || (FfiBinding.tryScalar builtins type' |> Option.isSome)
            || userTypes.Contains type'

        let isNever typeId =
            Map.tryFind NeverType program.AuthenticatedTypes = Some typeId
            && (Map.tryFind typeId typeDefinitions
                |> Option.exists (fun definition -> definition.Kind = HirUnion && definition.Cases.IsEmpty))

        let invalidFixedArrays =
            fixedArrays.Count <> program.FixedArrays.Length
            || (program.FixedArrays
                |> List.map (fun array -> array.ElementTypeId, array.Length)
                |> Set.ofList
                |> Set.count)
               <> program.FixedArrays.Length
            || (program.FixedArrays
                |> List.exists (fun array -> array.TypeId = array.ElementTypeId || not (validType array.ElementTypeId)))

        let interfaceIds = program.Interfaces |> List.map _.InterfaceId |> Set.ofList
        let conformanceIds = program.Conformances |> List.map _.ConformanceId |> Set.ofList

        let interfacesById =
            program.Interfaces
            |> List.map (fun value -> value.InterfaceId, value)
            |> Map.ofList

        let opaqueByType =
            program.OpaqueInterfaces
            |> List.map (fun opaque -> opaque.TypeId, opaque)
            |> Map.ofList

        let erasedByType =
            program.ErasedInterfaces
            |> List.map (fun erased -> erased.TypeId, erased)
            |> Map.ofList

        let interfaceMethods =
            program.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let bodySignatures =
            (allBodies
             |> List.map (fun body ->
                 body.FunctionId,
                 (body.Parameters |> List.map _.Mode,
                  body.Parameters |> List.map _.Type,
                  body.ResultType,
                  body.FailureType)))
            @ (program.ImportedFunctions
               |> List.map (fun imported ->
                   imported.FunctionId,
                   (imported.ParameterModes, imported.ParameterTypes, imported.ResultType, imported.FailureType)))
            |> Map.ofList

        let bodyGenericParameters =
            program.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template.Parameters)
            |> Map.ofList

        let bodiesById =
            allBodies |> List.map (fun body -> body.FunctionId, body) |> Map.ofList

        let ordinaryBodiesById =
            program.Bodies |> List.map (fun body -> body.FunctionId, body) |> Map.ofList

        let invalidOpaqueMetadata =
            opaqueByType.Count <> program.OpaqueInterfaces.Length
            || (program.OpaqueInterfaces
                |> List.exists (fun opaque ->
                    match
                        Map.tryFind opaque.InterfaceId interfacesById, Map.tryFind opaque.FunctionId ordinaryBodiesById
                    with
                    | Some interface', Some body ->
                        opaque.InterfaceArguments.Length <> interface'.Parameters.Length
                        || not interface'.AssociatedTypes.IsEmpty
                        || not interface'.AssociatedConsts.IsEmpty
                        || not interface'.AssociatedRelations.IsEmpty
                        || (opaque.InterfaceArguments |> List.exists (validType >> not))
                        || not (validType opaque.ImplementerTypeId)
                        || opaque.ImplementerTypeId = opaque.TypeId
                        || isMustDrop Set.empty opaque.ImplementerTypeId
                        || isBox opaque.ImplementerTypeId
                        || body.ResultType <> opaque.TypeId
                        || not (
                            program.Conformances
                            |> List.exists (fun conformance ->
                                conformance.TargetTypeId = opaque.ImplementerTypeId
                                && conformance.InterfaceId = opaque.InterfaceId
                                && conformance.InterfaceArguments = opaque.InterfaceArguments)
                        )
                    | _ -> true))

        let erasedIds = program.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

        let semanticTypeChildren typeId =
            match Map.tryFind typeId applications, Map.tryFind typeId constructors, Map.tryFind typeId fixedArrays with
            | Some application, _, _ -> application.Arguments
            | _, Some constructor, _ -> constructor.Arguments |> List.choose id
            | _, _, Some array -> [ array.ElementTypeId ]
            | _ ->
                match Map.tryFind typeId typeDefinitions with
                | None -> []
                | Some definition ->
                    let shapeChildren =
                        match definition.Kind with
                        | HirTuple elements -> elements
                        | HirOpaque payload
                        | HirBox payload
                        | HirView payload
                        | HirMutView payload
                        | HirSpan payload
                        | HirMutableSpan payload
                        | HirList payload
                        | HirSmallListIterator payload
                        | HirOwnedArray payload
                        | HirShared payload
                        | HirWeak payload
                        | HirAtomic payload
                        | HirRawPointer(_, payload) -> [ payload ]
                        | HirSmallList(payload, storage, _) -> [ payload; storage ]
                        | HirCFunctionPointer(_, parameters, result) -> parameters @ [ result ]
                        | HirCallable contract ->
                            contract.ParameterTypes
                            @ [ contract.ResultType ]
                            @ (contract.FailureType |> Option.toList)
                        | _ -> []

                    shapeChildren
                    @ (definition.Fields |> List.map _.Type)
                    @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type))

        let containsInterfaceSelf =
            SemanticTypeGraph.containment userTypes semanticTypeChildren
            |> SemanticTypeGraph.contains

        let invalidErasedMetadata =
            erasedByType.Count <> program.ErasedInterfaces.Length
            || (programTypes
                |> List.filter (fun definition ->
                    match definition.Kind with
                    | HirErasedInterface _ -> true
                    | _ -> false)
                |> List.map _.TypeId
                |> Set.ofList)
               <> erasedIds
            || (program.ErasedInterfaces
                |> List.exists (fun erased ->
                    match Map.tryFind erased.TypeId typeDefinitions, Map.tryFind erased.InterfaceId interfacesById with
                    | Some definition, Some interface' ->
                        definition.Kind <> HirErasedInterface erased.InterfaceId
                        || not definition.Fields.IsEmpty
                        || not definition.Cases.IsEmpty
                        || erased.InterfaceArguments.Length <> interface'.Parameters.Length
                        || not erased.InterfaceArguments.IsEmpty
                        || (erased.InterfaceArguments |> List.exists (validType >> not))
                        || not interface'.Parameters.IsEmpty
                        || not interface'.Constraints.IsEmpty
                        || not interface'.AssociatedTypes.IsEmpty
                        || not interface'.AssociatedConsts.IsEmpty
                        || not interface'.AssociatedRelations.IsEmpty
                        || interface'.Methods.Length <> 1
                        || (interface'.Methods
                            |> List.exists (fun method' ->
                                not method'.Parameters.IsEmpty
                                || method'.FailureType.IsSome
                                || not method'.Pure
                                || not method'.NoAlloc
                                || not method'.NoPanic
                                || not method'.NoTrap
                                || method'.ParameterModes.IsEmpty
                                || method'.ParameterModes.Head <> Look
                                || method'.ParameterTypes.Head <> interface'.SelfTypeId
                                || containsInterfaceSelf interface'.SelfTypeId method'.ResultType
                                || (method'.ParameterTypes.Tail
                                    |> List.exists (containsInterfaceSelf interface'.SelfTypeId))))
                    | _ -> true))

        let invalidErasedTypePositions =
            not (Set.intersect erasedIds (program.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList)).IsEmpty
            || (programTypes
                |> List.exists (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> erasedIds.Contains field.Type)))
            || (allBodies
                |> List.exists (fun body ->
                    erasedIds.Contains body.ResultType
                    || (body.FailureType |> Option.exists erasedIds.Contains)
                    || (body.Parameters
                        |> List.exists (fun parameter -> erasedIds.Contains parameter.Type && parameter.Mode <> Look))))
            || (program.TypeApplications
                |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))
            || (program.FunctionApplications
                |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))

        let rec validErasedPackExpression allowPack (value: HirExpression) =
            let rec argument (value: HirExpression) =
                match value.Kind with
                | HirPass(_, Look, false, None, ({ Kind = HirErasedPack _ } as packed)) ->
                    validErasedPackExpression true packed
                | _ -> nested value

            and nested (value: HirExpression) =
                match value.Kind with
                | HirErasedPack _ -> false
                | HirCall(_, _, _, values)
                | HirBoxCreate(_, _, values)
                | HirInterfaceCall(_, _, _, _, _, values, _)
                | HirSumCase(_, _, values) -> values |> List.forall argument
                | HirTransfer(_, _, operand)
                | HirPass(_, _, _, _, operand)
                | HirUnary(_, operand)
                | HirField(operand, _)
                | HirIs(operand, _, _, _) -> nested operand
                | HirBinary(left, _, right) -> nested left && nested right
                | HirProduct(_, fields) -> fields |> List.forall (snd >> nested)
                | HirFixedArray values -> values |> List.forall nested
                | HirFixedArrayRepeat(value, _) -> nested value
                | HirMatch(subject, _, arms, _) ->
                    nested subject
                    && (arms
                        |> List.forall (fun arm -> arm.Condition |> Option.forall nested && nested arm.Value))
                | HirFail(_, operand, _, _)
                | HirAttempt(operand, _, _, _, _)
                | HirTryResult(operand, _, _, _, _, _, _, _) -> nested operand
                | HirCatch(operand, _, handler, _) -> nested operand && nested handler
                | _ -> true

            match value.Kind with
            | HirErasedPack _ when allowPack -> true
            | _ -> nested value

        let invalidErasedPackOrigins =
            let rec verifyStatement current =
                let expression = validErasedPackExpression false
                let all = List.forall verifyStatement

                match current with
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> expression value
                | HirFieldAssignment(target, value, _) -> expression target && expression value
                | HirIf(condition, yes, no, _) -> expression condition && all yes && all no
                | HirWhile(condition, body, _) -> expression condition && all body
                | HirLoop(body, _)
                | HirBlock(body, _) -> all body
                | _ -> true

            allBodies
            |> List.exists (fun body -> body.Statements |> List.forall verifyStatement |> not)

        let rec opaquePacks (expression: HirExpression) =
            let many values = values |> List.collect opaquePacks

            match expression.Kind with
            | HirOpaquePack(_, nested) -> expression.Type :: opaquePacks nested
            | HirErasedPack(_, _, nested) -> opaquePacks nested
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirAtomicOperation(_, _, values)
            | HirSumCase(_, _, values) -> many values
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _) -> opaquePacks nested
            | HirBinary(left, _, right) -> opaquePacks left @ opaquePacks right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> opaquePacks)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> opaquePacks value
            | HirMatch(subject, _, arms, _) ->
                opaquePacks subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map opaquePacks |> Option.defaultValue [])
                       @ opaquePacks arm.Value))
            | HirFail(_, value, _, _)
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _) -> opaquePacks value
            | HirCatch(value, _, handler, _) -> opaquePacks value @ opaquePacks handler
            | _ -> []

        let rec validOpaqueStatement functionId statement =
            let empty value = opaquePacks value |> List.isEmpty

            let all statements =
                statements |> List.forall (validOpaqueStatement functionId)

            let owned =
                program.OpaqueInterfaces
                |> List.tryFind (fun opaque -> opaque.FunctionId = functionId)

            match statement with
            | HirReturn(_, ({ Kind = HirOpaquePack _ } as value), _) ->
                opaquePacks value = [ value.Type ]
                && (Map.tryFind value.Type opaqueByType
                    |> Option.exists (fun opaque -> opaque.FunctionId = functionId))
            | HirReturn(_, value, _) -> owned.IsNone && empty value
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirUse(_, _, _, value, _) -> empty value
            | HirFieldAssignment(target, value, _) -> empty target && empty value
            | HirIf(condition, yes, no, _) -> empty condition && all yes && all no
            | HirWhile(condition, body, _) -> empty condition && all body
            | HirLoop(body, _)
            | HirBlock(body, _) -> all body
            | _ -> true

        let rec directOpaqueReturns statements =
            statements
            |> List.collect (function
                | HirReturn(_, { Kind = HirOpaquePack _ }, _) -> [ () ]
                | HirIf(_, yes, no, _) -> directOpaqueReturns yes @ directOpaqueReturns no
                | HirWhile(_, body, _)
                | HirLoop(body, _)
                | HirBlock(body, _) -> directOpaqueReturns body
                | _ -> [])

        let invalidOpaquePackOrigins =
            (allBodies
             |> List.exists (fun body -> body.Statements |> List.forall (validOpaqueStatement body.FunctionId) |> not))
            || (allBodies
                |> List.exists (fun body ->
                    match Map.tryFind body.ResultType opaqueByType with
                    | Some opaque -> opaque.FunctionId <> body.FunctionId
                    | None -> false))
            || (program.OpaqueInterfaces
                |> List.exists (fun opaque ->
                    Map.tryFind opaque.FunctionId ordinaryBodiesById
                    |> Option.exists (fun owner -> directOpaqueReturns owner.Statements |> List.isEmpty)))

        let opaqueIds = program.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList

        let hiddenIds = Set.union opaqueIds erasedIds

        let hiddenContainingTypes =
            SemanticTypeGraph.typesReaching userTypes semanticTypeChildren hiddenIds

        let containsHidden typeId = hiddenContainingTypes.Contains typeId

        let invalidHiddenInterfaceMetadata =
            (program.Interfaces
             |> List.exists (fun interface' ->
                 (interface'.Constraints
                  |> List.exists (fun constraint' ->
                      containsHidden constraint'.Subject
                      || (constraint'.Arguments |> List.exists containsHidden)))
                 || (interface'.AssociatedTypes |> List.exists (snd >> Option.exists containsHidden))
                 || (interface'.AssociatedConsts
                     |> List.exists (fun (typeId, value) ->
                         containsHidden typeId
                         || (value |> Option.exists (fun expression -> containsHidden expression.Type))))
                 || (interface'.Methods
                     |> List.exists (fun method' ->
                         (method'.ParameterTypes |> List.exists containsHidden)
                         || containsHidden method'.ResultType
                         || (method'.FailureType |> Option.exists containsHidden)))))
            || (program.Conformances
                |> List.exists (fun conformance ->
                    containsHidden conformance.TargetTypeId
                    || (conformance.InterfaceArguments |> List.exists containsHidden)
                    || (conformance.AssociatedTypes |> List.exists containsHidden)
                    || (conformance.AssociatedConsts
                        |> List.exists (fun expression -> containsHidden expression.Type))))

        let invalidOpaqueTypePositions =
            (programTypes
             |> List.exists (fun definition ->
                 (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                 |> List.exists (fun field -> opaqueIds.Contains field.Type)))
            || (allBodies
                |> List.exists (fun body ->
                    (body.Parameters
                     |> List.exists (fun parameter -> opaqueIds.Contains parameter.Type))
                    || (body.FailureType |> Option.exists opaqueIds.Contains)))
            || (program.TypeApplications
                |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))
            || (program.FunctionApplications
                |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))

        let applicationTemplates =
            program.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template)
            |> Map.ofList

        let functionApplicationsById =
            program.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        let dispositionCopyCore =
            OwnershipObligations.isDispositionCopy
                (fun typeId ->
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome))
                (fun typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = HirBox _ }
                    | Some { Kind = HirList _ }
                    | Some { Kind = HirOwnedArray _ }
                    | Some { Kind = HirErasedInterface _ } -> Some DispositionStorageOwner
                    | Some { Kind = HirSmallList(payload, _, _) } ->
                        Some(DispositionAggregate(false, false, [ payload ]))
                    | Some definition ->
                        Some(
                            DispositionAggregate(
                                definition.MoveOnlyRoot,
                                definition.MustDropRoot,
                                (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                |> List.map _.Type
                            )
                        )
                    | None ->
                        Map.tryFind typeId fixedArrays
                        |> Option.map (fun array -> DispositionFixedArray(array.Length, array.ElementTypeId)))

        let dispositionCopy _ typeId = dispositionCopyCore typeId

        let emptyCaseUpdateType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                definition.Kind = HirUnion
                && not definition.MoveOnlyRoot
                && not definition.MustDropRoot
                && (definition.Cases |> List.exists (fun case -> case.Fields.IsEmpty)))

        let effectiveBody functionId =
            match Map.tryFind functionId bodiesById with
            | Some body -> Some body
            | None ->
                Map.tryFind functionId functionApplicationsById
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateFunctionId applicationTemplates
                    |> Option.bind (fun template ->
                        if template.Parameters.Length <> application.Arguments.Length then
                            None
                        else
                            let substitution =
                                List.zip template.Parameters application.Arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList

                            let parameters =
                                template.Body.Parameters
                                |> List.map (fun parameter ->
                                    { parameter with
                                        Type = substitute substitution parameter.Type })

                            Some
                                { template.Body with
                                    FunctionId = application.FunctionId
                                    BodyId = application.BodyId
                                    OwnerTypeId = template.Body.OwnerTypeId |> Option.map (substitute substitution)
                                    Parameters = parameters
                                    TakeFailureDispositions =
                                        template.Body.TakeFailureDispositions
                                        |> List.filter (fun (index, _) ->
                                            parameters
                                            |> List.tryItem index
                                            |> Option.exists (fun parameter ->
                                                parameter.Mode = Take
                                                && not (dispositionCopy Set.empty parameter.Type)))
                                        |> List.map (fun (index, dispositions) ->
                                            index,
                                            dispositions
                                            |> List.map (function
                                                | Transferred typeId -> Transferred(substitute substitution typeId)
                                                | EnvironmentDischarged typeId ->
                                                    EnvironmentDischarged(substitute substitution typeId)
                                                | Invoked typeId -> Invoked(substitute substitution typeId)
                                                | disposition -> disposition))
                                    ResultType = substitute substitution template.Body.ResultType
                                    FailureType = template.Body.FailureType |> Option.map (substitute substitution) }))

        let importedFunctionsById =
            program.ImportedFunctions
            |> List.map (fun imported -> imported.FunctionId, imported)
            |> Map.ofList

        let tryImportedFunction functionId =
            let importedId =
                Map.tryFind functionId functionApplicationsById
                |> Option.map _.TemplateFunctionId
                |> Option.defaultValue functionId

            Map.tryFind importedId importedFunctionsById

        let importedCleanup owner target =
            Map.tryFind target importedFunctionsById
            |> Option.exists (fun cleanup ->
                cleanup.IsCleanup
                && cleanup.OwnerTypeId = Some owner
                && cleanup.HasReceiver
                && cleanup.ParameterRoles = [ Ordinary ]
                && cleanup.ParameterModes = [ Take ]
                && cleanup.ParameterTypes = [ owner ]
                && cleanup.ResultType = builtins.Unit
                && cleanup.FailureType.IsNone
                && cleanup.NoAlloc
                && not cleanup.MayPanic
                && not cleanup.MayTrap)

        let summaryCalls statements =
            let calls = System.Collections.Generic.HashSet<FunctionId>()
            let expressions = System.Collections.Generic.Stack<HirExpression>()
            let pendingStatements = System.Collections.Generic.Stack<HirStatement>()
            let pushExpressions values = values |> List.iter expressions.Push

            let pushStatements values =
                values |> List.iter pendingStatements.Push

            pushStatements statements

            while pendingStatements.Count > 0 || expressions.Count > 0 do
                if expressions.Count = 0 then
                    match pendingStatements.Pop() with
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> expressions.Push value
                    | HirFieldAssignment(target, value, _) -> pushExpressions [ target; value ]
                    | HirIf(condition, yes, no, _) ->
                        expressions.Push condition
                        pushStatements yes
                        pushStatements no
                    | HirWhile(condition, nested, _) ->
                        expressions.Push condition
                        pushStatements nested
                    | HirLoop(nested, _)
                    | HirAwaitFor(nested, _)
                    | HirBlock(nested, _) -> pushStatements nested
                    | HirDefer(_, target, _, _) -> calls.Add target |> ignore
                    | HirUse(_, _, target, value, _) ->
                        target
                        |> CleanupTarget.functionId
                        |> Option.iter (fun functionId -> calls.Add functionId |> ignore)

                        expressions.Push value
                    | _ -> ()
                else
                    match expressions.Pop().Kind with
                    | HirCall(target, _, _, arguments) ->
                        calls.Add target |> ignore
                        pushExpressions arguments
                    | HirInterfaceCall(_, _, _, _, _, arguments, _)
                    | HirBoxCreate(_, _, arguments)
                    | HirAtomicOperation(_, _, arguments)
                    | HirSumCase(_, _, arguments)
                    | HirFixedArray arguments -> pushExpressions arguments
                    | HirCallableCall(callable, _, _, arguments) ->
                        expressions.Push callable
                        pushExpressions arguments
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> expressions.Push)
                    | HirListReserve(left, right, _)
                    | HirBinary(left, _, right)
                    | HirCatch(left, _, right, _) -> pushExpressions [ left; right ]
                    | HirListAdd(_, receiver, value, _, _, _, _) -> pushExpressions [ receiver; value ]
                    | HirSmallListSet(receiver, index, value, _, _, _, _) -> pushExpressions [ receiver; index; value ]
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _)
                    | HirIs(value, _, _, _)
                    | HirFail(_, value, _, _)
                    | HirAttempt(value, _, _, _, _)
                    | HirTryResult(value, _, _, _, _, _, _, _)
                    | HirAwait(_, value)
                    | HirFixedArrayRepeat(value, _) -> expressions.Push value
                    | HirProduct(_, fields) -> fields |> List.iter (snd >> expressions.Push)
                    | HirMatch(subject, _, arms, _) ->
                        expressions.Push subject

                        for arm in arms do
                            arm.Condition |> Option.iter expressions.Push
                            expressions.Push arm.Value
                    | _ -> ()

            calls |> Seq.toList

        let summaryFunctionIds =
            [ yield! allBodies |> List.map _.FunctionId
              yield! program.FunctionApplications |> List.map _.FunctionId ]
            |> List.distinct

        let summaryDependencies =
            summaryFunctionIds
            |> List.map (fun functionId ->
                functionId,
                effectiveBody functionId
                |> Option.map (_.Statements >> summaryCalls)
                |> Option.defaultValue []
                |> List.filter (fun target -> effectiveBody target |> Option.isSome)
                |> List.distinct)
            |> Map.ofList

        let summaryDependents =
            summaryFunctionIds
            |> List.map (fun functionId -> functionId, ResizeArray<FunctionId>())
            |> dict

        for KeyValue(source, dependencies) in summaryDependencies do
            for dependency in dependencies do
                summaryDependents[dependency].Add source

        let cleanupBodySafeCache = System.Collections.Generic.Dictionary<FunctionId, bool>()

        let rec cleanupBodySafeCore visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match effectiveBody functionId with
                | None ->
                    tryImportedFunction functionId
                    |> Option.exists (fun imported ->
                        imported.FailureType.IsNone
                        && imported.NoAlloc
                        && not imported.MayPanic
                        && not imported.MayTrap)
                | Some body when body.FailureType.IsSome -> false
                | Some body ->
                    let visiting = Set.add functionId visiting

                    let rec expressionSafe (expression: HirExpression) =
                        let many values = values |> List.forall expressionSafe

                        match expression.Kind with
                        | HirPanic
                        | HirTrap
                        | HirBoxCreate _
                        | HirInterfaceCall _
                        | HirFail _ -> false
                        | HirCall(target, _, _, arguments) -> many arguments && cleanupBodySafe visiting target
                        | HirAtomicOperation(_, _, arguments) -> many arguments
                        | HirTransfer(_, _, nested)
                        | HirOpaquePack(_, nested)
                        | HirErasedPack(_, _, nested)
                        | HirPass(_, _, _, _, nested)
                        | HirField(nested, _)
                        | HirIs(nested, _, _, _) -> expressionSafe nested
                        | HirUnary(_, nested) -> expressionSafe nested
                        | HirBinary(left, operation, right) ->
                            expressionSafe left
                            && expressionSafe right
                            && (match operation with
                                | HirDivide
                                | HirRemainder
                                | HirListAddReserved -> false
                                | _ -> true)
                        | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                        | HirFixedArray values -> many values
                        | HirFixedArrayRepeat(value, _) -> expressionSafe value
                        | HirSumCase(_, _, values) -> many values
                        | HirMatch(subject, _, arms, _) ->
                            expressionSafe subject
                            && (arms
                                |> List.forall (fun arm ->
                                    arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                        | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                        | HirAttempt(value, _, _, _, _)
                        | HirTryResult(value, _, _, _, _, _, _, _) -> expressionSafe value
                        | _ -> true

                    let rec statementSafe (statement: HirStatement) =
                        match statement with
                        | HirLocalDeclaration(_, _, value, _)
                        | HirAssignment(_, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _) -> expressionSafe value
                        | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                        | HirIf(condition, yes, no, _) ->
                            expressionSafe condition
                            && List.forall statementSafe yes
                            && List.forall statementSafe no
                        | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                        | HirLoop(nested, _)
                        | HirAwaitFor(nested, _)
                        | HirBlock(nested, _) -> List.forall statementSafe nested
                        | HirDefer(_, target, _, _) -> cleanupBodySafe visiting target
                        | HirUse(_, _, target, value, _) ->
                            expressionSafe value
                            && (target |> CleanupTarget.functionId |> Option.forall (cleanupBodySafe visiting))
                        | _ -> true

                    body.Statements |> List.forall statementSafe

        and cleanupBodySafe visiting functionId =
            match cleanupBodySafeCache.TryGetValue functionId with
            | true, result -> result
            | _ -> cleanupBodySafeCore visiting functionId

        let bodyExitSafeCache =
            System.Collections.Generic.Dictionary<bool * bool * FunctionId, bool>()

        let rec bodyExitSafeCore requireNoPanic requireNoTrap visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match effectiveBody functionId with
                | None ->
                    tryImportedFunction functionId
                    |> Option.exists (fun imported ->
                        (not requireNoPanic || not imported.MayPanic)
                        && (not requireNoTrap || not imported.MayTrap))
                | Some body ->
                    let visiting = Set.add functionId visiting

                    let rec expressionSafe (expression: HirExpression) =
                        let many values = values |> List.forall expressionSafe

                        match expression.Kind with
                        | HirPanic -> not requireNoPanic
                        | HirTrap -> not requireNoTrap
                        | HirCall(target, _, _, arguments) ->
                            many arguments && bodyExitSafe requireNoPanic requireNoTrap visiting target
                        | HirAtomicOperation(_, _, arguments) -> many arguments
                        | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                            many arguments
                            && (Map.tryFind slot interfaceMethods
                                |> Option.exists (fun (_, _, method') ->
                                    (not requireNoPanic || method'.NoPanic) && (not requireNoTrap || method'.NoTrap)))
                        | HirCallableCall(callable, _, _, arguments) ->
                            many (callable :: arguments)
                            && (Map.tryFind callable.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirCallable contract ->
                                        (not requireNoPanic || contract.NoPanic)
                                        && (not requireNoTrap || contract.NoTrap)
                                    | _ -> false))
                        | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
                        | HirBoxCreate(_, _, arguments)
                        | HirSumCase(_, _, arguments)
                        | HirFixedArray arguments -> many arguments
                        | HirListReserve(receiver, capacity, _) -> expressionSafe receiver && expressionSafe capacity
                        | HirListAdd(smallList, receiver, value, _, _, _, _) ->
                            (not requireNoPanic || smallList)
                            && expressionSafe receiver
                            && expressionSafe value
                        | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                            expressionSafe receiver && expressionSafe index && expressionSafe value
                        | HirTransfer(_, _, nested)
                        | HirOpaquePack(_, nested)
                        | HirErasedPack(_, _, nested)
                        | HirPass(_, _, _, _, nested)
                        | HirField(nested, _)
                        | HirIs(nested, _, _, _)
                        | HirFail(_, nested, _, _)
                        | HirAttempt(nested, _, _, _, _)
                        | HirTryResult(nested, _, _, _, _, _, _, _)
                        | HirAwait(_, nested) -> expressionSafe nested
                        | HirUnary(operation, nested) ->
                            expressionSafe nested
                            && (not requireNoPanic
                                || (operation <> HirNegate
                                    && operation <> HirSharedRetain
                                    && operation <> HirSharedDowngrade
                                    && operation <> HirWeakUpgrade))
                        | HirBinary(left, operation, right) ->
                            expressionSafe left
                            && expressionSafe right
                            && (not requireNoPanic
                                || (operation <> HirAdd
                                    && operation <> HirSubtract
                                    && operation <> HirMultiply
                                    && operation <> HirDivide
                                    && operation <> HirRemainder
                                    && operation <> HirSpanPrefix
                                    && operation <> HirMutableSpanSplitAt
                                    && operation <> HirFixedArrayIndex
                                    && operation <> HirListAddReserved))
                        | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                        | HirFixedArrayRepeat(value, _) -> expressionSafe value
                        | HirMatch(subject, _, arms, _) ->
                            expressionSafe subject
                            && (arms
                                |> List.forall (fun arm ->
                                    arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                        | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                        | _ -> true

                    let rec statementSafe =
                        function
                        | HirLocalDeclaration(_, _, value, _)
                        | HirAssignment(_, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _) -> expressionSafe value
                        | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                        | HirIf(condition, yes, no, _) ->
                            expressionSafe condition
                            && List.forall statementSafe yes
                            && List.forall statementSafe no
                        | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                        | HirLoop(nested, _)
                        | HirAwaitFor(nested, _)
                        | HirBlock(nested, _) -> List.forall statementSafe nested
                        | HirDefer(_, target, _, _) -> cleanupBodySafe visiting target
                        | HirUse(_, _, target, value, _) ->
                            expressionSafe value
                            && (target |> CleanupTarget.functionId |> Option.forall (cleanupBodySafe visiting))
                        | _ -> true

                    body.Statements |> List.forall statementSafe

        and bodyExitSafe requireNoPanic requireNoTrap visiting functionId =
            let key = requireNoPanic, requireNoTrap, functionId

            match bodyExitSafeCache.TryGetValue key with
            | true, result -> result
            | _ -> bodyExitSafeCore requireNoPanic requireNoTrap visiting functionId

        let drainBodySafe visiting functionId =
            bodyExitSafe true true visiting functionId

        let bodyNonBlockingCache = System.Collections.Generic.Dictionary<FunctionId, bool>()

        let rec bodyNonBlockingCore visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match effectiveBody functionId with
                | None -> tryImportedFunction functionId |> Option.exists _.NonBlocking
                | Some body ->
                    let visiting = Set.add functionId visiting

                    let rec expressionSafe (expression: HirExpression) =
                        let many values = values |> List.forall expressionSafe

                        match expression.Kind with
                        | HirCall(target, _, _, arguments) -> many arguments && bodyNonBlocking visiting target
                        | HirAtomicOperation _ -> false
                        | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                            many arguments
                            && (Map.tryFind slot interfaceMethods
                                |> Option.exists (fun (_, _, method') -> method'.NonBlocking))
                        | HirCallableCall(callable, _, _, arguments) ->
                            many (callable :: arguments)
                            && (Map.tryFind callable.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirCallable contract -> contract.NonBlocking
                                    | _ -> false))
                        | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
                        | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                                   _) -> false
                        | HirUnary(HirRetainedCallbackFinish _, _) -> false
                        | HirBoxCreate(_, _, arguments)
                        | HirSumCase(_, _, arguments)
                        | HirFixedArray arguments -> many arguments
                        | HirListReserve(receiver, capacity, _) -> expressionSafe receiver && expressionSafe capacity
                        | HirListAdd(_, receiver, value, _, _, _, _) -> expressionSafe receiver && expressionSafe value
                        | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                            expressionSafe receiver && expressionSafe index && expressionSafe value
                        | HirTransfer(_, _, nested)
                        | HirOpaquePack(_, nested)
                        | HirErasedPack(_, _, nested)
                        | HirPass(_, _, _, _, nested)
                        | HirUnary(_, nested)
                        | HirField(nested, _)
                        | HirIs(nested, _, _, _)
                        | HirFail(_, nested, _, _)
                        | HirAttempt(nested, _, _, _, _)
                        | HirTryResult(nested, _, _, _, _, _, _, _)
                        | HirAwait(_, nested)
                        | HirFixedArrayRepeat(nested, _) -> expressionSafe nested
                        | HirBinary(left, _, right)
                        | HirCatch(left, _, right, _) -> expressionSafe left && expressionSafe right
                        | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                        | HirMatch(subject, _, arms, _) ->
                            expressionSafe subject
                            && (arms
                                |> List.forall (fun arm ->
                                    arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                        | _ -> true

                    let rec statementSafe =
                        function
                        | HirLocalDeclaration(_, _, value, _)
                        | HirAssignment(_, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _) -> expressionSafe value
                        | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                        | HirIf(condition, yes, no, _) ->
                            expressionSafe condition
                            && List.forall statementSafe yes
                            && List.forall statementSafe no
                        | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                        | HirLoop(nested, _)
                        | HirAwaitFor(nested, _)
                        | HirBlock(nested, _) -> List.forall statementSafe nested
                        | HirDefer(_, target, _, _) -> bodyNonBlocking visiting target
                        | HirUse(_, _, target, value, _) ->
                            expressionSafe value
                            && (match target with
                                | StaticCleanupTarget target -> bodyNonBlocking visiting target
                                | CallableEnvironmentCleanupTarget _ -> false)
                        | _ -> true

                    body.Statements |> List.forall statementSafe

        and bodyNonBlocking visiting functionId =
            match bodyNonBlockingCache.TryGetValue functionId with
            | true, result -> result
            | _ -> bodyNonBlockingCore visiting functionId

        let functionEffectFacts functionId =
            match effectiveBody functionId with
            | Some body ->
                { Domains = body.Effects
                  Blocking = body.Blocking }
            | None ->
                Map.tryFind functionId functionApplicationsById
                |> Option.map (fun application ->
                    { Domains = application.Effects
                      Blocking = application.Blocking })
                |> Option.orElseWith (fun () ->
                    tryImportedFunction functionId
                    |> Option.map (fun imported ->
                        { Domains = imported.Effects
                          Blocking = imported.Blocking }))
                |> Option.defaultValue EffectFacts.unknown

        let bodyEffectFacts functionId =
            match effectiveBody functionId with
            | None -> functionEffectFacts functionId
            | Some body ->
                let many values =
                    values |> List.fold EffectFacts.join EffectFacts.none

                let thread blocking =
                    { Domains = Set.singleton EffectDomain.Thread
                      Blocking = blocking }

                let rec expressionFacts (expression: HirExpression) =
                    let nested values =
                        values |> List.map expressionFacts |> many

                    match expression.Kind with
                    | HirCall(target, _, _, arguments) ->
                        EffectFacts.join (nested arguments) (functionEffectFacts target)
                    | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                        let contract =
                            Map.tryFind slot interfaceMethods
                            |> Option.map (fun (_, _, method') ->
                                { Domains = method'.Effects
                                  Blocking = method'.Blocking })
                            |> Option.defaultValue EffectFacts.unknown

                        EffectFacts.join (nested arguments) contract
                    | HirCallableCall(callable, _, _, arguments) ->
                        let contract =
                            Map.tryFind callable.Type typeDefinitions
                            |> Option.bind (fun definition ->
                                match definition.Kind with
                                | HirCallable contract ->
                                    Some
                                        { Domains = contract.Effects
                                          Blocking = contract.Blocking }
                                | _ -> None)
                            |> Option.defaultValue EffectFacts.unknown

                        EffectFacts.join (nested (callable :: arguments)) contract
                    | HirBinary(storage, HirRetainedCallbackStart _, value) ->
                        EffectFacts.join (nested [ storage; value ]) (thread BlockingPolicy.NonBlocking)
                    | HirUnary(HirRetainedCallbackFinish _, value) ->
                        EffectFacts.join (expressionFacts value) (thread BlockingPolicy.Blocking)
                    | HirBinary(left, HirStructuredChildStart _, right) ->
                        EffectFacts.join (nested [ left; right ]) (thread BlockingPolicy.NonBlocking)
                    | HirStructuredCallbackScope(_, arguments) ->
                        EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                    | HirAtomicOperation(_, _, arguments) ->
                        EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                    | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                               value) ->
                        EffectFacts.join
                            (expressionFacts value)
                            { Domains = Set.empty
                              Blocking = BlockingPolicy.Blocking }
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> nested
                    | HirBoxCreate(_, _, arguments)
                    | HirSumCase(_, _, arguments)
                    | HirFixedArray arguments -> nested arguments
                    | HirListReserve(receiver, capacity, _) -> nested [ receiver; capacity ]
                    | HirListAdd(_, receiver, value, _, _, _, _) -> nested [ receiver; value ]
                    | HirSmallListSet(receiver, index, value, _, _, _, _) -> nested [ receiver; index; value ]
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _)
                    | HirIs(value, _, _, _)
                    | HirFail(_, value, _, _)
                    | HirAttempt(value, _, _, _, _)
                    | HirTryResult(value, _, _, _, _, _, _, _)
                    | HirAwait(_, value)
                    | HirFixedArrayRepeat(value, _) -> expressionFacts value
                    | HirBinary(left, _, right)
                    | HirCatch(left, _, right, _) -> nested [ left; right ]
                    | HirProduct(_, fields) -> fields |> List.map snd |> nested
                    | HirMatch(subject, _, arms, _) ->
                        subject
                        :: (arms
                            |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                        |> nested
                    | _ -> EffectFacts.none

                let rec statementFacts =
                    function
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> expressionFacts value
                    | HirFieldAssignment(target, value, _) -> many [ expressionFacts target; expressionFacts value ]
                    | HirIf(condition, yes, no, _) ->
                        many
                            [ expressionFacts condition
                              yes |> List.map statementFacts |> many
                              no |> List.map statementFacts |> many ]
                    | HirWhile(condition, nested, _) ->
                        many [ expressionFacts condition; nested |> List.map statementFacts |> many ]
                    | HirLoop(nested, _)
                    | HirAwaitFor(nested, _)
                    | HirBlock(nested, _) -> nested |> List.map statementFacts |> many
                    | HirDefer(_, target, _, _) -> functionEffectFacts target
                    | HirUse(_, _, target, value, _) ->
                        target
                        |> CleanupTarget.functionId
                        |> Option.map functionEffectFacts
                        |> Option.defaultValue
                            { Domains = Set.empty
                              Blocking = BlockingPolicy.Blocking }
                        |> EffectFacts.join (expressionFacts value)
                    | _ -> EffectFacts.none

                body.Statements |> List.map statementFacts |> many

        let effectBodySafeCache =
            System.Collections.Generic.Dictionary<bool * FunctionId, bool>()

        let rec effectBodySafeCore requirePure visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match effectiveBody functionId with
                | None ->
                    tryImportedFunction functionId
                    |> Option.exists (fun imported -> imported.NoAlloc && (not requirePure || imported.Pure))
                | Some body ->
                    let visiting = Set.add functionId visiting

                    let rec expressionSafe (expression: HirExpression) =
                        let many values = values |> List.forall expressionSafe

                        match expression.Kind with
                        | HirBoxCreate _ -> false
                        | HirCall(target, _, _, arguments) ->
                            many arguments && effectBodySafe requirePure visiting target
                        | HirAtomicOperation(_, _, arguments) -> many arguments && not requirePure
                        | HirCallableCall(callable, _, _, arguments) ->
                            many (callable :: arguments)
                            && not requirePure
                            && (Map.tryFind callable.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirCallable contract -> contract.NoAlloc
                                    | _ -> false))
                        | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
                        | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                            many arguments
                            && (Map.tryFind slot interfaceMethods
                                |> Option.exists (fun (_, _, method') ->
                                    method'.NoAlloc && (not requirePure || method'.Pure)))
                        | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                                   nested) -> expressionSafe nested && not requirePure
                        | HirTransfer(_, _, nested)
                        | HirOpaquePack(_, nested)
                        | HirErasedPack(_, _, nested)
                        | HirPass(_, _, _, _, nested)
                        | HirUnary(_, nested)
                        | HirField(nested, _)
                        | HirIs(nested, _, _, _)
                        | HirFail(_, nested, _, _)
                        | HirAttempt(nested, _, _, _, _)
                        | HirTryResult(nested, _, _, _, _, _, _, _) -> expressionSafe nested
                        | HirBinary(left, _, right) -> expressionSafe left && expressionSafe right
                        | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                        | HirFixedArray values -> many values
                        | HirFixedArrayRepeat(value, _) -> expressionSafe value
                        | HirSumCase(_, _, values) -> many values
                        | HirMatch(subject, _, arms, _) ->
                            expressionSafe subject
                            && (arms
                                |> List.forall (fun arm ->
                                    arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                        | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                        | _ -> true

                    let rec statementSafe =
                        function
                        | HirLocalDeclaration(_, _, value, _)
                        | HirAssignment(_, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _) -> expressionSafe value
                        | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                        | HirIf(condition, yes, no, _) ->
                            expressionSafe condition
                            && List.forall statementSafe yes
                            && List.forall statementSafe no
                        | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                        | HirLoop(nested, _)
                        | HirAwaitFor(nested, _)
                        | HirBlock(nested, _) -> List.forall statementSafe nested
                        | HirDefer(_, target, _, _) -> effectBodySafe requirePure visiting target
                        | HirUse(_, _, target, value, _) ->
                            expressionSafe value
                            && (match target with
                                | StaticCleanupTarget target -> effectBodySafe requirePure visiting target
                                | CallableEnvironmentCleanupTarget _ -> not requirePure)
                        | _ -> true

                    body.Statements |> List.forall statementSafe

        and effectBodySafe requirePure visiting functionId =
            let key = requirePure, functionId

            match effectBodySafeCache.TryGetValue key with
            | true, result -> result
            | _ -> effectBodySafeCore requirePure visiting functionId

        let solveBooleanSummary
            (cache: System.Collections.Generic.Dictionary<'Key, bool>)
            (key: FunctionId -> 'Key)
            (evaluate: FunctionId -> bool)
            =
            let pending = System.Collections.Generic.Queue<FunctionId>()
            let queued = System.Collections.Generic.HashSet<FunctionId>()

            for functionId in summaryFunctionIds do
                cache[key functionId] <- true
                pending.Enqueue functionId
                queued.Add functionId |> ignore

            while pending.Count > 0 do
                let functionId = pending.Dequeue()
                queued.Remove functionId |> ignore
                let cacheKey = key functionId
                let result = evaluate functionId

                if cache[cacheKey] <> result then
                    cache[cacheKey] <- result

                    for dependent in summaryDependents[functionId] do
                        if queued.Add dependent then
                            pending.Enqueue dependent

        solveBooleanSummary cleanupBodySafeCache id (cleanupBodySafeCore Set.empty)
        solveBooleanSummary bodyNonBlockingCache id (bodyNonBlockingCore Set.empty)

        for requireNoPanic, requireNoTrap in [ true, false; false, true; true, true ] do
            solveBooleanSummary
                bodyExitSafeCache
                (fun functionId -> requireNoPanic, requireNoTrap, functionId)
                (bodyExitSafeCore requireNoPanic requireNoTrap Set.empty)

        for requirePure in [ true; false ] do
            solveBooleanSummary
                effectBodySafeCache
                (fun functionId -> requirePure, functionId)
                (effectBodySafeCore requirePure Set.empty)

        let dispositionBodies =
            (allBodies |> List.map (fun body -> body.FunctionId, body))
            @ (program.FunctionApplications
               |> List.choose (fun application ->
                   effectiveBody application.FunctionId
                   |> Option.map (fun body -> body.FunctionId, body)))
            |> Map.ofList

        let interfaceTarget subject interfaceId interfaceArguments slot =
            selectExactConformance subject interfaceId interfaceArguments
            |> Option.bind (fun (conformance, _) ->
                conformance.MethodBindings |> List.tryFind (fst >> (=) slot) |> Option.map snd)

        let directTakenLocal (value: HirExpression) =
            match value.Kind with
            | HirPass(index, Take, true, _, { Kind = HirLocal local }) -> Some(index, local)
            | _ -> None

        let dispositionFunction functionId =
            Map.tryFind functionId functionApplicationsById
            |> Option.map _.TemplateFunctionId
            |> Option.defaultValue functionId

        let directDisposition target =
            let semanticTarget = dispositionFunction target

            match effectiveBody semanticTarget with
            | Some body when body.FailureType.IsSome -> None
            | Some body when body.IsCleanup -> Some(Discharged target)
            | Some _ -> Some(Committed target)
            | None when
                Map.tryFind semanticTarget importedFunctionsById
                |> Option.exists (fun imported ->
                    imported.OwnerTypeId
                    |> Option.exists (fun owner -> importedCleanup owner semanticTarget))
                ->
                Some(Discharged target)
            | None when
                Map.tryFind semanticTarget importedFunctionsById
                |> Option.exists (fun imported -> not imported.IsCleanup && imported.FailureType.IsNone)
                ->
                Some(Committed target)
            | None -> None

        let invocationDependencies =
            Dictionary<FunctionId * int, Set<(FunctionId * int) * (FunctionId * int)>>()

        let analyzeDisposition (body: HirBody) (parameter: HirParameter) =
            let parameterLocal = parameter.LocalId

            let key =
                body.FunctionId, (body.Parameters |> List.findIndex (fun value -> value.LocalId = parameterLocal))

            let rec analyzeExpression inFailurePayload (value: HirExpression) =
                let many values =
                    values
                    |> List.map (analyzeExpression inFailurePayload)
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)

                let call target values =
                    let mutable nested = many values

                    for value in values do
                        match value.Kind with
                        | HirPass(index, Take, _, _, { Kind = HirClosedThunk(thunk, captures, _, _) }) ->
                            for _, capture in captures do
                                match directTakenLocal capture with
                                | Some(captureIndex, local) when local = parameterLocal ->
                                    match directDisposition target with
                                    | Some disposition -> nested <- Set.add disposition (fst nested), snd nested
                                    | None ->
                                        let known =
                                            match invocationDependencies.TryGetValue key with
                                            | true, values -> values
                                            | _ -> Set.empty

                                        invocationDependencies[key] <-
                                            Set.add ((target, index), (thunk, captureIndex)) known
                                | _ -> ()
                        | _ -> ()

                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match directDisposition target with
                            | Some disposition -> Set.add disposition dispositions, dependencies
                            | None -> dispositions, Set.add (target, index) dependencies)
                        nested

                match value.Kind with
                | HirTransfer(true, _, { Kind = HirLocal local }) when local = parameterLocal ->
                    if inFailurePayload then
                        Set.singleton Returned, Set.empty
                    else
                        Set.empty, Set.empty
                | HirCall(target, _, _, values) -> call target values
                | HirCallableCall(callable, _, _, values) ->
                    let dispositions, dependencies = many (callable :: values)

                    match directTakenLocal callable with
                    | Some(_, local) when local = parameterLocal ->
                        Set.add (Invoked parameter.Type) dispositions, dependencies
                    | _ -> dispositions, dependencies
                | HirListAdd(_, receiver, added, _, _, _, HirPropagate _) ->
                    let receiverDispositions, receiverDependencies = analyzeExpression false receiver
                    let addedDispositions, addedDependencies = analyzeExpression true added

                    Set.union receiverDispositions addedDispositions, Set.union receiverDependencies addedDependencies
                | HirListAdd(_, receiver, added, _, _, _, HirCapture) -> many [ receiver; added ]
                | HirSmallListSet(receiver, index, added, _, _, _, HirPropagate _) ->
                    let receiverDispositions, receiverDependencies = analyzeExpression false receiver
                    let indexDispositions, indexDependencies = analyzeExpression false index
                    let addedDispositions, addedDependencies = analyzeExpression true added

                    Set.unionMany [ receiverDispositions; indexDispositions; addedDispositions ],
                    Set.unionMany [ receiverDependencies; indexDependencies; addedDependencies ]
                | HirSmallListSet(receiver, index, added, _, _, _, HirCapture) -> many [ receiver; index; added ]
                | HirInterfaceCall(subject, interfaceId, slot, _, _, values, interfaceArguments) ->
                    interfaceTarget subject interfaceId interfaceArguments slot
                    |> Option.map (fun target -> call target values)
                    |> Option.toList
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (many values)
                | HirBoxCreate(_, _, values) ->
                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                        (many values)
                | HirStructuredCallbackScope(_, values) ->
                    let dispositions, dependencies = many values

                    values
                    |> List.indexed
                    |> List.choose (fun (index, value) ->
                        match value.Kind with
                        | HirPass(_, Take, true, _, { Kind = HirLocal local })
                        | HirTransfer(true, _, { Kind = HirLocal local }) -> Some(index, local)
                        | _ -> None)
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match index with
                            | 1 -> Set.add (EnvironmentDischarged parameter.Type) dispositions, dependencies
                            | 2 -> Set.add (Invoked parameter.Type) dispositions, dependencies
                            | _ -> dispositions, dependencies)
                        (dispositions, dependencies)
                | HirFail(_, nested, _, HirPropagate _) -> analyzeExpression true nested
                | HirFail(_, nested, _, HirCapture) -> analyzeExpression false nested
                | HirTransfer(_, _, nested)
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _) -> analyzeExpression inFailurePayload nested
                | HirBinary(left, _, right) -> many [ left; right ]
                | HirProduct(_, fields) -> fields |> List.map snd |> many
                | HirFixedArray values -> many values
                | HirFixedArrayRepeat(value, _) -> analyzeExpression inFailurePayload value
                | HirSumCase(_, _, values) -> many values
                | HirMatch(subject, _, arms, _) ->
                    subject
                    :: (arms
                        |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                    |> many
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirTryResult(({ Kind = HirLocal local } as nested), _, _, _, _, _, _, HirPropagate _) when
                    local = parameterLocal
                    ->
                    let dispositions, dependencies = analyzeExpression inFailurePayload nested
                    Set.add Returned dispositions, dependencies
                | HirAttempt(nested, _, _, _, _)
                | HirTryResult(nested, _, _, _, _, _, _, _)
                | HirAwait(_, nested) -> analyzeExpression inFailurePayload nested
                | _ -> Set.empty, Set.empty

            let rec statement =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _) -> analyzeExpression false value
                | HirFieldAssignment(target, value, _) ->
                    let firstRead, firstTake = analyzeExpression false target
                    let secondRead, secondTake = analyzeExpression false value
                    Set.union firstRead secondRead, Set.union firstTake secondTake
                | HirIf(condition, yes, no, _) ->
                    sequence (HirExpressionStatement(condition, condition.Origin) :: yes @ no)
                | HirWhile(condition, nested, _) ->
                    sequence (HirExpressionStatement(condition, condition.Origin) :: nested)
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> sequence nested
                | HirUse(_, _, target, value, _) ->
                    let dispositions, dependencies = analyzeExpression false value

                    match value.Kind with
                    | HirLocal local
                    | HirTransfer(true, _, { Kind = HirLocal local }) when local = parameterLocal ->
                        let disposition =
                            match target with
                            | StaticCleanupTarget target -> Discharged target
                            | CallableEnvironmentCleanupTarget typeId -> EnvironmentDischarged typeId

                        Set.add disposition dispositions, dependencies
                    | _ ->
                        match value.Kind with
                        | HirUnary(HirOwnedArrayFromList,
                                   { Kind = HirPass(_, Take, true, _, { Kind = HirLocal local }) }) when
                            local = parameterLocal
                            ->
                            Set.add (Transferred value.Type) dispositions, dependencies
                        | _ -> dispositions, dependencies
                | HirDefer(_, target, captures, _) when
                    captures
                    |> List.exists (fun (local, mode, _, _) -> local = parameterLocal && mode = Take)
                    ->
                    (directDisposition target |> Option.toList |> Set.ofList), Set.empty
                | _ -> Set.empty, Set.empty

            and sequence statements =
                statements
                |> List.map statement
                |> List.fold
                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                        Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                    (Set.empty, Set.empty)

            sequence body.Statements

        let dispositionAnalyses =
            dispositionBodies
            |> Map.toList
            |> List.collect (fun (functionId, body) ->
                body.Parameters
                |> List.mapi (fun index parameter -> index, parameter)
                |> List.filter (fun (_, parameter) ->
                    body.FailureType.IsSome
                    && not (body.FailureType |> Option.exists isBox)
                    && parameter.Mode = Take
                    && not (dispositionCopy Set.empty parameter.Type))
                |> List.map (fun (index, parameter) -> (functionId, index), analyzeDisposition body parameter))
            |> Map.ofList

        let dispositionOwnerTypes =
            dispositionBodies
            |> Map.toList
            |> List.collect (fun (functionId, body) ->
                body.Parameters
                |> List.mapi (fun index parameter -> (functionId, index), parameter.Type))
            |> Map.ofList

        let initialDispositionSummaries =
            program.ImportedFunctions
            |> List.collect (fun imported ->
                imported.TakeFailureDispositions
                |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
            |> List.fold (fun state (key, values) -> Map.add key values state) Map.empty

        let verifiedDispositionSummaries =
            OwnershipObligations.resolveTakeFailureDispositions
                id
                directDisposition
                (invocationDependencies
                 |> Seq.map (fun pair -> pair.Key, pair.Value)
                 |> Map.ofSeq)
                dispositionOwnerTypes
                initialDispositionSummaries
                dispositionAnalyses

        let invalidTakeFailureDispositions =
            dispositionBodies
            |> Map.exists (fun functionId body ->
                let expected =
                    body.Parameters
                    |> List.mapi (fun index parameter -> index, parameter)
                    |> List.choose (fun (index, parameter) ->
                        if
                            body.FailureType.IsSome
                            && not (body.FailureType |> Option.exists isBox)
                            && parameter.Mode = Take
                            && not (dispositionCopy Set.empty parameter.Type)
                        then
                            let key = functionId, index

                            let values =
                                match Map.tryFind key dispositionAnalyses with
                                | Some(_, dependencies) when
                                    dependencies
                                    |> Set.forall (fun dependency ->
                                        Map.tryFind dependency verifiedDispositionSummaries
                                        |> Option.exists (Set.isEmpty >> not))
                                    ->
                                    Map.tryFind key verifiedDispositionSummaries |> Option.defaultValue Set.empty
                                | _ -> Set.empty

                            Some(index, values |> Set.toList)
                        else
                            None)

                expected <> body.TakeFailureDispositions
                || expected |> List.exists (snd >> List.isEmpty))

        let bodyRoles =
            (allBodies
             |> List.map (fun body -> body.FunctionId, (body.Parameters |> List.map _.Role)))
            @ (program.FunctionApplications
               |> List.choose (fun application ->
                   Map.tryFind application.TemplateFunctionId applicationTemplates
                   |> Option.map (fun template ->
                       application.FunctionId, (template.Body.Parameters |> List.map _.Role))))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.ParameterRoles))
            |> Map.ofList

        let bodyRelations =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.Relations))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.Relations))
            |> Map.ofList

        let bodyAccessSummaries =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.AccessSummary))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.AccessSummary))
            |> Map.ofList

        let bodyDispositions =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.TakeFailureDispositions))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.TakeFailureDispositions))
            |> Map.ofList

        let bodyReceivers =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.HasReceiver))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.HasReceiver))
            |> Map.ofList

        let callSignatures =
            program.FunctionApplications
            |> List.choose (fun application ->
                Map.tryFind application.TemplateFunctionId applicationTemplates
                |> Option.bind (fun template ->
                    if template.Parameters.Length <> application.Arguments.Length then
                        None
                    else
                        let substitution =
                            List.zip template.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        Some(
                            application.FunctionId,
                            (template.Body.Parameters |> List.map _.Mode,
                             template.Body.Parameters |> List.map (_.Type >> substitute substitution),
                             substitute substitution template.Body.ResultType,
                             template.Body.FailureType |> Option.map (substitute substitution))
                        )))
            |> List.fold
                (fun signatures (functionId, signature) -> Map.add functionId signature signatures)
                bodySignatures

        let hasConcurrencySignature target primitive modes types result failure =
            Map.tryFind target concurrencyPrimitiveRows = Some primitive
            && Map.tryFind target callSignatures = Some(modes, types, result, failure)

        let callExecutionRows =
            [ yield! allBodies |> List.map (fun body -> body.FunctionId, body.PublishedExecution)
              yield!
                  program.ImportedFunctions
                  |> List.map (fun imported -> imported.FunctionId, imported.Execution)
              yield!
                  program.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, method'.Execution) ]

        let mutable invalidCallExecutionMetadata =
            callExecutionRows
            |> List.groupBy fst
            |> List.exists (fun (_, rows) -> rows |> List.map snd |> List.distinct |> List.length <> 1)

        let mutable callExecutions = callExecutionRows |> List.distinctBy fst |> Map.ofList

        let mutable callExecutionsChanged = true

        while callExecutionsChanged do
            callExecutionsChanged <- false

            for application in program.FunctionApplications do
                match
                    Map.tryFind application.TemplateFunctionId callExecutions,
                    Map.tryFind application.FunctionId callExecutions
                with
                | Some expected, None ->
                    callExecutions <- Map.add application.FunctionId expected callExecutions
                    callExecutionsChanged <- true
                | Some expected, Some actual when expected <> actual -> invalidCallExecutionMetadata <- true
                | _ -> ()

        invalidCallExecutionMetadata <-
            invalidCallExecutionMetadata
            || (program.FunctionApplications
                |> List.exists (fun application ->
                    not (callExecutions.ContainsKey application.FunctionId)
                    || not (callExecutions.ContainsKey application.TemplateFunctionId)))

        let callUnsafeObligations =
            [ yield! allBodies |> List.map (fun body -> body.FunctionId, body.UnsafeCallerObligation)
              yield!
                  program.ImportedFunctions
                  |> List.map (fun imported -> imported.FunctionId, imported.UnsafeCallerObligation)
              yield!
                  program.FunctionApplications
                  |> List.choose (fun application ->
                      Map.tryFind application.TemplateFunctionId applicationTemplates
                      |> Option.map (fun template -> application.FunctionId, template.Body.UnsafeCallerObligation)) ]
            |> Map.ofList

        let mutable callRuntimeHostEntries =
            [ yield!
                  program.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, method'.EntersRuntimeHost)
              yield!
                  program.ImportedFunctions
                  |> List.map (fun imported -> imported.FunctionId, imported.EntersRuntimeHost)
              yield! allBodies |> List.map (fun body -> body.FunctionId, body.EntersRuntimeHost) ]
            |> Map.ofList

        let mutable callRuntimeHostEntriesChanged = true

        while callRuntimeHostEntriesChanged do
            callRuntimeHostEntriesChanged <- false

            for application in program.FunctionApplications do
                match Map.tryFind application.TemplateFunctionId callRuntimeHostEntries with
                | Some expected when Map.tryFind application.FunctionId callRuntimeHostEntries <> Some expected ->
                    callRuntimeHostEntries <- Map.add application.FunctionId expected callRuntimeHostEntries
                    callRuntimeHostEntriesChanged <- true
                | _ -> ()

        let callableExecutionSatisfies required actual =
            required = Selectable || required = actual

        let primitiveConst typeId (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant _ -> typeId = builtins.I32 && value.Type = typeId
            | HirInt64Constant _ -> typeId = builtins.I64 && value.Type = typeId
            | HirUnsignedConstant number ->
                value.Type = typeId
                && ((typeId = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                    || (typeId = builtins.U16 && number <= uint64 System.UInt16.MaxValue)
                    || (typeId = builtins.U32 && number <= uint64 System.UInt32.MaxValue)
                    || typeId = builtins.USize)
            | HirBooleanConstant _ -> typeId = builtins.Bool && value.Type = typeId
            | _ -> false

        let effectiveMethodRelations selected method' =
            RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
            |> Result.toOption

        let validRelationApplication (method': HirInterfaceMethod) (application: AssociatedRelationApplication) =
            let offset = if method'.HasReceiver then 1 else 0

            let valid place =
                let rootType =
                    match place.Root with
                    | ReceiverRoot when method'.HasReceiver -> List.tryHead method'.ParameterTypes
                    | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) method'.ParameterTypes
                    | ResultRoot -> Some method'.ResultType
                    | _ -> None

                rootType |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path)

            valid application.Target && valid application.Source

        let validAssociatedDescriptor descriptor =
            RelationDescriptor.validateSignature true [ Change ] descriptor |> List.isEmpty
            && (descriptor
                |> RelationDescriptor.relations
                |> List.collect RelationDescriptor.places
                |> List.forall (fun place ->
                    match place.Root with
                    | ResultRoot
                    | ReceiverRoot -> true
                    | ParameterRoot _ -> false))

        let validBlocking nonBlocking blocking =
            nonBlocking = (blocking = BlockingPolicy.NonBlocking)

        let invalidEffectMetadata =
            (allBodies
             |> List.exists (fun body ->
                 not (validBlocking body.NonBlocking body.Blocking)
                 || not (
                     EffectFacts.within
                         { Domains = body.Effects
                           Blocking = body.Blocking }
                         (bodyEffectFacts body.FunctionId)
                 )))
            || (program.ImportedFunctions
                |> List.exists (fun function' -> not (validBlocking function'.NonBlocking function'.Blocking)))
            || (program.Interfaces
                |> List.collect _.Methods
                |> List.exists (fun method' -> not (validBlocking method'.NonBlocking method'.Blocking)))
            || (program.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | HirCallable contract -> Some contract
                    | _ -> None)
                |> List.exists (fun contract -> not (validBlocking contract.NonBlocking contract.Blocking)))

        let invalidInterfaceMetadata =
            (allBodies
             |> List.exists (fun body ->
                 RelationDescriptor.validateSignature
                     body.HasReceiver
                     (body.Parameters |> List.map _.Mode)
                     body.Relations
                 |> List.isEmpty
                 |> not
                 || not (
                     validBoundaryDescriptor
                         body.HasReceiver
                         (body.Parameters |> List.map _.Type)
                         body.ResultType
                         body.Relations
                 )))
            || interfaceIds.Count <> program.Interfaces.Length
            || conformanceIds.Count <> program.Conformances.Length
            || (program.Conformances
                |> List.map (fun conformance ->
                    conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                |> Set.ofList
                |> Set.count)
               <> program.Conformances.Length
            || interfaceMethods.Count
               <> (program.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            || (program.Interfaces
                |> List.exists (fun interface' ->
                    interface'.FailureConversion
                    <> (Map.tryFind FromProtocol program.AuthenticatedProtocols = Some interface'.InterfaceId)
                    || interface'.AssociatedRelations.Length
                       <> (interface'.AssociatedRelations |> List.map fst |> Set.ofList |> Set.count)
                    || (interface'.AssociatedRelations
                        |> List.exists (fun (_, value) ->
                            match value with
                            | ExactRelation descriptor -> not (RelationDescriptor.isAssociatedPreset descriptor)
                            | ForwardedRelation -> false))
                    || (not interface'.Parameters.IsEmpty
                        && not (
                            interface'.Parameters.Length = 1
                            && interface'.Constraints.IsEmpty
                            && interface'.AssociatedTypes.IsEmpty
                            && interface'.AssociatedConsts.IsEmpty
                            && interface'.AssociatedRelations.IsEmpty
                            && interface'.Methods.Length = 1
                            && interface'.Methods.Head.Parameters.IsEmpty
                            && interface'.Methods.Head.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                            && interface'.Methods.Head.FailureType.IsNone
                            && not interface'.Methods.Head.HasDefault
                            && (if interface'.FailureConversion then
                                    interface'.Methods.Head.ParameterModes = [ Look ]
                                    && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                                else
                                    not interface'.Methods.Head.HasReceiver
                                    && interface'.Methods.Head.ParameterModes = [ Take ]
                                    && interface'.Methods.Head.ResultType = builtins.Unit)
                        ))
                    || (interface'.Constraints
                        |> List.exists (fun constraint' ->
                            constraint'.Subject <> interface'.SelfTypeId
                            || not (interfaceIds.Contains constraint'.InterfaceId)
                            || (constraint'.Arguments |> List.exists (validType >> not))))
                    || (interface'.AssociatedTypes
                        |> List.exists (fun (identity, defaultType) ->
                            not (validType identity) || defaultType |> Option.exists (validType >> not)))
                    || (interface'.AssociatedConstructors
                        |> List.exists (fun (parameter, defaultType) ->
                            match parameter.Kind with
                            | ConstructorKind arity ->
                                defaultType
                                |> Option.exists (fun typeId ->
                                    constructors |> Map.tryFind typeId |> Option.forall (_.HoleCount >> (<>) arity))
                            | _ -> true))
                    || (interface'.AssociatedConsts
                        |> List.exists (fun (typeId, value) ->
                            not (validType typeId) || value |> Option.exists (primitiveConst typeId >> not)))
                    || (interface'.Methods
                        |> List.exists (fun method' ->
                            method'.HasDefault
                            || method'.ParameterNames.Length <> method'.ParameterTypes.Length
                            || method'.ParameterRoles.Length <> method'.ParameterTypes.Length
                            || method'.ParameterModes.Length <> method'.ParameterTypes.Length
                            || (let required =
                                    if method'.FailureType.IsSome then
                                        List.zip method'.ParameterModes method'.ParameterTypes
                                        |> List.indexed
                                        |> List.choose (fun (index, (mode, typeId)) ->
                                            if mode = Take && not (dispositionCopy Set.empty typeId) then
                                                Some index
                                            else
                                                None)
                                    else
                                        []

                                method'.TakeFailureDispositions |> List.map fst <> required
                                || method'.TakeFailureDispositions
                                   |> List.exists (fun (index, values) ->
                                       values.IsEmpty
                                       || values <> (values |> List.distinct |> List.sort)
                                       || values
                                          |> List.exists (function
                                              | Returned -> false
                                              | Transferred typeId -> not (validType typeId)
                                              | Discharged target ->
                                                  directDisposition target <> Some(Discharged target)
                                              | EnvironmentDischarged typeId ->
                                                  match Map.tryFind typeId typeDefinitions with
                                                  | Some { Kind = HirCallable contract } ->
                                                      typeId <> method'.ParameterTypes[index]
                                                      || contract.Invocation <> Take
                                                  | _ -> true
                                              | Committed target ->
                                                  directDisposition target <> Some(Committed target)
                                              | Invoked typeId ->
                                                  match Map.tryFind typeId typeDefinitions with
                                                  | Some { Kind = HirCallable contract } ->
                                                      typeId <> method'.ParameterTypes[index]
                                                      || contract.Invocation <> Take
                                                  | _ -> true)))
                            || method'.RelationApplications.Length
                               <> (method'.RelationApplications |> List.map _.Name |> Set.ofList |> Set.count)
                            || (RelationDescriptor.validateSignature
                                    method'.HasReceiver
                                    method'.ParameterModes
                                    method'.Relations
                                |> List.isEmpty
                                |> not)
                            || not (
                                validBoundaryDescriptor
                                    method'.HasReceiver
                                    method'.ParameterTypes
                                    method'.ResultType
                                    method'.Relations
                            )
                            || (method'.RelationApplications
                                |> List.exists (validRelationApplication method' >> not))
                            || (effectiveMethodRelations interface'.AssociatedRelations method'
                                |> Option.forall (fun relations ->
                                    not (
                                        RelationDescriptor.validateSignature
                                            method'.HasReceiver
                                            method'.ParameterModes
                                            relations
                                        |> List.isEmpty
                                    )
                                    || not (
                                        validBoundaryDescriptor
                                            method'.HasReceiver
                                            method'.ParameterTypes
                                            method'.ResultType
                                            relations
                                    )))
                            || (method'.Pure && not method'.NoAlloc)
                            || ((method'.NoPanic || method'.NoTrap) && not method'.NoAlloc)
                            || (List.zip method'.ParameterRoles method'.ParameterModes
                                |> List.exists (fun (role, mode) -> role <> Ordinary && mode <> Look))
                            || not (validType method'.ResultType)
                            || method'.ResultType = builtins.Allocator
                            || method'.FailureType
                               |> Option.exists (fun typeId ->
                                   not (validType typeId) || typeId = builtins.Allocator || isBox typeId)
                            || List.zip3 method'.ParameterTypes method'.ParameterRoles method'.ParameterModes
                               |> List.exists (fun (typeId, role, mode) ->
                                   (typeId = builtins.Allocator && (role = UsingCapability || mode <> Look))
                                   || (isBox typeId && mode <> Take))
                            || (method'.ParameterTypes |> List.exists (validType >> not))))))
            || (program.Conformances
                |> List.exists (fun conformance ->
                    let invalidPrerequisites =
                        (not conformance.Constraints.IsEmpty
                         && not (
                             applications.ContainsKey conformance.TargetTypeId
                             || constructors.ContainsKey conformance.TargetTypeId
                         ))
                        || (conformance.Constraints
                            |> List.exists (fun prerequisite ->
                                not (
                                    conformance.Parameters
                                    |> List.exists (fun parameter -> parameter.TypeId = prerequisite.Subject)
                                )
                                || not prerequisite.Arguments.IsEmpty
                                || (Map.tryFind prerequisite.InterfaceId interfacesById
                                    |> Option.forall (fun required -> not required.Parameters.IsEmpty))))

                    match Map.tryFind conformance.InterfaceId interfacesById with
                    | None -> true
                    | Some _ when invalidPrerequisites -> true
                    | Some interface' ->
                        let slots = conformance.MethodBindings |> List.map fst

                        let substitution =
                            (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                            @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                            @ (List.zip
                                (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                                conformance.AssociatedConstructors)
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                        (match interface'.SelfKind with
                         | ConcreteTypeKind -> not (validType conformance.TargetTypeId)
                         | ConstructorKind arity ->
                             constructors
                             |> Map.tryFind conformance.TargetTypeId
                             |> Option.forall (_.HoleCount >> (<>) arity)
                         | ConstKind _ -> true)
                        || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                        || List.contains builtins.Allocator conformance.InterfaceArguments
                        || (conformance.InterfaceArguments |> List.exists (validType >> not))
                        || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
                        || conformance.AssociatedConstructors.Length
                           <> interface'.AssociatedConstructors.Length
                        || conformance.AssociatedConsts.Length <> interface'.AssociatedConsts.Length
                        || conformance.AssociatedRelations.Length <> interface'.AssociatedRelations.Length
                        || (conformance.AssociatedRelations |> List.map fst)
                           <> (interface'.AssociatedRelations |> List.map fst)
                        || (conformance.AssociatedRelations
                            |> List.exists (fun (_, value) ->
                                match value with
                                | ExactRelation descriptor -> not (validAssociatedDescriptor descriptor)
                                | ForwardedRelation -> false))
                        || slots.Length <> interface'.Methods.Length
                        || (slots |> Set.ofList)
                           <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                        || (conformance.AssociatedTypes |> List.exists (validType >> not))
                        || (List.zip interface'.AssociatedConstructors conformance.AssociatedConstructors
                            |> List.exists (fun ((parameter, _), typeId) ->
                                match parameter.Kind with
                                | ConstructorKind arity ->
                                    constructors |> Map.tryFind typeId |> Option.forall (_.HoleCount >> (<>) arity)
                                | _ -> true))
                        || (interface'.Constraints
                            |> List.exists (fun prerequisite ->
                                let subject = substitute substitution prerequisite.Subject
                                let arguments = prerequisite.Arguments |> List.map (substitute substitution)

                                program.Conformances
                                |> List.exists (fun candidate ->
                                    candidate.TargetTypeId = subject
                                    && candidate.InterfaceId = prerequisite.InterfaceId
                                    && candidate.InterfaceArguments = arguments)
                                |> not))
                        || (List.zip interface'.AssociatedConsts conformance.AssociatedConsts
                            |> List.exists (fun ((typeId, _), value) ->
                                let requiredType = substitute substitution typeId

                                value.Type <> requiredType
                                || not (validType requiredType)
                                || not (primitiveConst requiredType value)))
                        || (conformance.MethodBindings
                            |> List.exists (fun (slot, target) ->
                                match Map.tryFind slot interfaceMethods with
                                | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                    let targetParameters =
                                        match Map.tryFind target functionApplicationsById with
                                        | Some application ->
                                            let parameters =
                                                Map.tryFind application.TemplateFunctionId bodyGenericParameters
                                                |> Option.defaultValue []

                                            let ownerCount = parameters.Length - method'.Parameters.Length

                                            if
                                                parameters.Length <> application.Arguments.Length || ownerCount < 0
                                            then
                                                None
                                            elif
                                                (application.Arguments |> List.skip ownerCount)
                                                <> (method'.Parameters |> List.map _.TypeId)
                                            then
                                                None
                                            else
                                                List.zip (parameters |> List.skip ownerCount) method'.Parameters
                                                |> List.map (fun (parameter, expected) ->
                                                    { parameter with
                                                        TypeId = expected.TypeId })
                                                |> Some
                                        | None ->
                                            let parameters =
                                                Map.tryFind target bodyGenericParameters |> Option.defaultValue []

                                            if parameters.Length < conformance.Parameters.Length then
                                                None
                                            else
                                                Some(parameters |> List.skip conformance.Parameters.Length)

                                    let matchingParameters =
                                        targetParameters
                                        |> Option.exists (fun parameters ->
                                            parameters.Length = method'.Parameters.Length
                                            && List.map _.Kind parameters = List.map _.Kind method'.Parameters)

                                    let targetParameters = targetParameters |> Option.defaultValue []

                                    let methodSubstitution =
                                        if matchingParameters then
                                            List.zip
                                                (method'.Parameters |> List.map _.TypeId)
                                                (targetParameters |> List.map _.TypeId)
                                            |> List.fold
                                                (fun current (source, target) -> Map.add source target current)
                                                substitution
                                        else
                                            substitution

                                    let invalid =
                                        not matchingParameters
                                        || (let application = Map.tryFind target functionApplicationsById

                                            let templateId =
                                                application
                                                |> Option.map _.TemplateFunctionId
                                                |> Option.defaultValue target

                                            program.FunctionTemplates
                                            |> List.tryFind (fun template -> template.Body.FunctionId = templateId)
                                            |> Option.exists (fun template ->
                                                let bindings =
                                                    match application with
                                                    | Some application when
                                                        template.Parameters.Length = application.Arguments.Length
                                                        ->
                                                        List.zip
                                                            (template.Parameters |> List.map _.TypeId)
                                                            application.Arguments
                                                        |> Map.ofList
                                                    | _ -> Map.empty

                                                template.Constraints
                                                |> List.exists (fun requirement ->
                                                    let subject = substitute bindings requirement.Subject

                                                    let arguments =
                                                        requirement.Arguments |> List.map (substitute bindings)

                                                    let available =
                                                        (conformance.Constraints
                                                         |> List.map (fun value ->
                                                             value.Subject, value.InterfaceId, value.Arguments))
                                                        @ (interface'.Constraints
                                                           |> List.map (fun value ->
                                                               substitute methodSubstitution value.Subject,
                                                               value.InterfaceId,
                                                               value.Arguments
                                                               |> List.map (substitute methodSubstitution)))

                                                    let available = expandInterfaceConstraints available

                                                    not (
                                                        List.contains
                                                            (subject, requirement.InterfaceId, arguments)
                                                            available
                                                        || (selectExactConformanceIn
                                                                typeDefinitions
                                                                available
                                                                subject
                                                                requirement.InterfaceId
                                                                arguments
                                                            |> Option.isSome)
                                                    ))))
                                        || Map.tryFind target bodyRoles <> Some method'.ParameterRoles
                                        || Map.tryFind target bodyDispositions
                                           <> Some(
                                               method'.TakeFailureDispositions
                                               |> List.map (fun (index, values) ->
                                                   index,
                                                   values
                                                   |> List.map (function
                                                       | Transferred typeId ->
                                                           Transferred(substitute methodSubstitution typeId)
                                                       | value -> value))
                                           )
                                        || (effectiveMethodRelations conformance.AssociatedRelations method'
                                            |> Option.bind (fun expected ->
                                                if
                                                    method'.HasReceiver
                                                    && Map.tryFind target bodyReceivers = Some false
                                                then
                                                    RelationDescriptor.receiverAsFirstParameter expected
                                                    |> Result.toOption
                                                else
                                                    Some expected)
                                            |> Option.forall (fun expected ->
                                                Map.tryFind target bodyRelations
                                                |> Option.exists (RelationDescriptor.refines expected)
                                                |> not))
                                        || (method'.AccessSummary |> AccessSummary.accesses |> List.isEmpty |> not
                                            && (Map.tryFind target bodyAccessSummaries
                                                |> Option.exists (AccessSummary.refines method'.AccessSummary)
                                                |> not))
                                        || ((method'.Pure || method'.NoAlloc)
                                            && not (effectBodySafe method'.Pure Set.empty target))
                                        || (method'.NonBlocking && not (bodyNonBlocking Set.empty target))
                                        || (method'.NoPanic && not (bodyExitSafe true false Set.empty target))
                                        || (method'.NoTrap && not (bodyExitSafe false true Set.empty target))
                                        || (match Map.tryFind target callSignatures with
                                            | Some(modes, parameters, result, failure) ->
                                                let expectedFailure =
                                                    method'.FailureType |> Option.map (substitute methodSubstitution)

                                                modes <> method'.ParameterModes
                                                || parameters
                                                   <> (method'.ParameterTypes
                                                       |> List.map (substitute methodSubstitution))
                                                || result <> substitute methodSubstitution method'.ResultType
                                                || (failure <> expectedFailure
                                                    && not (
                                                        failure.IsNone && expectedFailure |> Option.exists isNever
                                                    ))
                                            | None -> true)

                                    invalid
                                | _ -> true))))

        let validOrigin range = range.Start >= 0 && range.Length >= 0

        let rec patternDefinitions (pattern: HirPattern) =
            match pattern with
            | HirBinding local -> [ local ]
            | HirCasePattern(_, _, payload) -> payload |> List.collect patternDefinitions
            | HirProductPattern(_, fields) -> fields |> List.collect (snd >> patternDefinitions)
            | _ -> []

        let rec expressionDefinitions (expression: HirExpression) =
            match expression.Kind with
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments) -> arguments |> List.collect expressionDefinitions
            | HirInterfaceCall(_, _, _, _, _, arguments, _) -> arguments |> List.collect expressionDefinitions
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _) -> expressionDefinitions operand
            | HirBinary(left, _, right) -> expressionDefinitions left @ expressionDefinitions right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> expressionDefinitions)
            | HirFixedArray values -> values |> List.collect expressionDefinitions
            | HirFixedArrayRepeat(value, _) -> expressionDefinitions value
            | HirSumCase(_, _, payload) -> payload |> List.collect expressionDefinitions
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                [ subjectLocal; resultLocal ]
                @ expressionDefinitions subject
                @ (arms
                   |> List.collect (fun arm ->
                       patternDefinitions arm.Pattern
                       @ (arm.Condition |> Option.map expressionDefinitions |> Option.defaultValue [])
                       @ expressionDefinitions arm.Value))
            | HirIs(subject, subjectLocal, pattern, resultLocal) ->
                [ subjectLocal; resultLocal ]
                @ expressionDefinitions subject
                @ patternDefinitions pattern
            | HirFail(local, value, _, _) -> local :: expressionDefinitions value
            | HirCatch(value, errorLocal, handler, resultLocal) ->
                errorLocal :: resultLocal :: expressionDefinitions value
                @ expressionDefinitions handler
            | HirAttempt(value, _, _, resultLocal, errorLocal) ->
                resultLocal :: errorLocal :: expressionDefinitions value
            | HirTryResult(value, _, _, _, _, resultLocal, _, _) -> resultLocal :: expressionDefinitions value
            | _ -> []

        let rec statementDefinitions (statement: HirStatement) =
            match statement with
            | HirLocalDeclaration(local, _, value, _) -> local :: expressionDefinitions value
            | HirUse(_, local, _, value, _) -> local :: expressionDefinitions value
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _) -> expressionDefinitions value
            | HirFieldAssignment(target, value, _) -> expressionDefinitions target @ expressionDefinitions value
            | HirReturn(local, value, _) -> local :: expressionDefinitions value
            | HirIf(condition, whenTrue, whenFalse, _) ->
                expressionDefinitions condition
                @ (whenTrue |> List.collect statementDefinitions)
                @ (whenFalse |> List.collect statementDefinitions)
            | HirWhile(condition, body, _) ->
                expressionDefinitions condition @ (body |> List.collect statementDefinitions)
            | HirLoop(body, _)
            | HirBlock(body, _) -> body |> List.collect statementDefinitions
            | HirDefer _ -> []
            | _ -> []

        let rec statementCleanups (statement: HirStatement) =
            match statement with
            | HirDefer(cleanupId, _, _, _) -> [ cleanupId ]
            | HirUse(cleanupId, _, _, _, _) -> [ cleanupId ]
            | HirIf(_, whenTrue, whenFalse, _) ->
                (whenTrue |> List.collect statementCleanups)
                @ (whenFalse |> List.collect statementCleanups)
            | HirWhile(_, body, _)
            | HirLoop(body, _)
            | HirBlock(body, _) -> body |> List.collect statementCleanups
            | _ -> []

        let validFunctionApplicationMetadata =
            let functionTemplates =
                program.FunctionTemplates
                |> List.map (fun template -> template.Body.FunctionId, template)
                |> Map.ofList

            let interfaceMethods =
                program.Interfaces
                |> List.collect _.Methods
                |> List.map (fun method' -> method'.FunctionId, method')
                |> Map.ofList

            let genericTypes =
                (program.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (program.TypeAliases
                   |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId))
                @ (program.FunctionTemplates
                   |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (program.Conformances
                   |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                @ (program.Interfaces
                   |> List.collect (fun interface' ->
                       interface'.SelfTypeId
                       :: ((interface'.Parameters |> List.map _.TypeId)
                           @ (interface'.AssociatedTypes |> List.map fst)
                           @ (interface'.AssociatedConstructors
                              |> List.map (fun (parameter, _) -> parameter.TypeId))
                           @ (interface'.Methods
                              |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))
                |> Set.ofList

            let genericContainingTypes =
                SemanticTypeGraph.typesReaching userTypes semanticTypeChildren genericTypes

            let isClosedGenericArgument typeId =
                not (genericContainingTypes.Contains typeId)

            let containments =
                System.Collections.Generic.Dictionary<Map<TypeId, TypeId>, SemanticTypeGraph.Containment<TypeId>>()

            let containsTypeUnder substitutions needle root =
                let resolve typeId =
                    Map.tryFind typeId substitutions |> Option.defaultValue typeId

                let containment =
                    match containments.TryGetValue substitutions with
                    | true, cached -> cached
                    | false, _ ->
                        let cached =
                            SemanticTypeGraph.containment userTypes (semanticTypeChildren >> List.map resolve)

                        containments[substitutions] <- cached
                        cached

                SemanticTypeGraph.contains containment (resolve needle) (resolve root)

            let containsType = containsTypeUnder Map.empty

            let validGenerativeTemplate (template: HirFunctionTemplate) =
                match template.GenerativeParameter with
                | None -> template.Body.ConcurrencyPrimitive <> Some RuntimeHostEntry
                | Some marker ->
                    let escapingCallableContainsMarker =
                        typeDefinitions
                        |> Map.exists (fun typeId definition ->
                            match definition.Kind with
                            | HirCallable contract when contract.Escaping -> containsType marker typeId
                            | HirCFunctionPointer _ -> containsType marker typeId
                            | _ -> false)

                    let markerCount =
                        template.Parameters
                        |> List.filter (fun parameter -> parameter.TypeId = marker && parameter.Kind = ConcreteTypeKind)
                        |> List.length

                    let carriers =
                        template.Body.Parameters
                        |> List.filter (fun parameter ->
                            parameter.Role = Ordinary && containsType marker parameter.Type)

                    let validSupport =
                        template.Body.Parameters
                        |> List.forall (fun parameter ->
                            not (containsType marker parameter.Type)
                            || parameter.Role = Ordinary
                            || (parameter.Role = UsingCapability && parameter.Mode = Look))

                    let supportSubjects =
                        template.Body.Parameters
                        |> List.choose (fun parameter ->
                            if parameter.Role = UsingCapability && parameter.Mode = Look then
                                Some parameter.Type
                            else
                                None)
                        |> Set.ofList

                    let validCarrierDisposition =
                        template.Body.Parameters
                        |> List.tryFindIndex (fun parameter ->
                            parameter.Role = Ordinary && containsType marker parameter.Type)
                        |> Option.bind (fun index ->
                            template.Body.TakeFailureDispositions |> List.tryFind (fst >> (=) index))
                        |> Option.forall (fun (_, dispositions) ->
                            dispositions
                            |> List.forall (function
                                | Discharged _
                                | EnvironmentDischarged _
                                | Committed _
                                | Invoked _ -> true
                                | Returned
                                | Transferred _ -> false))

                    let validCarrier (parameter: HirParameter) =
                        match Map.tryFind parameter.Type typeDefinitions with
                        | Some { Kind = HirCallable contract } ->
                            parameter.Role = Ordinary
                            && parameter.Mode = Take
                            && contract.Scoped
                            && not contract.Escaping
                            && contract.Invocation = Take
                            && (contract.ParameterTypes |> List.exists (containsType marker))
                            && not (containsType marker contract.ResultType)
                            && (contract.FailureType |> Option.forall (containsType marker >> not))
                        | _ -> false

                    template.Body.ConcurrencyPrimitive = Some RuntimeHostEntry
                    && markerCount = 1
                    && carriers.Length = 1
                    && (carriers |> List.forall validCarrier)
                    && validSupport
                    && validCarrierDisposition
                    && not escapingCallableContainsMarker
                    && (template.Body.OwnerTypeId |> Option.forall (containsType marker >> not))
                    && not (containsType marker template.Body.ResultType)
                    && (template.Body.FailureType |> Option.forall (containsType marker >> not))
                    && (template.Constraints
                        |> List.forall (fun constraint' ->
                            (not (containsType marker constraint'.Subject)
                             && (constraint'.Arguments |> List.forall (containsType marker >> not)))
                            || supportSubjects.Contains constraint'.Subject))

            let templateGenerativeMarkers =
                program.FunctionTemplates |> List.choose _.GenerativeParameter

            let mintedGenerativeDomains =
                program.FunctionApplications
                |> List.choose (fun application ->
                    Map.tryFind application.TemplateFunctionId functionTemplates
                    |> Option.bind (fun template ->
                        template.GenerativeParameter
                        |> Option.bind (fun marker ->
                            template.Parameters
                            |> List.map _.TypeId
                            |> ScopedRuntimeDomain.tryMarkerIndex marker
                            |> Option.bind (fun index ->
                                application.GenerativeDomain
                                |> Option.filter (fun domain ->
                                    application.Arguments |> List.tryItem index = Some domain)))))

            let scopedGenerativeTypes = templateGenerativeMarkers @ mintedGenerativeDomains

            let generativeDomains =
                [ yield! templateGenerativeMarkers
                  yield! program.FunctionApplications |> List.choose _.GenerativeDomain ]
                |> List.distinct

            let mintedGenerativeDomainSet = mintedGenerativeDomains |> Set.ofList

            let occupiedGenerativeDomains =
                Set.unionMany
                    [ userTypes
                      program.TypeApplications |> List.map _.TypeId |> Set.ofList
                      program.TypeConstructors |> List.map _.TypeId |> Set.ofList
                      program.ErasedInterfaces |> List.map _.TypeId |> Set.ofList
                      BuiltinTypeIdentity.all
                      |> List.map (fst >> BuiltinTypes.id builtins)
                      |> Set.ofList ]

            let invalidEscapingGenerativeCallable =
                typeDefinitions
                |> Map.exists (fun typeId definition ->
                    match definition.Kind with
                    | HirCallable contract when contract.Escaping ->
                        generativeDomains |> List.exists (fun domain -> containsType domain typeId)
                    | HirCFunctionPointer _ ->
                        generativeDomains |> List.exists (fun domain -> containsType domain typeId)
                    | _ -> false)

            let invalidGenerativeCapture, invalidGenerativeCaptureBodies =
                let containsForbidden substitutions typeId =
                    generativeDomains
                    |> List.exists (fun domain -> containsTypeUnder substitutions domain typeId)

                let evidence = ResizeArray<string>()
                let mutable evidenceOwner = -1

                let rec expression substitutions (value: HirExpression) =
                    let nestedExpression = expression substitutions
                    let many values = values |> List.exists nestedExpression

                    let nested =
                        match value.Kind with
                        | HirCall(_, _, _, values)
                        | HirInterfaceCall(_, _, _, _, _, values, _)
                        | HirBoxCreate(_, _, values)
                        | HirAtomicOperation(_, _, values)
                        | HirFixedArray values
                        | HirSumCase(_, _, values) -> many values
                        | HirCallableCall(callable, _, _, values) -> many (callable :: values)
                        | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                        | HirTransfer(_, _, nested)
                        | HirPass(_, _, _, _, nested)
                        | HirUnary(_, nested)
                        | HirField(nested, _)
                        | HirIs(nested, _, _, _)
                        | HirFail(_, nested, _, _)
                        | HirAttempt(nested, _, _, _, _)
                        | HirTryResult(nested, _, _, _, _, _, _, _)
                        | HirAwait(_, nested)
                        | HirFixedArrayRepeat(nested, _) -> nestedExpression nested
                        | HirListReserve(left, right, _)
                        | HirBinary(left, _, right)
                        | HirCatch(left, _, right, _) -> many [ left; right ]
                        | HirListAdd(_, first, second, _, _, _, _) -> many [ first; second ]
                        | HirSmallListSet(first, second, third, _, _, _, _) -> many [ first; second; third ]
                        | HirOpaquePack(implementer, nested)
                        | HirErasedPack(implementer, _, nested) ->
                            let forbidden = containsForbidden substitutions implementer

                            if forbidden then
                                evidence.Add($"#{evidenceOwner}:pack/{TypeId.value implementer}")

                            nestedExpression nested || forbidden
                        | HirProduct(_, fields) -> fields |> List.map snd |> many
                        | HirMatch(subject, _, arms, _) ->
                            subject
                            :: (arms
                                |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                            |> many
                        | _ -> false

                    nested
                    || (match value.Kind with
                        | HirClosedThunk(_, captures, _, _) ->
                            let canEscape =
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirCallable contract -> contract.Escaping
                                    | HirCFunctionPointer _ -> true
                                    | _ -> false)

                            let forbidden =
                                if canEscape then
                                    captures
                                    |> List.filter (fun (_, capture) -> containsForbidden substitutions capture.Type)
                                else
                                    []

                            forbidden
                            |> List.iter (fun (_, capture) ->
                                evidence.Add($"#{evidenceOwner}:capture/{TypeId.value capture.Type}"))

                            not forbidden.IsEmpty
                        | _ -> false)

                let rec statement substitutions candidate =
                    let nestedStatement = statement substitutions
                    let nestedExpression = expression substitutions

                    match candidate with
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _)
                    | HirUse(_, _, _, value, _) -> nestedExpression value
                    | HirFieldAssignment(target, value, _) -> nestedExpression target || nestedExpression value
                    | HirIf(condition, whenTrue, whenFalse, _) ->
                        nestedExpression condition || List.exists nestedStatement (whenTrue @ whenFalse)
                    | HirWhile(condition, body, _) -> nestedExpression condition || List.exists nestedStatement body
                    | HirLoop(body, _)
                    | HirAwaitFor(body, _)
                    | HirBlock(body, _) -> List.exists nestedStatement body
                    | _ -> false

                let bodyEscapes substitutions (body: HirBody) =
                    evidenceOwner <- FunctionId.value body.FunctionId
                    body.Statements |> List.exists (statement substitutions)

                let direct =
                    allBodies
                    |> List.filter (bodyEscapes Map.empty)
                    |> List.map (fun body -> $"#{FunctionId.value body.FunctionId}")

                let instantiated =
                    program.FunctionApplications
                    |> List.choose (fun application ->
                        match Map.tryFind application.TemplateFunctionId functionTemplates with
                        | Some template when template.Parameters.Length = application.Arguments.Length ->
                            let substitutions =
                                List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                                |> Map.ofList

                            if bodyEscapes substitutions template.Body then
                                Some($"application/#{FunctionId.value application.FunctionId}")
                            else
                                None
                        | _ -> None)

                not (direct.IsEmpty && instantiated.IsEmpty), direct @ instantiated @ (evidence |> Seq.toList)

            let applicationLocals =
                program.FunctionApplications
                |> List.collect (fun value -> value.LocalIds |> List.map snd)

            let declaredBodyLocals =
                allBodies
                |> List.collect (fun body ->
                    (body.Parameters |> List.map _.LocalId)
                    @ (body.Statements |> List.collect statementDefinitions))
                |> Set.ofList

            let globalMetadataChecks =
                [ "template identities", functionTemplates.Count = program.FunctionTemplates.Length
                  "generative templates", program.FunctionTemplates |> List.forall validGenerativeTemplate
                  "fresh generative types", ScopedRuntimeDomain.areFresh scopedGenerativeTypes
                  "escaping generative callables", not invalidEscapingGenerativeCallable
                  "generative captures", not invalidGenerativeCapture
                  "application locals unique", (applicationLocals |> Set.ofList |> Set.count) = applicationLocals.Length
                  "application locals disjoint",
                  Set.intersect declaredBodyLocals (applicationLocals |> Set.ofList)
                  |> Set.isEmpty ]

            (globalMetadataChecks |> List.forall snd)
            && (program.FunctionApplications |> List.map _.FunctionId |> Set.ofList |> Set.count) = program.FunctionApplications.Length
            && (program.FunctionApplications |> List.map _.BodyId |> Set.ofList |> Set.count) = program.FunctionApplications.Length
            && (program.FunctionApplications
                |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
                |> Set.ofList
                |> Set.count) = program.FunctionApplications.Length
            && (applicationLocals |> Set.ofList |> Set.count) = applicationLocals.Length
            && (Set.intersect declaredBodyLocals (applicationLocals |> Set.ofList)
                |> Set.isEmpty)
            && (program.FunctionApplications
                |> List.forall (fun application ->
                    match
                        Map.tryFind application.TemplateFunctionId functionTemplates,
                        Map.tryFind application.TemplateFunctionId interfaceMethods
                    with
                    | None, Some method' ->
                        let valid =
                            application.Arguments.Length = method'.Parameters.Length
                            && application.Effects = method'.Effects
                            && application.Blocking = method'.Blocking
                            && application.GenerativeDomain.IsNone
                            && application.LocalIds.IsEmpty
                            && application.Concrete = (application.Arguments |> List.forall isClosedGenericArgument)

                        valid
                    | Some template, _ ->
                        let locals = bodyLocals template.Body |> Set.ofList

                        let allocatorArgumentsAdmitted =
                            application.Arguments.Length = template.Parameters.Length
                            && (List.zip template.Parameters application.Arguments
                                |> List.forall (fun (parameter, argument) ->
                                    not (isAllocatorImplementation Set.empty argument)
                                    || ((template.Constraints
                                         |> List.exists (fun constraint' ->
                                             constraint'.Subject = parameter.TypeId
                                             && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                             && constraint'.Arguments.IsEmpty))
                                        && (template.Body.Parameters
                                            |> List.exists (fun bodyParameter ->
                                                bodyParameter.Type = parameter.TypeId
                                                && bodyParameter.Role = StorageDestination)))))

                        let generativeIndex =
                            template.GenerativeParameter
                            |> Option.bind (fun marker ->
                                template.Parameters
                                |> List.map _.TypeId
                                |> ScopedRuntimeDomain.tryMarkerIndex marker)

                        let inheritedGenerativeIndex =
                            match generativeIndex, application.GenerativeDomain with
                            | None, Some domain when mintedGenerativeDomainSet.Contains domain ->
                                application.Arguments
                                |> List.indexed
                                |> List.choose (fun (index, argument) ->
                                    if argument = domain then Some index else None)
                                |> function
                                    | [ index ] -> Some index
                                    | _ -> None
                            | _ -> None

                        let applicationGenerativeIndex =
                            generativeIndex |> Option.orElse inheritedGenerativeIndex

                        let generativeApplicationMatches =
                            match applicationGenerativeIndex, application.GenerativeDomain with
                            | None, None -> true
                            | Some index, Some domain -> application.Arguments |> List.tryItem index = Some domain
                            | _ -> false

                        let generativeArgumentsAdmitted =
                            match applicationGenerativeIndex, application.GenerativeDomain with
                            | None, None -> true
                            | Some domainIndex, Some _ ->
                                application.Arguments
                                |> List.indexed
                                |> List.forall (fun (index, argument) ->
                                    index = domainIndex
                                    || (generativeDomains
                                        |> List.forall (fun domain -> not (containsType domain argument))))
                            | _ -> false

                        let domainAdmitted =
                            application.GenerativeDomain
                            |> Option.forall (fun domain ->
                                not (occupiedGenerativeDomains.Contains domain)
                                && isClosedGenericArgument domain)

                        let concreteMatches =
                            application.Concrete = (application.Arguments |> List.forall isClosedGenericArgument)

                        let valid =
                            application.Arguments.Length = template.Parameters.Length
                            && application.Effects = template.Body.Effects
                            && application.Blocking = template.Body.Blocking
                            && generativeApplicationMatches
                            && generativeArgumentsAdmitted
                            && domainAdmitted
                            && allocatorArgumentsAdmitted
                            && concreteMatches
                            && application.LocalIds.Length = locals.Count
                            && (application.LocalIds |> List.map fst |> Set.ofList) = locals
                            && (application.LocalIds |> List.map snd |> Set.ofList |> Set.count) = application.LocalIds.Length

                        valid
                    | None, None -> false))

        let validImportedFunctions =
            program.ImportedFunctions
            |> List.forall (fun import ->
                let validFfiProvenance =
                    match import.Ffi |> Option.bind _.ResultProvenance with
                    | None -> true
                    | Some proof ->
                        match import.Ffi with
                        | Some ffi ->
                            ffi.RawFfiAuthenticated
                            && ffi.TreatyIdentity |> Option.exists (System.String.IsNullOrWhiteSpace >> not)
                            && proof.BackingParameter >= 0
                            && proof.BackingParameter < import.ParameterTypes.Length
                            && proof.LengthParameter >= 0
                            && proof.LengthParameter < import.ParameterTypes.Length
                            && (import.ParameterTypes[proof.LengthParameter] = builtins.USize
                                || import.ParameterTypes[proof.LengthParameter] = builtins.CSize)
                            && (Map.tryFind import.ParameterTypes[proof.BackingParameter] typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirRawPointer((ReadPointer | MutablePointer), _) -> true
                                    | _ -> false))
                            && (Map.tryFind import.ResultType typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirRawPointer((ReadPointer | MutablePointer), _) -> true
                                    | _ -> false))
                        | None -> false

                let requiredIndices =
                    if import.FailureType.IsSome then
                        List.zip import.ParameterModes import.ParameterTypes
                        |> List.indexed
                        |> List.choose (fun (index, (mode, typeId)) ->
                            if mode = Take && not (dispositionCopy Set.empty typeId) then
                                Some index
                            else
                                None)
                    else
                        []

                import.Name <> ""
                && validFfiProvenance
                && import.ParameterRoles.Length = import.ParameterModes.Length
                && import.ParameterModes.Length = import.ParameterTypes.Length
                && import.ParameterTypes |> List.forall validType
                && validType import.ResultType
                && import.FailureType |> Option.forall validType
                && (not import.Pure || import.NoAlloc)
                && (import.TakeFailureDispositions |> List.map fst) = requiredIndices
                && (import.TakeFailureDispositions
                    |> List.forall (fun (index, values) ->
                        not values.IsEmpty
                        && values = (values |> List.distinct |> List.sort)
                        && (values
                            |> List.forall (function
                                | Returned -> true
                                | Transferred typeId -> validType typeId
                                | Discharged target -> directDisposition target = Some(Discharged target)
                                | EnvironmentDischarged typeId ->
                                    match Map.tryFind typeId typeDefinitions with
                                    | Some { Kind = HirCallable contract } ->
                                        typeId = import.ParameterTypes[index] && contract.Invocation = Take
                                    | _ -> false
                                | Committed target -> directDisposition target = Some(Committed target)
                                | Invoked typeId ->
                                    match Map.tryFind typeId typeDefinitions with
                                    | Some { Kind = HirCallable contract } ->
                                        typeId = import.ParameterTypes[index] && contract.Invocation = Take
                                    | _ -> false))))
                && (not import.IsCleanup
                    || (import.OwnerTypeId
                        |> Option.exists (fun owner ->
                            isMustDrop Set.empty owner && importedCleanup owner import.FunctionId)))
                && (RelationDescriptor.validateSignature import.HasReceiver import.ParameterModes import.Relations)
                   |> List.isEmpty)

        let bodyIds =
            (allBodies |> List.map _.BodyId)
            @ (program.FunctionApplications |> List.map _.BodyId)
            |> Set.ofList

        let localDefinitions =
            allBodies
            |> List.collect (fun body ->
                (body.Parameters |> List.map _.LocalId)
                @ (body.Statements |> List.collect statementDefinitions))

        let cleanupDefinitions =
            allBodies
            |> List.collect (fun body -> body.Statements |> List.collect statementCleanups)

        let exactCleanupOwners =
            [ yield!
                  allBodies
                  |> List.choose (fun body -> if body.IsCleanup then body.OwnerTypeId else None)
              yield!
                  program.ImportedFunctions
                  |> List.choose (fun function' -> if function'.IsCleanup then function'.OwnerTypeId else None) ]
            |> Set.ofList

        let rec completeOwnerPattern cleanupOwner allowRootCleanup subjectType pattern =
            let cleanupSafe =
                not (exactCleanupOwners.Contains subjectType)
                || (allowRootCleanup && cleanupOwner = Some subjectType)

            match pattern with
            | HirBinding _ -> true
            | HirWildcard
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ -> dispositionCopy Set.empty subjectType
            | HirProductPattern(_, fields) ->
                match Map.tryFind subjectType typeDefinitions with
                | Some definition when
                    (definition.Kind = HirStruct
                     || (match definition.Kind with
                         | HirTuple _ -> true
                         | _ -> false))
                    && not definition.Fields.IsEmpty
                    && cleanupSafe
                    ->
                    let byField = fields |> Map.ofList

                    byField.Count = fields.Length
                    && (definition.Fields
                        |> List.forall (fun field ->
                            match Map.tryFind field.FieldId byField with
                            | Some nested -> completeOwnerPattern cleanupOwner false field.Type nested
                            | None -> dispositionCopy Set.empty field.Type))
                | _ -> false
            | HirCasePattern(_, caseId, payload) ->
                match Map.tryFind subjectType typeDefinitions with
                | Some definition when definition.Kind = HirUnion && cleanupSafe ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.CaseId = caseId)
                    |> Option.exists (fun case ->
                        (case.Fields |> List.forall (fun field -> dispositionCopy Set.empty field.Type))
                        || (payload.Length = case.Fields.Length
                            && List.forall2
                                (fun (field: HirFieldDefinition) nested ->
                                    completeOwnerPattern cleanupOwner false field.Type nested)
                                case.Fields
                                payload))
                | _ -> false

        let consumesCompleteOwner cleanupOwner subjectType pattern =
            match pattern with
            | HirBinding _ when not (dispositionCopy Set.empty subjectType) -> true
            | HirProductPattern _
            | HirCasePattern _ when not (dispositionCopy Set.empty subjectType) ->
                completeOwnerPattern cleanupOwner true subjectType pattern
            | _ -> false

        let rec validTransferExpression cleanupOwner allowTransfer (expression: HirExpression) =
            let all allow values =
                values |> List.forall (validTransferExpression cleanupOwner allow)

            let rec containsTransfer (value: HirExpression) =
                let many values = values |> List.exists containsTransfer

                match value.Kind with
                | HirTransfer _
                | HirPass(_, Take, true, _, _) -> true
                | HirPass(_, Take, false, _, passed) when isMustDrop Set.empty passed.Type -> true
                | HirCall _
                | HirCallableCall _
                | HirProduct _
                | HirFixedArray _
                | HirFixedArrayRepeat _
                | HirSumCase _
                | HirBoxCreate _
                | HirInterfaceCall _ when requiresOwnedDisposition true value.Type -> true
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _) -> containsTransfer nested
                | HirCall(_, _, _, values)
                | HirBoxCreate(_, _, values)
                | HirInterfaceCall(_, _, _, _, _, values, _)
                | HirStructuredCallbackScope(_, values)
                | HirSumCase(_, _, values) -> many values
                | HirCallableCall(callable, _, _, values) -> many (callable :: values)
                | HirBinary(left, _, right) -> containsTransfer left || containsTransfer right
                | HirProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
                | HirFixedArray values -> values |> List.exists containsTransfer
                | HirFixedArrayRepeat(value, _) -> containsTransfer value
                | HirMatch _
                | HirFail _
                | HirCatch _
                | HirAttempt _
                | HirTryResult _ -> false
                | _ -> false

            let rec mayExit (value: HirExpression) =
                let many values = values |> List.exists mayExit

                match value.Kind with
                | HirPanic
                | HirTrap
                | HirFail _
                | HirCall _
                | HirCallableCall _
                | HirBoxCreate _
                | HirInterfaceCall _
                | HirMatch _
                | HirCatch _
                | HirAttempt _
                | HirTryResult _ -> true
                | HirStructuredCallbackScope _ -> true
                | HirBinary(_,
                            (HirAdd | HirSubtract | HirMultiply | HirDivide | HirRemainder | HirMutableSpanSplitAt | HirListAddReserved | HirSpanPrefix | HirFixedArrayIndex),
                            _) -> true
                | HirUnary(HirNegate, _) -> true
                | HirTransfer(_, _, nested)
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _) -> mayExit nested
                | HirBinary(left, _, right) -> mayExit left || mayExit right
                | HirProduct(_, fields) -> fields |> List.exists (snd >> mayExit)
                | HirFixedArray values -> values |> List.exists mayExit
                | HirFixedArrayRepeat(value, _) -> mayExit value
                | HirSumCase(_, _, values) -> many values
                | _ -> false

            let ordered (values: HirExpression list) =
                not (OwnershipObligations.transferPrecedesExit containsTransfer mayExit values)

            match expression.Kind with
            | HirTransfer(retires, cleanup, value) ->
                let consumesSingleFieldOwner =
                    match value.Kind with
                    | HirField({ Kind = HirLocal _; Type = owner }, field) ->
                        Map.tryFind owner typeDefinitions
                        |> Option.exists (fun definition ->
                            definition.Fields
                            |> List.tryFind (fun owned -> owned.FieldId = field)
                            |> Option.exists (fun owned ->
                                owned.Type = expression.Type
                                && (definition.Fields
                                    |> List.filter (fun candidate -> candidate.FieldId <> field)
                                    |> List.forall (fun candidate -> dispositionCopy Set.empty candidate.Type))))
                    | _ -> false

                allowTransfer
                && value.Type = expression.Type
                && (match retires, cleanup, value.Kind with
                    | true, _, HirLocal _ when not (dispositionCopy Set.empty expression.Type) -> true
                    | true, _, _ when consumesSingleFieldOwner -> true
                    | false, None, _ -> true
                    | _ -> false)
                && validTransferExpression cleanupOwner false value
            | HirOpaquePack(_, value) -> validTransferExpression cleanupOwner allowTransfer value
            | HirErasedPack(_, _, value) -> validTransferExpression cleanupOwner false value
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _) -> ordered values && all false values
            | HirCallableCall(callable, _, _, values) -> ordered (callable :: values) && all false (callable :: values)
            | HirStructuredCallbackScope(_, [ capacity; body; discharge; storage ]) ->
                ordered [ capacity; body; discharge; storage ]
                && validTransferExpression cleanupOwner false capacity
                && (match body.Kind with
                    | HirTransfer(true, None, { Kind = HirLocal _ }) -> true
                    | _ -> validTransferExpression cleanupOwner true body)
                && (match discharge.Kind with
                    | HirTransfer(true, None, { Kind = HirLocal _ }) -> true
                    | _ -> validTransferExpression cleanupOwner true discharge)
                && validTransferExpression cleanupOwner false storage
            | HirStructuredCallbackScope _ -> false
            | HirSumCase(_, _, values) -> ordered values && all true values
            | HirFixedArray values -> ordered values && all true values
            | HirFixedArrayRepeat(value, _) -> validTransferExpression cleanupOwner false value
            | HirClosedThunk(_, captures, _, _) ->
                let values = captures |> List.map snd
                ordered values && all true values
            | HirUnary((HirListIntoIter | HirListDischargeRemaining | HirSmallListIntoIter | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease | HirRetainedCallbackFinish _),
                       value) -> validTransferExpression cleanupOwner true value
            | HirBinary(left, HirFixedArrayIntoIter, right) ->
                validTransferExpression cleanupOwner true left
                && validTransferExpression cleanupOwner false right
            | HirBinary(left, HirMutableSpanSplitAt, right) ->
                validTransferExpression cleanupOwner true left
                && validTransferExpression cleanupOwner false right
            | HirBinary(left, HirRetainedCallbackStart _, right) ->
                validTransferExpression cleanupOwner false left
                && validTransferExpression cleanupOwner true right
            | HirBinary(left, (HirScopeSpawn _ | HirStructuredChildStart _), right) ->
                validTransferExpression cleanupOwner false left
                && validTransferExpression cleanupOwner true right
            | HirTransfer(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _) -> validTransferExpression cleanupOwner false value
            | HirBinary(left, _, right) ->
                validTransferExpression cleanupOwner false left
                && validTransferExpression cleanupOwner false right
            | HirProduct(_, fields) ->
                let values = fields |> List.map snd
                ordered values && List.forall (validTransferExpression cleanupOwner true) values
            | HirMatch(subject, _, arms, _) ->
                let consumesSubject =
                    arms
                    |> List.forall (fun arm -> consumesCompleteOwner cleanupOwner subject.Type arm.Pattern)

                (match subject.Kind with
                 | HirTransfer(true, _, { Kind = HirLocal _ }) when consumesSubject ->
                     validTransferExpression cleanupOwner true subject
                 | HirTransfer _ -> false
                 | _ -> validTransferExpression cleanupOwner false subject)
                && (arms
                    |> List.forall (fun arm ->
                        arm.Condition |> Option.forall (validTransferExpression cleanupOwner false)
                        && validTransferExpression cleanupOwner false arm.Value))
            | HirFail(_, value, _, _) -> validTransferExpression cleanupOwner true value
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _) -> validTransferExpression cleanupOwner false value
            | HirCatch(value, _, handler, _) ->
                validTransferExpression cleanupOwner false value
                && validTransferExpression cleanupOwner false handler
            | _ -> true

        let rec validTransferStatement cleanupOwner statement =
            match statement with
            | HirReturn(_, value, _) -> validTransferExpression cleanupOwner true value
            | HirUse(_, _, _, value, _) -> validTransferExpression cleanupOwner true value
            | HirLocalDeclaration(_, _, value, _) -> validTransferExpression cleanupOwner false value
            | HirExpressionStatement(({ Kind = HirTransfer(true, None, { Kind = HirLocal _ }) } as value), _) when
                Map.tryFind value.Type typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | HirTuple elements ->
                        elements
                        |> List.forall (fun element ->
                            Map.tryFind element typeDefinitions
                            |> Option.exists (fun item ->
                                match item.Kind with
                                | HirMutableSpan _ -> true
                                | _ -> false))
                    | _ -> false)
                ->
                validTransferExpression cleanupOwner true value
            | HirExpressionStatement(value, _) -> validTransferExpression cleanupOwner false value
            | HirAssignment(_, value, _) -> validTransferExpression cleanupOwner true value
            | HirFieldAssignment(target, value, _) ->
                validTransferExpression cleanupOwner false target
                && validTransferExpression cleanupOwner (emptyCaseUpdateType value.Type) value
            | HirIf(condition, yes, no, _) ->
                validTransferExpression cleanupOwner false condition
                && List.forall (validTransferStatement cleanupOwner) yes
                && List.forall (validTransferStatement cleanupOwner) no
            | HirWhile(condition, body, _) ->
                validTransferExpression cleanupOwner false condition
                && List.forall (validTransferStatement cleanupOwner) body
            | HirLoop(body, _)
            | HirBlock(body, _) -> List.forall (validTransferStatement cleanupOwner) body
            | _ -> true

        let invalidTransferPlacement =
            allBodies
            |> List.exists (fun body ->
                let cleanupOwner = if body.IsCleanup then body.OwnerTypeId else None
                body.Statements |> List.forall (validTransferStatement cleanupOwner) |> not)

        let rec verifyPattern subjectType locals pattern =
            let patternSubjectType, lendField =
                match Map.tryFind subjectType typeDefinitions |> Option.map _.Kind with
                | Some(HirView payload) ->
                    payload,
                    fun fieldType ->
                        typeDefinitions
                        |> Map.tryPick (fun typeId definition ->
                            if definition.Kind = HirView fieldType then
                                Some typeId
                            else
                                None)
                        |> Option.defaultValue fieldType
                | Some(HirMutView payload) ->
                    payload,
                    fun fieldType ->
                        typeDefinitions
                        |> Map.tryPick (fun typeId definition ->
                            if definition.Kind = HirMutView fieldType then
                                Some typeId
                            else
                                None)
                        |> Option.defaultValue fieldType
                | _ -> subjectType, id

            match pattern with
            | HirWildcard -> Ok locals
            | HirBinding local when not (Map.containsKey local locals) -> Ok(Map.add local (subjectType, false) locals)
            | HirInt32Pattern _ when subjectType = builtins.I32 -> Ok locals
            | HirInt32RangePattern(lower, upper, inclusive) when
                subjectType = builtins.I32 && (lower < upper || (inclusive && lower = upper))
                ->
                Ok locals
            | HirBooleanPattern _ when subjectType = builtins.Bool -> Ok locals
            | HirCasePattern(typeId, caseId, payload) when typeId = patternSubjectType ->
                match Map.tryFind caseId cases with
                | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                    List.zip case.Fields payload
                    |> List.fold
                        (fun state (field, pattern) ->
                            state
                            |> Result.bind (fun locals -> verifyPattern (lendField field.Type) locals pattern))
                        (Ok locals)
                | _ -> Error "HIR013 invalid case pattern"
            | HirProductPattern(typeId, values) when typeId = patternSubjectType ->
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    (definition.Kind = HirStruct
                     || definition.Kind = HirViewStruct
                     || (match definition.Kind with
                         | HirTuple _ -> true
                         | _ -> false))
                    && definition.Fields.Length = values.Length
                    ->
                    List.zip definition.Fields values
                    |> List.fold
                        (fun state (field, (fieldId, pattern)) ->
                            if field.FieldId <> fieldId then
                                Error "HIR021 invalid product pattern field"
                            else
                                state
                                |> Result.bind (fun locals -> verifyPattern (lendField field.Type) locals pattern))
                        (Ok locals)
                | _ -> Error "HIR021 invalid product pattern"
            | _ -> Error "HIR014 invalid pattern"

        let validConversion source target conversion =
            match conversion with
            | HirFailureIdentity -> source = target
            | HirFailureFrom functionId ->
                Map.tryFind functionId callSignatures = Some([ Look ], [ source ], target, None)

        let validSourceConversion source conversion =
            match conversion with
            | HirFailureIdentity -> true
            | HirFailureFrom functionId ->
                match Map.tryFind functionId callSignatures with
                | Some([ Look ], [ parameter ], _, None) -> parameter = source
                | _ -> false

        let rec capturedFailures (expression: HirExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | HirCall(_, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
            | HirInterfaceCall(_, _, _, Some failureType, Some HirCapture, arguments, _) ->
                failureType :: many arguments
            | HirCallableCall(callable, Some failureType, Some HirCapture, arguments) ->
                failureType :: many (callable :: arguments)
            | HirBoxCreate(_, HirCapture, arguments) -> builtins.AllocError :: many arguments
            | HirListReserve(receiver, additional, HirCapture) -> builtins.AllocError :: many [ receiver; additional ]
            | HirListAdd(_, receiver, value, rejectedType, _, _, HirCapture) -> rejectedType :: many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, rejectedType, _, _, HirCapture) ->
                rejectedType :: many [ receiver; index; value ]
            | HirFail(_, value, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirTryResult(value, _, _, _, _, _, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments, _)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirCallableCall(callable, _, _, arguments) -> many (callable :: arguments)
            | HirListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _)
            | HirIs(operand, _, _, _)
            | HirAwait(_, operand) -> capturedFailures operand
            | HirBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | HirProduct(_, values) -> values |> List.collect (snd >> capturedFailures)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> capturedFailures value
            | HirMatch(subject, _, arms, _) ->
                capturedFailures subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map capturedFailures |> Option.defaultValue [])
                       @ capturedFailures arm.Value))
            | HirCatch(_, _, handler, _) -> capturedFailures handler
            | HirAttempt _ -> []
            | _ -> []

        let capturedFailure expression =
            match capturedFailures expression |> List.distinct with
            | [ failureType ] -> Some failureType
            | _ -> None

        let crossingFactTable =
            Concurrency.crossingFacts
                (fun typeId ->
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome))
                (fun typeId ->
                    match Map.tryFind typeId fixedArrays, Map.tryFind typeId typeDefinitions with
                    | Some array, _ -> Some(CrossingPayload(false, false, array.ElementTypeId))
                    | None, Some definition ->
                        let noSend, noSuspend = definition.NoSendRoot, definition.NoSuspendRoot
                        let fields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                        match definition.Kind with
                        | HirBox payload
                        | HirList payload
                        | HirOwnedArray payload
                        | HirShared payload
                        | HirWeak payload
                        | HirAtomic payload
                        | HirSmallList(payload, _, _) -> Some(CrossingPayload(noSend, noSuspend, payload))
                        | HirStruct
                        | HirTuple _
                        | HirEnum
                        | HirFlagsEnum
                        | HirUnion
                        | HirOpaque _ when not fields.IsEmpty ->
                            Some(CrossingAggregate(noSend, noSuspend, fields |> List.map _.Type))
                        | HirOpaque representation -> Some(CrossingPayload(noSend, noSuspend, representation))
                        | _ -> Some(CrossingNone(noSend, noSuspend))
                    | _ -> None)

        let sendable _ typeId =
            crossingFactTable typeId |> Set.contains SendRequired

        let mutable verifyingBody: HirBody option = None
        let usedUnsafeCalls = HashSet<HirUnsafeCallSite>()

        let validUnsafeEvidence (expression: HirExpression) (evidence: UnsafeReconstructionEvidence) =
            verifyingBody
            |> Option.exists (fun body ->
                let expectedProofClasses =
                    if body.UnsafeCallerObligation then
                        Set.ofList [ ProvenanceProof; AlignmentProof; ExtentProof; InitializationProof ]
                    else
                        Set.empty

                UnsafeSiteId.matches body.ModuleName body.Name RawViewReconstruction expression.Origin evidence.Site
                && not (System.String.IsNullOrWhiteSpace evidence.Reason)
                && evidence.AssertedProofClasses = expectedProofClasses)

        let validUnsafeCall required target (expression: HirExpression) =
            let matches =
                verifyingBody
                |> Option.map (fun body ->
                    body.UnsafeCalls
                    |> List.filter (fun site -> site.Target = target && site.Origin = expression.Origin))
                |> Option.defaultValue []

            if required then
                match matches with
                | [ site ] when not (System.String.IsNullOrWhiteSpace site.Reason) ->
                    usedUnsafeCalls.Add site |> ignore
                    true
                | _ -> false
            else
                matches.IsEmpty

        let rec verifyExpression (locals: Map<LocalId, TypeId * bool>) (expression: HirExpression) =
            let rec placeRoot (candidate: HirExpression) =
                match candidate.Kind with
                | HirLocal local -> Some local
                | HirField(receiver, _) -> placeRoot receiver
                | _ -> None

            let singleFieldOwner (candidate: HirExpression) =
                match candidate.Kind with
                | HirField({ Kind = HirLocal _; Type = owner }, field) ->
                    Map.tryFind owner typeDefinitions
                    |> Option.exists (fun definition ->
                        definition.Fields
                        |> List.tryFind (fun owned -> owned.FieldId = field)
                        |> Option.exists (fun owned ->
                            definition.Fields
                            |> List.filter (fun candidate -> candidate.FieldId <> field)
                            |> List.forall (fun candidate -> dispositionCopy Set.empty candidate.Type)))
                | _ -> false

            let mutablePlace (candidate: HirExpression) =
                placeRoot candidate
                |> Option.exists (fun local -> Map.tryFind local locals |> Option.exists snd)

            let mutablePlaceOrScopedCallable candidate =
                mutablePlace candidate
                || (match candidate.Kind, Map.tryFind candidate.Type typeDefinitions with
                    | (HirClosedThunk _ | HirFunctionAddress _), Some { Kind = HirCallable contract } -> contract.Scoped
                    | _ -> false)

            let verifyPassed mode expectedType (passed: HirExpression) =
                match mode, passed.Kind with
                | Look, HirUnary(HirViewRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirView payload } when payload = expectedType -> verifyExpression locals operand
                    | _ -> verifyExpression locals passed
                | _ -> verifyExpression locals passed

            let callableInvocationSatisfies required actual =
                match required, actual with
                | Look, Look
                | Change, (Look | Change)
                | Take, _ -> true
                | _ -> false

            let callableTypeSatisfies requiredType actualType =
                match Map.tryFind requiredType typeDefinitions, Map.tryFind actualType typeDefinitions with
                | Some { Kind = HirCallable required }, Some { Kind = HirCallable actual } ->
                    required.UnsafeCallerObligation = actual.UnsafeCallerObligation
                    && (required.Scoped || not actual.Scoped)
                    && (not required.Escaping || actual.Escaping)
                    && (not required.NoAlloc || actual.NoAlloc)
                    && (not required.NonBlocking || actual.NonBlocking)
                    && EffectFacts.within
                        { Domains = required.Effects
                          Blocking = required.Blocking }
                        { Domains = actual.Effects
                          Blocking = actual.Blocking }
                    && (not required.NoPanic || actual.NoPanic)
                    && (not required.NoTrap || actual.NoTrap)
                    && callableInvocationSatisfies required.Invocation actual.Invocation
                    && required.ParameterModes = actual.ParameterModes
                    && required.ParameterTypes = actual.ParameterTypes
                    && required.ResultType = actual.ResultType
                    && required.FailureType = actual.FailureType
                    && (required.Execution = Selectable || required.Execution = actual.Execution)
                    && required.EntersRuntimeHost = actual.EntersRuntimeHost
                | _ -> false

            let closedThunkFields (captures: (FieldId * HirExpression) list) =
                match captures with
                | [] -> true
                | _ ->
                    let captured =
                        captures
                        |> List.map (fun (field, capture) ->
                            Map.tryFind field fields
                            |> Option.map (fun (owner, fieldType) -> owner, field, fieldType, capture.Type))

                    match captured |> List.tryFind Option.isNone with
                    | Some _ -> false
                    | None ->
                        let captured = captured |> List.choose id
                        let owner, _, _, _ = captured.Head

                        captured
                        |> List.forall (fun (candidate, _, fieldType, captureType) ->
                            candidate = owner && fieldType = captureType)
                        && (Map.tryFind owner typeDefinitions
                            |> Option.exists (fun definition ->
                                definition.Kind = HirStruct
                                && definition.Cases.IsEmpty
                                && (definition.Fields |> List.map (fun field -> field.FieldId, field.Type)) = (captures
                                                                                                               |> List.map
                                                                                                                   (fun
                                                                                                                       (field,
                                                                                                                        capture) ->
                                                                                                                       field,
                                                                                                                       capture.Type))))

            if not (validType expression.Type) then
                Error "HIR001 invalid or unsupported type identity"
            elif not (validOrigin expression.Origin) then
                Error "HIR002 invalid source origin"
            else
                match expression.Kind with
                | HirInt32Constant _ when expression.Type = builtins.I32 -> Ok()
                | HirInt64Constant _ when expression.Type = builtins.I64 -> Ok()
                | HirUnsignedConstant number when
                    (expression.Type = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                    || (expression.Type = builtins.U16 && number <= uint64 System.UInt16.MaxValue)
                    || (expression.Type = builtins.U32 && number <= uint64 System.UInt32.MaxValue)
                    || expression.Type = builtins.USize
                    ->
                    Ok()
                | HirStringConstant _ when expression.Type = builtins.StringView -> Ok()
                | HirBooleanConstant _ when expression.Type = builtins.Bool -> Ok()
                | HirUnitConstant when expression.Type = builtins.Unit -> Ok()
                | HirPanic
                | HirTrap -> Ok()
                | HirLocal local when
                    Map.tryFind local locals
                    |> Option.exists (fun (actualType, _) ->
                        actualType = expression.Type || callableTypeSatisfies expression.Type actualType)
                    ->
                    Ok()
                | HirFunctionAddress target when
                    Map.tryFind target callUnsafeObligations
                    |> Option.exists (fun required ->
                        not (validUnsafeCall required (HirUnsafeFunction target) expression))
                    ->
                    Error "HIR080 unsafe call evidence does not match its target"
                | HirFunctionAddress target when
                    Map.containsKey target callSignatures
                    && (Map.tryFind target callUnsafeObligations
                        |> Option.exists (fun required ->
                            validUnsafeCall required (HirUnsafeFunction target) expression))
                    ->
                    match Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirCFunctionPointer(_, parameters, result) } when
                        Map.tryFind target callSignatures = Some(
                            List.replicate parameters.Length Look,
                            parameters,
                            result,
                            None
                        )
                        ->
                        Ok()
                    | Some { Kind = HirCallable contract } when
                        Map.tryFind target callSignatures = Some(
                            contract.ParameterModes,
                            contract.ParameterTypes,
                            contract.ResultType,
                            contract.FailureType
                        )
                        && Map.tryFind target callUnsafeObligations = Some contract.UnsafeCallerObligation
                        && Map.tryFind target callRuntimeHostEntries = Some contract.EntersRuntimeHost
                        && (Map.tryFind target callExecutions
                            |> Option.exists (callableExecutionSatisfies contract.Execution))
                        && (not contract.NoAlloc || effectBodySafe false Set.empty target)
                        && (not contract.NonBlocking || bodyNonBlocking Set.empty target)
                        && EffectFacts.within
                            { Domains = contract.Effects
                              Blocking = contract.Blocking }
                            (functionEffectFacts target)
                        && (not contract.NoPanic || bodyExitSafe true false Set.empty target)
                        && (not contract.NoTrap || bodyExitSafe false true Set.empty target)
                        ->
                        Ok()
                    | _ when expression.Type = builtins.USize -> Ok()
                    | _ -> Error "HIR060 invalid function-pointer address"
                | HirClosedThunk(target, captures, resultType, failureType) ->
                    match Map.tryFind expression.Type typeDefinitions, Map.tryFind target callSignatures with
                    | Some { Kind = HirCallable contract }, Some(parameterModes, parameterTypes, result, failure) when
                        resultType = contract.ResultType
                        && failureType = contract.FailureType
                        && result = resultType
                        && failure = failureType
                        && Map.tryFind target callUnsafeObligations = Some contract.UnsafeCallerObligation
                        && Map.tryFind target callRuntimeHostEntries = Some contract.EntersRuntimeHost
                        && (Map.tryFind target callExecutions
                            |> Option.exists (callableExecutionSatisfies contract.Execution))
                        && (not contract.NoAlloc || effectBodySafe false Set.empty target)
                        && (not contract.NonBlocking || bodyNonBlocking Set.empty target)
                        && EffectFacts.within
                            { Domains = contract.Effects
                              Blocking = contract.Blocking }
                            (functionEffectFacts target)
                        && (not contract.NoPanic || bodyExitSafe true false Set.empty target)
                        && (not contract.NoTrap || bodyExitSafe false true Set.empty target)
                        && closedThunkFields captures
                        && parameterModes = ((captures
                                              |> List.map (
                                                  snd
                                                  >> fun capture ->
                                                      match capture.Kind with
                                                      | HirPass(_, mode, _, _, _) -> mode
                                                      | _ -> Look
                                              ))
                                             @ contract.ParameterModes)
                        && parameterTypes = (captures |> List.map (snd >> _.Type)) @ contract.ParameterTypes
                        ->
                        captures
                        |> List.mapi (fun index (field, capture) ->
                            match Map.tryFind field fields, capture.Kind with
                            | Some(_, fieldType), HirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && fieldType = capture.Type
                                && passed.Type = capture.Type
                                && (callableInvocationSatisfies contract.Invocation mode
                                    || (mode = Take && not retires && dispositionCopy Set.empty capture.Type))
                                && (mode = Take || not retires)
                                && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                ->
                                verifyPassed mode capture.Type passed
                            | _ -> Error "HIR079 invalid callable capture")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "HIR079 invalid callable closure"
                | HirTransfer(retires, cleanup, operand) when operand.Type = expression.Type ->
                    match retires, cleanup, operand.Kind with
                    | true, _, HirLocal _ when not (dispositionCopy Set.empty expression.Type) ->
                        verifyExpression locals operand
                    | true, _, _ when singleFieldOwner operand -> verifyExpression locals operand
                    | false, None, _ -> verifyExpression locals operand
                    | _ -> Error "HIR048 invalid storage transfer"
                | HirCall(target, _, _, _) when
                    Map.tryFind target callUnsafeObligations
                    |> Option.exists (fun required ->
                        not (validUnsafeCall required (HirUnsafeFunction target) expression))
                    ->
                    Error "HIR080 unsafe call evidence does not match its target"
                | HirCall(target, failureType, failure, arguments) ->
                    match Map.tryFind target callSignatures, Map.tryFind target bodyRoles with
                    | Some(parameterModes, parameterTypes, resultType, declaredFailure), Some parameterRoles when
                        (Map.tryFind target callUnsafeObligations
                         |> Option.exists (fun required ->
                             validUnsafeCall required (HirUnsafeFunction target) expression))
                        && resultType = expression.Type
                        && declaredFailure = failureType
                        && (match failureType, failure with
                            | None, None -> true
                            | Some source, Some(HirPropagate conversion) -> validSourceConversion source conversion
                            | Some _, Some HirCapture -> true
                            | _ -> false)
                        && parameterModes.Length = arguments.Length
                        && parameterTypes.Length = arguments.Length
                        && parameterRoles.Length = arguments.Length
                        ->
                        arguments
                        |> List.sortBy (fun argument ->
                            match argument.Kind with
                            | HirPass(index, _, _, _, _) -> index
                            | _ -> -1)
                        |> List.mapi (fun index argument ->
                            let expectedMode = parameterModes[index]
                            let expectedType = parameterTypes[index]

                            let compatibleType actualType =
                                actualType = expectedType
                                || (parameterRoles[index] = StorageDestination
                                    && isAllocatorImplementation Set.empty actualType
                                    && isAllocatorImplementation Set.empty expectedType)

                            match argument.Kind with
                            | HirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && mode = expectedMode
                                && (mode = Take || not retires)
                                && compatibleType argument.Type
                                && compatibleType passed.Type
                                && (not retires
                                    || (match passed.Kind with
                                        | HirLocal _ -> true
                                        | _ -> singleFieldOwner passed))
                                && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                ->
                                verifyPassed mode expectedType passed
                            | _ ->
                                Error
                                    $"HIR026 invalid call passing mode index={index} expected={expectedMode}/{TypeId.value expectedType} actual={argument.Kind}/{TypeId.value argument.Type}")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "HIR026 invalid call signature"
                | HirCallableCall(callable, _, _, _) when
                    Map.tryFind callable.Type typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirCallable contract ->
                            not (
                                validUnsafeCall
                                    contract.UnsafeCallerObligation
                                    (HirUnsafeCallable callable.Type)
                                    expression
                            )
                        | _ -> false)
                    ->
                    Error "HIR080 unsafe call evidence does not match its target"
                | HirCallableCall(callable, failureType, failure, arguments) ->
                    match Map.tryFind callable.Type typeDefinitions with
                    | Some { Kind = HirCallable contract } when
                        validUnsafeCall contract.UnsafeCallerObligation (HirUnsafeCallable callable.Type) expression
                        && expression.Type = contract.ResultType
                        && failureType = contract.FailureType
                        && (match failureType, failure with
                            | None, None -> true
                            | Some source, Some(HirPropagate conversion) -> validSourceConversion source conversion
                            | Some _, Some HirCapture -> true
                            | _ -> false)
                        && arguments.Length = contract.ParameterTypes.Length
                        ->
                        (match callable.Kind with
                         | HirPass(0, mode, retires, _, passed) when
                             mode = contract.Invocation
                             && callable.Type = passed.Type
                             && (mode = Take || not retires)
                             && (mode <> Change || mutablePlaceOrScopedCallable passed)
                             ->
                             verifyPassed mode callable.Type passed
                         | _ -> Error "HIR079 invalid callable receiver")
                        |> Result.bind (fun () ->
                            arguments
                            |> List.sortBy (fun argument ->
                                match argument.Kind with
                                | HirPass(index, _, _, _, _) -> index
                                | _ -> -1)
                            |> List.mapi (fun index argument ->
                                match argument.Kind with
                                | HirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && mode = contract.ParameterModes[index]
                                    && argument.Type = contract.ParameterTypes[index]
                                    && passed.Type = contract.ParameterTypes[index]
                                    && (mode = Take || not retires)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode contract.ParameterTypes[index] passed
                                | _ -> Error "HIR079 invalid callable argument")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "HIR079 invalid callable invocation"
                | HirBoxCreate(payloadType, failure, arguments) ->
                    match Map.tryFind expression.Type typeDefinitions with
                    | Some definition when
                        (definition.Kind = HirBox payloadType || definition.Kind = HirShared payloadType)
                        && arguments.Length = 2
                        ->
                        let validFailure =
                            match failure with
                            | HirCapture -> true
                            | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion

                        match arguments with
                        | [ payload; allocator ] when validFailure ->
                            match payload.Kind, allocator.Kind with
                            | HirPass(0, Take, retires, _, passed), HirPass(1, Look, false, _, selected) when
                                payload.Type = payloadType
                                && passed.Type = payloadType
                                && isAllocatorImplementation Set.empty allocator.Type
                                && isAllocatorImplementation Set.empty selected.Type
                                && (not retires
                                    || (match passed.Kind with
                                        | HirLocal _ -> true
                                        | _ -> false))
                                ->
                                verifyExpression locals passed
                                |> Result.bind (fun () -> verifyExpression locals selected)
                            | _ -> Error "HIR041 invalid Box.Create arguments"
                        | _ -> Error "HIR041 invalid Box.Create arguments"
                    | Some definition when definition.Kind = HirList payloadType && arguments.Length = 3 ->
                        let validFailure =
                            match failure with
                            | HirCapture -> true
                            | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion

                        match arguments with
                        | [ capacity; allocator; discharge ] when validFailure ->
                            match capacity.Kind, allocator.Kind, discharge.Kind with
                            | HirPass(0, Look, false, _, selectedCapacity),
                              HirPass(1, Look, false, _, selectedAllocator),
                              HirPass(2, Look, false, _, selectedDischarge) when
                                capacity.Type = builtins.USize
                                && selectedCapacity.Type = builtins.USize
                                && isAllocatorImplementation Set.empty allocator.Type
                                && isAllocatorImplementation Set.empty selectedAllocator.Type
                                && discharge.Type = builtins.USize
                                && selectedDischarge.Type = builtins.USize
                                ->
                                verifyExpression locals selectedCapacity
                                |> Result.bind (fun () -> verifyExpression locals selectedAllocator)
                                |> Result.bind (fun () -> verifyExpression locals selectedDischarge)
                            | _ -> Error "HIR041 invalid List.Create arguments"
                        | _ -> Error "HIR041 invalid List.Create arguments"
                    | Some definition when definition.Kind = HirOwnedArray payloadType && arguments.Length = 4 ->
                        let validFailure =
                            match failure with
                            | HirCapture -> true
                            | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion

                        match arguments with
                        | [ count; allocator; discharge; initialize ] when validFailure ->
                            match count.Kind, allocator.Kind, discharge.Kind, initialize.Kind with
                            | HirPass(0, Look, false, _, selectedCount),
                              HirPass(1, Look, false, _, selectedAllocator),
                              HirPass(2, Look, false, _, selectedDischarge),
                              HirCall(target, None, None, captures) ->
                                let expectedModes =
                                    (captures
                                     |> List.map (fun capture ->
                                         match capture.Kind with
                                         | HirPass(_, mode, _, _, _) -> mode
                                         | _ -> Look))
                                    @ [ Take ]

                                let expectedTypes = (captures |> List.map _.Type) @ [ builtins.USize ]
                                let signature = Map.tryFind target callSignatures

                                let captured =
                                    captures
                                    |> List.mapi (fun position capture ->
                                        match capture.Kind with
                                        | HirPass(index, mode, false, None, value) when
                                            (mode <> Take || dispositionCopy Set.empty capture.Type)
                                            && index = position
                                            && capture.Type = value.Type
                                            && (mode <> Change || mutablePlace value)
                                            ->
                                            Some value
                                        | _ -> None)
                                    |> List.choose id

                                if
                                    count.Type = builtins.USize
                                    && selectedCount.Type = builtins.USize
                                    && isAllocatorImplementation Set.empty allocator.Type
                                    && isAllocatorImplementation Set.empty selectedAllocator.Type
                                    && discharge.Type = builtins.USize
                                    && selectedDischarge.Type = builtins.USize
                                    && initialize.Type = payloadType
                                    && captured.Length = captures.Length
                                    && (signature
                                        |> Option.exists (fun (modes, types, result, failure) ->
                                            (modes = expectedModes
                                             || modes = (List.take captures.Length expectedModes @ [ Look ]))
                                            && types = expectedTypes
                                            && result = payloadType
                                            && failure.IsNone))
                                then
                                    [ selectedCount; selectedAllocator; selectedDischarge ] @ captured
                                    |> List.map (verifyExpression locals)
                                    |> List.tryFind Result.isError
                                    |> Option.defaultValue (Ok())
                                else
                                    Error "HIR041 invalid OwnedArray.Create callback"
                            | _ -> Error "HIR041 invalid OwnedArray.Create arguments"
                        | _ -> Error "HIR041 invalid OwnedArray.Create arguments"
                    | _ -> Error "HIR041 invalid Box.Create type"
                | HirListReserve(receiver, additional, failure) when
                    expression.Type = builtins.Unit
                    && additional.Type = builtins.USize
                    && (match Map.tryFind receiver.Type typeDefinitions with
                        | Some { Kind = HirList _ } -> true
                        | _ -> false)
                    && mutablePlace receiver
                    && (match failure with
                        | HirCapture -> true
                        | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion)
                    ->
                    verifyExpression locals receiver
                    |> Result.bind (fun () -> verifyExpression locals additional)
                | HirListReserve _ -> Error "HIR041 invalid List.Reserve"
                | HirListAdd(smallList, receiver, value, rejectedType, valueField, errorField, failure) when
                    expression.Type = builtins.Unit
                    && (match Map.tryFind receiver.Type typeDefinitions with
                        | Some { Kind = HirList payloadType }
                        | Some { Kind = HirSmallList(payloadType, _, _) } ->
                            match value.Kind, Map.tryFind rejectedType typeDefinitions with
                            | HirPass(0, Take, retires, _, passed), Some { Fields = [ returned; error ] } ->
                                let errorType = error.Type

                                let validError =
                                    match Map.tryFind receiver.Type typeDefinitions with
                                    | Some { Kind = HirList _ } when not smallList -> errorType = builtins.AllocError
                                    | Some { Kind = HirSmallList _ } when smallList ->
                                        Map.tryFind CapacityErrorType program.AuthenticatedTypes = Some errorType
                                        && (Map.tryFind errorType typeDefinitions
                                            |> Option.exists (fun definition ->
                                                definition.Kind = HirEnum
                                                && definition.Cases.Length = 1
                                                && definition.Cases.Head.Fields.IsEmpty))
                                    | _ -> false

                                value.Type = payloadType
                                && passed.Type = payloadType
                                && (not retires
                                    || (match passed.Kind with
                                        | HirLocal _ -> true
                                        | _ -> false))
                                && returned.FieldId = valueField
                                && returned.Type = payloadType
                                && error.FieldId = errorField
                                && validError
                            | _ -> false
                        | _ -> false)
                    && mutablePlace receiver
                    && (match failure with
                        | HirCapture -> true
                        | HirPropagate conversion -> validSourceConversion rejectedType conversion)
                    ->
                    verifyExpression locals receiver
                    |> Result.bind (fun () ->
                        match value.Kind with
                        | HirPass(_, _, _, _, passed) -> verifyExpression locals passed
                        | _ -> Error "HIR041 invalid List.Add value")
                | HirListAdd _ -> Error "HIR041 invalid List.Add"
                | HirSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure) when
                    index.Type = builtins.USize
                    && (match Map.tryFind receiver.Type typeDefinitions with
                        | Some { Kind = HirSmallList(payloadType, _, _) }
                        | Some { Kind = HirOwnedArray payloadType } when expression.Type = payloadType ->
                            match value.Kind, Map.tryFind rejectedType typeDefinitions with
                            | HirPass(0, Take, retires, _, passed), Some { Fields = [ returned; error ] } ->
                                let errorType = error.Type

                                value.Type = payloadType
                                && passed.Type = payloadType
                                && (not retires
                                    || (match passed.Kind with
                                        | HirLocal _ -> true
                                        | _ -> false))
                                && returned.FieldId = valueField
                                && returned.Type = payloadType
                                && error.FieldId = errorField
                                && Map.tryFind BoundsErrorType program.AuthenticatedTypes = Some errorType
                                && (Map.tryFind errorType typeDefinitions
                                    |> Option.exists (fun definition ->
                                        definition.Kind = HirEnum
                                        && definition.Cases.Length = 1
                                        && definition.Cases.Head.Fields.IsEmpty))
                            | _ -> false
                        | _ -> false)
                    && mutablePlace receiver
                    && (match failure with
                        | HirCapture -> true
                        | HirPropagate conversion -> validSourceConversion rejectedType conversion)
                    ->
                    verifyExpression locals receiver
                    |> Result.bind (fun () -> verifyExpression locals index)
                    |> Result.bind (fun () ->
                        match value.Kind with
                        | HirPass(_, _, _, _, passed) -> verifyExpression locals passed
                        | _ -> Error "HIR059 invalid collection Set value")
                | HirSmallListSet _ -> Error "HIR059 invalid collection Set"
                | HirOpaquePack(implementer, value) ->
                    match Map.tryFind expression.Type opaqueByType with
                    | Some opaque when opaque.ImplementerTypeId = implementer && value.Type = implementer ->
                        verifyExpression locals value
                    | _ -> Error "HIR050 invalid opaque static pack"
                | HirErasedPack(implementer, interfaceId, ({ Kind = HirLocal _ } as value)) ->
                    match Map.tryFind expression.Type erasedByType with
                    | Some erased when
                        erased.InterfaceId = interfaceId
                        && value.Type = implementer
                        && (program.Conformances
                            |> List.exists (fun conformance ->
                                conformance.TargetTypeId = implementer
                                && conformance.InterfaceId = interfaceId
                                && conformance.InterfaceArguments = erased.InterfaceArguments))
                        ->
                        verifyExpression locals value
                    | _ -> Error "HIR052 invalid erased interface pack"
                | HirErasedPack _ -> Error "HIR052 invalid erased interface pack"
                | HirInterfaceCall(subject, interfaceId, target, failureType, failure, arguments, interfaceArguments) when
                    validType subject
                    && (Map.tryFind subject opaqueByType
                        |> Option.forall (fun opaque -> opaque.InterfaceId = interfaceId))
                    && (Map.tryFind subject erasedByType
                        |> Option.forall (fun erased -> erased.InterfaceId = interfaceId))
                    ->
                    let selectedMethod =
                        match Map.tryFind target interfaceMethods with
                        | Some selected -> Some(selected, [])
                        | None ->
                            Map.tryFind target functionApplicationsById
                            |> Option.bind (fun application ->
                                Map.tryFind application.TemplateFunctionId interfaceMethods
                                |> Option.bind (fun ((_, _, method') as selected) ->
                                    if method'.Parameters.Length = application.Arguments.Length then
                                        Some(selected, application.Arguments)
                                    else
                                        None))

                    match selectedMethod with
                    | Some((owner, interface', method'), methodArguments) when
                        owner = interfaceId
                        && interface'.Parameters.Length = interfaceArguments.Length
                        && List.forall validType interfaceArguments
                        ->
                        let substitution =
                            (List.zip interface'.Parameters interfaceArguments
                             |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                            @ (List.zip method'.Parameters methodArguments
                               |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId subject

                        let substitution =
                            let concrete = selectExactConformance subject interfaceId interfaceArguments

                            (substitution, interface'.AssociatedTypes |> List.indexed)
                            ||> List.fold (fun bindings (index, (slot, _)) ->
                                let selected =
                                    concrete
                                    |> Option.bind (fun (conformance, typeBindings) ->
                                        conformance.AssociatedTypes
                                        |> List.tryItem index
                                        |> Option.map (substitute typeBindings))
                                    |> Option.orElseWith (fun () ->
                                        applicationsByKey
                                        |> Map.tryFind (slot, subject :: interfaceArguments)
                                        |> Option.map _.TypeId)

                                selected
                                |> Option.map (fun typeId -> Map.add slot typeId bindings)
                                |> Option.defaultValue bindings)

                        let parameterTypes = method'.ParameterTypes |> List.map (substitute substitution)
                        let resultType = substitute substitution method'.ResultType
                        let declaredFailure = method'.FailureType |> Option.map (substitute substitution)

                        let validFailure =
                            match failureType, failure with
                            | None, None -> true
                            | Some source, Some(HirPropagate conversion) -> validSourceConversion source conversion
                            | Some _, Some HirCapture -> true
                            | _ -> false

                        if
                            resultType <> expression.Type
                            || declaredFailure <> failureType
                            || not validFailure
                            || method'.ParameterModes.Length <> arguments.Length
                            || parameterTypes.Length <> arguments.Length
                        then
                            Error "HIR024 invalid interface call signature"
                        else
                            arguments
                            |> List.sortBy (fun argument ->
                                match argument.Kind with
                                | HirPass(index, _, _, _, _) -> index
                                | _ -> -1)
                            |> List.mapi (fun index argument ->
                                let expectedMode = method'.ParameterModes[index]
                                let expectedType = parameterTypes[index]

                                match argument.Kind with
                                | HirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && mode = expectedMode
                                    && (mode = Take || not retires)
                                    && argument.Type = expectedType
                                    && passed.Type = expectedType
                                    && (not retires
                                        || (match passed.Kind with
                                            | HirLocal _ -> true
                                            | _ -> singleFieldOwner passed))
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode expectedType passed
                                | _ ->
                                    Error
                                        $"HIR024 invalid interface call passing mode (index={index}, expected={expectedMode}/{TypeId.value expectedType}, argument={argument.Kind}/{TypeId.value argument.Type})")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok())
                    | _ -> Error "HIR024 invalid interface call signature"
                | HirUnary(HirNegate, operand) when
                    (expression.Type = builtins.I32 || expression.Type = builtins.I64)
                    && operand.Type = expression.Type
                    ->
                    verifyExpression locals operand
                | HirUnary(HirNot, operand) when expression.Type = builtins.Bool && operand.Type = builtins.Bool ->
                    verifyCondition locals expression |> Result.map ignore
                | HirUnary(HirUSizeFromU8, operand) when expression.Type = builtins.USize && operand.Type = builtins.U8 ->
                    verifyExpression locals operand
                | HirUnary(HirUSizeFromU32, operand) when
                    expression.Type = builtins.USize && operand.Type = builtins.U32
                    ->
                    verifyExpression locals operand
                | HirUnary(HirU32TruncateUSize, operand) when
                    expression.Type = builtins.U32 && operand.Type = builtins.USize
                    ->
                    verifyExpression locals operand
                | HirUnary(HirU16FromU8, operand) when expression.Type = builtins.U16 && operand.Type = builtins.U8 ->
                    verifyExpression locals operand
                | HirUnary(HirI32TruncateU32, operand) when
                    expression.Type = builtins.I32 && operand.Type = builtins.U32
                    ->
                    verifyExpression locals operand
                | HirUnary(HirCSizeFromUSize, operand) when
                    expression.Type = builtins.CSize && operand.Type = builtins.USize
                    ->
                    verifyExpression locals operand
                | HirUnary(HirUSizeTruncateI64, operand) when
                    expression.Type = builtins.USize && operand.Type = builtins.I64
                    ->
                    verifyExpression locals operand
                | HirUnary(HirNullPointer, operand) ->
                    match Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirRawPointer((NullableReadPointer | NullableMutablePointer), _) } when
                        operand.Type = builtins.Unit
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid null pointer construction"
                | HirUnary(HirPointerNullable, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirRawPointer(ReadPointer, source) },
                      Some { Kind = HirRawPointer(NullableReadPointer, target) }
                    | Some { Kind = HirRawPointer(MutablePointer, source) },
                      Some { Kind = HirRawPointer(NullableMutablePointer, target) } when source = target ->
                        verifyExpression locals operand
                    | _ -> Error "HIR061 invalid nullable pointer conversion"
                | HirUnary(HirPointerIsNotNull, operand) when expression.Type = builtins.Bool ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirRawPointer((NullableReadPointer | NullableMutablePointer), _) } ->
                        verifyExpression locals operand
                    | _ -> Error "HIR062 invalid nullable pointer test"
                | HirUnary(HirViewRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirView payload } when
                        expression.Type = payload && dispositionCopy Set.empty payload
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR054 invalid Copy read through View"
                | HirUnary(HirPointerRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirRawPointer((ReadPointer | MutablePointer), payload) } when
                        expression.Type = payload && dispositionCopy Set.empty payload
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid raw pointer read"
                | HirUnary(HirPointerTake, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirRawPointer(MutablePointer, payload) } when expression.Type = payload ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid raw pointer take"
                | HirUnary(HirOwnedArrayAsPointer, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirOwnedArray payload }, Some { Kind = HirRawPointer(MutablePointer, pointed) } when
                        payload = pointed
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid OwnedArray stable pointer"
                | HirUnary(HirPointerReinterpret, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirRawPointer(sourceKind, _) }, Some { Kind = HirRawPointer(resultKind, _) } when
                        sourceKind = resultKind
                        && (sourceKind = ReadPointer
                            || sourceKind = MutablePointer
                            || sourceKind = NullableReadPointer
                            || sourceKind = NullableMutablePointer)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid raw pointer reinterpretation"
                | HirUnary((HirViewFromRaw evidence | HirMutViewFromRaw evidence as operation), operand) when
                    validUnsafeEvidence expression evidence
                    ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | HirViewFromRaw _, HirRawPointer(ReadPointer, payload), HirView viewed
                         | HirMutViewFromRaw _, HirRawPointer(MutablePointer, payload), HirMutView viewed ->
                             payload = viewed
                         | _ -> false)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR083 invalid raw view reconstruction"
                | HirUnary((HirViewFromRaw _ | HirMutViewFromRaw _), _) ->
                    Error "HIR083 unsafe evidence does not authenticate this raw view reconstruction site"
                | HirUnary(HirAssumeNonNull, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirRawPointer(NullableReadPointer, payload) },
                      Some { Kind = HirRawPointer(ReadPointer, result) }
                    | Some { Kind = HirRawPointer(NullableMutablePointer, payload) },
                      Some { Kind = HirRawPointer(MutablePointer, result) } when payload = result ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid nullable pointer assumption"
                | HirUnary((HirOutTake | HirAssumeInit as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirRawPointer((OutValue | OutPointer), payload) } when
                        operation = HirOutTake && expression.Type = payload
                        ->
                        verifyExpression locals operand
                    | Some { Kind = HirRawPointer(Uninitialized, payload) } when
                        operation = HirAssumeInit && expression.Type = payload
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid output initialization transition"
                | HirUnary(HirUninitCreate, operand) ->
                    match Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirRawPointer((OutValue | Uninitialized), _) } when operand.Type = builtins.Unit ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid uninitialized storage creation"
                | HirUnary(HirStringByteCount, operand) when
                    expression.Type = builtins.USize && operand.Type = builtins.StringView
                    ->
                    verifyExpression locals operand
                | HirUnary(HirBoxGet, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirBox payload }, Some { Kind = HirView viewed } when payload = viewed ->
                        verifyExpression locals operand
                    | _ -> Error "HIR054 invalid Box.Get address construction"
                | HirUnary(HirBoxGetMut, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirBox payload }, Some { Kind = HirMutView viewed } when payload = viewed ->
                        verifyExpression locals operand
                    | _ -> Error "HIR054 invalid Box.GetMut address construction"
                | HirUnary(HirSharedGet, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirShared payload }, Some { Kind = HirView viewed } when payload = viewed ->
                        verifyExpression locals operand
                    | _ -> Error "HIR061 invalid Shared.Get address construction"
                | HirUnary((HirSharedRetain | HirSharedDowngrade as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirShared payload }, Some result when
                        (operation = HirSharedRetain && result.Kind = HirShared payload)
                        || (operation = HirSharedDowngrade && result.Kind = HirWeak payload)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR061 invalid Shared ownership operation"
                | HirUnary((HirSharedRelease | HirWeakRelease), operand) when expression.Type = builtins.Unit ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirShared _ }
                    | Some { Kind = HirWeak _ } -> verifyExpression locals operand
                    | _ -> Error "HIR061 invalid shared owner release"
                | HirUnary(HirWeakUpgrade, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirWeak payload }, Some result when
                        result.Cases
                        |> List.tryItem 1
                        |> Option.bind (_.Fields >> List.tryHead)
                        |> Option.bind (fun field -> Map.tryFind field.Type typeDefinitions)
                        |> Option.exists (fun definition ->
                            definition.Kind = HirShared payload
                            && validOptionApplication definition.TypeId expression.Type)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR061 invalid Weak.Upgrade result"
                | HirUnary((HirSpanCount | HirMutableSpanCount as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some definition when
                        expression.Type = builtins.USize
                        && (match operation, definition.Kind with
                            | HirSpanCount, HirSpan _
                            | HirMutableSpanCount, HirMutableSpan _ -> true
                            | _ -> false)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR055 invalid Span.Count"
                | HirUnary(HirFixedArrayCount, operand) ->
                    match Map.tryFind operand.Type fixedArrays with
                    | Some _ when expression.Type = builtins.USize -> verifyExpression locals operand
                    | _ -> Error "HIR058 invalid fixed-array Count"
                | HirUnary((HirFixedArrayAsSpan | HirFixedArrayAsMutableSpan as operation), operand) ->
                    match
                        Map.tryFind operand.Type fixedArrays, Map.tryFind expression.Type typeDefinitions, operand.Kind
                    with
                    | Some array, Some result, _ when
                        (operation = HirFixedArrayAsSpan
                         && result.Kind = HirSpan array.ElementTypeId
                         && placeRoot operand |> Option.isSome)
                        || (operation = HirFixedArrayAsMutableSpan
                            && result.Kind = HirMutableSpan array.ElementTypeId
                            && mutablePlace operand)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR058 invalid fixed-array span construction"
                | HirUnary(HirMutableSpanAsSpan, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirMutableSpan payload }, Some { Kind = HirSpan viewed } when payload = viewed ->
                        verifyExpression locals operand
                    | _ -> Error "HIR055 invalid MutableSpan.AsSpan"
                | HirUnary((HirSpanAsPointer | HirMutableSpanAsPointer as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | HirSpanAsPointer, HirSpan payload, HirRawPointer(ReadPointer, pointed)
                         | HirMutableSpanAsPointer, HirMutableSpan payload, HirRawPointer(MutablePointer, pointed) ->
                             payload = pointed
                         | _ -> false)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR060 invalid Span.AsPointer"
                | HirUnary(HirSpanUtf8View, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirSpan payload } when
                        payload = builtins.U8 && expression.Type = builtins.StringView
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR059 invalid authenticated UTF-8 view"
                | HirUnary(HirStringAsBytes, operand) ->
                    match Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirSpan payload } when operand.Type = builtins.StringView && payload = builtins.U8 ->
                        verifyExpression locals operand
                    | _ -> Error "HIR057 invalid StringView.AsBytes"
                | HirUnary((HirSpanIter | HirMutableSpanIter | HirMutableSpanMut as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | HirSpanIter, HirSpan payload, HirSpan viewed
                         | HirMutableSpanIter, HirMutableSpan payload, HirSpan viewed
                         | HirMutableSpanMut, HirMutableSpan payload, HirMutableSpan viewed -> payload = viewed
                         | _ -> false)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR055 invalid Span iterator construction"
                | HirUnary((HirSpanNext | HirMutableSpanNext as operation), operand) ->
                    let expectedPayload =
                        match Map.tryFind operand.Type typeDefinitions, operation with
                        | Some { Kind = HirSpan payload }, HirSpanNext ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = HirMutableSpan payload }, HirMutableSpanNext ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirMutView payload)
                            |> Option.map _.TypeId
                        | _ -> None

                    match expectedPayload, Map.tryFind expression.Type typeDefinitions with
                    | Some payload, Some _ when validOptionApplication payload expression.Type ->
                        verifyExpression locals operand
                    | _ -> Error "HIR055 invalid Span iterator Next"
                | HirUnary((HirListCount | HirListCapacity | HirListIsEmpty as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirList _ } when
                        ((operation = HirListIsEmpty && expression.Type = builtins.Bool)
                         || (operation <> HirListIsEmpty && expression.Type = builtins.USize))
                        ->
                        verifyExpression locals operand
                    | Some { Kind = HirOwnedArray _ } when
                        operation <> HirListCapacity
                        && ((operation = HirListIsEmpty && expression.Type = builtins.Bool)
                            || (operation = HirListCount && expression.Type = builtins.USize))
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR056 invalid List query"
                | HirUnary((HirListAsSpan | HirListAsMutableSpan as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirList payload }, Some result when
                        (operation = HirListAsSpan && result.Kind = HirSpan payload)
                        || (operation = HirListAsMutableSpan && result.Kind = HirMutableSpan payload)
                        ->
                        verifyExpression locals operand
                    | Some { Kind = HirOwnedArray payload }, Some result when
                        (operation = HirListAsSpan && result.Kind = HirSpan payload)
                        || (operation = HirListAsMutableSpan && result.Kind = HirMutableSpan payload)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR056 invalid List span construction"
                | HirUnary(HirListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirList payload }, Some { Kind = HirList result } when payload = result ->
                        verifyExpression locals operand
                    | Some { Kind = HirOwnedArray payload }, Some { Kind = HirOwnedArray result } when payload = result ->
                        verifyExpression locals operand
                    | _ -> Error "HIR056 invalid List.IntoIter"
                | HirUnary(HirListNext, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, operand.Kind with
                    | Some { Kind = HirList payload }, HirLocal local when
                        Map.tryFind local locals |> Option.exists snd
                        && validOptionApplication payload expression.Type
                        ->
                        verifyExpression locals operand
                    | Some { Kind = HirOwnedArray payload }, HirLocal local when
                        Map.tryFind local locals |> Option.exists snd
                        && validOptionApplication payload expression.Type
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR056 invalid List iterator Next"
                | HirUnary(HirOwnedArrayFromList, operand) ->
                    match
                        Map.tryFind operand.Type typeDefinitions,
                        Map.tryFind expression.Type typeDefinitions,
                        operand.Kind
                    with
                    | Some { Kind = HirList payload },
                      Some { Kind = HirOwnedArray result },
                      HirPass(0, Take, true, _, passed) when payload = result && passed.Type = operand.Type ->
                        verifyExpression locals passed
                    | _ -> Error "HIR056 invalid OwnedArray.FromList"
                | HirUnary(HirSmallListCreate, operand) ->
                    match Map.tryFind expression.Type typeDefinitions, operand.Kind with
                    | Some { Kind = HirSmallList(payload, _, _) }, HirFunctionAddress target when
                        operand.Type = builtins.USize
                        && (Map.tryFind target callSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = [ Take ]
                                && types = [ payload ]
                                && result = builtins.Unit
                                && failure.IsNone
                                && cleanupBodySafe Set.empty target))
                        ->
                        verifyExpression locals operand
                    | Some { Kind = HirSmallList _ }, HirUnsignedConstant 0UL when operand.Type = builtins.USize ->
                        verifyExpression locals operand
                    | _ -> Error "HIR058 invalid SmallList.Create"
                | HirUnary(HirSmallListDischargeRemaining, operand) ->
                    let owner =
                        match operand.Kind with
                        | HirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = HirSmallList _ }, HirLocal _
                    | Some { Kind = HirSmallListIterator _ }, HirLocal _ when expression.Type = builtins.Unit ->
                        verifyExpression locals operand
                    | _ -> Error "HIR058 invalid SmallList.DischargeRemaining"
                | HirUnary(HirListDischargeRemaining, operand) ->
                    let owner =
                        match operand.Kind with
                        | HirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = HirList _ }, HirLocal _
                    | Some { Kind = HirOwnedArray _ }, HirLocal _ when expression.Type = builtins.Unit ->
                        verifyExpression locals operand
                    | _ -> Error "HIR058 invalid collection DischargeRemaining"
                | HirUnary((HirSmallListCount | HirSmallListCapacity as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirSmallList _ } when expression.Type = builtins.USize ->
                        verifyExpression locals operand
                    | _ -> Error $"HIR058 invalid SmallList query {operation}"
                | HirUnary(HirSmallListClear, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirSmallList _ } when expression.Type = builtins.Unit && mutablePlace operand ->
                        verifyExpression locals operand
                    | _ -> Error "HIR058 invalid SmallList.Clear"
                | HirUnary(HirSmallListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirSmallList _ }, Some { Kind = HirSmallListIterator representation } when
                        representation = operand.Type
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR058 invalid SmallList.IntoIter"
                | HirUnary((HirSmallListAsSpan | HirSmallListAsMutableSpan as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirSmallList(payload, _, _) }, Some result when
                        (operation = HirSmallListAsSpan && result.Kind = HirSpan payload)
                        || (operation = HirSmallListAsMutableSpan
                            && result.Kind = HirMutableSpan payload
                            && mutablePlace operand)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR058 invalid SmallList span construction"
                | HirBinary(storage, HirRetainedCallbackStart primitiveTarget, operand) ->
                    let validSpawn =
                        hasConcurrencySignature
                            primitiveTarget
                            RetainedCallbackStart
                            [ Take; Look ]
                            [ operand.Type; storage.Type ]
                            expression.Type
                            None

                    match operand.Kind with
                    | HirTransfer(true, _, { Kind = HirLocal _ }) when
                        validSpawn && isAllocatorImplementation Set.empty storage.Type
                        ->
                        verifyExpression locals storage
                        |> Result.bind (fun () -> verifyExpression locals operand)
                    | HirClosedThunk(target, captures, resultType, failureType) when
                        validSpawn
                        && isAllocatorImplementation Set.empty storage.Type
                        && sendable Set.empty resultType
                        && (failureType |> Option.forall (sendable Set.empty))
                        && (Map.tryFind operand.Type typeDefinitions
                            |> Option.exists (fun callable ->
                                match callable.Kind with
                                | HirCallable contract ->
                                    contract.Invocation = Take
                                    && contract.ParameterModes.IsEmpty
                                    && contract.ParameterTypes.IsEmpty
                                    && contract.ResultType = resultType
                                    && contract.FailureType = Some(failureType |> Option.defaultValue builtins.Unit)
                                | _ -> false))
                        && closedThunkFields captures
                        && (Map.tryFind target callSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = List.replicate captures.Length Take
                                && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                                && result = resultType
                                && failure = failureType))
                        ->
                        verifyExpression locals storage
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun index (_, capture) ->
                                match capture.Kind with
                                | HirPass(parameterIndex, Take, retires, cleanup, passed) when
                                    parameterIndex = index
                                    && passed.Type = capture.Type
                                    && sendable Set.empty capture.Type
                                    && (retires || (cleanup.IsNone && dispositionCopy Set.empty capture.Type))
                                    ->
                                    verifyPassed Take capture.Type passed
                                | _ -> Error "HIR078 invalid Thread.Spawn capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "HIR078 invalid Thread.Spawn"
                | HirUnary(((HirProcessArgumentCount target | HirProcessArgument target) as operation), operand) ->
                    let primitive, modes, types, input =
                        match operation with
                        | HirProcessArgumentCount _ -> ProcessArgumentCount, [], [], builtins.Unit
                        | _ -> ProcessArgument, [ Look ], [ builtins.USize ], builtins.USize

                    if
                        operand.Type = input
                        && Map.tryFind target primitiveRows = Some primitive
                        && Map.tryFind target callSignatures = Some(modes, types, expression.Type, None)
                    then
                        verifyExpression locals operand
                    else
                        Error "HIR078 invalid startup argument primitive"
                | HirUnary(HirRetainedCallbackFinish primitiveTarget, operand) ->
                    if
                        hasConcurrencySignature
                            primitiveTarget
                            RetainedCallbackFinish
                            [ Take ]
                            [ operand.Type ]
                            expression.Type
                            None
                        && (match operand.Kind with
                            | HirTransfer(true, _, _)
                            | HirPass(_, Take, true, _, _) -> true
                            | _ -> false)
                    then
                        verifyExpression locals operand
                    else
                        Error "HIR078 invalid ThreadHandle.Join"
                | HirBinary(left, HirStructuredChildStart primitiveTarget, right) ->
                    let validPrimitive =
                        match
                            Map.tryFind primitiveTarget concurrencyPrimitiveRows,
                            Map.tryFind primitiveTarget callSignatures
                        with
                        | Some StructuredChildStart, Some([ Change; Take ], [ scopeType; workType ], resultType, None) ->
                            scopeType = left.Type
                            && resultType = expression.Type
                            && (match Map.tryFind workType typeDefinitions with
                                | Some { Kind = HirCallable contract } ->
                                    contract.Scoped
                                    && contract.Invocation = Take
                                    && contract.ParameterModes.IsEmpty
                                    && contract.ParameterTypes.IsEmpty
                                    && contract.ResultType = builtins.Unit
                                    && (match right.Kind with
                                        | HirClosedThunk(_, _, actualResult, actualFailure) ->
                                            actualResult = contract.ResultType && actualFailure = contract.FailureType
                                        | _ -> right.Type = workType)
                                | _ -> false)
                        | _ -> false

                    match Map.tryFind left.Type applications, Map.tryFind expression.Type applications, right.Kind with
                    | Some scope, Some spawn, HirTransfer(true, _, { Kind = HirLocal _ }) when
                        validPrimitive
                        && scope.Arguments.Length = 1
                        && spawn.Arguments = scope.Arguments
                        && mutablePlace left
                        && (Map.tryFind right.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirCallable contract ->
                                    contract.Scoped
                                    && contract.Invocation = Take
                                    && contract.ParameterModes.IsEmpty
                                    && contract.ParameterTypes.IsEmpty
                                    && contract.ResultType = builtins.Unit
                                    && contract.FailureType = Some scope.Arguments.Head
                                | _ -> false))
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | Some scope, Some spawn, HirClosedThunk(target, captures, resultType, failureType) when
                        validPrimitive
                        && scope.Arguments.Length = 1
                        && spawn.Arguments = scope.Arguments
                        && resultType = builtins.Unit
                        && failureType = Some scope.Arguments.Head
                        && sendable Set.empty scope.Arguments.Head
                        && mutablePlace left
                        && (Map.tryFind right.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirCallable contract ->
                                    contract.Scoped
                                    && contract.Invocation = Take
                                    && contract.ParameterModes.IsEmpty
                                    && contract.ParameterTypes.IsEmpty
                                    && contract.ResultType = builtins.Unit
                                    && contract.FailureType = failureType
                                | _ -> false))
                        && (Map.tryFind target callSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = (captures
                                         |> List.map (fun (_, capture) ->
                                             match capture.Kind with
                                             | HirPass(_, mode, _, _, _) -> mode
                                             | _ -> Look))
                                && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                                && result = resultType
                                && failure = failureType))
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun index (_, capture) ->
                                match capture.Kind with
                                | HirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && (mode = Take || not retires)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode capture.Type passed
                                | _ -> Error "HIR058 invalid structured child capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "HIR058 invalid structured child start"
                | HirBinary(left, HirScopeSpawn primitiveTarget, right) ->
                    let validRuntimeScope =
                        hasConcurrencySignature
                            primitiveTarget
                            RuntimeScopeSpawn
                            [ Change; Take ]
                            [ left.Type; right.Type ]
                            expression.Type
                            None

                    match Map.tryFind left.Type applications, Map.tryFind expression.Type applications, right.Kind with
                    | Some scope, Some spawn, HirClosedThunk(target, captures, resultType, failureType) when
                        scope.Arguments.Length = 1
                        && spawn.Arguments = [ resultType; scope.Arguments.Head; right.Type ]
                        && sendable Set.empty resultType
                        && (failureType |> Option.forall (sendable Set.empty))
                        && validRuntimeScope
                        && (Map.tryFind right.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirCallable contract -> contract.Execution = Direct
                                | _ -> false))
                        && mutablePlace left
                        && (failureType.IsNone || failureType = Some scope.Arguments.Head)
                        && (Map.tryFind right.Type typeDefinitions
                            |> Option.exists (fun environment ->
                                environment.Fields
                                |> List.map (fun field -> field.FieldId, field.Type)
                                |> (=) (captures |> List.map (fun (field, capture) -> field, capture.Type))))
                        && (Map.tryFind target callSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = (captures
                                         |> List.map (fun (_, capture) ->
                                             match capture.Kind with
                                             | HirPass(_, mode, _, _, _) -> mode
                                             | _ -> Look))
                                && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                                && result = resultType
                                && failure = failureType))
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun index (_, capture) ->
                                match capture.Kind with
                                | HirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && (mode = Take || not retires)
                                    && (not retires
                                        || match passed.Kind with
                                           | HirLocal _ -> true
                                           | _ -> singleFieldOwner passed)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode capture.Type passed
                                | _ -> Error "HIR058 invalid Scope.Spawn capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "HIR058 invalid Scope.Spawn"
                | HirBinary(left, HirSmallListDrain, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = HirSmallList(payload, _, _) }, HirCall(target, None, None, captures) when
                        expression.Type = builtins.Unit
                        && right.Type = builtins.Unit
                        && mutablePlace left
                        && (Map.tryFind target callSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = (captures
                                         |> List.map (fun capture ->
                                             match capture.Kind with
                                             | HirPass(_, mode, _, _, _) -> mode
                                             | _ -> Look))
                                        @ [ Take ]
                                && types = (captures |> List.map _.Type) @ [ payload ]
                                && result = builtins.Unit
                                && failure.IsNone
                                && drainBodySafe Set.empty target))
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun position capture ->
                                match capture.Kind with
                                | HirPass(index, mode, false, None, value) when
                                    index = position
                                    && capture.Type = value.Type
                                    && (mode <> Change || mutablePlace value)
                                    && (mode <> Take || dispositionCopy Set.empty capture.Type)
                                    ->
                                    verifyExpression locals value
                                | _ -> Error "HIR058 invalid SmallList.Drain capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "HIR058 invalid SmallList.Drain"
                | HirBinary(left, HirSmallListRemove, right) ->
                    let payload =
                        match Map.tryFind left.Type typeDefinitions with
                        | Some { Kind = HirSmallList(payload, _, _) } -> Some payload
                        | Some { Kind = HirSmallListIterator representation } ->
                            match Map.tryFind representation typeDefinitions with
                            | Some { Kind = HirSmallList(payload, _, _) } -> Some payload
                            | _ -> None
                        | _ -> None

                    match payload with
                    | Some payload when
                        right.Type = builtins.USize
                        && mutablePlace left
                        && validOptionApplication payload expression.Type
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR058 invalid SmallList.Remove"
                | HirBinary(left, HirStringGetByteChecked, right) ->
                    if
                        left.Type = builtins.StringView
                        && right.Type = builtins.USize
                        && validOptionApplication builtins.U8 expression.Type
                    then
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    else
                        Error "HIR057 invalid StringView checked byte access"
                | HirBinary(left, (HirSpanFromRaw evidence | HirMutableSpanFromRaw evidence as operation), right) when
                    validUnsafeEvidence expression evidence
                    ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some source, Some result when
                        right.Type = builtins.USize
                        && (match operation, source.Kind, result.Kind with
                            | HirSpanFromRaw _, HirRawPointer(ReadPointer, payload), HirSpan viewed
                            | HirMutableSpanFromRaw _, HirRawPointer(MutablePointer, payload), HirMutableSpan viewed ->
                                payload = viewed
                            | _ -> false)
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR083 invalid raw span reconstruction"
                | HirBinary(_, (HirSpanFromRaw _ | HirMutableSpanFromRaw _), _) ->
                    Error "HIR083 unsafe evidence does not authenticate this raw span reconstruction site"
                | HirBinary(left, HirSpanPrefix, right) ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirSpan payload }, Some { Kind = HirSpan result } when
                        payload = result && right.Type = builtins.USize
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR055 invalid Span.Prefix"
                | HirBinary(left, HirMutableSpanSplitAt, right) ->
                    match left.Kind, Map.tryFind expression.Type typeDefinitions with
                    | HirTransfer(true, _, source), Some { Kind = HirTuple [ first; second ] } ->
                        match Map.tryFind source.Type typeDefinitions with
                        | Some { Kind = HirMutableSpan _ } when
                            first = source.Type && second = source.Type && right.Type = builtins.USize
                            ->
                            verifyExpression locals left
                            |> Result.bind (fun () -> verifyExpression locals right)
                        | _ -> Error "HIR055 invalid MutableSpan.SplitAtMut"
                    | _ -> Error "HIR055 invalid MutableSpan.SplitAtMut"
                | HirBinary(left, HirFixedArrayIndex, right) ->
                    match Map.tryFind left.Type fixedArrays, placeRoot left with
                    | Some array, Some _ when right.Type = builtins.USize ->
                        let validResult =
                            if dispositionCopy Set.empty array.ElementTypeId then
                                expression.Type = array.ElementTypeId
                            else
                                Map.tryFind expression.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = HirView array.ElementTypeId)

                        if validResult then
                            verifyExpression locals left
                            |> Result.bind (fun () -> verifyExpression locals right)
                        else
                            Error "HIR058 invalid fixed-array index result"
                    | _ -> Error "HIR058 invalid fixed-array index"
                | HirBinary(left, HirFixedArrayIntoIter, right) ->
                    match Map.tryFind left.Type fixedArrays, Map.tryFind expression.Type typeDefinitions with
                    | Some array, Some { Kind = HirSmallListIterator representation } ->
                        match Map.tryFind representation typeDefinitions with
                        | Some { Kind = HirSmallList(payload, storage, capacity) } when
                            payload = array.ElementTypeId
                            && storage = array.TypeId
                            && capacity = array.Length
                            && right.Type = builtins.USize
                            ->
                            verifyExpression locals left
                            |> Result.bind (fun () -> verifyExpression locals right)
                        | _ -> Error "HIR058 invalid fixed-array IntoIter representation"
                    | _ -> Error "HIR058 invalid fixed-array IntoIter"
                | HirBinary(left, operation, right) when
                    operation = HirSpanGetChecked
                    || operation = HirMutableSpanGetChecked
                    || operation = HirMutableSpanGetMutChecked
                    || operation = HirFixedArrayGetChecked
                    || operation = HirFixedArrayGetMutChecked
                    || operation = HirListGetChecked
                    ->
                    let expectedPayload =
                        match Map.tryFind left.Type typeDefinitions, operation with
                        | Some { Kind = HirSpan payload }, HirSpanGetChecked
                        | Some { Kind = HirMutableSpan payload }, HirMutableSpanGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = HirList payload }, HirListGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = HirOwnedArray payload }, HirListGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = HirMutableSpan payload }, HirMutableSpanGetMutChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirMutView payload)
                            |> Option.map _.TypeId
                        | None, HirFixedArrayGetChecked when fixedArrays.ContainsKey left.Type ->
                            let payload = fixedArrays[left.Type].ElementTypeId

                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                            |> Option.map _.TypeId
                        | None, HirFixedArrayGetMutChecked when fixedArrays.ContainsKey left.Type ->
                            let payload = fixedArrays[left.Type].ElementTypeId

                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirMutView payload)
                            |> Option.map _.TypeId
                        | _ -> None

                    match expectedPayload with
                    | Some payload when
                        right.Type = builtins.USize
                        && validOptionApplication payload expression.Type
                        && (operation <> HirFixedArrayGetMutChecked
                            || (placeRoot left
                                |> Option.bind (fun local -> Map.tryFind local locals)
                                |> Option.exists snd))
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR055 invalid Span checked access"
                | HirBinary(left, HirListAddReserved, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = HirList payload }, HirPass(0, Take, _, _, passed) when
                        right.Type = payload
                        && passed.Type = payload
                        && expression.Type = builtins.Unit
                        && (placeRoot left
                            |> Option.bind (fun local -> Map.tryFind local locals)
                            |> Option.exists snd)
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals passed)
                    | _ -> Error "HIR056 invalid List.AddReserved"
                | HirBinary(left, HirPointerWrite, right) ->
                    match Map.tryFind left.Type typeDefinitions with
                    | Some { Kind = HirRawPointer(MutablePointer, payload) } when
                        right.Type = payload && expression.Type = builtins.Unit
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR060 invalid raw pointer write"
                | HirBinary(left, HirPointerOffset, right) ->
                    match Map.tryFind left.Type typeDefinitions with
                    | Some { Kind = HirRawPointer((ReadPointer | MutablePointer), _) } when
                        right.Type = builtins.USize && expression.Type = left.Type
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR060 invalid raw pointer offset"
                | HirBinary(_, (HirAnd | HirOr), _) -> verifyCondition locals expression |> Result.map ignore
                | HirBinary(left, operation, right) ->
                    let integer typeId =
                        typeId = builtins.I32
                        || typeId = builtins.I64
                        || typeId = builtins.U8
                        || typeId = builtins.U16
                        || typeId = builtins.U32
                        || typeId = builtins.USize

                    let arithmetic =
                        match operation with
                        | HirAdd
                        | HirSubtract
                        | HirMultiply
                        | HirDivide
                        | HirRemainder -> true
                        | _ -> false

                    if
                        left.Type <> right.Type
                        || (arithmetic && (not (integer left.Type) || expression.Type <> left.Type))
                        || (not arithmetic
                            && (expression.Type <> builtins.Bool
                                || (not (integer left.Type) && left.Type <> builtins.Bool)))
                    then
                        Error "HIR007 invalid binary operation"
                    else
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                | HirProduct(typeId, values) when typeId = expression.Type ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some definition when
                        (definition.Kind = HirStruct
                         || definition.Kind = HirViewStruct
                         || (match definition.Kind with
                             | HirTuple _ -> true
                             | _ -> false)
                         || (match definition.Kind with
                             | HirOpaque _ -> true
                             | _ -> false))
                        && definition.Fields.Length = values.Length
                        ->
                        List.zip definition.Fields values
                        |> List.map (fun (field, (fieldId, value)) ->
                            if field.FieldId <> fieldId || field.Type <> value.Type then
                                Error "HIR008 invalid product field"
                            else
                                verifyExpression locals value)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "HIR009 invalid product type"
                | HirFixedArray values ->
                    match Map.tryFind expression.Type fixedArrays with
                    | Some array when
                        array.Length = uint64 values.Length
                        && values |> List.forall (fun value -> value.Type = array.ElementTypeId)
                        ->
                        values
                        |> List.map (verifyExpression locals)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "HIR058 invalid fixed-array literal"
                | HirFixedArrayRepeat(value, length) ->
                    match Map.tryFind expression.Type fixedArrays with
                    | Some array when
                        array.Length = length
                        && value.Type = array.ElementTypeId
                        && dispositionCopy Set.empty value.Type
                        ->
                        verifyExpression locals value
                    | _ -> Error "HIR059 invalid fixed-array repeat literal"
                | HirField(receiver, field) ->
                    let receiverDefinition = Map.tryFind receiver.Type typeDefinitions

                    let owner =
                        receiverDefinition
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirStruct
                            | HirViewStruct
                            | HirTuple _
                            | HirOpaque _ -> Some receiver.Type
                            | HirView payload
                            | HirMutView payload -> Some payload
                            | _ -> None)

                    match owner, Map.tryFind field fields with
                    | Some projectedOwner, Some(fieldOwner, fieldType) when fieldOwner = projectedOwner ->
                        let expectedType =
                            if
                                dispositionCopy Set.empty fieldType
                                || (match Map.tryFind fieldType typeDefinitions |> Option.map _.Kind with
                                    | Some(HirView _)
                                    | Some(HirMutView _) -> true
                                    | _ -> false)
                            then
                                Some fieldType
                            else
                                match receiverDefinition with
                                | Some { Kind = HirView _ } ->
                                    typeDefinitions
                                    |> Map.values
                                    |> Seq.tryFind (fun definition -> definition.Kind = HirView fieldType)
                                    |> Option.map _.TypeId
                                | Some { Kind = HirMutView _ } ->
                                    typeDefinitions
                                    |> Map.values
                                    |> Seq.tryFind (fun definition -> definition.Kind = HirMutView fieldType)
                                    |> Option.map _.TypeId
                                | _ -> Some fieldType

                        let directBorrow =
                            Map.tryFind expression.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirView payload -> payload = fieldType
                                | HirMutView payload -> payload = fieldType && mutablePlace receiver
                                | _ -> false)

                        if expectedType = Some expression.Type || directBorrow then
                            verifyExpression locals receiver
                        else
                            Error "HIR010 invalid field projection"
                    | _ -> Error "HIR010 invalid field projection"
                | HirSumCase(typeId, caseId, payload) when typeId = expression.Type ->
                    match Map.tryFind caseId cases with
                    | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                        List.zip case.Fields payload
                        |> List.map (fun (field, value) ->
                            if field.Type <> value.Type then
                                Error "HIR015 invalid case payload"
                            else
                                verifyExpression locals value)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "HIR016 invalid sum construction"
                | HirMatch(subject, subjectLocal, arms, resultLocal) when
                    subjectLocal <> resultLocal
                    && not (isBox subject.Type)
                    && not (isBox expression.Type)
                    && not (Map.containsKey subjectLocal locals)
                    && not (Map.containsKey resultLocal locals)
                    ->
                    verifyExpression locals subject
                    |> Result.bind (fun () ->
                        arms
                        |> List.map (fun arm ->
                            if not (validOrigin arm.Origin) || arm.Value.Type <> expression.Type then
                                Error "HIR017 invalid match arm"
                            else
                                verifyPattern subject.Type locals arm.Pattern
                                |> Result.bind (fun armLocals ->
                                    match arm.Condition with
                                    | Some condition when condition.Type = builtins.Bool ->
                                        verifyCondition armLocals condition
                                    | Some _ -> Error "HIR018 invalid match condition"
                                    | None -> Ok armLocals)
                                |> Result.bind (fun resultLocals -> verifyExpression resultLocals arm.Value))
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok()))
                | HirIs(subject, subjectLocal, pattern, resultLocal) when
                    expression.Type = builtins.Bool
                    && not (isBox subject.Type)
                    && subjectLocal <> resultLocal
                    && not (Map.containsKey subjectLocal locals)
                    && not (Map.containsKey resultLocal locals)
                    ->
                    verifyExpression locals subject
                    |> Result.bind (fun () ->
                        verifyPattern subject.Type locals pattern
                        |> Result.bind (fun patternLocals ->
                            if patternLocals.Count = locals.Count then
                                Ok()
                            else
                                Error "HIR019 is pattern introduces binding"))
                | HirFail(local, value, failureType, failure) when not (Map.containsKey local locals) ->
                    verifyExpression locals value
                    |> Result.bind (fun () ->
                        match failure with
                        | HirCapture when failureType = value.Type -> Ok()
                        | HirPropagate conversion when validConversion value.Type failureType conversion -> Ok()
                        | _ -> Error "HIR029 invalid failure conversion")
                | HirCatch(value, errorLocal, handler, resultLocal) when
                    errorLocal <> resultLocal
                    && not (isBox expression.Type)
                    && not (Map.containsKey errorLocal locals)
                    && not (Map.containsKey resultLocal locals)
                    ->
                    match capturedFailure value with
                    | Some failureType ->
                        verifyExpression locals value
                        |> Result.bind (fun () ->
                            verifyExpression (Map.add errorLocal (failureType, false) locals) handler)
                    | _ -> Error "HIR030 catch requires one captured failure edge"
                | HirAttempt(value, okCase, errorCase, resultLocal, errorLocal) when
                    resultLocal <> errorLocal
                    && not (Map.containsKey resultLocal locals)
                    && not (Map.containsKey errorLocal locals)
                    ->
                    match capturedFailure value, Map.tryFind okCase cases, Map.tryFind errorCase cases with
                    | Some failureType, Some(okOwner, ok), Some(errorOwner, error) when
                        okOwner = expression.Type
                        && errorOwner = expression.Type
                        && okCase <> errorCase
                        && (Map.tryFind expression.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                validResultApplication expression.Type
                                && definition.Kind = HirUnion
                                && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList
                                    [ okCase; errorCase ]))
                        && ok.Fields.Length = 1
                        && error.Fields.Length = 1
                        && ok.Fields.Head.Type = value.Type
                        && error.Fields.Head.Type = failureType
                        ->
                        verifyExpression locals value
                    | _ -> Error "HIR031 invalid attempt Result materialization"
                | HirTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) when
                    not (Map.containsKey resultLocal locals)
                    ->
                    match
                        Map.tryFind okCase cases,
                        Map.tryFind errorCase cases,
                        Map.tryFind okField fields,
                        Map.tryFind errorField fields
                    with
                    | Some(owner, ok),
                      Some(errorOwner, error),
                      Some(okFieldOwner, okType),
                      Some(errorFieldOwner, errorType) when
                        owner = value.Type
                        && errorOwner = value.Type
                        && okCase <> errorCase
                        && (Map.tryFind value.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                validResultApplication value.Type
                                && definition.Kind = HirUnion
                                && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList
                                    [ okCase; errorCase ]))
                        && okFieldOwner = value.Type
                        && errorFieldOwner = value.Type
                        && ok.Fields.Length = 1
                        && ok.Fields.Head.FieldId = okField
                        && ok.Fields.Head.Type = okType
                        && error.Fields.Length = 1
                        && error.Fields.Head.FieldId = errorField
                        && error.Fields.Head.Type = errorType
                        && okType = expression.Type
                        && failureType = errorType
                        && (match failure with
                            | HirCapture -> true
                            | HirPropagate conversion -> validSourceConversion errorType conversion)
                        ->
                        verifyExpression locals value
                    | _ -> Error "HIR032 invalid try Result edge"
                | HirStructuredCallbackScope(primitiveTarget, operands) ->
                    let validPrimitive =
                        hasConcurrencySignature
                            primitiveTarget
                            StructuredCallbackScope
                            [ Look; Take; Take; Look ]
                            (operands |> List.map _.Type)
                            expression.Type
                            (Some builtins.AllocError)

                    match operands with
                    | [ capacity; body; discharge; storage ] when
                        validPrimitive
                        && capacity.Type = builtins.USize
                        && isAllocatorImplementation Set.empty storage.Type
                        ->
                        let verifyConsumed (operand: HirExpression) =
                            match operand.Kind with
                            | HirTransfer(true, None, ({ Kind = HirLocal _ } as local)) -> verifyExpression locals local
                            | _ -> Error "HIR078 invalid structured callback owner transfer"

                        [ verifyExpression locals capacity
                          verifyConsumed body
                          verifyConsumed discharge
                          verifyExpression locals storage ]
                        |> List.fold (fun state next -> state |> Result.bind (fun () -> next)) (Ok())
                    | _ -> Error "HIR078 invalid structured callback scope"
                | HirAtomicOperation(operation, plan, operands) ->
                    let verifyOperands () =
                        operands
                        |> List.fold
                            (fun state operand ->
                                state
                                |> Result.bind (fun () ->
                                    match operand.Kind with
                                    | HirPass(_, mode, _, _, passed) -> verifyPassed mode operand.Type passed
                                    | _ -> verifyExpression locals operand))
                            (Ok())

                    let atomicPayload (receiver: HirExpression) =
                        let rec payload typeId =
                            Map.tryFind typeId typeDefinitions
                            |> Option.bind (fun definition ->
                                match definition.Kind with
                                | HirAtomic atomic -> Some atomic
                                | HirView atomic
                                | HirMutView atomic -> payload atomic
                                | _ -> None)

                        payload receiver.Type

                    let orderValue expectedIdentity (order: HirExpression) =
                        let order =
                            match order.Kind with
                            | HirPass(_, _, _, _, passed) -> passed
                            | _ -> order

                        match
                            Map.tryFind expectedIdentity program.AuthenticatedTypes,
                            Map.tryFind order.Type typeDefinitions,
                            order.Kind
                        with
                        | Some expectedType, Some definition, HirSumCase(typeId, caseId, []) when
                            typeId = order.Type && order.Type = expectedType
                            ->
                            let index = definition.Cases |> List.tryFindIndex (_.CaseId >> (=) caseId)

                            match expectedIdentity, index with
                            | (LoadOrderType | StoreOrderType | RmwOrderType | CompareFailureOrderType), Some 0 ->
                                Some AtomicRelaxed
                            | (LoadOrderType | RmwOrderType | CompareFailureOrderType), Some 1 -> Some AtomicAcquire
                            | StoreOrderType, Some 1
                            | RmwOrderType, Some 2 -> Some AtomicRelease
                            | RmwOrderType, Some 3 -> Some AtomicAcquireRelease
                            | LoadOrderType, Some 2
                            | StoreOrderType, Some 2
                            | RmwOrderType, Some 4
                            | CompareFailureOrderType, Some 2 -> Some AtomicSequentiallyConsistent
                            | _ -> None
                        | _ -> None

                    let authenticatedApplication identity typeId =
                        match Map.tryFind identity program.AuthenticatedTypes, Map.tryFind typeId applications with
                        | Some templateTypeId, Some application -> application.TemplateTypeId = templateTypeId
                        | _ -> false

                    let validShape =
                        match operation, operands with
                        | AtomicIsAlwaysLockFree, [] ->
                            expression.Type = builtins.Bool && plan = { Orders = []; ResultCases = None }
                        | AtomicCreate, [ initial ] ->
                            Map.tryFind expression.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                definition.Kind = HirAtomic initial.Type
                                && plan = { Orders = []; ResultCases = None })
                        | AtomicLoad, [ receiver; order ] ->
                            atomicPayload receiver = Some expression.Type
                            && plan.Orders = (orderValue LoadOrderType order |> Option.toList)
                            && plan.ResultCases.IsNone
                        | AtomicStore, [ receiver; desired; order ] ->
                            atomicPayload receiver = Some desired.Type
                            && expression.Type = builtins.Unit
                            && plan.Orders = (orderValue StoreOrderType order |> Option.toList)
                            && plan.ResultCases.IsNone
                        | (AtomicExchange | AtomicFetchAdd), [ receiver; desired; order ] ->
                            atomicPayload receiver = Some desired.Type
                            && expression.Type = desired.Type
                            && plan.Orders = (orderValue RmwOrderType order |> Option.toList)
                            && plan.ResultCases.IsNone
                            && (operation <> AtomicFetchAdd || desired.Type <> builtins.Bool)
                        | (AtomicCompareExchange | AtomicCompareExchangeWeak),
                          [ receiver; expected; desired; success; failure ] ->
                            atomicPayload receiver = Some expected.Type
                            && desired.Type = expected.Type
                            && authenticatedApplication
                                (if operation = AtomicCompareExchange then
                                     CompareExchangeType
                                 else
                                     WeakCompareExchangeType)
                                expression.Type
                            && (match
                                    orderValue RmwOrderType success,
                                    orderValue CompareFailureOrderType failure,
                                    plan.ResultCases,
                                    Map.tryFind expression.Type typeDefinitions
                                with
                                | Some successOrder, Some failureOrder, Some resultCases, Some definition ->
                                    AtomicSemantics.validComparison successOrder failureOrder
                                    && plan.Orders = [ successOrder; failureOrder ]
                                    && definition.Cases.Length = (if operation = AtomicCompareExchange then 2 else 3)
                                    && resultCases.Exchanged = definition.Cases[0].CaseId
                                    && resultCases.Mismatch = definition.Cases[1].CaseId
                                    && resultCases.Spurious = (if operation = AtomicCompareExchange then
                                                                   None
                                                               else
                                                                   Some definition.Cases[2].CaseId)
                                | _ -> false)
                        | _ -> false

                    if validShape then
                        verifyOperands ()
                    else
                        Error "HIR056 invalid atomic operation"
                | HirAwait(_, value) when
                    value.Type = expression.Type
                    && (match value.Kind with
                        | HirCall _
                        | HirCallableCall _
                        | HirInterfaceCall _ -> true
                        | _ -> false)
                    ->
                    verifyExpression locals value
                | _ -> Error $"HIR003 malformed expression {expression.Kind}"

        and verifyCondition locals (condition: HirExpression) =
            if condition.Type <> builtins.Bool then
                Error "HIR018 invalid condition type"
            else
                match condition.Kind with
                | HirBinary(left, HirAnd, right) ->
                    verifyCondition locals left
                    |> Result.bind (fun successLocals -> verifyCondition successLocals right)
                | HirBinary(left, HirOr, right) ->
                    verifyCondition locals left
                    |> Result.bind (fun _ -> verifyCondition locals right)
                    |> Result.map (fun _ -> locals)
                | HirUnary(HirNot, operand) -> verifyCondition locals operand |> Result.map (fun _ -> locals)
                | HirIs(subject, subjectLocal, pattern, resultLocal) when
                    not (isBox subject.Type)
                    && subjectLocal <> resultLocal
                    && not (Map.containsKey subjectLocal locals)
                    && not (Map.containsKey resultLocal locals)
                    ->
                    verifyExpression locals subject
                    |> Result.bind (fun () -> verifyPattern subject.Type locals pattern)
                | _ -> verifyExpression locals condition |> Result.map (fun () -> locals)

        let rec expressionRoot (expression: HirExpression) =
            match expression.Kind with
            | HirLocal local -> Some local
            | HirField(receiver, _) -> expressionRoot receiver
            | _ -> None

        let rec retiresLocal local (expression: HirExpression) =
            let any values =
                values |> List.exists (retiresLocal local)

            match expression.Kind with
            | HirTransfer(true, _, operand)
            | HirPass(_, Take, true, _, operand) -> expressionRoot operand = Some local
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirSumCase(_, _, values) -> any values
            | HirTransfer(_, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _) -> retiresLocal local value
            | HirBinary(left, _, right) -> retiresLocal local left || retiresLocal local right
            | HirProduct(_, fields) -> fields |> List.exists (snd >> retiresLocal local)
            | HirFixedArray values -> any values
            | HirFixedArrayRepeat(value, _) -> retiresLocal local value
            | HirMatch(subject, _, arms, _) ->
                retiresLocal local subject
                || (arms
                    |> List.exists (fun arm ->
                        arm.Condition |> Option.exists (retiresLocal local)
                        || retiresLocal local arm.Value))
            | HirFail(_, value, _, _)
            | HirAttempt(value, _, _, _, _) -> retiresLocal local value
            | HirTryResult(value, _, _, _, _, _, _, _) ->
                retiresLocal local value
                || (not (dispositionCopy Set.empty value.Type) && expressionRoot value = Some local)
            | HirCatch(value, _, handler, _) -> retiresLocal local value || retiresLocal local handler
            | _ -> false

        let rec verifyStatements
            (resultType: TypeId)
            (failureType: TypeId option)
            (locals: Map<LocalId, TypeId * bool>)
            (loopDepth: int)
            (statements: HirStatement list)
            =
            let rec validDeferExpression (expression: HirExpression) =
                (expression.Type = builtins.I32
                 || expression.Type = builtins.I64
                 || expression.Type = builtins.U8
                 || expression.Type = builtins.U16
                 || expression.Type = builtins.U32
                 || expression.Type = builtins.USize
                 || expression.Type = builtins.Bool)
                && (match expression.Kind with
                    | HirInt32Constant _
                    | HirInt64Constant _
                    | HirUnsignedConstant _
                    | HirBooleanConstant _
                    | HirLocal _ -> true
                    | _ -> false)

            let rec containsLocal (expression: HirExpression) =
                let any values = values |> List.exists containsLocal

                match expression.Kind with
                | HirLocal local ->
                    Map.tryFind local locals
                    |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId)
                | HirCall(_, _, _, values)
                | HirBoxCreate(_, _, values)
                | HirInterfaceCall(_, _, _, _, _, values, _)
                | HirSumCase(_, _, values) -> any values
                | HirTransfer(true, _, _)
                | HirPass(_, Take, true, _, _) -> false
                | HirTransfer(_, _, value)
                | HirOpaquePack(_, value)
                | HirErasedPack(_, _, value)
                | HirPass(_, _, _, _, value)
                | HirUnary(_, value)
                | HirField(value, _)
                | HirIs(value, _, _, _) -> containsLocal value
                | HirBinary(left, _, right) -> containsLocal left || containsLocal right
                | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> any
                | HirProduct(_, fields) -> fields |> List.exists (snd >> containsLocal)
                | HirFixedArray values -> values |> List.exists containsLocal
                | HirFixedArrayRepeat(value, _) -> containsLocal value
                | HirMatch(subject, _, arms, _) ->
                    containsLocal subject
                    || (arms
                        |> List.exists (fun arm ->
                            (arm.Condition |> Option.exists containsLocal) || containsLocal arm.Value))
                | HirFail(_, value, _, _)
                | HirTryResult(value, _, _, _, _, _, _, _)
                | HirAttempt(value, _, _, _, _) -> containsLocal value
                | HirCatch(value, _, handler, _) -> containsLocal value || containsLocal handler
                | HirAwait(_, value) -> containsLocal value
                | _ -> false

            let rec fieldRoot (expression: HirExpression) =
                match expression.Kind with
                | HirLocal local -> Some local
                | HirField(receiver, _) -> fieldRoot receiver
                | _ -> None

            match statements with
            | [] -> Ok locals
            | statement :: rest ->
                let next =
                    match statement with
                    | HirLocalDeclaration(_, _, { Kind = HirLocal _; Type = type' }, origin) when
                        validOrigin origin && isBox type'
                        ->
                        Error "HIR043 Box owner requires fresh provenance"
                    | HirLocalDeclaration(_, _, value, origin) when
                        validOrigin origin && isMustDrop Set.empty value.Type
                        ->
                        Error "HIR044 MustDrop owner requires use provenance"
                    | HirLocalDeclaration(local, mutable', value, origin) when
                        validOrigin origin
                        && value.Type <> builtins.Allocator
                        && not (Map.containsKey local locals)
                        ->
                        verifyExpression locals value
                        |> Result.map (fun () -> Map.add local (value.Type, mutable') locals)
                    | HirAssignment(_, value, origin) when validOrigin origin && isBox value.Type ->
                        Error "HIR043 Box assignment requires owner replacement"
                    | HirAssignment(local, value, origin) when
                        validOrigin origin
                        && isMustDrop Set.empty value.Type
                        && retiresLocal local value
                        && (Map.tryFind local locals
                            |> Option.exists (fun (type', mutable') -> mutable' && type' = value.Type))
                        ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirAssignment(_, value, origin) when validOrigin origin && isMustDrop Set.empty value.Type ->
                        Error "HIR044 MustDrop owner cannot be assigned"
                    | HirAssignment(local, value, origin) when
                        validOrigin origin
                        && value.Type <> builtins.Allocator
                        && (Map.tryFind local locals
                            |> Option.exists (fun (type', mutable') -> mutable' && type' = value.Type))
                        ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirFieldAssignment(target, value, origin) when
                        validOrigin origin
                        && (match target.Kind with
                            | HirField _ -> true
                            | _ -> false)
                        && target.Type = value.Type
                        && value.Type <> builtins.Allocator
                        && ((dispositionCopy Set.empty value.Type
                             && not (isBox value.Type)
                             && not (isMustDrop Set.empty value.Type))
                            || emptyCaseUpdateType value.Type)
                        && (let rec writesThroughMutView (expression: HirExpression) =
                                match expression.Kind with
                                | HirField(receiver, _) ->
                                    match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                                    | Some(HirMutView _) -> true
                                    | Some(HirView _) -> false
                                    | _ -> writesThroughMutView receiver
                                | _ -> false

                            let rec crossesSharedView (expression: HirExpression) =
                                match expression.Kind with
                                | HirField(receiver, _) ->
                                    match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                                    | Some(HirView _) -> true
                                    | _ -> crossesSharedView receiver
                                | _ -> false

                            not (crossesSharedView target)
                            && (writesThroughMutView target
                                || (fieldRoot target
                                    |> Option.bind (fun local -> Map.tryFind local locals)
                                    |> Option.exists snd)))
                        ->
                        verifyExpression locals target
                        |> Result.bind (fun () -> verifyExpression locals value)
                        |> Result.map (fun () -> locals)
                    | HirExpressionStatement(value, origin) when validOrigin origin && expressionStops value ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirExpressionStatement(value, origin) when
                        validOrigin origin
                        && (Map.tryFind value.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirBox _
                                | HirList _
                                | HirOwnedArray _
                                | HirSmallList _ -> true
                                | _ -> false))
                        ->
                        Error "HIR042 owned Box value cannot be discarded"
                    | HirExpressionStatement(value, origin) when validOrigin origin && isMustDrop Set.empty value.Type ->
                        Error "HIR044 MustDrop owner cannot be discarded"
                    | HirExpressionStatement(value, origin) when validOrigin origin ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirReturn(local, value, origin) when
                        validOrigin origin
                        && value.Type = resultType
                        && not (Map.containsKey local locals)
                        ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirIf(condition, whenTrue, whenFalse, origin) when
                        validOrigin origin && condition.Type = builtins.Bool
                        ->
                        verifyCondition locals condition
                        |> Result.bind (fun trueLocals ->
                            verifyStatements resultType failureType trueLocals loopDepth whenTrue
                            |> Result.map ignore)
                        |> Result.bind (fun () ->
                            verifyStatements resultType failureType locals loopDepth whenFalse
                            |> Result.map (fun _ -> locals))
                    | HirWhile(condition, body, origin) when validOrigin origin && condition.Type = builtins.Bool ->
                        verifyCondition locals condition
                        |> Result.bind (fun bodyLocals ->
                            verifyStatements resultType failureType bodyLocals (loopDepth + 1) body
                            |> Result.map (fun _ -> locals))
                    | HirLoop(body, origin) when validOrigin origin ->
                        verifyStatements resultType failureType locals (loopDepth + 1) body
                        |> Result.map (fun _ -> locals)
                    | HirAwaitFor(body, origin) when validOrigin origin ->
                        verifyStatements resultType failureType locals loopDepth body
                        |> Result.map (fun _ -> locals)
                    | HirBreak origin when validOrigin origin && loopDepth > 0 -> Ok locals
                    | HirContinue origin when validOrigin origin && loopDepth > 0 -> Ok locals
                    | HirDefer(_, target, captures, origin) when
                        validOrigin origin
                        && (effectiveBody target
                            |> Option.exists (fun deferred ->
                                not deferred.IsCleanup
                                && deferred.ResultType = builtins.Unit
                                && deferred.FailureType.IsNone
                                && cleanupBodySafe Set.empty target
                                && deferred.Parameters.Length = captures.Length
                                && List.forall2
                                    (fun parameter (_, mode, typeId, _) ->
                                        parameter.Mode = mode && parameter.Type = typeId)
                                    deferred.Parameters
                                    captures))
                        && (captures
                            |> List.forall (fun (local, _, typeId, _) ->
                                Map.tryFind local locals |> Option.exists (fun (actual, _) -> actual = typeId)))
                        && (captures |> List.map (fun (local, _, _, _) -> local) |> Set.ofList |> Set.count) = captures.Length
                        && (captures
                            |> List.forall (fun (local, mode, _, cleanup) ->
                                (mode <> Change || (Map.tryFind local locals |> Option.exists snd))
                                && (mode = Take || cleanup.IsNone)))
                        ->
                        Ok locals
                    | HirUse(_, local, target, value, origin) when
                        validOrigin origin
                        && not (Map.containsKey local locals)
                        && (not (containsLocal value)
                            || match value.Kind with
                               | HirUnary(HirListIntoIter, { Kind = HirTransfer(true, _, _) })
                               | HirUnary(HirSmallListIntoIter, { Kind = HirTransfer(true, _, _) })
                               | HirUnary(HirOwnedArrayFromList, { Kind = HirPass(_, Take, true, _, _) })
                               | HirUnary(HirSharedRetain, _)
                               | HirUnary(HirSharedDowngrade, _)
                               | HirUnary(HirWeakUpgrade, _)
                               | HirCall _
                               | HirCallableCall _
                               | HirInterfaceCall _
                               | HirBoxCreate _
                               | HirAwait _
                               | HirBinary({ Kind = HirTransfer(true, _, _) }, HirFixedArrayIntoIter, _) -> true
                               | _ -> false)
                        && (match target with
                            | StaticCleanupTarget target ->
                                isMustDrop Set.empty value.Type
                                && ((effectiveBody target
                                     |> Option.exists (fun cleanup ->
                                         cleanup.IsCleanup
                                         && cleanup.OwnerTypeId = Some value.Type
                                         && cleanup.Parameters.Length = 1
                                         && cleanup.Parameters.Head.Mode = Take
                                         && cleanup.Parameters.Head.Type = value.Type
                                         && cleanup.ResultType = builtins.Unit
                                         && cleanup.FailureType.IsNone))
                                    || importedCleanup value.Type target)
                            | CallableEnvironmentCleanupTarget typeId ->
                                typeId = value.Type
                                && (Map.tryFind typeId typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | HirCallable contract -> contract.Invocation = Take
                                        | _ -> false)))
                        ->
                        verifyExpression locals value
                        |> Result.map (fun () -> Map.add local (value.Type, true) locals)
                    | HirBlock(body, origin) when validOrigin origin ->
                        verifyStatements resultType failureType locals loopDepth body
                        |> Result.map (fun _ -> locals)
                    | _ -> Error "HIR004 malformed statement"

                next
                |> Result.bind (fun nextLocals -> verifyStatements resultType failureType nextLocals loopDepth rest)

        let rec verifyFailureExpression ambient allowCapture (expression: HirExpression) =
            let many values =
                values
                |> List.map (verifyFailureExpression ambient allowCapture)
                |> List.tryFind Result.isError
                |> Option.defaultValue (Ok())

            match expression.Kind with
            | HirCall(_, None, None, arguments) -> many arguments
            | HirCallableCall(callable, None, None, arguments) -> many (callable :: arguments)
            | HirCallableCall(callable, Some source, Some(HirPropagate conversion), arguments) ->
                match ambient with
                | Some target when validConversion source target conversion -> many (callable :: arguments)
                | _ -> Error "HIR034 invalid propagated callable failure target"
            | HirCallableCall(callable, Some _, Some HirCapture, arguments) when allowCapture ->
                many (callable :: arguments)
            | HirCallableCall _ -> Error "HIR035 captured callable failure edge escaped its boundary"
            | HirBoxCreate(_, HirPropagate conversion, arguments) ->
                match ambient with
                | Some target when validConversion builtins.AllocError target conversion -> many arguments
                | _ -> Error "HIR034 invalid propagated failure target"
            | HirBoxCreate(_, HirCapture, arguments) when allowCapture -> many arguments
            | HirBoxCreate _ -> Error "HIR035 captured failure edge escaped its boundary"
            | HirListReserve(receiver, additional, HirPropagate conversion) ->
                match ambient with
                | Some target when validConversion builtins.AllocError target conversion ->
                    many [ receiver; additional ]
                | _ -> Error "HIR034 invalid propagated failure target"
            | HirListReserve(receiver, additional, HirCapture) when allowCapture -> many [ receiver; additional ]
            | HirListReserve _ -> Error "HIR035 captured failure edge escaped its boundary"
            | HirListAdd(_, receiver, value, source, _, _, HirPropagate conversion) ->
                match ambient with
                | Some target when validConversion source target conversion -> many [ receiver; value ]
                | _ -> Error "HIR034 invalid propagated failure target"
            | HirListAdd(_, receiver, value, _, _, _, HirCapture) when allowCapture -> many [ receiver; value ]
            | HirListAdd _ -> Error "HIR035 captured failure edge escaped its boundary"
            | HirSmallListSet(receiver, index, value, source, _, _, HirPropagate conversion) ->
                match ambient with
                | Some target when validConversion source target conversion -> many [ receiver; index; value ]
                | _ -> Error "HIR034 invalid propagated failure target"
            | HirSmallListSet(receiver, index, value, _, _, _, HirCapture) when allowCapture ->
                many [ receiver; index; value ]
            | HirSmallListSet _ -> Error "HIR035 captured failure edge escaped its boundary"
            | HirCall(_, Some source, Some(HirPropagate conversion), arguments) ->
                match ambient with
                | Some target when validConversion source target conversion -> many arguments
                | _ -> Error "HIR034 invalid propagated failure target"
            | HirCall(_, Some _, Some HirCapture, arguments) when allowCapture -> many arguments
            | HirCall _ -> Error "HIR035 captured failure edge escaped its boundary"
            | HirInterfaceCall(_, _, _, None, None, arguments, _) -> many arguments
            | HirInterfaceCall(_, _, _, Some source, Some(HirPropagate conversion), arguments, _) ->
                match ambient with
                | Some target when validConversion source target conversion -> many arguments
                | _ -> Error "HIR034 invalid propagated interface failure target"
            | HirInterfaceCall(_, _, _, Some _, Some HirCapture, arguments, _) when allowCapture -> many arguments
            | HirInterfaceCall _ -> Error "HIR035 captured interface failure edge escaped its boundary"
            | HirSumCase(_, _, arguments) -> many arguments
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _) -> verifyFailureExpression ambient allowCapture operand
            | HirBinary(left, _, right) ->
                verifyFailureExpression ambient allowCapture left
                |> Result.bind (fun () -> verifyFailureExpression ambient allowCapture right)
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> verifyFailureExpression ambient allowCapture value
            | HirMatch(subject, _, arms, _) ->
                verifyFailureExpression ambient allowCapture subject
                |> Result.bind (fun () ->
                    arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ])
                    |> many)
            | HirIs(subject, _, _, _) -> verifyFailureExpression ambient allowCapture subject
            | HirFail(_, value, source, failure) ->
                match failure, ambient with
                | HirCapture, _ when allowCapture && source = value.Type -> verifyFailureExpression ambient true value
                | HirPropagate conversion, Some target when
                    source = target && validConversion value.Type target conversion
                    ->
                    verifyFailureExpression ambient true value
                | _ -> Error "HIR033 invalid function failure edge"
            | HirCatch(value, _, handler, _) ->
                verifyFailureExpression ambient true value
                |> Result.bind (fun () -> verifyFailureExpression ambient allowCapture handler)
            | HirAttempt(value, _, _, _, _) ->
                match capturedFailure value with
                | Some failureType when isMustDrop Set.empty failureType ->
                    Error "HIR050 attempt hides a resource-bearing failure"
                | _ -> verifyFailureExpression ambient true value
            | HirTryResult(value, _, _, _, errorField, _, source, failure) ->
                match Map.tryFind errorField fields, failure, ambient with
                | Some(_, errorType), HirCapture, _ when allowCapture && source = errorType ->
                    verifyFailureExpression ambient true value
                | Some(_, errorType), HirPropagate conversion, Some target when
                    source = errorType && validConversion source target conversion
                    ->
                    verifyFailureExpression ambient true value
                | _ -> Error "HIR036 invalid try failure target"
            | _ -> Ok()

        let rec verifyFailureStatements ambient statements =
            let expression value =
                verifyFailureExpression ambient false value

            statements
            |> List.map (function
                | HirLocalDeclaration(_, _, value, _)
                | HirUse(_, _, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _) -> expression value
                | HirReturn(_, value, _) ->
                    match capturedFailure value, ambient with
                    | Some source, Some target when source = target -> verifyFailureExpression ambient true value
                    | _ -> expression value
                | HirFieldAssignment(target, value, _) -> expression target |> Result.bind (fun () -> expression value)
                | HirIf(condition, yes, no, _) ->
                    expression condition
                    |> Result.bind (fun () -> verifyFailureStatements ambient yes)
                    |> Result.bind (fun () -> verifyFailureStatements ambient no)
                | HirWhile(condition, body, _) ->
                    expression condition
                    |> Result.bind (fun () -> verifyFailureStatements ambient body)
                | HirLoop(body, _)
                | HirBlock(body, _) -> verifyFailureStatements ambient body
                | HirDefer _ -> Ok()
                | _ -> Ok())
            |> List.tryFind Result.isError
            |> Option.defaultValue (Ok())

        let verifyEmptyCaseUpdates statements =
            let rec place (value: HirExpression) =
                match value.Kind with
                | HirLocal local -> Some(local, [])
                | HirField(receiver, field) ->
                    place receiver |> Option.map (fun (local, path) -> local, path @ [ field ])
                | _ -> None

            let invalidate local facts =
                facts |> Set.filter (fun ((root, _), _) -> root <> local)

            let changesEnvironment typeId =
                Map.tryFind typeId typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | HirCallable contract -> contract.Invocation <> Look
                    | _ -> false)

            let rec effects facts (value: HirExpression) =
                match value.Kind with
                | HirCallableCall(callable, _, _, _) when changesEnvironment callable.Type -> Set.empty
                | HirPass(_, Take, _, _, nested) when changesEnvironment nested.Type -> Set.empty
                | HirCatch(value, _, handler, _) ->
                    let after = effects facts value

                    if expressionStops handler then
                        after
                    else
                        Set.intersect after (effects after handler)
                | HirPass(_, Change, _, _, _) -> Set.empty
                | HirPass(_, Take, true, _, changed)
                | HirTransfer(true, _, changed) ->
                    let after = effects facts changed

                    place changed
                    |> Option.map (fun (local, _) -> invalidate local after)
                    |> Option.defaultValue Set.empty
                | HirAwait _ -> Set.empty
                | _ -> HirExpression.children value |> List.fold effects facts

            let rec refine truth facts (condition: HirExpression) =
                match truth, condition.Kind with
                | _, HirUnary(HirNot, nested) -> refine (not truth) facts nested
                | true, HirBinary(left, HirAnd, right) -> refine true (refine true facts left) right
                | false, HirBinary(left, HirAnd, right) ->
                    Set.intersect (refine false facts left) (refine false (refine true facts left) right)
                | false, HirBinary(left, HirOr, right) -> refine false (refine false facts left) right
                | true, HirBinary(left, HirOr, right) ->
                    Set.intersect (refine true facts left) (refine true (refine false facts left) right)
                | true, HirIs(subject, _, HirCasePattern(_, caseId, _), _) ->
                    let facts = effects facts condition

                    place subject
                    |> Option.map (fun path -> Set.add (path, caseId) facts)
                    |> Option.defaultValue facts
                | _ -> effects facts condition

            let rec sequence facts statements =
                match statements with
                | [] -> Ok(Some facts)
                | statement :: rest ->
                    let next =
                        match statement with
                        | HirFieldAssignment(target, value, _) ->
                            let after = effects (effects facts target) value
                            let destination = place target

                            let oldEmpty =
                                destination
                                |> Option.exists (fun destination ->
                                    Map.tryFind target.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        definition.Cases
                                        |> List.exists (fun case ->
                                            case.Fields.IsEmpty && after.Contains(destination, case.CaseId))))

                            if not (dispositionCopy Set.empty target.Type) && not oldEmpty then
                                Error "HIR044 non-Copy field update requires a proven empty active case"
                            elif
                                not (dispositionCopy Set.empty target.Type)
                                && exactCleanupOwners.Contains target.Type
                            then
                                Error "HIR044 field update cannot discard an independent cleanup owner"
                            else
                                let updated =
                                    destination
                                    |> Option.map (fun (local, _) -> invalidate local after)
                                    |> Option.defaultValue Set.empty

                                match destination, value.Kind with
                                | Some destination, HirSumCase(_, caseId, _) ->
                                    Ok(Some(Set.add (destination, caseId) updated))
                                | _ -> Ok(Some updated)
                        | HirIf(condition, yes, no, _) ->
                            sequence (refine true facts condition) yes
                            |> Result.bind (fun yes ->
                                sequence (refine false facts condition) no
                                |> Result.map (fun no ->
                                    match yes, no with
                                    | Some yes, Some no -> Some(Set.intersect yes no)
                                    | Some facts, None
                                    | None, Some facts -> Some facts
                                    | None, None -> None))
                        | HirBlock(body, _) -> sequence facts body |> Result.map (Option.map (fun _ -> Set.empty))
                        | HirAwaitFor(body, _)
                        | HirWhile(_, body, _)
                        | HirLoop(body, _) -> sequence Set.empty body |> Result.map (fun _ -> Some Set.empty)
                        | HirLocalDeclaration(local, _, value, _)
                        | HirAssignment(local, value, _)
                        | HirUse(_, local, _, value, _) ->
                            let after = effects facts value |> invalidate local
                            if expressionStops value then Ok None else Ok(Some after)
                        | HirExpressionStatement(value, _) ->
                            let after = effects facts value
                            if expressionStops value then Ok None else Ok(Some after)
                        | HirReturn _
                        | HirBreak _
                        | HirContinue _ -> Ok None
                        | _ -> Ok(Some facts)

                    next
                    |> Result.bind (function
                        | None -> Ok None
                        | Some facts -> sequence facts rest)

            sequence Set.empty statements |> Result.map ignore

        let isCopy = dispositionCopy

        let genericParameterTypes =
            (program.FunctionTemplates
             |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (program.TypeTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            |> Set.ofList

        let mutable borrowedNonCopyParameters = Set.empty<LocalId>
        let mutable changeNonCopyParameters = Set.empty<LocalId>

        let retireOwnedLocal available local =
            if borrowedNonCopyParameters.Contains local then
                Error
                    $"HIR027 borrowed non-Copy parameter cannot transfer ownership body={verifyingBody |> Option.map _.Name} local={local}"
            else
                Ok(Set.remove local available)

        let joinOwnership required left right =
            if Set.intersect required left <> Set.intersect required right then
                Error "HIR046 incoming ownership differs across control-flow join"
            else
                Ok(Set.intersect left right)

        let hasCapturedExit (expression: HirExpression) =
            match expression.Kind with
            | HirCall(_, _, Some HirCapture, _)
            | HirCallableCall(_, _, Some HirCapture, _)
            | HirInterfaceCall(_, _, _, _, Some HirCapture, _, _)
            | HirBoxCreate(_, HirCapture, _)
            | HirListReserve(_, _, HirCapture)
            | HirListAdd(_, _, _, _, _, _, HirCapture)
            | HirSmallListSet(_, _, _, _, _, _, HirCapture)
            | HirFail(_, _, _, HirCapture)
            | HirTryResult(_, _, _, _, _, _, _, HirCapture) -> true
            | _ -> false

        let mutable ownershipFailureStates = None: ResizeArray<Set<LocalId>> option
        let mutable capturedRequired = Set.empty<LocalId>

        let captureOwnership required action =
            let previous = ownershipFailureStates
            let previousRequired = capturedRequired
            let states = ResizeArray()
            ownershipFailureStates <- Some states
            capturedRequired <- required
            let result = action ()
            ownershipFailureStates <- previous
            capturedRequired <- previousRequired
            result, Seq.toList states

        let rec ownershipExpression deferred required locals available expression =
            ownershipExpressionCore deferred required locals available expression
            |> Result.bind (fun after ->
                if hasCapturedExit expression then
                    ownershipFailureStates |> Option.iter (fun states -> states.Add after)

                let propagates =
                    match expression.Kind with
                    | HirCall(_, _, Some(HirPropagate _), _)
                    | HirCallableCall(_, _, Some(HirPropagate _), _)
                    | HirInterfaceCall(_, _, _, _, Some(HirPropagate _), _, _)
                    | HirBoxCreate(_, HirPropagate _, _)
                    | HirListReserve(_, _, HirPropagate _)
                    | HirListAdd(_, _, _, _, _, _, HirPropagate _)
                    | HirSmallListSet(_, _, _, _, _, _, HirPropagate _)
                    | HirFail(_, _, _, HirPropagate _)
                    | HirTryResult(_, _, _, _, _, _, _, HirPropagate _)
                    | HirPanic -> true
                    | _ -> false

                let escapingCapturedOwners =
                    Set.difference (Set.difference required capturedRequired) deferred

                let mayPanic =
                    match expression.Kind with
                    | HirCall(target, _, _, _) -> not (bodyExitSafe true false Set.empty target)
                    | HirInterfaceCall(_, _, slot, _, _, _, _) ->
                        Map.tryFind slot interfaceMethods
                        |> Option.exists (fun (_, _, method') -> not method'.NoPanic)
                    | HirCallableCall(callable, _, _, _) ->
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirCallable contract -> not contract.NoPanic
                            | _ -> false)
                    | HirUnary((HirNegate | HirSharedRetain | HirSharedDowngrade | HirWeakUpgrade), _)
                    | HirBinary(_,
                                (HirAdd | HirSubtract | HirMultiply | HirDivide | HirRemainder | HirSpanPrefix | HirMutableSpanSplitAt | HirFixedArrayIndex | HirListAddReserved),
                                _)
                    | HirListAdd(false, _, _, _, _, _, _) -> true
                    | _ -> false

                let liveMustDrop =
                    Set.intersect (Set.difference required deferred) after
                    |> Set.exists (fun local ->
                        Map.tryFind local locals
                        |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId))

                if
                    hasCapturedExit expression
                    && not (Set.intersect escapingCapturedOwners after |> Set.isEmpty)
                then
                    Error "HIR046 MustDrop payload escapes to an outer failure handler"
                elif mayPanic && liveMustDrop then
                    Error "HIR046 MustDrop owner escapes a Panic edge"
                elif propagates && not (Set.isSubset changeNonCopyParameters after) then
                    Error "HIR027 borrowed non-Copy parameter requires restoration before controlled exit"
                else
                    Ok after)

        and ownershipExpressionCore
            (deferred: Set<LocalId>)
            (required: Set<LocalId>)
            (locals: Map<LocalId, TypeId * bool>)
            (available: Set<LocalId>)
            (expression: HirExpression)
            =
            let exitRequired = Set.difference required deferred

            let mustDropRequired =
                exitRequired
                |> Set.filter (fun local ->
                    Map.tryFind local locals
                    |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId))

            let fold state (values: HirExpression list) =
                values
                |> List.fold
                    (fun state value ->
                        state
                        |> Result.bind (fun available -> ownershipExpression deferred required locals available value))
                    state

            let singleFieldRoot (value: HirExpression) =
                match value.Kind with
                | HirField({ Kind = HirLocal owner
                             Type = ownerType },
                           field) ->
                    Map.tryFind ownerType typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Fields
                        |> List.tryFind (fun owned -> owned.FieldId = field)
                        |> Option.filter (fun owned ->
                            definition.Fields
                            |> List.filter (fun candidate -> candidate.FieldId <> field)
                            |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                        |> Option.map (fun _ -> owner))
                | _ -> None

            let arguments (values: HirExpression list) =
                values
                |> List.fold
                    (fun state (argument: HirExpression) ->
                        state
                        |> Result.bind (fun (available, seen) ->
                            match argument.Kind with
                            | HirPass(_, mode, retires, _, passed) ->
                                let directLocal =
                                    match passed.Kind with
                                    | HirLocal local -> Some local
                                    | _ -> None

                                let rec rootPlace (value: HirExpression) : (LocalId * FieldId list) option =
                                    match value.Kind with
                                    | HirLocal local -> Some(local, [])
                                    | HirField(receiver, field) ->
                                        rootPlace receiver
                                        |> Option.map (fun (local, projected) -> local, projected @ [ field ])
                                    | HirErasedPack(_, _, packed) -> rootPlace packed
                                    | _ -> None

                                let root = rootPlace passed

                                let retiringOwner =
                                    directLocal |> Option.orElseWith (fun () -> singleFieldRoot passed)

                                let conflict =
                                    root
                                    |> Option.bind (fun (local: LocalId, field: FieldId list) ->
                                        seen
                                        |> Map.toSeq
                                        |> Seq.tryPick
                                            (fun
                                                ((previousLocal: LocalId, previousField: FieldId list),
                                                 (previousMode, previousRetires, previousCopy)) ->
                                                let overlaps =
                                                    let shared = min field.Length previousField.Length
                                                    List.take shared field = List.take shared previousField

                                                if
                                                    previousLocal = local
                                                    && overlaps
                                                    && (previousMode = Change
                                                        || previousRetires
                                                        || ((mode = Change || retires) && not previousCopy))
                                                then
                                                    Some "HIR027 conflicting call authority"
                                                else
                                                    None))

                                match conflict with
                                | Some problem -> Error problem
                                | None ->
                                    ownershipExpression deferred required locals available passed
                                    |> Result.bind (fun available ->
                                        match mode, retires, passed.Kind, retiringOwner with
                                        | Take, true, _, Some local ->
                                            retireOwnedLocal available local
                                            |> Result.map (fun after ->
                                                after, Map.add (local, []) (mode, retires, false) seen)
                                        | Take, false, HirLocal _, _ when not (isCopy Set.empty passed.Type) ->
                                            Error "HIR027 implicit Take requires Copy"
                                        | Take, _, HirField _, _ -> Error "HIR027 field Take requires place analysis"
                                        | Take, true, _, _ -> Error "HIR027 retiring Take requires a local"
                                        | Look, true, _, _
                                        | Change, true, _, _ -> Error "HIR027 non-Take argument retires"
                                        | _ ->
                                            let add place =
                                                let copy = isCopy Set.empty passed.Type

                                                match Map.tryFind place seen with
                                                | Some(previousMode, previousRetires, previousCopy) ->
                                                    Map.add
                                                        place
                                                        ((if mode = Change then Change else previousMode),
                                                         previousRetires || retires,
                                                         previousCopy && copy)
                                                        seen
                                                | None -> Map.add place (mode, retires, copy) seen

                                            Ok(available, root |> Option.map add |> Option.defaultValue seen))
                            | _ -> Error "HIR027 call argument has no passing form"))
                    (Ok(available, Map.empty<LocalId * FieldId list, PassingMode * bool * bool>))
                |> Result.map fst

            match expression.Kind with
            | HirLocal local when available.Contains local -> Ok available
            | HirLocal _ -> Error "HIR027 use of retired local"
            | HirTransfer(retires, _, operand) ->
                ownershipExpression deferred required locals available operand
                |> Result.bind (fun available ->
                    match retires, operand.Kind with
                    | true, HirLocal local when not (isCopy Set.empty operand.Type) -> retireOwnedLocal available local
                    | true, _ ->
                        singleFieldRoot operand
                        |> Option.map (retireOwnedLocal available)
                        |> Option.defaultValue (Error "HIR027 invalid storage transfer")
                    | false, _ -> Ok available)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand) -> ownershipExpression deferred required locals available operand
            | HirCall(_, _, failure, values) ->
                arguments values
                |> Result.bind (fun available ->
                    match failure with
                    | Some(HirPropagate _) when not (Set.intersect exitRequired available |> Set.isEmpty) ->
                        Error "HIR046 fallible Take owner escapes call failure"
                    | _ -> Ok available)
            | HirCallableCall(callable, _, failure, values) ->
                arguments (callable :: values)
                |> Result.bind (fun available ->
                    match failure with
                    | Some(HirPropagate _) when not (Set.intersect exitRequired available |> Set.isEmpty) ->
                        Error "HIR046 fallible Take owner escapes callable failure"
                    | _ -> Ok available)
            | HirBoxCreate(_, failure, values) ->
                (match Map.tryFind expression.Type typeDefinitions, values with
                 | Some { Kind = HirOwnedArray _ },
                   [ count; allocator; discharge; { Kind = HirCall(_, None, None, captures) } ] ->
                     arguments ([ count; allocator; discharge ] @ captures)
                 | _ -> arguments values)
                |> Result.bind (fun available ->
                    match failure with
                    | HirPropagate _ when not (Set.intersect exitRequired available |> Set.isEmpty) ->
                        Error "HIR046 fallible Take owner escapes allocation failure"
                    | _ -> Ok available)
            | HirListReserve(receiver, additional, _) ->
                ownershipExpression deferred required locals available receiver
                |> Result.bind (fun available -> ownershipExpression deferred required locals available additional)
            | HirListAdd(_, receiver, value, _, _, _, _) ->
                ownershipExpression deferred required locals available receiver
                |> Result.bind (fun available -> arguments [ value ] |> Result.map (fun next -> next))
            | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                ownershipExpression deferred required locals available receiver
                |> Result.bind (fun available -> ownershipExpression deferred required locals available index)
                |> Result.bind (fun available -> arguments [ value ] |> Result.map (fun next -> next))
            | HirInterfaceCall(_, _, _, _, failure, values, _) ->
                arguments values
                |> Result.bind (fun available ->
                    match failure with
                    | Some(HirPropagate _) when not (Set.intersect exitRequired available |> Set.isEmpty) ->
                        Error "HIR046 fallible Take owner escapes interface-call failure"
                    | _ -> Ok available)
            | HirUnary(HirOwnedArrayFromList, operand) -> arguments [ operand ]
            | HirPass _ -> Error "HIR027 passing form outside call"
            | HirUnary(HirNot, operand) ->
                ownershipExpression deferred required locals available operand
                |> Result.bind (fun after ->
                    verifyCondition locals operand
                    |> Result.bind (fun conditionLocals ->
                        if
                            conditionLocals
                            |> Map.exists (fun local (typeId, _) ->
                                not (locals.ContainsKey local) && isMustDrop Set.empty typeId)
                        then
                            Error "HIR046 negation discards an owning condition binding"
                        else
                            Ok after))
            | HirUnary(_, operand)
            | HirField(operand, _) -> ownershipExpression deferred required locals available operand
            | HirBinary(left, HirListAddReserved, right) ->
                ownershipExpression deferred required locals available left
                |> Result.bind (fun available -> arguments [ right ] |> Result.map (fun next -> next))
            | HirBinary(left, (HirAnd | HirOr as operation), right) ->
                ownershipExpression deferred required locals available left
                |> Result.bind (fun initial ->
                    let rightLocals =
                        if operation = HirAnd then
                            verifyCondition locals left |> Result.defaultValue locals
                        else
                            locals

                    let introduced =
                        rightLocals
                        |> Map.toSeq
                        |> Seq.map fst
                        |> Set.ofSeq
                        |> Set.filter (fun local -> not (Map.containsKey local locals))

                    let introducedOwners =
                        introduced
                        |> Set.filter (fun local -> isMustDrop Set.empty (fst rightLocals[local]))

                    let discardedConditionOwners condition =
                        verifyCondition locals condition
                        |> Result.map (
                            Map.exists (fun local (typeId, _) ->
                                not (locals.ContainsKey local) && isMustDrop Set.empty typeId)
                        )

                    let discarded =
                        if operation = HirOr then
                            discardedConditionOwners left
                            |> Result.bind (fun left -> discardedConditionOwners right |> Result.map ((||) left))
                        else
                            Ok false

                    discarded
                    |> Result.bind (fun discarded ->
                        if discarded then
                            Error "HIR046 disjunction discards an owning condition binding"
                        else
                            ownershipExpression
                                deferred
                                (Set.union required introducedOwners)
                                rightLocals
                                (Set.union initial introduced)
                                right)
                    |> Result.bind (fun after ->
                        if expressionStops right then
                            Ok initial
                        elif
                            conditionCanReturn false right
                            && not (Set.intersect introducedOwners after |> Set.isEmpty)
                        then
                            Error "HIR046 owning condition binding escapes the false edge"
                        else
                            joinOwnership required initial after))
            | HirBinary(left, _, right) ->
                ownershipExpression deferred required locals available left
                |> Result.bind (fun available -> ownershipExpression deferred required locals available right)
            | HirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
            | HirFixedArray values -> values |> fold (Ok available)
            | HirFixedArrayRepeat(value, _) -> ownershipExpression deferred required locals available value
            | HirSumCase(_, _, values) -> values |> fold (Ok available)
            | HirIs(subject, _, _, _) -> ownershipExpression deferred required locals available subject
            | HirMatch(subject, _, arms, _) ->
                ownershipExpression deferred required locals available subject
                |> Result.bind (fun initial ->
                    match subject.Kind with
                    | HirLocal local when not (isCopy Set.empty subject.Type) ->
                        let observesAggregate =
                            Map.tryFind subject.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                (match definition.Kind with
                                 | HirStruct
                                 | HirUnion
                                 | HirTuple _ -> true
                                 | _ -> false)
                                && not (
                                    arms
                                    |> List.forall (fun arm -> consumesCompleteOwner None subject.Type arm.Pattern)
                                ))

                        if observesAggregate then
                            Ok initial
                        else
                            retireOwnedLocal initial local
                    | _ -> Ok initial)
                |> Result.bind (fun initial ->
                    let outer = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                    arms
                    |> List.map (fun arm ->
                        verifyPattern subject.Type locals arm.Pattern
                        |> Result.bind (fun armLocals ->
                            let armLocalIds = armLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                            let addedArmLocals =
                                Set.difference armLocalIds (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)

                            let armAvailable = Set.union initial addedArmLocals

                            let armOwners =
                                addedArmLocals
                                |> Set.filter (fun local ->
                                    Map.tryFind local armLocals
                                    |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId))

                            let afterCondition =
                                match arm.Condition with
                                | Some condition ->
                                    ownershipExpression
                                        deferred
                                        (Set.union required armOwners)
                                        armLocals
                                        armAvailable
                                        condition
                                    |> Result.bind (fun available ->
                                        verifyCondition armLocals condition
                                        |> Result.map (fun conditionLocals ->
                                            let conditionLocalIds =
                                                conditionLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                                            Set.union available (Set.difference conditionLocalIds armLocalIds)))
                                | None -> Ok armAvailable

                            let valueLocals =
                                match arm.Condition with
                                | Some condition ->
                                    verifyCondition armLocals condition |> Result.defaultValue armLocals
                                | _ -> armLocals

                            let armOwners =
                                valueLocals
                                |> Map.toSeq
                                |> Seq.choose (fun (local, (typeId, _)) ->
                                    if not (locals.ContainsKey local) && isMustDrop Set.empty typeId then
                                        Some local
                                    else
                                        None)
                                |> Set.ofSeq

                            afterCondition
                            |> Result.bind (fun afterCondition ->
                                if not (Set.isSubset armAvailable afterCondition) then
                                    Error "HIR027 match condition retires a pattern or outer local"
                                else
                                    ownershipExpression
                                        deferred
                                        (Set.union required armOwners)
                                        valueLocals
                                        afterCondition
                                        arm.Value
                                    |> Result.bind (fun after ->
                                        if
                                            expressionStops arm.Value
                                            || (arm.Condition |> Option.exists expressionStops)
                                        then
                                            Ok None
                                        else
                                            let outgoing =
                                                match arm.Value.Kind with
                                                | HirLocal local
                                                | HirTransfer(false, _, { Kind = HirLocal local }) when
                                                    not (isCopy Set.empty arm.Value.Type)
                                                    ->
                                                    Set.remove local after
                                                | _ -> after

                                            if Set.intersect armOwners outgoing |> Set.isEmpty then
                                                Ok(Some(Set.intersect outer outgoing))
                                            else
                                                Error "HIR046 MustDrop match payload escapes its arm"))))
                    |> List.fold
                        (fun state arm ->
                            state
                            |> Result.bind (fun joined ->
                                arm
                                |> Result.bind (function
                                    | None -> Ok joined
                                    | Some available ->
                                        match joined with
                                        | None -> Ok(Some available)
                                        | Some previous ->
                                            joinOwnership required previous available |> Result.map Some)))
                        (Ok(None: Set<LocalId> option))
                    |> Result.bind (function
                        | Some available -> Ok available
                        | None -> Ok initial))
            | HirFail(_, value, _, failure) ->
                ownershipExpression deferred required locals available value
                |> Result.bind (fun after ->
                    match value.Kind with
                    | HirLocal local when not (isCopy Set.empty value.Type) -> retireOwnedLocal after local
                    | _ -> Ok after)
                |> Result.bind (fun available ->
                    if failure = HirCapture || (Set.intersect exitRequired available |> Set.isEmpty) then
                        Ok available
                    else
                        Error "HIR046 MustDrop parameter escapes failure")
            | HirPanic ->
                if Set.intersect mustDropRequired available |> Set.isEmpty then
                    Ok available
                else
                    Error "HIR046 MustDrop parameter escapes panic"
            | HirCatch(value, errorLocal, handler, _) ->
                let success, failures =
                    captureOwnership required (fun () -> ownershipExpression deferred required locals available value)

                success
                |> Result.bind (fun afterValue ->
                    let failure =
                        match failures with
                        | [] -> Ok afterValue
                        | first :: rest ->
                            rest
                            |> List.fold
                                (fun state next ->
                                    state |> Result.bind (fun state -> joinOwnership required state next))
                                (Ok first)

                    failure
                    |> Result.bind (fun failure ->
                        match capturedFailure value with
                        | Some failureType ->
                            ownershipExpression
                                deferred
                                required
                                (Map.add errorLocal (failureType, false) locals)
                                (Set.add errorLocal failure)
                                handler
                            |> Result.bind (fun afterHandler ->
                                if expressionStops handler then
                                    Ok afterValue
                                else
                                    joinOwnership required afterValue (Set.remove errorLocal afterHandler))
                        | _ -> Error "HIR030 catch requires one captured failure edge"))
            | HirAttempt(value, _, _, _, _) ->
                let success, failures =
                    captureOwnership required (fun () -> ownershipExpression deferred required locals available value)

                failures
                |> List.fold
                    (fun state failure -> state |> Result.bind (fun state -> joinOwnership required state failure))
                    success
            | HirTryResult(value, _, _, _, _, _, _, _) ->
                ownershipExpression deferred required locals available value
                |> Result.bind (fun available ->
                    if dispositionCopy Set.empty value.Type then
                        Ok available
                    else
                        expressionRoot value
                        |> Option.map (retireOwnedLocal available)
                        |> Option.defaultValue (Ok available))
            | HirAwait(_, value) -> ownershipExpression deferred required locals available value
            | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> arguments
            | _ -> Ok available

        let rec ownershipStops statement =
            match statement with
            | HirReturn _
            | HirBreak _
            | HirContinue _ -> true
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _) -> expressionStops value
            | HirFieldAssignment(_, value, _) -> expressionStops value
            | HirIf(_, yes, no, _) -> ownershipSequenceStops yes && ownershipSequenceStops no
            | HirDefer _ -> false
            | HirBlock(statements, _) -> ownershipSequenceStops statements
            | _ -> false

        and ownershipSequenceStops statements =
            statements |> List.exists ownershipStops

        let singleFieldOwner (expression: HirExpression) =
            match expression.Kind with
            | HirField({ Kind = HirLocal owner
                         Type = ownerType },
                       field) ->
                Map.tryFind ownerType typeDefinitions
                |> Option.bind (fun definition ->
                    definition.Fields
                    |> List.tryFind (fun owned -> owned.FieldId = field)
                    |> Option.filter (fun owned ->
                        definition.Fields
                        |> List.filter (fun candidate -> candidate.FieldId <> field)
                        |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                    |> Option.map (fun _ -> owner))
            | _ -> None

        let mutable cleanupFailureStates = None: ResizeArray<Map<CleanupId, LocalId>> option

        let captureCleanup action =
            let previous = cleanupFailureStates
            let states = ResizeArray()
            cleanupFailureStates <- Some states
            let result = action ()
            cleanupFailureStates <- previous
            result, Seq.toList states

        let rec cleanupOwnerUsed (state: Map<CleanupId, LocalId>) (expression: HirExpression) =
            let any values =
                values |> List.exists (cleanupOwnerUsed state)

            match expression.Kind with
            | HirLocal local -> state |> Map.exists (fun _ owner -> owner = local)
            | HirCall(_, _, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _) -> carriesView Set.empty expression.Type && any values
            | HirBoxCreate(_, _, values)
            | HirSumCase(_, _, values) -> any values
            | HirTransfer(_, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirPass(_, _, _, _, value) -> cleanupOwnerUsed state value
            | HirUnary(_, value)
            | HirField(value, _) ->
                (carriesView Set.empty expression.Type
                 || not (dispositionCopy Set.empty expression.Type))
                && cleanupOwnerUsed state value
            | HirIs _ -> false
            | HirBinary(left, _, right) ->
                carriesView Set.empty expression.Type
                && (cleanupOwnerUsed state left || cleanupOwnerUsed state right)
            | HirProduct(_, fields) -> fields |> List.exists (snd >> cleanupOwnerUsed state)
            | HirFixedArray values -> values |> List.exists (cleanupOwnerUsed state)
            | HirFixedArrayRepeat(value, _) -> cleanupOwnerUsed state value
            | HirMatch(subject, _, arms, _) ->
                cleanupOwnerUsed state subject
                || (arms
                    |> List.exists (fun arm ->
                        (arm.Condition |> Option.exists (cleanupOwnerUsed state))
                        || cleanupOwnerUsed state arm.Value))
            | HirFail(_, value, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _)
            | HirAttempt(value, _, _, _, _) -> cleanupOwnerUsed state value
            | HirCatch(value, _, handler, _) -> cleanupOwnerUsed state value || cleanupOwnerUsed state handler
            | _ -> false

        let rec verifyCleanupExpression state expression =
            verifyCleanupExpressionCore state expression
            |> Result.map (fun after ->
                if hasCapturedExit expression then
                    cleanupFailureStates |> Option.iter (fun states -> states.Add after)

                after)

        and verifyCleanupExpressionCore (state: Map<CleanupId, LocalId>) (expression: HirExpression) =
            let many state values =
                values
                |> List.fold
                    (fun result value -> result |> Result.bind (fun state -> verifyCleanupExpression state value))
                    (Ok state)

            match expression.Kind with
            | HirTransfer(retires, cleanup, transferred) ->
                verifyCleanupExpression state transferred
                |> Result.bind (fun state ->
                    let owner =
                        match transferred.Kind with
                        | HirLocal owner -> Some owner
                        | _ -> singleFieldOwner transferred

                    match retires, cleanup, owner with
                    | true, Some cleanupId, Some owner when Map.tryFind cleanupId state = Some owner ->
                        Ok(Map.remove cleanupId state)
                    | true, None, Some owner when state |> Map.exists (fun _ active -> active = owner) ->
                        Error "HIR047 active cleanup owner transfers without disarm"
                    | true, None, Some _ -> Ok state
                    | true, Some _, _ -> Error "HIR047 invalid cleanup transfer disarm"
                    | false, None, _ -> Ok state
                    | _ -> Error "HIR047 invalid storage transfer")
            | HirOpaquePack(_, transferred)
            | HirErasedPack(_, _, transferred) -> verifyCleanupExpression state transferred
            | HirPass(_, mode, retires, cleanup, passed) ->
                verifyCleanupExpression state passed
                |> Result.bind (fun state ->
                    let owner =
                        match passed.Kind with
                        | HirLocal local -> Some local
                        | _ -> singleFieldOwner passed

                    match mode, retires, cleanup, owner with
                    | Take, true, Some cleanupId, Some owner when Map.tryFind cleanupId state = Some owner ->
                        Ok(Map.remove cleanupId state)
                    | Take, true, None, Some owner when state |> Map.exists (fun _ active -> active = owner) ->
                        Error "HIR047 active cleanup owner retires without disarm"
                    | Take, true, Some _, _
                    | _, _, Some _, _ -> Error "HIR047 invalid cleanup disarm"
                    | _ -> Ok state)
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirSumCase(_, _, values) -> many state values
            | HirCallableCall(callable, _, _, values) -> many state (callable :: values)
            | HirListReserve(receiver, additional, _) -> many state [ receiver; additional ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many state [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many state [ receiver; index; value ]
            | HirClosedThunk(_, captures, _, _) -> many state (captures |> List.map snd)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _)
            | HirAwait(_, value) -> verifyCleanupExpression state value
            | HirBinary(left, (HirAnd | HirOr), right) ->
                verifyCleanupExpression state left
                |> Result.bind (fun initial ->
                    verifyCleanupExpression initial right
                    |> Result.bind (fun after ->
                        if expressionStops right || initial = after then
                            Ok initial
                        else
                            Error "HIR047 short-circuit conditionally disarms cleanup"))
            | HirBinary(left, _, right) ->
                verifyCleanupExpression state left
                |> Result.bind (fun state -> verifyCleanupExpression state right)
            | HirProduct(_, fields) -> many state (fields |> List.map snd)
            | HirFixedArray values -> many state values
            | HirFixedArrayRepeat(value, _) -> verifyCleanupExpression state value
            | HirMatch(subject, _, arms, _) ->
                verifyCleanupExpression state subject
                |> Result.bind (fun initial ->
                    arms
                    |> List.map (fun arm ->
                        let condition =
                            arm.Condition
                            |> Option.map (verifyCleanupExpression initial)
                            |> Option.defaultValue (Ok initial)

                        condition
                        |> Result.bind (fun condition ->
                            if condition <> initial then
                                Error "HIR047 match guard conditionally disarms cleanup"
                            else
                                verifyCleanupExpression initial arm.Value
                                |> Result.map (fun value ->
                                    if
                                        expressionStops arm.Value
                                        || (arm.Condition |> Option.exists expressionStops)
                                    then
                                        None
                                    else
                                        Some value)))
                    |> List.fold
                        (fun joined next ->
                            joined
                            |> Result.bind (fun joined ->
                                next
                                |> Result.bind (function
                                    | None -> Ok joined
                                    | Some state ->
                                        match joined with
                                        | None -> Ok(Some state)
                                        | Some previous when previous = state -> Ok joined
                                        | _ -> Error "HIR047 match arms have different cleanup")))
                        (Ok None)
                    |> Result.map (Option.defaultValue initial))
            | HirCatch(value, _, handler, _) ->
                let success, failures =
                    captureCleanup (fun () -> verifyCleanupExpression state value)

                success
                |> Result.bind (fun valueState ->
                    let failureState = failures |> List.tryHead |> Option.defaultValue valueState

                    if failures |> List.exists ((<>) failureState) then
                        Error "HIR047 captured failure edges have different cleanup"
                    else
                        verifyCleanupExpression failureState handler
                        |> Result.bind (fun handlerState ->
                            if not (expressionStops handler) && handlerState <> valueState then
                                Error "HIR047 catch handler conditionally disarms cleanup"
                            else
                                Ok valueState))
            | HirFail(_, value, _, _) ->
                verifyCleanupExpression state value
                |> Result.bind (fun after ->
                    if cleanupOwnerUsed after value then
                        Error "HIR047 active cleanup owner escapes failure"
                    else
                        Ok after)
            | HirTryResult(value, _, _, _, _, _, _, _) -> verifyCleanupExpression state value
            | HirAttempt(value, _, _, _, _) ->
                let success, failures =
                    captureCleanup (fun () -> verifyCleanupExpression state value)

                success
                |> Result.bind (fun after ->
                    if failures |> List.exists ((<>) after) then
                        Error "HIR047 attempt conditionally disarms cleanup"
                    else
                        Ok after)
            | _ -> Ok state

        let rec verifyCleanupStatements state statements =
            let scoped initial result =
                result
                |> Result.map (fun state -> state |> Map.filter (fun cleanupId _ -> Map.containsKey cleanupId initial))

            match statements with
            | [] -> Ok state
            | statement :: rest ->
                let next =
                    match statement with
                    | HirUse(cleanupId, local, _, value, _) ->
                        verifyCleanupExpression state value
                        |> Result.bind (fun state ->
                            if
                                Map.containsKey cleanupId state
                                || state |> Map.exists (fun _ owner -> owner = local)
                            then
                                Error "HIR047 duplicate cleanup registration"
                            else
                                Ok(Map.add cleanupId local state))
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _) -> verifyCleanupExpression state value
                    | HirFieldAssignment(target, value, _) ->
                        verifyCleanupExpression state target
                        |> Result.bind (fun state -> verifyCleanupExpression state value)
                    | HirReturn(_, value, _) ->
                        verifyCleanupExpression state value
                        |> Result.bind (fun after ->
                            if cleanupOwnerUsed after value then
                                Error "HIR047 active cleanup owner escapes return"
                            else
                                Ok after)
                    | HirIf(condition, yes, no, _) ->
                        verifyCleanupExpression state condition
                        |> Result.bind (fun afterCondition ->
                            verifyCleanupStatements afterCondition yes
                            |> scoped afterCondition
                            |> Result.bind (fun afterTrue ->
                                verifyCleanupStatements afterCondition no
                                |> scoped afterCondition
                                |> Result.bind (fun afterFalse ->
                                    match ownershipSequenceStops yes, ownershipSequenceStops no with
                                    | true, false -> Ok afterFalse
                                    | false, true -> Ok afterTrue
                                    | false, false when afterTrue = afterFalse -> Ok afterTrue
                                    | false, false -> Error "HIR047 cleanup state differs across branch"
                                    | true, true -> Ok afterCondition)))
                    | HirWhile(condition, body, _) ->
                        verifyCleanupExpression state condition
                        |> Result.bind (fun afterCondition ->
                            verifyCleanupStatements afterCondition body
                            |> scoped afterCondition
                            |> Result.bind (fun afterBody ->
                                if afterCondition = state && afterBody = state then
                                    Ok state
                                else
                                    Error "HIR047 loop disarms cleanup"))
                    | HirLoop(body, _) ->
                        verifyCleanupStatements state body
                        |> scoped state
                        |> Result.bind (fun after ->
                            if after = state then
                                Ok state
                            else
                                Error "HIR047 loop disarms cleanup")
                    | HirDefer(_, _, captures, _) ->
                        if
                            captures
                            |> List.forall (fun (local, mode, _, cleanup) ->
                                let active = state |> Map.toSeq |> Seq.tryFind (fun (_, owner) -> owner = local)

                                match mode, cleanup, active with
                                | Take, Some cleanupId, Some(activeId, _) -> cleanupId = activeId
                                | Take, None, None -> true
                                | Look, None, _
                                | Change, None, _ -> true
                                | _ -> false)
                        then
                            Ok state
                        else
                            Error "HIR047 invalid deferred cleanup capture"
                    | HirAwaitFor(body, _)
                    | HirBlock(body, _) -> verifyCleanupStatements state body |> scoped state
                    | _ -> Ok state

                next
                |> Result.bind (fun next ->
                    if ownershipStops statement then
                        Ok next
                    else
                        verifyCleanupStatements next rest)
                |> Result.map (fun after ->
                    match statement with
                    | HirDefer(_, _, captures, _) ->
                        captures
                        |> List.fold
                            (fun state (_, mode, _, cleanup) ->
                                match mode, cleanup with
                                | Take, Some cleanupId -> Map.remove cleanupId state
                                | _ -> state)
                            after
                    | _ -> after)

        let rec verifyOwnershipStatements deferred required loopRequired locals available statements =
            let scoped originalLocals result =
                result
                |> Result.map (fun (_, available) ->
                    originalLocals, Set.intersect available (originalLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq))

            let admitIntroducedLocals nextLocals available =
                nextLocals
                |> Map.toSeq
                |> Seq.choose (fun (local, _) -> if Map.containsKey local locals then None else Some local)
                |> Set.ofSeq
                |> Set.union available

            let introducedOwners nextLocals =
                nextLocals
                |> Map.toSeq
                |> Seq.choose (fun (local, (typeId, _)) ->
                    if not (Map.containsKey local locals) && isMustDrop Set.empty typeId then
                        Some local
                    else
                        None)
                |> Set.ofSeq

            match statements with
            | [] -> Ok(locals, available)
            | statement :: rest ->
                let next =
                    match statement with
                    | HirLocalDeclaration(local, mutable', value, _) ->
                        ownershipExpression deferred required locals available value
                        |> Result.map (fun available ->
                            Map.add local (value.Type, mutable') locals, Set.add local available)
                    | HirUse(_, local, _, value, _) ->
                        ownershipExpression deferred required locals available value
                        |> Result.map (fun available ->
                            Map.add local (value.Type, true) locals, Set.add local available)
                    | HirAssignment(local, value, _) ->
                        ownershipExpression deferred required locals available value
                        |> Result.map (fun available -> locals, Set.add local available)
                    | HirFieldAssignment(target, value, _) ->
                        ownershipExpression deferred required locals available target
                        |> Result.bind (fun available -> ownershipExpression deferred required locals available value)
                        |> Result.map (fun available -> locals, available)
                    | HirExpressionStatement(value, _) ->
                        ownershipExpression deferred required locals available value
                        |> Result.map (fun available -> locals, available)
                    | HirReturn(_, value, _) ->
                        ownershipExpression deferred required locals available value
                        |> Result.bind (fun available ->
                            let mustDropRequired =
                                Set.difference required deferred
                                |> Set.filter (fun local ->
                                    Map.tryFind local locals
                                    |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId))

                            if
                                not (expressionStops value)
                                && not (Set.isSubset changeNonCopyParameters available)
                            then
                                Error "HIR027 borrowed non-Copy parameter requires restoration before return"
                            elif
                                not (expressionStops value)
                                && not (Set.intersect mustDropRequired available |> Set.isEmpty)
                            then
                                Error "HIR046 MustDrop parameter escapes return"
                            else
                                Ok(locals, available))
                    | HirIf(condition, yes, no, _) ->
                        ownershipExpression deferred required locals available condition
                        |> Result.bind (fun afterCondition ->
                            let conditionLocals = verifyCondition locals condition |> Result.defaultValue locals

                            let trueAvailable = admitIntroducedLocals conditionLocals afterCondition

                            let patternOwners =
                                if conditionCanReturn true condition then
                                    introducedOwners conditionLocals
                                else
                                    Set.empty

                            verifyOwnershipStatements
                                deferred
                                (Set.union required patternOwners)
                                loopRequired
                                conditionLocals
                                trueAvailable
                                yes
                            |> Result.bind (fun (_, afterTrue) ->
                                verifyOwnershipStatements deferred required loopRequired locals afterCondition no
                                |> Result.bind (fun (_, afterFalse) ->
                                    let after =
                                        match ownershipSequenceStops yes, ownershipSequenceStops no with
                                        | true, false -> Ok afterFalse
                                        | false, true -> Ok afterTrue
                                        | false, false ->
                                            joinOwnership (Set.union required patternOwners) afterTrue afterFalse
                                        | true, true -> Ok afterCondition

                                    after
                                    |> Result.bind (fun after ->
                                        if
                                            not (ownershipSequenceStops yes)
                                            && not (Set.intersect patternOwners afterTrue |> Set.isEmpty)
                                        then
                                            Error "HIR046 MustDrop conditional payload escapes its branch"
                                        else
                                            Ok(
                                                locals,
                                                Set.intersect
                                                    after
                                                    (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)
                                            )))))
                    | HirWhile(condition, body, _) ->
                        ownershipExpression deferred required locals available condition
                        |> Result.bind (fun afterCondition ->
                            if not (Set.isSubset available afterCondition) then
                                Error "HIR027 loop condition retires outer local"
                            else
                                let conditionLocals = verifyCondition locals condition |> Result.defaultValue locals

                                let bodyAvailable = admitIntroducedLocals conditionLocals afterCondition

                                let patternOwners =
                                    conditionLocals
                                    |> Map.toSeq
                                    |> Seq.choose (fun (local, (typeId, _)) ->
                                        if
                                            conditionCanReturn true condition
                                            && not (Map.containsKey local locals)
                                            && isMustDrop Set.empty typeId
                                        then
                                            Some local
                                        else
                                            None)
                                    |> Set.ofSeq

                                verifyOwnershipStatements
                                    deferred
                                    (Set.union required patternOwners)
                                    required
                                    conditionLocals
                                    bodyAvailable
                                    body
                                |> Result.bind (fun (_, afterBody) ->
                                    if
                                        not (ownershipSequenceStops body)
                                        && not (Set.intersect patternOwners afterBody |> Set.isEmpty)
                                    then
                                        Error "HIR046 MustDrop loop payload escapes an iteration"
                                    elif not (Set.isSubset afterCondition afterBody) then
                                        Error "HIR027 loop body retires outer local"
                                    else
                                        Ok(locals, Set.intersect available afterBody)))
                    | HirLoop(body, _) ->
                        verifyOwnershipStatements deferred required required locals available body
                        |> Result.bind (fun (_, afterBody) ->
                            if not (Set.isSubset available afterBody) then
                                Error "HIR027 loop body retires outer local"
                            else
                                Ok(locals, Set.intersect available afterBody))
                    | HirDefer(_, _, captures, _) ->
                        captures
                        |> List.fold
                            (fun state (local, mode, _, _) ->
                                state
                                |> Result.bind (fun available ->
                                    if Set.contains local available then
                                        if mode = Take then
                                            retireOwnedLocal available local |> Result.map (fun _ -> available)
                                        else
                                            Ok available
                                    else
                                        Error "HIR027 deferred capture is unavailable"))
                            (Ok available)
                        |> Result.map (fun available -> locals, available)
                    | HirBlock(body, _)
                    | HirAwaitFor(body, _) ->
                        verifyOwnershipStatements deferred required loopRequired locals available body
                        |> scoped locals
                    | HirBreak _
                    | HirContinue _ ->
                        let pending = Set.difference (Set.difference required loopRequired) deferred

                        if Set.intersect pending available |> Set.isEmpty then
                            Ok(locals, available)
                        else
                            Error "HIR046 MustDrop payload escapes loop control"

                let introduced =
                    match statement with
                    | HirDefer(_, _, captures, _) ->
                        captures
                        |> List.choose (fun (local, mode, _, _) -> if mode = Take then Some local else None)
                        |> Set.ofList
                    | _ -> Set.empty

                next
                |> Result.bind (fun (nextLocals, nextAvailable) ->
                    if ownershipStops statement then
                        Ok(nextLocals, nextAvailable)
                    else
                        verifyOwnershipStatements
                            (Set.union deferred introduced)
                            required
                            loopRequired
                            nextLocals
                            nextAvailable
                            rest)
                |> Result.map (fun (locals, available) -> locals, Set.difference available introduced)

        let rec deferredReads (expression: HirExpression) =
            let many values = values |> List.collect deferredReads

            match expression.Kind with
            | HirLocal local -> [ local ]
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirSumCase(_, _, values) -> many values
            | HirTransfer(_, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _) -> deferredReads value
            | HirBinary(left, _, right) -> deferredReads left @ deferredReads right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> deferredReads)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> deferredReads value
            | HirMatch(subject, _, arms, _) ->
                deferredReads subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map deferredReads |> Option.defaultValue [])
                       @ deferredReads arm.Value))
            | HirIs(value, _, _, _)
            | HirFail(_, value, _, _)
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _) -> deferredReads value
            | HirCatch(value, _, handler, _) -> deferredReads value @ deferredReads handler
            | _ -> []

        let rec retiredLocals (expression: HirExpression) =
            match expression.Kind with
            | HirTransfer(true, _, { Kind = HirLocal local })
            | HirPass(_, Take, true, _, { Kind = HirLocal local }) -> [ local ]
            | HirTransfer(true, _, value)
            | HirPass(_, Take, true, _, value) -> (singleFieldOwner value |> Option.toList) @ retiredLocals value
            | HirTryResult(value, _, _, _, _, _, _, _) ->
                retiredLocals value
                @ (if dispositionCopy Set.empty value.Type then
                       []
                   else
                       expressionRoot value |> Option.toList)
            | _ -> HirExpression.children expression |> List.collect retiredLocals

        let rec verifyDeferredLiveness (pinned: Set<LocalId>) (statements: HirStatement list) =
            let check (expression: HirExpression) =
                if retiredLocals expression |> List.exists pinned.Contains then
                    Error "HIR044 active defer local is retired"
                else
                    Ok()

            match statements with
            | [] -> Ok pinned
            | statement :: rest ->
                let next =
                    match statement with
                    | HirLocalDeclaration(_, _, value, _)
                    | HirUse(_, _, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> check value |> Result.map (fun () -> pinned)
                    | HirFieldAssignment(target, value, _) ->
                        check target
                        |> Result.bind (fun () -> check value)
                        |> Result.map (fun () -> pinned)
                    | HirIf(condition, yes, no, _) ->
                        check condition
                        |> Result.bind (fun () -> verifyDeferredLiveness pinned yes |> Result.map ignore)
                        |> Result.bind (fun () -> verifyDeferredLiveness pinned no |> Result.map (fun _ -> pinned))
                    | HirWhile(condition, body, _) ->
                        check condition
                        |> Result.bind (fun () -> verifyDeferredLiveness pinned body |> Result.map (fun _ -> pinned))
                    | HirAwaitFor(body, _)
                    | HirLoop(body, _)
                    | HirBlock(body, _) -> verifyDeferredLiveness pinned body |> Result.map (fun _ -> pinned)
                    | HirDefer(_, _, captures, _) when
                        captures
                        |> List.exists (fun (local, mode, _, _) -> mode = Take && pinned.Contains local)
                        ->
                        Error "HIR044 active defer local is captured for retirement again"
                    | HirDefer(_, _, captures, _) ->
                        captures
                        |> List.map (fun (local, _, _, _) -> local)
                        |> Set.ofList
                        |> Set.union pinned
                        |> Ok
                    | _ -> Ok pinned

                next |> Result.bind (fun nextPinned -> verifyDeferredLiveness nextPinned rest)

        let valueCycles =
            SemanticTypeGraph.typesReachingCycles (Seq.append typeDefinitions.Keys fixedArrays.Keys) (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId -> [ fixedArrays[typeId].ElementTypeId ]
                | None -> []
                | Some definition ->
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                    |> List.map _.Type)

        let boxReachableTypes =
            let typeIds =
                seq {
                    yield! typeDefinitions.Keys
                    yield! boundaryApplicationTemplates.Keys
                    yield! fixedArrays.Keys
                }

            SemanticTypeGraph.typesReaching
                typeIds
                (fun typeId ->
                    match boundaryDefinition typeId with
                    | Some { Kind = HirSmallList(payload, _, _) } -> [ payload ]
                    | Some definition ->
                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.map _.Type
                    | None when fixedArrays.ContainsKey typeId && fixedArrays[typeId].Length <> 0UL ->
                        [ fixedArrays[typeId].ElementTypeId ]
                    | None -> [])
                (typeIds
                 |> Seq.choose (fun typeId ->
                     match boundaryDefinition typeId with
                     | Some { Kind = HirBox _ }
                     | Some { Kind = HirList _ }
                     | Some { Kind = HirOwnedArray _ } -> Some typeId
                     | _ -> None))

        let containsBox _ typeId = boxReachableTypes.Contains typeId

        let closureEnvironmentOwners =
            closureEnvironmentTypes
                (fun field -> Map.tryFind field fields |> Option.map fst)
                (program.TypeApplications
                 |> List.map (fun application -> application.TypeId, application.TemplateTypeId))
                allBodies

        let containsScopedCallable root =
            let pending = Stack<TypeId>()
            let visited = HashSet<TypeId>()
            let mutable found = false
            pending.Push root

            while not found && pending.Count > 0 do
                let typeId = pending.Pop()

                if visited.Add typeId then
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = HirCallable contract } when contract.Scoped -> found <- true
                    | Some definition ->
                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.iter (fun field -> pending.Push field.Type)
                    | None -> ()

            found

        let scopedCarrier typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                definition.MoveOnlyRoot && definition.MustDropRoot && definition.NoSuspendRoot)

        let retainedCallbackBoundary (body: HirBody) =
            match body.Statements with
            | [ HirReturn(_, value, _) ] ->
                match value.Kind with
                | HirBinary(_, (HirRetainedCallbackStart _ | HirStructuredChildStart _), _) -> true
                | _ -> false
            | _ -> false

        let invalidScopedCallableEscape =
            (programTypes
             |> List.exists (fun definition ->
                 not (closureEnvironmentOwners.Contains definition.TypeId)
                 && not (scopedCarrier definition.TypeId)
                 && (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                     |> List.exists (_.Type >> containsScopedCallable))))
            || (allBodies
                |> List.exists (fun body ->
                    containsScopedCallable body.ResultType && not (retainedCallbackBoundary body)))
            || (program.FunctionApplications
                |> List.exists (fun application ->
                    effectiveBody application.FunctionId
                    |> Option.exists (fun body ->
                        containsScopedCallable body.ResultType && not (retainedCallbackBoundary body))))

        let invalidTypeDefinition definition =
            let allFields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

            let opaqueAllocator =
                match definition.Kind with
                | HirOpaque representation -> representation = builtins.Allocator
                | _ -> false

            allFields.Length <> (allFields |> List.map _.FieldId |> Set.ofList |> Set.count)
            || definition.Cases.Length
               <> (definition.Cases |> List.map _.CaseId |> Set.ofList |> Set.count)
            || (allFields
                |> List.exists (fun field ->
                    not (validType field.Type)
                    || (field.Type = builtins.Allocator
                        && not opaqueAllocator
                        && not (closureEnvironmentOwners.Contains definition.TypeId))))
            || (not definition.MoveOnlyRoot
                && not definition.MustDropRoot
                && (allFields |> List.exists (fun field -> containsBox Set.empty field.Type)))
            || (match definition.Kind with
                | HirStruct
                | HirViewStruct -> not definition.Cases.IsEmpty
                | HirTuple elements ->
                    not definition.Cases.IsEmpty
                    || elements.Length <> definition.Fields.Length
                    || List.exists2 (fun element field -> element <> field.Type) elements definition.Fields
                | HirEnum ->
                    not definition.Fields.IsEmpty
                    || definition.Cases.IsEmpty
                    || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
                | HirFlagsEnum -> true
                | HirUnion -> not definition.Fields.IsEmpty
                | HirOpaque representation ->
                    definition.Fields.Length <> 1
                    || definition.Fields.Head.Type <> representation
                    || not definition.Cases.IsEmpty
                | HirSmallListIterator owner ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validType owner)
                | HirErasedInterface _ -> not definition.Fields.IsEmpty || not definition.Cases.IsEmpty
                | HirAtomic payload ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validType payload)
                | HirRawPointer(_, payload) ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validType payload)
                | HirCFunctionPointer(_, parameters, result) ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || (parameters |> List.exists (validType >> not))
                    || not (validType result)
                | HirCallable contract ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || definition.MoveOnlyRoot <> (contract.Invocation = Take)
                    || (contract.ParameterTypes |> List.exists (validType >> not))
                    || not (validType contract.ResultType)
                    || (contract.FailureType |> Option.exists (validType >> not))
                    || (contract.Scoped && contract.Escaping)
                    || contract.ParameterModes.Length <> contract.ParameterTypes.Length
                | HirBox payload
                | HirList payload
                | HirOwnedArray payload
                | HirShared payload
                | HirWeak payload
                | HirAtomic payload
                | HirView payload
                | HirMutView payload
                | HirSpan payload
                | HirMutableSpan payload ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validType payload)
                    || payload = builtins.Allocator
                | HirSmallList(payload, storage, capacity) ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validType payload)
                    || not (fixedArrays.ContainsKey storage)
                    || fixedArrays[storage].ElementTypeId <> payload
                    || fixedArrays[storage].Length <> capacity
                    || payload = builtins.Allocator)

        let rec executionCallsExpression (expression: HirExpression) =
            let many values =
                values |> List.collect executionCallsExpression

            match expression.Kind with
            | HirCall(target, _, _, arguments) -> target :: many arguments
            | HirClosedThunk(_, captures, _, _) -> captures |> List.collect (snd >> executionCallsExpression)
            | HirInterfaceCall(_, _, target, _, _, arguments, _) -> target :: many arguments
            | HirAtomicOperation(_, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirSumCase(_, _, arguments)
            | HirFixedArray arguments -> many arguments
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _)
            | HirFail(_, nested, _, _)
            | HirAttempt(nested, _, _, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _)
            | HirAwait(_, nested) -> executionCallsExpression nested
            | HirBinary(left, _, right)
            | HirCatch(left, _, right, _) -> many [ left; right ]
            | HirProduct(_, fields) -> fields |> List.collect (snd >> executionCallsExpression)
            | HirFixedArrayRepeat(value, _) -> executionCallsExpression value
            | HirMatch(subject, _, arms, _) ->
                executionCallsExpression subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.toList |> List.collect executionCallsExpression)
                       @ executionCallsExpression arm.Value))
            | _ -> []

        let rec callableExecutionExpression (expression: HirExpression) =
            let many values =
                values
                |> List.fold
                    (fun execution value -> Execution.join execution (callableExecutionExpression value))
                    Direct

            match expression.Kind with
            | HirCallableCall(callable, _, _, arguments) ->
                let execution =
                    Map.tryFind callable.Type typeDefinitions
                    |> Option.bind (fun definition ->
                        match definition.Kind with
                        | HirCallable contract -> Some contract.Execution
                        | _ -> None)
                    |> Option.defaultValue Direct

                Execution.join execution (many (callable :: arguments))
            | HirCall(_, _, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments, _)
            | HirAtomicOperation(_, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirSumCase(_, _, arguments)
            | HirFixedArray arguments -> many arguments
            | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _)
            | HirFail(_, nested, _, _)
            | HirAttempt(nested, _, _, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _)
            | HirAwait(_, nested)
            | HirFixedArrayRepeat(nested, _) -> callableExecutionExpression nested
            | HirBinary(left, _, right)
            | HirCatch(left, _, right, _) -> many [ left; right ]
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirMatch(subject, _, arms, _) ->
                subject
                :: (arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                |> many
            | _ -> Direct

        let rec executionCallsStatement statement =
            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> executionCallsExpression value
            | HirFieldAssignment(left, right, _) -> executionCallsExpression left @ executionCallsExpression right
            | HirIf(condition, yes, no, _) ->
                executionCallsExpression condition
                @ ((yes @ no) |> List.collect executionCallsStatement)
            | HirWhile(condition, body, _) ->
                executionCallsExpression condition
                @ (body |> List.collect executionCallsStatement)
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> body |> List.collect executionCallsStatement
            | HirDefer(_, target, _, _) -> [ target ]
            | _ -> []

        let rec callableExecutionStatement statement =
            let many statements =
                statements
                |> List.fold
                    (fun execution statement -> Execution.join execution (callableExecutionStatement statement))
                    Direct

            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> callableExecutionExpression value
            | HirFieldAssignment(left, right, _) ->
                Execution.join (callableExecutionExpression left) (callableExecutionExpression right)
            | HirIf(condition, yes, no, _) -> Execution.join (callableExecutionExpression condition) (many (yes @ no))
            | HirWhile(condition, body, _) -> Execution.join (callableExecutionExpression condition) (many body)
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> many body
            | _ -> Direct

        let externalExecutions =
            System.Collections.Generic.Dictionary<FunctionId, ExecutionKind>()

        let externalRuntimeHosts = System.Collections.Generic.Dictionary<FunctionId, bool>()

        program.ImportedFunctions
        |> List.iter (fun function' ->
            externalExecutions[function'.FunctionId] <- function'.ActualExecution
            externalRuntimeHosts[function'.FunctionId] <- function'.EntersRuntimeHost)

        program.Interfaces
        |> Seq.collect _.Methods
        |> Seq.iter (fun method' ->
            externalExecutions[method'.FunctionId] <- method'.Execution
            externalRuntimeHosts[method'.FunctionId] <- method'.EntersRuntimeHost)

        let inferredExecutions =
            let bodyFunctionIds = allBodies |> List.map _.FunctionId |> Set.ofList

            ((allBodies
              |> List.map (fun body ->
                  { FunctionId = body.FunctionId
                    Ceiling = Inferred
                    Calls =
                      if body.ConcurrencyPrimitive = Some RuntimeHostEntry then
                          []
                      else
                          body.Statements |> List.collect executionCallsStatement |> List.distinct
                    Intrinsic =
                      if body.ConcurrencyPrimitive = Some RuntimeHostEntry then
                          Direct
                      else
                          body.Statements
                          |> List.fold
                              (fun execution statement ->
                                  Execution.join execution (callableExecutionStatement statement))
                              (body.CompilerPrimitive
                               |> Option.map CompilerPrimitive.execution
                               |> Option.defaultValue Direct)
                    EntersRuntimeHost = body.ConcurrencyPrimitive = Some RuntimeHostEntry }))
             @ (program.FunctionApplications
                |> List.choose (fun application ->
                    if bodyFunctionIds.Contains application.FunctionId then
                        None
                    else
                        Some
                            { FunctionId = application.FunctionId
                              Ceiling = Inferred
                              Calls = [ application.TemplateFunctionId ]
                              Intrinsic = Direct
                              EntersRuntimeHost = false })))
            |> Execution.infer externalExecutions
            |> List.map (fun (functionId, execution, _) -> functionId, execution)
            |> Map.ofList

        let runtimeHostEntries =
            let bodyFunctionIds = allBodies |> List.map _.FunctionId |> Set.ofList

            let equations =
                (allBodies
                 |> List.map (fun body ->
                     { FunctionId = body.FunctionId
                       Ceiling = Inferred
                       Calls = body.Statements |> List.collect executionCallsStatement |> List.distinct
                       Intrinsic = body.ActualExecution
                       EntersRuntimeHost = body.ConcurrencyPrimitive = Some RuntimeHostEntry }))
                @ (program.FunctionApplications
                   |> List.choose (fun application ->
                       if bodyFunctionIds.Contains application.FunctionId then
                           None
                       else
                           Some
                               { FunctionId = application.FunctionId
                                 Ceiling = Inferred
                                 Calls = [ application.TemplateFunctionId ]
                                 Intrinsic = Direct
                                 EntersRuntimeHost = false }))

            Execution.inferRuntimeHostEntries externalExecutions externalRuntimeHosts equations
            |> Map.ofList

        let invalidExecutionMetadata =
            allBodies
            |> List.exists (fun body ->
                Map.tryFind body.FunctionId inferredExecutions <> Some body.ActualExecution
                || Map.tryFind body.FunctionId runtimeHostEntries <> Some body.EntersRuntimeHost
                || not (
                    body.PublishedExecution = Selectable
                    || body.PublishedExecution = body.ActualExecution
                ))

        let invalidNestedRuntimeHost =
            allBodies
            |> List.exists (fun body ->
                body.ActualExecution = Suspending
                && body.ConcurrencyPrimitive <> Some RuntimeHostEntry
                && Map.tryFind body.FunctionId runtimeHostEntries = Some true)

        let invalidAwaitSemantics =
            let rec expression inAwaitFor awaited (value: HirExpression) =
                let many values =
                    values |> List.forall (expression inAwaitFor None)

                let invocation target execution =
                    let selected = awaited.IsSome

                    let awaitForSelection =
                        match target, awaited with
                        | Some target, Some(AwaitForProtocol selectedTarget) -> inAwaitFor && selectedTarget = target
                        | _ -> false

                    (if execution = Direct then
                         not selected || awaitForSelection
                     else
                         selected
                         && (match awaited with
                             | Some ExplicitAwait -> true
                             | Some(AwaitForProtocol _) -> awaitForSelection
                             | None -> false))

                match value.Kind with
                | HirAwait(site, nested) ->
                    let legalSite =
                        match site with
                        | ExplicitAwait -> true
                        | AwaitForProtocol _ -> inAwaitFor

                    legalSite
                    && (match nested.Kind with
                        | HirCall _
                        | HirCallableCall _
                        | HirInterfaceCall _ -> expression inAwaitFor (Some site) nested
                        | _ -> false)
                | HirCall(target, _, _, arguments) ->
                    Map.tryFind target callExecutions |> Option.exists (invocation (Some target))
                    && many arguments
                | HirInterfaceCall(_, _, target, _, _, arguments, _) ->
                    Map.tryFind target callExecutions |> Option.exists (invocation (Some target))
                    && many arguments
                | HirCallableCall(callable, _, _, arguments) ->
                    let execution =
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirCallable contract -> Some contract.Execution
                            | _ -> None)

                    execution |> Option.exists (invocation None)
                    && expression inAwaitFor None callable
                    && many arguments
                | HirBoxCreate(_, _, arguments)
                | HirSumCase(_, _, arguments)
                | HirFixedArray arguments
                | HirAtomicOperation(_, _, arguments) -> many arguments
                | HirListReserve(left, right, _)
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirListAdd(_, receiver, added, _, _, _, _) -> many [ receiver; added ]
                | HirSmallListSet(receiver, index, added, _, _, _, _) -> many [ receiver; index; added ]
                | HirTransfer(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _)
                | HirFail(_, nested, _, _)
                | HirAttempt(nested, _, _, _, _)
                | HirTryResult(nested, _, _, _, _, _, _, _)
                | HirFixedArrayRepeat(nested, _) -> expression inAwaitFor None nested
                | HirProduct(_, fields) -> fields |> List.forall (snd >> expression inAwaitFor None)
                | HirMatch(subject, _, arms, _) ->
                    expression inAwaitFor None subject
                    && (arms
                        |> List.forall (fun arm ->
                            arm.Condition |> Option.forall (expression inAwaitFor None)
                            && expression inAwaitFor None arm.Value))
                | _ -> true

            let rec statement inAwaitFor =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> expression inAwaitFor None value
                | HirFieldAssignment(left, right, _) ->
                    expression inAwaitFor None left && expression inAwaitFor None right
                | HirIf(condition, yes, no, _) ->
                    expression inAwaitFor None condition
                    && ((yes @ no) |> List.forall (statement inAwaitFor))
                | HirWhile(condition, body, _) ->
                    expression inAwaitFor None condition
                    && (body |> List.forall (statement inAwaitFor))
                | HirLoop(body, _)
                | HirBlock(body, _) -> body |> List.forall (statement inAwaitFor)
                | HirAwaitFor(body, _) -> body |> List.forall (statement true)
                | _ -> true

            invalidCallExecutionMetadata
            || (allBodies
                |> List.exists (fun body -> body.Statements |> List.forall (statement false) |> not))

        if program.ModuleName = "" || (requireExecutableEntry && allBodies.IsEmpty) then
            Error "HIR005 program is empty"
        elif invalidPrimitiveAuthority || invalidAuthenticatedIdentityAuthority then
            Error "HIR055 compiler primitive authority mismatch"
        elif invalidPrimitiveShape then
            Error "HIR055 compiler primitive structural contract mismatch"
        elif invalidConcurrencyPrimitiveAuthority || invalidConcurrencyPrimitiveShape then
            Error "HIR080 concurrency primitive authority mismatch"
        elif invalidRuntimeLinkAuthority || invalidRuntimeLinkShape then
            Error "HIR081 runtime link authority mismatch"
        elif invalidCExportAuthority || invalidCExportContract then
            Error "HIR061 invalid C export authority or execution contract"
        elif invalidExecutionMetadata then
            Error "HIR054 invalid execution metadata"
        elif invalidNestedRuntimeHost then
            Error "HIR083 nested RuntimeHost entry from a suspending activation"
        elif invalidAwaitSemantics then
            Error "HIR082 invalid await execution contract"
        elif not validApplicationMetadata then
            Error "HIR023 invalid generic type application metadata"
        elif not validFunctionApplicationMetadata then
            Error "HIR025 invalid generic function application metadata"
        elif not validImportedFunctions then
            Error "HIR052 invalid imported function contract"
        elif invalidTransferPlacement then
            Error "HIR048 invalid storage transfer placement"
        elif invalidTakeFailureDispositions then
            Error "HIR049 invalid fallible Take disposition"
        elif invalidScopedCallableEscape then
            Error "HIR084 scoped callable escapes through a result or durable field"
        elif (declaredTypeNames |> Set.ofList |> Set.count) <> declaredTypeNames.Length then
            Error "HIR011 duplicate type name"
        elif invalidFixedArrays then
            Error "HIR012 invalid fixed-array type"
        elif
            userTypes.Count <> typeIdentityCount
            || (Set.intersect
                    userTypes
                    (BuiltinTypeIdentity.all
                     |> List.map (fst >> BuiltinTypes.id builtins)
                     |> Set.ofList)
                |> Set.isEmpty
                |> not)
        then
            Error "HIR011 duplicate type identity"
        elif
            bodyIds.Count <> allBodies.Length + program.FunctionApplications.Length
            || (localDefinitions |> Set.ofList |> Set.count) <> localDefinitions.Length
            || (cleanupDefinitions |> Set.ofList |> Set.count) <> cleanupDefinitions.Length
        then
            Error "HIR020 duplicate semantic identity"
        elif
            fields.Count
            <> (programTypes
                |> List.sumBy (fun definition ->
                    definition.Fields.Length
                    + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
            || cases.Count
               <> (programTypes |> List.sumBy (fun definition -> definition.Cases.Length))
        then
            Error
                $"HIR012 invalid type definition identity count (fields {fields.Count}, expected {programTypes
                                                                                                  |> List.sumBy (fun definition ->
                                                                                                      definition.Fields.Length
                                                                                                      + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length)))}; cases {cases.Count}, expected {programTypes |> List.sumBy (fun definition -> definition.Cases.Length)})"
        elif programTypes |> List.exists invalidTypeDefinition then
            let definition = programTypes |> List.find invalidTypeDefinition

            Error
                $"HIR012 invalid type definition '{definition.Name}' type={TypeId.value definition.TypeId} move={definition.MoveOnlyRoot} drop={definition.MustDropRoot} kind={definition.Kind} fields={definition.Fields
                                                                                                                                                                                                        |> List.map (fun field -> field.Name, TypeId.value field.Type, validType field.Type, containsBox Set.empty field.Type)}"
        elif
            programTypes
            |> List.exists (fun definition -> valueCycles.Contains definition.TypeId)
        then
            Error "HIR012 cyclic type definition"
        elif invalidOpaqueTypePositions then
            Error "HIR050 invalid opaque static type position"
        elif invalidHiddenInterfaceMetadata then
            Error "HIR052 hidden type in interface or conformance metadata"
        elif invalidInferredRelations then
            Error(
                "HIR053 invalid inferred relation summary ("
                + String.concat "; " invalidInferredRelationDetails
                + ")"
            )
        elif
            allBodies
            |> List.exists (fun body ->
                RelationDescriptor.validateSignature
                    body.HasReceiver
                    (body.Parameters |> List.map _.Mode)
                    body.Relations
                |> List.isEmpty
                |> not
                || not (
                    validBoundaryDescriptor
                        body.HasReceiver
                        (body.Parameters |> List.map _.Type)
                        body.ResultType
                        body.Relations
                ))
        then
            let body =
                allBodies
                |> List.find (fun body ->
                    RelationDescriptor.validateSignature
                        body.HasReceiver
                        (body.Parameters |> List.map _.Mode)
                        body.Relations
                    |> List.isEmpty
                    |> not
                    || not (
                        validBoundaryDescriptor
                            body.HasReceiver
                            (body.Parameters |> List.map _.Type)
                            body.ResultType
                            body.Relations
                    ))

            Error
                $"HIR022 invalid function boundary relation on function#{FunctionId.value body.FunctionId} at {body.Origin.Start}: {RelationDescriptor.relations body.Relations} ({RelationDescriptor.validateSignature body.HasReceiver (body.Parameters |> List.map _.Mode) body.Relations})"
        elif invalidInterfaceMetadata then
            Error "HIR022 invalid interface or conformance identity"
        elif invalidOpaqueMetadata then
            Error "HIR050 invalid opaque static metadata"
        elif invalidEffectMetadata then
            match
                allBodies
                |> List.tryFind (fun body ->
                    not (validBlocking body.NonBlocking body.Blocking)
                    || not (
                        EffectFacts.within
                            { Domains = body.Effects
                              Blocking = body.Blocking }
                            (bodyEffectFacts body.FunctionId)
                    ))
            with
            | Some body ->
                Error
                    $"HIR051 invalid finite effect or Blocking metadata on function#{FunctionId.value body.FunctionId}: declared={body.Effects}/{body.Blocking}, actual={bodyEffectFacts body.FunctionId}, statements={body.Statements}"
            | None -> Error "HIR051 invalid finite effect or Blocking metadata on an imported callable contract"
        elif invalidOpaquePackOrigins then
            Error "HIR050 invalid opaque static pack origin"
        elif invalidErasedMetadata then
            Error "HIR052 invalid erased interface metadata"
        elif invalidErasedPackOrigins then
            Error "HIR052 invalid erased interface pack origin"
        elif invalidErasedTypePositions then
            Error "HIR052 invalid erased interface type position"
        elif
            allBodies
            |> List.tryFind (fun body ->
                (body.Pure && not body.NoAlloc)
                || ((body.Pure || body.NoAlloc)
                    && not (effectBodySafe body.Pure Set.empty body.FunctionId))
                || (body.NonBlocking && not (bodyNonBlocking Set.empty body.FunctionId)))
            |> Option.isSome
        then
            let body =
                allBodies
                |> List.find (fun body ->
                    (body.Pure && not body.NoAlloc)
                    || ((body.Pure || body.NoAlloc)
                        && not (effectBodySafe body.Pure Set.empty body.FunctionId))
                    || (body.NonBlocking && not (bodyNonBlocking Set.empty body.FunctionId)))

            Error
                $"HIR051 function#{FunctionId.value body.FunctionId} at {body.Origin.Start} exceeds declared effect ceiling (pure={body.Pure}, noalloc={body.NoAlloc}, nonblocking={body.NonBlocking}, statements={body.Statements})"
        elif
            (allBodies
             |> List.exists (fun body ->
                 body.IsCleanup
                 && (body.OwnerTypeId |> Option.exists (isMustDrop Set.empty) |> not)))
            || (allBodies
                |> List.filter _.IsCleanup
                |> List.choose _.OwnerTypeId
                |> List.countBy id
                |> List.exists (fun (_, count) -> count <> 1))
        then
            Error "HIR045 invalid cleanup role"
        elif
            functions.Count
            <> allBodies.Length
               + program.FunctionApplications.Length
               + program.ImportedFunctions.Length
               + (program.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            || (match requireExecutableEntry, program.MainFunctionId with
                | false, None -> false
                | false, Some _
                | true, None -> true
                | true, Some main ->
                    not (functions.Contains main)
                    || match program.Bodies |> List.tryFind (fun body -> body.FunctionId = main) with
                       | Some body when body.ResultType = builtins.I32 && body.FailureType.IsNone ->
                           match body.Parameters with
                           | [] -> false
                           | [ parameter ] ->
                               not (
                                   parameter.Role = StorageDestination
                                   && parameter.Mode = Look
                                   && parameter.Type = builtins.Allocator
                               )
                           | _ -> true
                       | _ -> true)
        then
            Error "HIR006 invalid function identity"
        else
            allBodies
            |> List.map (fun body ->
                verifyingBody <- Some body

                borrowedNonCopyParameters <-
                    body.Parameters
                    |> List.filter (fun parameter ->
                        parameter.Mode = Look
                        && not (isCopy Set.empty parameter.Type)
                        && not (genericParameterTypes.Contains parameter.Type))
                    |> List.map _.LocalId
                    |> Set.ofList

                changeNonCopyParameters <-
                    body.Parameters
                    |> List.filter (fun parameter ->
                        parameter.Mode = Change
                        && not (isCopy Set.empty parameter.Type)
                        && not (genericParameterTypes.Contains parameter.Type))
                    |> List.map _.LocalId
                    |> Set.ofList

                usedUnsafeCalls.Clear()

                if
                    not (validType body.ResultType)
                    || body.ResultType = builtins.Allocator
                    || not (validOrigin body.Origin)
                    || (body.IsCleanup
                        && (body.OwnerTypeId.IsNone
                            || body.Parameters.Length <> 1
                            || body.Parameters.Head.Mode <> Take
                            || body.Parameters.Head.Type <> body.OwnerTypeId.Value
                            || body.ResultType <> builtins.Unit
                            || body.FailureType.IsSome))
                    || (body.IsCleanup && not (cleanupBodySafe Set.empty body.FunctionId))
                then
                    Error "HIR007 invalid body"
                elif
                    body.Parameters
                    |> List.exists (fun parameter ->
                        (parameter.Role <> Ordinary && parameter.Mode <> Look)
                        || (parameter.Type = builtins.Allocator
                            && (parameter.Role = UsingCapability || parameter.Mode <> Look))
                        || (Map.tryFind parameter.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirBox _ -> parameter.Mode <> Take
                                | _ -> false)))
                then
                    Error "HIR025 invalid using parameter"
                elif
                    body.FailureType
                    |> Option.exists (fun typeId -> typeId = builtins.Allocator || isBox typeId)
                then
                    Error "HIR007 invalid body"
                else
                    let locals =
                        body.Parameters
                        |> List.fold
                            (fun state parameter ->
                                Map.add parameter.LocalId (parameter.Type, parameter.Mode <> Look) state)
                            Map.empty

                    let available = body.Parameters |> List.map _.LocalId |> Set.ofList

                    let required =
                        if body.IsCleanup then
                            Set.empty
                        else
                            body.Parameters
                            |> List.filter (fun parameter ->
                                parameter.Mode = Take
                                && (isMustDrop Set.empty parameter.Type
                                    || (body.FailureType.IsSome && not (isCopy Set.empty parameter.Type))))
                            |> List.map _.LocalId
                            |> Set.ofList

                    verifyStatements body.ResultType body.FailureType locals 0 body.Statements
                    |> Result.bind (fun _ ->
                        if usedUnsafeCalls.Count = body.UnsafeCalls.Length then
                            Ok()
                        else
                            Error "HIR080 invalid unsafe call evidence")
                    |> Result.bind (fun _ -> verifyFailureStatements body.FailureType body.Statements)
                    |> Result.bind (fun _ -> verifyCleanupStatements Map.empty body.Statements)
                    |> Result.bind (fun _ -> verifyEmptyCaseUpdates body.Statements)
                    |> Result.bind (fun _ ->
                        verifyOwnershipStatements Set.empty required required locals available body.Statements)
                    |> Result.bind (fun (_, after) ->
                        if
                            not (ownershipSequenceStops body.Statements)
                            && not (Set.isSubset changeNonCopyParameters after)
                        then
                            Error "HIR027 borrowed non-Copy parameter requires restoration before body completion"
                        else
                            Ok())
                    |> Result.bind (fun _ -> verifyDeferredLiveness Set.empty body.Statements)
                    |> Result.mapError id
                    |> Result.map ignore)
            |> List.tryFind Result.isError
            |> Option.defaultValue (Ok())
            |> Result.map (fun () -> VerifiedHir(requireExecutableEntry, program))

    let verify builtins program = verifyCore true builtins program
    let verifyLibrary builtins program = verifyCore false builtins program

    let value (VerifiedHir(_, program)) = program
    let requiresExecutableEntry (VerifiedHir(required, _)) = required

    let bodyTypes (body: HirBody) =
        let rec expression (value: HirExpression) =
            let types =
                match value.Kind with
                | HirCall(_, failureType, _, _)
                | HirCallableCall(_, failureType, _, _) -> Option.toList failureType
                | HirInterfaceCall(subject, _, _, failureType, _, _, arguments) ->
                    subject :: Option.toList failureType @ arguments
                | HirClosedThunk(_, _, resultType, failureType) -> resultType :: Option.toList failureType
                | HirBoxCreate(typeId, _, _)
                | HirSumCase(typeId, _, _)
                | HirOpaquePack(typeId, _)
                | HirErasedPack(typeId, _, _)
                | HirProduct(typeId, _)
                | HirListAdd(_, _, _, typeId, _, _, _)
                | HirSmallListSet(_, _, _, typeId, _, _, _)
                | HirFail(_, _, typeId, _)
                | HirTryResult(_, _, _, _, _, _, typeId, _) -> [ typeId ]
                | _ -> []

            value.Type :: types @ (HirExpression.children value |> List.collect expression)

        let rec statements values =
            values
            |> List.collect (function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> expression value
                | HirFieldAssignment(target, value, _) -> expression target @ expression value
                | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
                | HirWhile(condition, nested, _) -> expression condition @ statements nested
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> statements nested
                | HirDefer(_, _, captures, _) -> captures |> List.map (fun (_, _, typeId, _) -> typeId)
                | _ -> [])

        [ yield! body.OwnerTypeId |> Option.toList
          yield! body.Parameters |> List.map _.Type
          yield body.ResultType
          yield! body.FailureType |> Option.toList
          yield! statements body.Statements ]
        |> List.distinct

    let bodyClosureFields (body: HirBody) =
        let rec expression (value: HirExpression) =
            let fields =
                match value.Kind with
                | HirClosedThunk(_, captures, _, _) -> captures |> List.map fst
                | _ -> []

            fields @ (HirExpression.children value |> List.collect expression)

        let rec statement =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> expression value
            | HirFieldAssignment(target, value, _) -> expression target @ expression value
            | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
            | HirWhile(condition, nested, _) -> expression condition @ statements nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> statements nested
            | _ -> []

        and statements values = values |> List.collect statement

        statements body.Statements |> List.distinct

    let bodyCallTargets (body: HirBody) =
        let rec expression (value: HirExpression) =
            let targets =
                match value.Kind with
                | HirFunctionAddress target
                | HirCall(target, _, _, _)
                | HirStructuredCallbackScope(target, _)
                | HirClosedThunk(target, _, _, _)
                | HirUnary(HirRetainedCallbackFinish target, _)
                | HirUnary(HirProcessArgumentCount target, _)
                | HirUnary(HirProcessArgument target, _)
                | HirBinary(_,
                            (HirRetainedCallbackStart target | HirScopeSpawn target | HirStructuredChildStart target),
                            _) -> [ target ]
                | _ -> []

            targets @ (HirExpression.children value |> List.collect expression)

        let rec statement =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> expression value
            | HirFieldAssignment(target, value, _) -> expression target @ expression value
            | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
            | HirWhile(condition, body, _) -> expression condition @ statements body
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> statements body
            | HirDefer(_, target, _, _) -> [ target ]
            | HirUse(_, _, target, value, _) -> (target |> CleanupTarget.functionId |> Option.toList) @ expression value
            | _ -> []

        and statements values = values |> List.collect statement

        statements body.Statements |> List.distinct

    let bodyInterfaceCalls (body: HirBody) =
        let rec expression (value: HirExpression) =
            let calls =
                match value.Kind with
                | HirInterfaceCall(subject, interfaceId, slot, _, _, _, interfaceArguments) ->
                    [ subject, interfaceId, interfaceArguments, slot ]
                | _ -> []

            calls @ (HirExpression.children value |> List.collect expression)

        let rec statement =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> expression value
            | HirFieldAssignment(target, value, _) -> expression target @ expression value
            | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
            | HirWhile(condition, nested, _) -> expression condition @ statements nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> statements nested
            | _ -> []

        and statements values = values |> List.collect statement

        statements body.Statements |> List.distinct

    let exitFacts (VerifiedHir(_, program)) =
        let typeDefinitions =
            program.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let applications =
            program.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
            |> Map.ofList

        let interfaceTargets =
            program.Conformances
            |> List.collect _.MethodBindings
            |> List.groupBy fst
            |> List.map (fun (slot, targets) -> slot, targets |> List.map snd)
            |> Map.ofList

        let rec expressionFacts (expression: HirExpression) =
            let many values =
                values
                |> List.map expressionFacts
                |> List.fold
                    (fun (panic, trap, calls) (nextPanic, nextTrap, nextCalls) ->
                        panic || nextPanic, trap || nextTrap, calls @ nextCalls)
                    (false, false, [])

            match expression.Kind with
            | HirPanic -> true, false, []
            | HirTrap -> false, true, []
            | HirListAdd(smallList, receiver, value, _, _, _, failure) ->
                let panic, trap, calls = many [ receiver; value ]

                let calls =
                    match failure with
                    | HirPropagate(HirFailureFrom target) -> target :: calls
                    | _ -> calls

                panic || not smallList, trap, calls
            | HirCall(target, _, failure, arguments) ->
                let panic, trap, calls = many arguments

                let targets =
                    match Map.tryFind target applications with
                    | Some template -> [ target; template ]
                    | None -> [ target ]

                let conversions =
                    match failure with
                    | Some(HirPropagate(HirFailureFrom functionId)) -> [ functionId ]
                    | _ -> []

                panic, trap, targets @ conversions @ calls
            | HirInterfaceCall(_, _, slot, _, failure, arguments, _) ->
                let panic, trap, calls = many arguments

                let conversions =
                    match failure with
                    | Some(HirPropagate(HirFailureFrom functionId)) -> [ functionId ]
                    | _ -> []

                panic,
                trap,
                (Map.tryFind slot interfaceTargets |> Option.defaultValue [])
                @ conversions
                @ calls
            | HirCallableCall(callable, _, failure, arguments) ->
                let panic, trap, calls = many (callable :: arguments)

                let contract =
                    match Map.tryFind callable.Type typeDefinitions with
                    | Some { Kind = HirCallable contract } -> Some contract
                    | _ -> None

                let conversions =
                    match failure with
                    | Some(HirPropagate(HirFailureFrom functionId)) -> [ functionId ]
                    | _ -> []

                panic || (contract |> Option.exists (fun value -> not value.NoPanic)),
                trap || (contract |> Option.exists (fun value -> not value.NoTrap)),
                conversions @ calls
            | HirUnary(HirProcessArgument _, value) ->
                let panic, _, calls = expressionFacts value
                panic, true, calls
            | HirUnary((HirNegate | HirSharedRetain | HirSharedDowngrade | HirWeakUpgrade), value) ->
                let _, trap, calls = expressionFacts value
                true, trap, calls
            | HirTransfer(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _)
            | HirAttempt(value, _, _, _, _)
            | HirAwait(_, value) -> expressionFacts value
            | HirFail(_, value, _, failure)
            | HirTryResult(value, _, _, _, _, _, _, failure) ->
                let panic, trap, calls = expressionFacts value

                match failure with
                | HirPropagate(HirFailureFrom functionId) -> panic, trap, functionId :: calls
                | _ -> panic, trap, calls
            | HirBinary(left, operation, right) ->
                let panic, trap, calls = many [ left; right ]

                panic
                || operation = HirAdd
                || operation = HirSubtract
                || operation = HirMultiply
                || operation = HirDivide
                || operation = HirRemainder
                || operation = HirSpanPrefix
                || operation = HirMutableSpanSplitAt
                || operation = HirFixedArrayIndex
                || operation = HirListAddReserved,
                trap,
                calls
            | HirBoxCreate(_, _, values) -> many values
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> expressionFacts value
            | HirSumCase(_, _, values) -> many values
            | HirMatch(subject, _, arms, _) ->
                subject
                :: (arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                |> many
            | HirCatch(value, _, handler, _) -> many [ value; handler ]
            | _ -> false, false, []

        let rec statementFacts (statement: HirStatement) =
            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> expressionFacts value
            | HirFieldAssignment(target, value, _) ->
                let firstPanic, firstTrap, firstCalls = expressionFacts target
                let secondPanic, secondTrap, secondCalls = expressionFacts value
                firstPanic || secondPanic, firstTrap || secondTrap, firstCalls @ secondCalls
            | HirIf(condition, yes, no, _) ->
                sequenceFacts (HirExpressionStatement(condition, condition.Origin) :: yes @ no)
            | HirWhile(condition, body, _) ->
                sequenceFacts (HirExpressionStatement(condition, condition.Origin) :: body)
            | HirLoop(body, _)
            | HirBlock(body, _) -> sequenceFacts body
            | HirUse(_, _, _, value, _) -> expressionFacts value
            | _ -> false, false, []

        and sequenceFacts (statements: HirStatement list) =
            statements
            |> List.map statementFacts
            |> List.fold
                (fun (panic, trap, calls) (nextPanic, nextTrap, nextCalls) ->
                    panic || nextPanic, trap || nextTrap, calls @ nextCalls)
                (false, false, [])

        let bodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let facts =
            bodies
            |> List.map (fun body -> body.FunctionId, sequenceFacts body.Statements)
            |> Map.ofList

        let close (seed: Set<FunctionId>) fact =
            let mutable functions = seed
            let mutable changed = true

            while changed do
                let aliases =
                    program.FunctionApplications
                    |> List.fold
                        (fun (state: Set<FunctionId>) application ->
                            if state.Contains application.TemplateFunctionId then
                                Set.add application.FunctionId state
                            elif state.Contains application.FunctionId then
                                Set.add application.TemplateFunctionId state
                            else
                                state)
                        functions

                let next =
                    facts
                    |> Map.fold
                        (fun state functionId value ->
                            let direct, calls = fact value

                            if direct || calls |> List.exists functions.Contains then
                                Set.add functionId state
                            else
                                state)
                        aliases

                changed <- next <> functions
                functions <- next

            functions

        let panic =
            program.ImportedFunctions
            |> List.choose (fun function' ->
                if function'.MayPanic then
                    Some function'.FunctionId
                else
                    None)
            |> Set.ofList
            |> fun seed -> close seed (fun (direct, _, calls) -> direct, calls)

        let trap =
            program.ImportedFunctions
            |> List.choose (fun function' ->
                if function'.MayTrap then
                    Some function'.FunctionId
                else
                    None)
            |> Set.ofList
            |> fun seed -> close seed (fun (_, direct, calls) -> direct, calls)

        panic, trap

    let fingerprint program =
        ContentHash.ofString (sprintf "%A" program)

    let dump (VerifiedHir(_, program)) =
        let rec expression (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant number -> $"const.i32 {number}"
            | HirInt64Constant number -> $"const.i64 {number}"
            | HirUnsignedConstant number -> $"const.u {number}"
            | HirStringConstant bytes -> $"const.string {System.Convert.ToHexString bytes}"
            | HirBooleanConstant boolean -> $"const.bool {boolean.ToString().ToLowerInvariant()}"
            | HirUnitConstant -> "const.unit"
            | HirLocal local -> $"local#{LocalId.value local}"
            | HirFunctionAddress target -> $"function-address#{FunctionId.value target}"
            | HirClosedThunk(target, captures, resultType, failureType) ->
                let fields =
                    captures
                    |> List.map (fun (field, capture) -> $"field#{FieldId.value field}=({expression capture})")
                    |> String.concat ", "

                let failure =
                    failureType |> Option.map (TypeId.value >> string) |> Option.defaultValue "none"

                $"closed-thunk#{FunctionId.value target} result#{TypeId.value resultType} failure#{failure} {{{fields}}}"
            | HirCallableCall(callable, failureType, _, arguments) ->
                let failure =
                    failureType |> Option.map (TypeId.value >> string) |> Option.defaultValue "none"

                let values = arguments |> List.map expression |> String.concat ", "
                $"callable-call failure#{failure} ({expression callable}) ({values})"
            | HirAtomicOperation(operation, _, operands) ->
                let rendered = operands |> List.map expression |> String.concat ", "
                $"atomic.{operation} ({rendered})"
            | HirStructuredCallbackScope(target, operands) ->
                let rendered = operands |> List.map expression |> String.concat ", "
                $"structured-callback-scope#{FunctionId.value target} ({rendered})"
            | HirTransfer(retires, disarm, value) ->
                let marker = if retires then "!" else ""

                let cleanup =
                    disarm
                    |> Option.map (CleanupId.value >> string >> (+) "#")
                    |> Option.defaultValue ""

                $"transfer{marker}{cleanup} ({expression value})"
            | HirPass(index, mode, retires, disarm, value) ->
                let marker = if retires then "!" else ""

                let cleanup =
                    disarm
                    |> Option.map (CleanupId.value >> string >> (+) "#")
                    |> Option.defaultValue ""

                $"arg{index}:{mode.ToString().ToLowerInvariant()}{marker}{cleanup} ({expression value})"
            | HirCall(target, _, failure, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                let edge = if failure.IsSome then " fails" else ""
                $"call{edge} func#{FunctionId.value target}({rendered})"
            | HirBoxCreate(_, _, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                $"box.create({rendered})"
            | HirListReserve(receiver, additional, _) -> $"list.reserve({expression receiver}, {expression additional})"
            | HirListAdd(_, receiver, value, _, _, _, _) -> $"list.add({expression receiver}, {expression value})"
            | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                $"small-list.set({expression receiver}, {expression index}, {expression value})"
            | HirInterfaceCall(subject, interfaceId, target, failureType, failure, arguments, _) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                let edge = if failure.IsSome then " fails" else ""
                $"interface{edge} type#{TypeId.value subject} interface#{InterfaceId.value interfaceId} func#{FunctionId.value target}({rendered})"
            | HirOpaquePack(implementer, value) -> $"opaque type#{TypeId.value implementer} ({expression value})"
            | HirErasedPack(implementer, interfaceId, value) ->
                $"erase type#{TypeId.value implementer} interface#{InterfaceId.value interfaceId} ({expression value})"
            | HirUnary(_, operand) -> $"neg ({expression operand})"
            | HirFixedArray values ->
                let rendered = values |> List.map expression |> String.concat ", "
                $"array [{rendered}]"
            | HirFixedArrayRepeat(value, length) -> $"array.repeat {length} ({expression value})"
            | HirBinary(left, operation, right) -> $"{operation} ({expression left}) ({expression right})"
            | HirProduct(typeId, fields) ->
                let rendered =
                    fields
                    |> List.map (fun (field, value) -> $"field#{FieldId.value field}: {expression value}")
                    |> String.concat ", "

                $"type#{TypeId.value typeId} {{ {rendered} }}"
            | HirField(receiver, field) -> $"({expression receiver}).field#{FieldId.value field}"
            | HirSumCase(typeId, caseId, payload) ->
                let rendered = payload |> List.map expression |> String.concat ", "
                $"type#{TypeId.value typeId}.case#{CaseId.value caseId}({rendered})"
            | HirMatch(subject, _, arms, _) -> $"match {expression subject} {{ {arms.Length} arms }}"
            | HirIs(subject, _, pattern, _) -> $"is ({expression subject}) {pattern}"
            | HirFail(_, value, _, _) -> $"fail ({expression value})"
            | HirCatch(value, _, handler, _) -> $"catch ({expression value}) ({expression handler})"
            | HirAttempt(value, _, _, _, _) -> $"attempt ({expression value})"
            | HirTryResult(value, _, _, _, _, _, _, _) -> $"try ({expression value})"
            | HirAwait(_, value) -> $"await ({expression value})"
            | HirPanic -> "panic"
            | HirTrap -> "trap"

        let rec statement indent (value: HirStatement) =
            let prefix = String.replicate indent "  "

            match value with
            | HirLocalDeclaration(local, _, value, _) -> $"{prefix}local#{LocalId.value local} = {expression value}\n"
            | HirAssignment(local, value, _) -> $"{prefix}local#{LocalId.value local} <- {expression value}\n"
            | HirFieldAssignment(target, value, _) -> $"{prefix}{expression target} <- {expression value}\n"
            | HirExpressionStatement(value, _) -> $"{prefix}{expression value}\n"
            | HirReturn(_, value, _) -> $"{prefix}return {expression value}\n"
            | HirIf(condition, whenTrue, whenFalse, _) ->
                let trueText = whenTrue |> List.map (statement (indent + 1)) |> String.concat ""
                let falseText = whenFalse |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}if {expression condition}\n{trueText}{prefix}else\n{falseText}"
            | HirWhile(condition, body, _) ->
                let bodyText = body |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}while {expression condition}\n{bodyText}"
            | HirLoop(body, _) ->
                let bodyText = body |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}loop\n{bodyText}"
            | HirAwaitFor(body, _) ->
                let bodyText = body |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}await-for\n{bodyText}"
            | HirBreak _ -> $"{prefix}break\n"
            | HirContinue _ -> $"{prefix}continue\n"
            | HirDefer(cleanupId, target, captures, _) ->
                let captureText =
                    captures
                    |> List.map (fun (local, mode, _, cleanup) ->
                        let cleanupText =
                            cleanup
                            |> Option.map (CleanupId.value >> string >> (+) "#")
                            |> Option.defaultValue ""

                        $"local#{LocalId.value local}:{mode}{cleanupText}")
                    |> String.concat ","

                $"{prefix}defer#{CleanupId.value cleanupId} func#{FunctionId.value target}({captureText})\n"
            | HirUse(cleanupId, local, target, value, _) ->
                let targetText =
                    match target with
                    | StaticCleanupTarget target -> $"func#{FunctionId.value target}"
                    | CallableEnvironmentCleanupTarget typeId -> $"callable-type#{TypeId.value typeId}"

                $"{prefix}use#{CleanupId.value cleanupId} local#{LocalId.value local} {targetText} = {expression value}\n"
            | HirBlock(body, _) -> body |> List.map (statement indent) |> String.concat ""

        program.Bodies
        |> List.map (fun body ->
            let bodyText = body.Statements |> List.map (statement 1) |> String.concat ""
            $"hir body#{BodyId.value body.BodyId} func#{FunctionId.value body.FunctionId}\n{bodyText}")
        |> String.concat ""
