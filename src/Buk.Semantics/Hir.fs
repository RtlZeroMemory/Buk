namespace Buk.Semantics

open Buk.Base

type HirUnaryOperator =
    | HirNegate
    | HirUSizeFromU8
    | HirBoxGet
    | HirBoxGetMut
    | HirSpanCount
    | HirMutableSpanCount
    | HirMutableSpanAsSpan
    | HirSpanIter
    | HirMutableSpanIter
    | HirMutableSpanMut
    | HirSpanNext
    | HirMutableSpanNext
    | HirListCount
    | HirListCapacity
    | HirListIsEmpty
    | HirListAsSpan
    | HirListAsMutableSpan
    | HirListIntoIter
    | HirListNext

type HirFailureConversion =
    | HirFailureIdentity
    | HirFailureFrom of FunctionId

type HirCallFailure =
    | HirPropagate of HirFailureConversion
    | HirCapture

type HirBinaryOperator =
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
    | HirSpanGetChecked
    | HirMutableSpanGetChecked
    | HirMutableSpanGetMutChecked
    | HirListGetChecked
    | HirListAddReserved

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
    | HirUnsignedConstant of uint64
    | HirBooleanConstant of bool
    | HirUnitConstant
    | HirLocal of LocalId
    | HirTransfer of bool * CleanupId option * HirExpression
    | HirPass of int * PassingMode * bool * CleanupId option * HirExpression
    | HirCall of FunctionId * TypeId option * HirCallFailure option * HirExpression list
    | HirBoxCreate of TypeId * HirCallFailure * HirExpression list
    | HirInterfaceCall of TypeId * InterfaceId * FunctionId * TypeId option * HirCallFailure option * HirExpression list
    | HirOpaquePack of TypeId * HirExpression
    | HirErasedPack of TypeId * InterfaceId * HirExpression
    | HirUnary of HirUnaryOperator * HirExpression
    | HirBinary of HirExpression * HirBinaryOperator * HirExpression
    | HirProduct of TypeId * (FieldId * HirExpression) list
    | HirField of HirExpression * FieldId
    | HirSumCase of TypeId * CaseId * HirExpression list
    | HirMatch of HirExpression * LocalId * HirMatchArm list * LocalId
    | HirIs of HirExpression * LocalId * HirPattern * LocalId
    | HirFail of LocalId * HirExpression * TypeId * HirCallFailure
    | HirCatch of HirExpression * LocalId * HirExpression * LocalId
    | HirAttempt of HirExpression * CaseId * CaseId * LocalId * LocalId
    | HirTryResult of HirExpression * CaseId * FieldId * CaseId * FieldId * LocalId * TypeId * HirCallFailure
    | HirPanic
    | HirTrap

and HirExpression =
    { Kind: HirExpressionKind
      Type: TypeId
      Origin: TextRange }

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
    | HirUse of CleanupId * LocalId * FunctionId * HirExpression * TextRange
    | HirBlock of HirStatement list * TextRange

type HirParameter =
    { LocalId: LocalId
      IsUsing: bool
      Mode: PassingMode
      Type: TypeId
      Origin: TextRange }

type HirBody =
    { BodyId: BodyId
      FunctionId: FunctionId
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      Pure: bool
      NoAlloc: bool
      Relations: RelationDescriptor
      Parameters: HirParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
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
    | HirOpaque of TypeId
    | HirErasedInterface of InterfaceId
    | HirBox of TypeId
    | HirView of TypeId
    | HirMutView of TypeId
    | HirSpan of TypeId
    | HirMutableSpan of TypeId
    | HirList of TypeId

type HirCaseDefinition =
    { CaseId: CaseId
      Name: string
      Fields: HirFieldDefinition list }

type HirTypeDefinition =
    { TypeId: TypeId
      Name: string
      Kind: HirTypeKind
      MoveOnlyRoot: bool
      MustDropRoot: bool
      Fields: HirFieldDefinition list
      Cases: HirCaseDefinition list }

type HirGenericParameter = { TypeId: TypeId }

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
      Parameters: HirGenericParameter list }

type HirFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      Arguments: TypeId list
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
      ParameterUsings: bool list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NoPanic: bool
      NoTrap: bool
      Relations: RelationDescriptor
      RelationApplications: AssociatedRelationApplication list
      HasDefault: bool }

type HirInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      FailureConversion: bool
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list
      AssociatedTypes: (TypeId * TypeId option) list
      AssociatedConsts: (TypeId * HirExpression option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: HirInterfaceMethod list }

type HirConformance =
    { ConformanceId: ConformanceId
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: TypeId list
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
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      ParameterUsings: bool list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      NoAlloc: bool
      MayPanic: bool
      MayTrap: bool
      Relations: RelationDescriptor }

type HirProgram =
    { ModuleName: string
      MainFunctionId: FunctionId
      Types: HirTypeDefinition list
      TypeTemplates: HirTypeTemplate list
      TypeApplications: HirTypeApplication list
      FixedArrays: HirFixedArray list
      FunctionTemplates: HirFunctionTemplate list
      FunctionApplications: HirFunctionApplication list
      ImportedFunctions: HirImportedFunction list
      Interfaces: HirInterface list
      Conformances: HirConformance list
      OpaqueInterfaces: HirOpaqueInterface list
      ErasedInterfaces: HirErasedInterface list
      Bodies: HirBody list }

type VerifiedHir = private VerifiedHir of HirProgram

[<RequireQualifiedAccess>]
module Hir =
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
            | BoundUnsignedConstant value -> HirUnsignedConstant value
            | BoundBooleanConstant value -> HirBooleanConstant value
            | BoundUnitConstant -> HirUnitConstant
            | BoundLocal local -> HirLocal local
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
            | BoundBoxCreate(payloadType, failure, arguments) ->
                HirBoxCreate(payloadType, lowerCallFailure failure, arguments |> List.map lowerExpression)
            | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, arguments) ->
                HirInterfaceCall(
                    subject,
                    interfaceId,
                    target,
                    failureType,
                    failure |> Option.map lowerCallFailure,
                    arguments |> List.map lowerExpression
                )
            | BoundOpaquePack(implementer, value) -> HirOpaquePack(implementer, lowerExpression value)
            | BoundErasedPack(implementer, interfaceId, value) ->
                HirErasedPack(implementer, interfaceId, lowerExpression value)
            | BoundUnary(BoundNegate, operand) -> HirUnary(HirNegate, lowerExpression operand)
            | BoundUnary(BoundUSizeFromU8, operand) -> HirUnary(HirUSizeFromU8, lowerExpression operand)
            | BoundUnary(BoundBoxGet, operand) -> HirUnary(HirBoxGet, lowerExpression operand)
            | BoundUnary(BoundBoxGetMut, operand) -> HirUnary(HirBoxGetMut, lowerExpression operand)
            | BoundUnary(BoundSpanCount, operand) -> HirUnary(HirSpanCount, lowerExpression operand)
            | BoundUnary(BoundMutableSpanCount, operand) -> HirUnary(HirMutableSpanCount, lowerExpression operand)
            | BoundUnary(BoundMutableSpanAsSpan, operand) -> HirUnary(HirMutableSpanAsSpan, lowerExpression operand)
            | BoundUnary(BoundSpanIter, operand) -> HirUnary(HirSpanIter, lowerExpression operand)
            | BoundUnary(BoundMutableSpanIter, operand) -> HirUnary(HirMutableSpanIter, lowerExpression operand)
            | BoundUnary(BoundMutableSpanMut, operand) -> HirUnary(HirMutableSpanMut, lowerExpression operand)
            | BoundUnary(BoundSpanNext, operand) -> HirUnary(HirSpanNext, lowerExpression operand)
            | BoundUnary(BoundMutableSpanNext, operand) -> HirUnary(HirMutableSpanNext, lowerExpression operand)
            | BoundUnary(BoundListCount, operand) -> HirUnary(HirListCount, lowerExpression operand)
            | BoundUnary(BoundListCapacity, operand) -> HirUnary(HirListCapacity, lowerExpression operand)
            | BoundUnary(BoundListIsEmpty, operand) -> HirUnary(HirListIsEmpty, lowerExpression operand)
            | BoundUnary(BoundListAsSpan, operand) -> HirUnary(HirListAsSpan, lowerExpression operand)
            | BoundUnary(BoundListAsMutableSpan, operand) -> HirUnary(HirListAsMutableSpan, lowerExpression operand)
            | BoundUnary(BoundListIntoIter, operand) -> HirUnary(HirListIntoIter, lowerExpression operand)
            | BoundUnary(BoundListNext, operand) -> HirUnary(HirListNext, lowerExpression operand)
            | BoundBinary(left, operation, right) ->
                let operation =
                    match operation with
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
                    | BoundSpanGetChecked -> HirSpanGetChecked
                    | BoundMutableSpanGetChecked -> HirMutableSpanGetChecked
                    | BoundMutableSpanGetMutChecked -> HirMutableSpanGetMutChecked
                    | BoundListGetChecked -> HirListGetChecked
                    | BoundListAddReserved -> HirListAddReserved

                HirBinary(lowerExpression left, operation, lowerExpression right)
            | BoundProduct(typeId, fields) ->
                HirProduct(typeId, fields |> List.map (fun (field, value) -> field, lowerExpression value))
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
        | BoundBlock(body, origin) -> HirBlock(List.map lowerStatement body, origin)

    let private lowerTypeDefinition (definition: SemanticTypeDefinition) =
        { TypeId = definition.TypeId
          Name = definition.Name
          MoveOnlyRoot = definition.MoveOnlyRoot
          MustDropRoot = definition.MustDropRoot
          Kind =
            match definition.Kind with
            | StructType -> HirStruct
            | ViewStructType -> HirViewStruct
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
        let lowerBody (function': BoundFunction) =
            { BodyId = function'.BodyId
              FunctionId = function'.FunctionId
              OwnerTypeId = function'.OwnerTypeId
              HasReceiver = function'.HasReceiver
              IsCleanup = function'.IsCleanup
              Pure = function'.Pure
              NoAlloc = function'.NoAlloc
              Relations = function'.Relations
              Parameters =
                function'.Parameters
                |> List.map (fun parameter ->
                    { LocalId = parameter.LocalId
                      IsUsing = parameter.IsUsing
                      Mode = parameter.Mode
                      Type = parameter.Type
                      Origin = parameter.Origin })
              TakeFailureDispositions = function'.TakeFailureDispositions
              ResultType = function'.ResultType
              FailureType = function'.FailureType
              Statements = function'.Body.Statements |> List.map lowerStatement
              Origin = function'.Origin }

        { ModuleName = program.Module.Name
          MainFunctionId = program.Main.FunctionId
          Types = program.Module.Types |> List.map lowerTypeDefinition
          TypeTemplates =
            program.Module.TypeTemplates
            |> List.map (fun template ->
                { Definition = lowerTypeDefinition template.Definition
                  Parameters = template.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId }) })
          TypeApplications =
            program.Module.TypeApplications
            |> List.map (fun application ->
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments
                  FieldIds = application.FieldIds
                  CaseIds = application.CaseIds
                  Concrete = application.Concrete })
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
                  Parameters = template.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId }) })
          FunctionApplications =
            program.Module.FunctionApplications
            |> List.map (fun application ->
                { FunctionId = application.FunctionId
                  BodyId = application.BodyId
                  TemplateFunctionId = application.TemplateFunctionId
                  Arguments = application.Arguments
                  LocalIds = application.LocalIds
                  Concrete = application.Concrete })
          ImportedFunctions =
            program.Module.ImportedFunctions
            |> List.map (fun import ->
                { FunctionId = import.FunctionId
                  Name = import.Name
                  LinkName = import.LinkName
                  OwnerTypeId = import.OwnerTypeId
                  IsCleanup = import.IsCleanup
                  HasReceiver = import.HasReceiver
                  ParameterUsings = import.ParameterUsings
                  ParameterModes = import.ParameterModes
                  ParameterTypes = import.ParameterTypes
                  TakeFailureDispositions = import.TakeFailureDispositions
                  ResultType = import.ResultType
                  FailureType = import.FailureType
                  NoAlloc = import.NoAlloc
                  MayPanic = import.MayPanic
                  MayTrap = import.MayTrap
                  Relations = import.Relations })
          Interfaces =
            program.Module.Interfaces
            |> List.map (fun interface' ->
                { InterfaceId = interface'.InterfaceId
                  SelfTypeId = interface'.SelfTypeId
                  FailureConversion = interface'.Name = "From" && interface'.Parameters.Length = 1
                  Parameters =
                    interface'.Parameters
                    |> List.map (fun parameter -> { TypeId = parameter.TypeId })
                  Constraints =
                    interface'.Constraints
                    |> List.map (fun constraint' ->
                        { Subject = constraint'.Subject
                          InterfaceId = constraint'.InterfaceId
                          Arguments = constraint'.Arguments })
                  AssociatedTypes =
                    interface'.AssociatedTypes
                    |> List.map (fun (_, identity, defaultType) -> identity, defaultType)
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
                            |> List.map (fun parameter -> { TypeId = parameter.TypeId })
                          ParameterNames = method'.ParameterNames
                          ParameterUsings = method'.ParameterUsings
                          ParameterModes = method'.ParameterModes
                          ParameterTypes = method'.ParameterTypes
                          TakeFailureDispositions = method'.TakeFailureDispositions
                          ResultType = method'.ResultType
                          FailureType = method'.FailureType
                          Pure = method'.Pure
                          NoAlloc = method'.NoAlloc
                          NoPanic = method'.NoPanic
                          NoTrap = method'.NoTrap
                          Relations = method'.Relations
                          RelationApplications = method'.RelationApplications
                          HasDefault = method'.HasDefault }) })
          Conformances =
            program.Module.Conformances
            |> List.map (fun conformance ->
                { ConformanceId = conformance.ConformanceId
                  TargetTypeId = conformance.TargetTypeId
                  InterfaceId = conformance.InterfaceId
                  InterfaceArguments = conformance.InterfaceArguments
                  AssociatedTypes = conformance.AssociatedTypes |> List.map snd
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
          Bodies = program.Module.Functions |> List.map lowerBody }

    let createUnchecked moduleName main types bodies =
        { ModuleName = moduleName
          MainFunctionId = main
          Types = types
          TypeTemplates = []
          TypeApplications = []
          FixedArrays = []
          FunctionTemplates = []
          FunctionApplications = []
          ImportedFunctions = []
          Interfaces = []
          Conformances = []
          OpaqueInterfaces = []
          ErasedInterfaces = []
          Bodies = bodies }

    let private verifyCore requireExecutableEntry (builtins: BuiltinTypes) program =
        let allBodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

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

        let fixedArrays =
            program.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            program.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let validApplicationMetadata =
            let validMapping expected mappings =
                List.length mappings = List.length expected
                && (mappings |> List.map fst |> Set.ofList) = (expected |> Set.ofList)
                && (mappings |> List.map snd |> Set.ofList |> Set.count) = List.length mappings

            templates.Count = program.TypeTemplates.Length
            && applications.Count = program.TypeApplications.Length
            && applicationsByKey.Count = program.TypeApplications.Length
            && (program.TypeApplications
                |> List.forall (fun application ->
                    match Map.tryFind application.TemplateTypeId templates with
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
                        ->
                        application.Arguments.Length = 1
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

        let substitute (substitution: Map<TypeId, TypeId>) (root: TypeId) =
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

                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | None, None -> resolved[typeId] <- typeId
                    | None, Some array ->
                        let element = value array.ElementTypeId

                        resolved[typeId] <-
                            Map.tryFind (element, array.Length) fixedArraysByKey
                            |> Option.defaultValue typeId
                    | Some application, _ ->
                        let arguments = application.Arguments |> List.map value

                        resolved[typeId] <-
                            applicationsByKey
                            |> Map.tryFind (application.TemplateTypeId, arguments)
                            |> Option.map _.TypeId
                            |> Option.defaultValue typeId
                | None when active.Add typeId ->
                    pending.Push(typeId, true)

                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | Some application, _ ->
                        application.Arguments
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
                    if application.TemplateTypeId = builtins.Box then
                        Some("Box", HirBox application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.View then
                        Some("View", HirView application.Arguments.Head, false)
                    elif application.TemplateTypeId = builtins.MutView then
                        Some("MutView", HirMutView application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.Span then
                        Some("Span", HirSpan application.Arguments.Head, false)
                    elif application.TemplateTypeId = builtins.MutableSpan then
                        Some("MutableSpan", HirMutableSpan application.Arguments.Head, true)
                    elif application.TemplateTypeId = builtins.List then
                        Some("List", HirList application.Arguments.Head, true)
                    else
                        None

                if builtin.IsSome && application.Arguments.Length = 1 then
                    let name, kind, moveOnly = builtin.Value

                    Some
                        { TypeId = application.TypeId
                          Name = name
                          Kind = kind
                          MoveOnlyRoot = moveOnly
                          MustDropRoot = false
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

                        { template.Definition with
                            TypeId = application.TypeId
                            Fields = template.Definition.Fields |> List.map lowerField
                            Cases =
                                template.Definition.Cases
                                |> List.map (fun case ->
                                    { case with
                                        CaseId = caseIds[case.CaseId]
                                        Fields = case.Fields |> List.map lowerField }) }))

        let programTypes = program.Types @ materializedApplications

        let typeDefinitions =
            programTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rec carriesView visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    definition.Kind = HirViewStruct
                    || (match definition.Kind with
                        | HirView _
                        | HirMutView _
                        | HirSpan _
                        | HirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    true
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> carriesView (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length <> 0UL && carriesView (Set.add typeId visiting) array.ElementTypeId
                | None -> false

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

        let effectiveInterfaceMethod subject interfaceId target =
            Map.tryFind target interfaceMethods
            |> Option.bind (fun (owner, _, _) ->
                if owner <> interfaceId then
                    None
                else
                    program.Conformances
                    |> List.tryFind (fun conformance ->
                        conformance.TargetTypeId = subject && conformance.InterfaceId = interfaceId)
                    |> Option.bind (fun conformance ->
                        conformance.MethodBindings
                        |> List.tryFind (fst >> (=) target)
                        |> Option.bind (snd >> fun implementation -> Map.tryFind implementation implementationMethods)))

        let inferRelations final pinned directMethods (body: HirBody) =
            if not (carriesView Set.empty body.ResultType) then
                body
            else
                let offset = if body.HasReceiver then 1 else 0

                let mutable origins =
                    body.Parameters
                    |> List.indexed
                    |> List.map (fun (index, parameter) ->
                        let root =
                            if body.HasReceiver && index = 0 then
                                ReceiverRoot
                            else
                                ParameterRoot(index - offset)

                        parameter.LocalId, ({ Root = root; Path = [] }, parameter.Mode))
                    |> Map.ofList

                let rec origin (expression: HirExpression) =
                    match expression.Kind with
                    | HirLocal local -> Map.tryFind local origins
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value) -> origin value
                    | HirUnary((HirMutableSpanAsSpan | HirListAsSpan | HirListAsMutableSpan), value) -> origin value
                    | HirField(value, field) ->
                        origin value
                        |> Option.bind (fun (place, mode) ->
                            Map.tryFind field fieldNames
                            |> Option.map (fun name ->
                                let mode =
                                    match Map.tryFind expression.Type typeDefinitions with
                                    | Some { Kind = HirView _ }
                                    | Some { Kind = HirSpan _ } -> Look
                                    | _ -> mode

                                { place with
                                    Path = place.Path @ [ name ] },
                                mode))
                    | HirCall(targetFunction, _, _, arguments) ->
                        match Map.tryFind expression.Type typeDefinitions with
                        | Some definition when definition.Kind = HirViewStruct ->
                            Map.tryFind targetFunction directMethods
                            |> Option.bind (fun (hasReceiver, relations) -> callOrigin hasReceiver relations arguments)
                        | _ -> None
                    | HirInterfaceCall(subject, interfaceId, targetFunction, _, _, arguments) ->
                        match Map.tryFind expression.Type typeDefinitions with
                        | Some definition when definition.Kind = HirViewStruct ->
                            effectiveInterfaceMethod subject interfaceId targetFunction
                            |> Option.bind (fun (hasReceiver, relations) -> callOrigin hasReceiver relations arguments)
                        | _ -> None
                    | _ -> None

                and callOrigin hasReceiver relations arguments =
                    let source =
                        RelationDescriptor.relations relations
                        |> List.choose (function
                            | SharedBorrow({ Root = ResultRoot; Path = [] }, [ source ]) -> Some source
                            | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, source) -> Some source
                            | _ -> None)

                    match source with
                    | [ boundary ] ->
                        let index =
                            match boundary.Root with
                            | ReceiverRoot when hasReceiver -> Some 0
                            | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                            | _ -> None

                        index
                        |> Option.bind (fun index -> List.tryItem index arguments)
                        |> Option.bind origin
                        |> Option.map (fun (place, mode) ->
                            { place with
                                Path = place.Path @ boundary.Path },
                            mode)
                    | _ -> None

                let mutable ownedLocals = Set.empty
                let mutable deferredLocals = Set.empty

                let rec independent (expression: HirExpression) =
                    match expression.Kind with
                    | HirInt32Constant _
                    | HirUnsignedConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant -> true
                    | HirUnary((HirSpanCount | HirMutableSpanCount | HirListCount | HirListCapacity | HirListIsEmpty), _) ->
                        true
                    | HirLocal local -> Set.contains local ownedLocals
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value) -> independent value
                    | HirBinary(left, _, right) -> independent left && independent right
                    | HirProduct(_, fields) -> fields |> List.forall (snd >> independent)
                    | HirSumCase(_, _, values) -> values |> List.forall independent
                    | _ -> false

                let rec deferred (expression: HirExpression) =
                    match expression.Kind with
                    | HirCall _
                    | HirInterfaceCall _ -> true
                    | HirLocal local -> Set.contains local deferredLocals
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value) -> deferred value
                    | _ -> false

                let rec changesExpression (expression: HirExpression) =
                    match expression.Kind with
                    | HirPass(_, Change, _, _, _) -> true
                    | HirCall(_, _, _, values)
                    | HirBoxCreate(_, _, values)
                    | HirInterfaceCall(_, _, _, _, _, values)
                    | HirSumCase(_, _, values) -> values |> List.exists changesExpression
                    | HirTransfer(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _) -> changesExpression value
                    | HirBinary(left, _, right) -> changesExpression left || changesExpression right
                    | HirProduct(_, fields) -> fields |> List.exists (snd >> changesExpression)
                    | HirMatch(subject, _, arms, _) ->
                        changesExpression subject
                        || (arms
                            |> List.exists (fun arm ->
                                (arm.Condition |> Option.exists changesExpression)
                                || changesExpression arm.Value))
                    | HirIs(value, _, _, _)
                    | HirFail(_, value, _, _)
                    | HirAttempt(value, _, _, _, _)
                    | HirTryResult(value, _, _, _, _, _, _, _) -> changesExpression value
                    | HirCatch(value, _, handler, _) -> changesExpression value || changesExpression handler
                    | HirInt32Constant _
                    | HirUnsignedConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant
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
                        | HirBlock(body, _) -> changes body
                        | HirDefer(_, _, captures, _) -> captures |> List.exists (fun (_, mode, _, _) -> mode = Change)
                        | HirUse(_, _, _, value, _) -> changesExpression value
                        | HirBreak _
                        | HirContinue _ -> false)

                let mutable localFacts =
                    Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * PassingMode)) list>

                let mutable scalarOrigins = origins |> Map.map (fun _ source -> [ source ])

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
                    | HirUnsignedConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant
                    | HirLocal _ -> true, false
                    | HirPanic
                    | HirTrap -> false, false
                    | HirTransfer(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _)
                    | HirIs(value, _, _, _) -> outcome value
                    | HirBinary(left, _, right) -> strict [ left; right ]
                    | HirProduct(_, fields) -> fields |> List.map snd |> strict
                    | HirSumCase(_, _, values) -> strict values
                    | HirCall(_, _, failure, values) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || (success && failure.IsSome)
                    | HirInterfaceCall(_, _, _, _, failure, values) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || (success && failure.IsSome)
                    | HirBoxCreate(_, _, values) ->
                        let success, argumentFailure = strict values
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

                let rec scalarOrigin (expression: HirExpression) =
                    let nested value = scalarOrigin value

                    match expression.Kind with
                    | HirLocal local -> Map.tryFind local scalarOrigins
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value) -> nested value
                    | HirField(value, field) ->
                        nested value
                        |> Option.bind (fun sources ->
                            Map.tryFind field fieldNames
                            |> Option.map (fun name ->
                                sources
                                |> List.map (fun (source, mode) ->
                                    { source with
                                        Path = source.Path @ [ name ] },
                                    mode)))
                    | HirMatch(_, _, arms, _) ->
                        arms
                        |> List.filter armCanSucceed
                        |> List.map (fun arm -> scalarOrigin arm.Value)
                        |> List.fold (Option.map2 (@)) (Some [])
                        |> Option.map (List.distinct >> List.sort)
                    | HirCatch(value, _, handler, _) ->
                        let valueSuccess, valueFailure = outcome value

                        match valueSuccess, valueFailure with
                        | true, true ->
                            Option.map2 (@) (scalarOrigin value) (scalarOrigin handler)
                            |> Option.map (List.distinct >> List.sort)
                        | true, false -> scalarOrigin value
                        | false, true -> scalarOrigin handler
                        | false, false -> None
                    | _ -> origin expression |> Option.map List.singleton

                let projectFacts (path: string list) (values: (BoundaryPlace * (BoundaryPlace * PassingMode)) list) =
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
                    | HirCall(targetFunction, _, _, arguments) ->
                        Map.tryFind targetFunction directMethods
                        |> Option.bind (fun (hasReceiver, relations) ->
                            callFacts target hasReceiver relations arguments)
                    | HirInterfaceCall(subject, interfaceId, targetFunction, _, _, arguments) ->
                        effectiveInterfaceMethod subject interfaceId targetFunction
                        |> Option.bind (fun (hasReceiver, relations) ->
                            callFacts target hasReceiver relations arguments)
                    | _ ->
                        match origin expression with
                        | Some source when carriesView Set.empty expression.Type -> Some [ target, source ]
                        | Some _ -> Some []
                        | None when independent expression -> Some []
                        | None -> compositeFacts target expression

                and compositeFacts target (expression: HirExpression) =
                    match expression.Kind with
                    | HirProduct(_, fields) ->
                        fields
                        |> List.fold
                            (fun state (field, value) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    Map.tryFind field fieldNames
                                    |> Option.bind (fun name ->
                                        facts
                                            { target with
                                                Path = target.Path @ [ name ] }
                                            value
                                        |> Option.map (fun nested -> accumulated @ nested))))
                            (Some [])
                    | HirSumCase(_, caseId, values) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            List.zip case.Fields values
                            |> List.fold
                                (fun state (field, value) ->
                                    state
                                    |> Option.bind (fun accumulated ->
                                        facts
                                            { target with
                                                Path = target.Path @ [ case.Name; field.Name ] }
                                            value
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
                                  Path = target.Path @ [ "Some" ] },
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
                                if carriesView Set.empty argument.Type then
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

                    let resultRelations =
                        RelationDescriptor.relations relations
                        |> List.choose (function
                            | Owned({ Root = ResultRoot } as result) -> Some(Choice1Of3 result)
                            | SharedBorrow(({ Root = ResultRoot } as result), sources) ->
                                Some(Choice2Of3(result, sources))
                            | ExclusiveBorrow(({ Root = ResultRoot } as result), source) ->
                                Some(Choice3Of3(result, source))
                            | _ -> None)

                    if resultRelations.IsEmpty then
                        None
                    else
                        resultRelations
                        |> List.fold
                            (fun state relation ->
                                state
                                |> Option.bind (fun accumulated ->
                                    let targetFor result =
                                        { target with
                                            Path = target.Path @ result.Path }

                                    match relation with
                                    | Choice1Of3 _ -> Some accumulated
                                    | Choice2Of3(result, sources) ->
                                        sources
                                        |> List.map boundaryOrigins
                                        |> List.fold
                                            (fun values source ->
                                                Option.map2
                                                    (fun current mapped ->
                                                        (mapped |> List.map (fun value -> targetFor result, value))
                                                        @ current)
                                                    values
                                                    source)
                                            (Some accumulated)
                                    | Choice3Of3(result, source) ->
                                        boundaryOrigins source
                                        |> Option.map (fun values ->
                                            (values |> List.map (fun value -> targetFor result, value)) @ accumulated)))
                            (Some [])

                let rec declarations statements =
                    statements
                    |> List.collect (function
                        | HirLocalDeclaration(local, false, value, _) -> [ local, value ]
                        | HirIf(_, yes, no, _) -> declarations yes @ declarations no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirBlock(body, _) -> declarations body
                        | _ -> [])

                let aliases = declarations body.Statements

                let rec expressions (expression: HirExpression) =
                    expression
                    :: (match expression.Kind with
                        | HirCall(_, _, _, values)
                        | HirBoxCreate(_, _, values)
                        | HirInterfaceCall(_, _, _, _, _, values)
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
                    (values: (BoundaryPlace * (BoundaryPlace * PassingMode)) list)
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
                                    addPatternFacts (path @ [ case.Name; field.Name ]) values pattern || changed)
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
                        | _ -> ()

                    for local, value in aliases do
                        if not (carriesView Set.empty value.Type) then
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
                            | None when independent value ->
                                ownedLocals <- Set.add local ownedLocals
                                changed <- true
                            | None when deferred value ->
                                deferredLocals <- Set.add local deferredLocals
                                changed <- true
                            | None -> ()

                if changed then
                    invalidInferredRelations <- true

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
                let declared = RelationDescriptor.relations body.Relations
                let result = { Root = ResultRoot; Path = [] }

                let resolved = returned |> List.map (facts result)

                if returned.IsEmpty then
                    body
                elif final && (resolved |> List.exists Option.isNone) then
                    invalidInferredRelations <- true
                    body
                elif resolved |> List.forall Option.isNone then
                    body
                else
                    let inferredFacts = resolved |> List.choose id |> List.collect id |> List.distinct

                    let rec boundaryType typeId path =
                        match path, Map.tryFind typeId typeDefinitions with
                        | [], _ -> Some typeId
                        | name :: rest, Some definition ->
                            match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                            | Some field -> boundaryType field.Type rest
                            | None ->
                                definition.Cases
                                |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                                |> Option.bind (fun case -> boundaryType case.Fields.Head.Type rest)
                        | _ -> None

                    let addressBacked target =
                        match target.Root with
                        | ResultRoot ->
                            boundaryType body.ResultType target.Path
                            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirView _
                                | HirMutView _
                                | HirSpan _
                                | HirMutableSpan _ -> true
                                | _ -> false)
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

                                        if sources |> List.forall (snd >> (=) Look) then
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
                                            && snd sources.Head = Change
                                            && not (changes body.Statements)
                                        then
                                            let source = fst sources.Head
                                            let borrow = ExclusiveBorrow(target, source) :: accumulated

                                            Some(
                                                if addressBacked target then
                                                    BackedBy(target, [ source ]) :: borrow
                                                else
                                                    borrow
                                            )
                                        else
                                            None))
                                (Some [])

                    let overlappingExclusiveSources relations =
                        let sources =
                            relations
                            |> List.choose (function
                                | ExclusiveBorrow(_, source) -> Some source
                                | _ -> None)

                        sources
                        |> List.indexed
                        |> List.exists (fun (index, left) ->
                            sources
                            |> List.skip (index + 1)
                            |> List.exists (fun right ->
                                left.Root = right.Root
                                && (let shared = min left.Path.Length right.Path.Length
                                    List.take shared left.Path = List.take shared right.Path)))

                    let inferred =
                        inferred
                        |> Option.bind (fun relations ->
                            if overlappingExclusiveSources relations then
                                None
                            else
                                Some relations)

                    match inferred with
                    | None ->
                        if final then
                            invalidInferredRelations <- true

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
                            RelationDescriptor.create relations
                            |> Result.toOption
                            |> Option.map (fun relations -> { body with Relations = relations })
                            |> Option.defaultValue body
                        else
                            if final && not covered then
                                invalidInferredRelations <- true

                            body

        let inferProgram final current =
            let directMethods = callableRelations current

            { current with
                Bodies =
                    current.Bodies
                    |> List.map (fun body ->
                        inferRelations final (Set.contains body.FunctionId pinnedFunctions) directMethods body)
                FunctionTemplates =
                    current.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                inferRelations
                                    final
                                    (Set.contains template.Body.FunctionId pinnedFunctions)
                                    directMethods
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

        program <- inferProgram true program

        let functionsById =
            program.Bodies @ (program.FunctionTemplates |> List.map _.Body)
            |> List.map (fun body -> body.FunctionId, body)
            |> Map.ofList

        let interfacesById =
            program.Interfaces
            |> List.map (fun interface' -> interface'.InterfaceId, interface')
            |> Map.ofList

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
                    | HirInterfaceCall(subject, interfaceId, target, _, _, arguments) ->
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
                            |> Option.map ((=) targetBody.Relations))
                        |> Option.defaultValue false
                    | _ -> false)

            let selected = conformance.AssociatedRelations |> Map.ofList

            let derive name =
                conformance.MethodBindings
                |> List.choose (fun (slot, target) ->
                    match Map.tryFind conformance.InterfaceId interfacesById, Map.tryFind target functionsById with
                    | Some interface', Some targetBody when authenticallyForwards targetBody ->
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
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedRelations = normalizeAssociatedRelations conformance }) }

        let allBodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let typeIdentities =
            (programTypes |> List.map _.TypeId)
            @ (program.FixedArrays |> List.map _.TypeId)
            @ (program.TypeTemplates |> List.map (fun template -> template.Definition.TypeId))
            @ (program.TypeTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (program.FunctionTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (program.Interfaces
               |> List.collect (fun interface' ->
                   interface'.SelfTypeId
                   :: ((interface'.Parameters |> List.map _.TypeId)
                       @ (interface'.AssociatedTypes |> List.map fst)
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))

        let opaqueTypeIdentities = program.OpaqueInterfaces |> List.map _.TypeId

        let userTypes =
            Set.union (typeIdentities |> Set.ofList) (opaqueTypeIdentities |> Set.ofList)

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

            let ownerParameters owner =
                let template = Map.tryFind owner applicationTemplates |> Option.defaultValue owner
                Map.tryFind template typeTemplateParameters |> Option.defaultValue Set.empty

            let rec deferredTargets statements =
                statements
                |> List.collect (function
                    | HirDefer(_, target, _, _) -> [ target ]
                    | HirIf(_, yes, no, _) -> deferredTargets yes @ deferredTargets no
                    | HirWhile(_, body, _)
                    | HirLoop(body, _)
                    | HirBlock(body, _) -> deferredTargets body
                    | _ -> [])

            let deferredParents =
                program.FunctionTemplates
                |> List.collect (fun template ->
                    deferredTargets template.Body.Statements
                    |> List.map (fun target -> target, (template.Parameters |> List.map _.TypeId |> Set.ofList)))
                |> Map.ofList

            let functionDeclarations =
                program.FunctionTemplates
                |> List.collect (fun template ->
                    let inherited =
                        (if template.Body.IsCleanup then
                             template.Body.OwnerTypeId
                             |> Option.map ownerParameters
                             |> Option.defaultValue Set.empty
                         else
                             Set.empty)
                        |> Set.union (
                            Map.tryFind template.Body.FunctionId deferredParents
                            |> Option.defaultValue Set.empty
                        )

                    template.Parameters
                    |> List.map _.TypeId
                    |> List.filter (fun parameter -> not (inherited.Contains parameter)))

            let genericDeclarations =
                (program.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ functionDeclarations
                @ (program.Interfaces
                   |> List.collect (fun interface' ->
                       (interface'.Parameters |> List.map _.TypeId)
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))

            programTypes.Length
            + program.FixedArrays.Length
            + program.TypeTemplates.Length
            + genericDeclarations.Length
            + (program.Interfaces
               |> List.sumBy (fun interface' -> 1 + interface'.AssociatedTypes.Length))
            + opaqueTypeIdentities.Length

        let declaredTypeNames =
            (program.Types |> List.map _.Name)
            @ (program.TypeTemplates |> List.map _.Definition.Name)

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

        let rec validBoundaryPath typeId path =
            match path, boundaryDefinition typeId with
            | [], _ -> true
            | name :: rest, Some definition ->
                match definition.Kind with
                | HirStruct
                | HirViewStruct ->
                    definition.Fields
                    |> List.tryFind (fun field -> field.Name = name)
                    |> Option.exists (fun field -> validBoundaryPath field.Type rest)
                | HirUnion
                | HirEnum ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.Name = name)
                    |> Option.exists (fun case ->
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
                | HirList _ -> true
                | HirOpaque _ -> false
                | _ -> false)

        let rec isMustDrop visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length <> 0UL && isMustDrop (Set.add typeId visiting) array.ElementTypeId
                | None -> false
                | Some definition ->
                    definition.MustDropRoot
                    || ((definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> isMustDrop (Set.add typeId visiting) field.Type))

        let validResultApplication typeId =
            match Map.tryFind typeId applications with
            | None -> false
            | Some application ->
                match Map.tryFind application.TemplateTypeId templates with
                | Some template when
                    template.Definition.Name = "Result"
                    && template.Definition.Kind = HirUnion
                    && template.Definition.Fields.IsEmpty
                    && template.Parameters.Length = 2
                    ->
                    match
                        template.Definition.Cases |> List.tryFind (fun case -> case.Name = "Ok"),
                        template.Definition.Cases |> List.tryFind (fun case -> case.Name = "Err")
                    with
                    | Some ok, Some error ->
                        ok.Fields.Length = 1
                        && error.Fields.Length = 1
                        && ok.Fields.Head.Type = template.Parameters[0].TypeId
                        && error.Fields.Head.Type = template.Parameters[1].TypeId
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
            || type' = builtins.U8
            || type' = builtins.USize
            || type' = builtins.Bool
            || type' = builtins.Unit
            || type' = builtins.Allocator
            || type' = builtins.AllocError
            || userTypes.Contains type'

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

        let rec containsInterfaceSelf selfType visiting typeId =
            if typeId = selfType then
                true
            elif Set.contains typeId visiting then
                false
            else
                Map.tryFind typeId applications
                |> Option.exists (fun application ->
                    application.Arguments
                    |> List.exists (containsInterfaceSelf selfType (Set.add typeId visiting)))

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
                                || containsInterfaceSelf interface'.SelfTypeId Set.empty method'.ResultType
                                || (method'.ParameterTypes.Tail
                                    |> List.exists (containsInterfaceSelf interface'.SelfTypeId Set.empty))))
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
                | HirInterfaceCall(_, _, _, _, _, values)
                | HirSumCase(_, _, values) -> values |> List.forall argument
                | HirTransfer(_, _, operand)
                | HirPass(_, _, _, _, operand)
                | HirUnary(_, operand)
                | HirField(operand, _)
                | HirIs(operand, _, _, _) -> nested operand
                | HirBinary(left, _, right) -> nested left && nested right
                | HirProduct(_, fields) -> fields |> List.forall (snd >> nested)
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
            | HirInterfaceCall(_, _, _, _, _, values)
            | HirSumCase(_, _, values) -> many values
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _) -> opaquePacks nested
            | HirBinary(left, _, right) -> opaquePacks left @ opaquePacks right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> opaquePacks)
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

        let rec containsHidden visiting typeId =
            hiddenIds.Contains typeId
            || (not (Set.contains typeId visiting)
                && (Map.tryFind typeId applications
                    |> Option.exists (fun application ->
                        application.Arguments |> List.exists (containsHidden (Set.add typeId visiting)))))

        let invalidHiddenInterfaceMetadata =
            (program.Interfaces
             |> List.exists (fun interface' ->
                 (interface'.Constraints
                  |> List.exists (fun constraint' ->
                      containsHidden Set.empty constraint'.Subject
                      || (constraint'.Arguments |> List.exists (containsHidden Set.empty))))
                 || (interface'.AssociatedTypes
                     |> List.exists (snd >> Option.exists (containsHidden Set.empty)))
                 || (interface'.AssociatedConsts
                     |> List.exists (fun (typeId, value) ->
                         containsHidden Set.empty typeId
                         || (value
                             |> Option.exists (fun expression -> containsHidden Set.empty expression.Type))))
                 || (interface'.Methods
                     |> List.exists (fun method' ->
                         (method'.ParameterTypes |> List.exists (containsHidden Set.empty))
                         || containsHidden Set.empty method'.ResultType
                         || (method'.FailureType |> Option.exists (containsHidden Set.empty))))))
            || (program.Conformances
                |> List.exists (fun conformance ->
                    containsHidden Set.empty conformance.TargetTypeId
                    || (conformance.InterfaceArguments |> List.exists (containsHidden Set.empty))
                    || (conformance.AssociatedTypes |> List.exists (containsHidden Set.empty))
                    || (conformance.AssociatedConsts
                        |> List.exists (fun expression -> containsHidden Set.empty expression.Type))))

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

                            Some
                                { template.Body with
                                    FunctionId = application.FunctionId
                                    BodyId = application.BodyId
                                    OwnerTypeId = template.Body.OwnerTypeId |> Option.map (substitute substitution)
                                    Parameters =
                                        template.Body.Parameters
                                        |> List.map (fun parameter ->
                                            { parameter with
                                                Type = substitute substitution parameter.Type })
                                    TakeFailureDispositions =
                                        template.Body.TakeFailureDispositions
                                        |> List.map (fun (index, dispositions) ->
                                            index,
                                            dispositions
                                            |> List.map (function
                                                | Transferred typeId -> Transferred(substitute substitution typeId)
                                                | disposition -> disposition))
                                    ResultType = substitute substitution template.Body.ResultType
                                    FailureType = template.Body.FailureType |> Option.map (substitute substitution) }))

        let importedFunctionsById =
            program.ImportedFunctions
            |> List.map (fun imported -> imported.FunctionId, imported)
            |> Map.ofList

        let importedCleanup owner target =
            Map.tryFind target importedFunctionsById
            |> Option.exists (fun cleanup ->
                cleanup.IsCleanup
                && cleanup.OwnerTypeId = Some owner
                && cleanup.HasReceiver
                && cleanup.ParameterUsings = [ false ]
                && cleanup.ParameterModes = [ Take ]
                && cleanup.ParameterTypes = [ owner ]
                && cleanup.ResultType = builtins.Unit
                && cleanup.FailureType.IsNone
                && cleanup.NoAlloc
                && not cleanup.MayPanic
                && not cleanup.MayTrap)

        let rec cleanupBodySafe visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match effectiveBody functionId with
                | None ->
                    Map.tryFind functionId importedFunctionsById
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
                        | HirTransfer(_, _, nested)
                        | HirOpaquePack(_, nested)
                        | HirErasedPack(_, _, nested)
                        | HirPass(_, _, _, _, nested)
                        | HirField(nested, _)
                        | HirIs(nested, _, _, _) -> expressionSafe nested
                        | HirUnary _ -> false
                        | HirBinary(left, operation, right) ->
                            expressionSafe left
                            && expressionSafe right
                            && (match operation with
                                | HirDivide
                                | HirRemainder -> false
                                | _ -> true)
                        | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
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
                        | HirBlock(nested, _) -> List.forall statementSafe nested
                        | HirDefer(_, target, _, _) -> cleanupBodySafe visiting target
                        | HirUse(_, _, target, value, _) -> expressionSafe value && cleanupBodySafe visiting target
                        | _ -> true

                    body.Statements |> List.forall statementSafe

        let rec effectBodySafe visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match effectiveBody functionId with
                | None ->
                    Map.tryFind functionId importedFunctionsById
                    |> Option.exists (fun imported -> imported.NoAlloc)
                | Some body ->
                    let visiting = Set.add functionId visiting

                    let rec expressionSafe (expression: HirExpression) =
                        let many values = values |> List.forall expressionSafe

                        match expression.Kind with
                        | HirBoxCreate _ -> false
                        | HirCall(target, _, _, arguments) -> many arguments && effectBodySafe visiting target
                        | HirInterfaceCall(_, _, slot, _, _, arguments) ->
                            many arguments
                            && (Map.tryFind slot interfaceMethods
                                |> Option.exists (fun (_, _, method') -> method'.Pure && method'.NoAlloc))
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
                        | HirBlock(nested, _) -> List.forall statementSafe nested
                        | HirDefer(_, target, _, _) -> effectBodySafe visiting target
                        | HirUse(_, _, target, value, _) -> expressionSafe value && effectBodySafe visiting target
                        | _ -> true

                    body.Statements |> List.forall statementSafe

        let dispositionBodies =
            (allBodies |> List.map (fun body -> body.FunctionId, body))
            @ (program.FunctionApplications
               |> List.choose (fun application ->
                   effectiveBody application.FunctionId
                   |> Option.map (fun body -> body.FunctionId, body)))
            |> Map.ofList

        let rec dispositionCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.U8
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                | Some { Kind = HirBox _ }
                | Some { Kind = HirList _ } -> false
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.forall (fun field -> dispositionCopy (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]

                    array.Length = 0UL
                    || dispositionCopy (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        let interfaceTargets subject interfaceId slot =
            let targets exact =
                program.Conformances
                |> List.filter (fun conformance ->
                    conformance.InterfaceId = interfaceId
                    && (not exact || conformance.TargetTypeId = subject))
                |> List.choose (fun conformance ->
                    conformance.MethodBindings |> List.tryFind (fst >> (=) slot) |> Option.map snd)
                |> List.distinct

            match targets true with
            | [] -> targets false
            | exact -> exact

        let directTakenLocal (value: HirExpression) =
            match value.Kind with
            | HirPass(index, Take, true, _, { Kind = HirLocal local }) -> Some(index, local)
            | _ -> None

        let directDisposition target =
            match effectiveBody target with
            | Some body when body.FailureType.IsSome -> None
            | Some body when body.IsCleanup -> Some(Discharged target)
            | Some _ -> Some(Committed target)
            | None when
                Map.tryFind target importedFunctionsById
                |> Option.exists (fun imported ->
                    imported.OwnerTypeId
                    |> Option.exists (fun owner -> importedCleanup owner target))
                ->
                Some(Discharged target)
            | None when
                Map.tryFind target importedFunctionsById
                |> Option.exists (fun imported -> not imported.IsCleanup && imported.FailureType.IsNone)
                ->
                Some(Committed target)
            | None -> None

        let analyzeDisposition (body: HirBody) parameterLocal =
            let rec analyzeExpression inFailurePayload (value: HirExpression) =
                let many values =
                    values
                    |> List.map (analyzeExpression inFailurePayload)
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)

                let call target values =
                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match directDisposition target with
                            | Some disposition -> Set.add disposition dispositions, dependencies
                            | None -> dispositions, Set.add (target, index) dependencies)
                        (many values)

                match value.Kind with
                | HirTransfer(true, _, { Kind = HirLocal local }) when local = parameterLocal ->
                    if inFailurePayload then
                        Set.singleton Returned, Set.empty
                    else
                        Set.empty, Set.empty
                | HirCall(target, _, _, values) -> call target values
                | HirInterfaceCall(subject, interfaceId, slot, _, _, values) ->
                    interfaceTargets subject interfaceId slot
                    |> List.map (fun target -> call target values)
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
                | HirSumCase(_, _, values) -> many values
                | HirMatch(subject, _, arms, _) ->
                    subject
                    :: (arms
                        |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                    |> many
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirAttempt(nested, _, _, _, _)
                | HirTryResult(nested, _, _, _, _, _, _, _) -> analyzeExpression inFailurePayload nested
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
                | HirBlock(nested, _) -> sequence nested
                | HirUse(_, _, target, value, _) ->
                    let dispositions, dependencies = analyzeExpression false value

                    if value.Kind = HirLocal parameterLocal then
                        Set.add (Discharged target) dispositions, dependencies
                    else
                        dispositions, dependencies
                | HirDefer(_, target, captures, _) when
                    captures
                    |> List.exists (fun (local, mode, _, _) -> local = parameterLocal && mode = Take)
                    ->
                    Set.singleton (Discharged target), Set.empty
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
                |> List.map (fun (index, parameter) -> (functionId, index), analyzeDisposition body parameter.LocalId))
            |> Map.ofList

        let mutable verifiedDispositionSummaries =
            program.ImportedFunctions
            |> List.collect (fun imported ->
                imported.TakeFailureDispositions
                |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
            |> List.fold
                (fun state (key, values) -> Map.add key values state)
                (dispositionAnalyses |> Map.map (fun _ (dispositions, _) -> dispositions))

        let mutable dispositionChanged = true

        while dispositionChanged do
            dispositionChanged <- false

            for KeyValue(key, (direct, dependencies)) in dispositionAnalyses do
                let resolved =
                    dependencies
                    |> Seq.fold
                        (fun state dependency ->
                            Map.tryFind dependency verifiedDispositionSummaries
                            |> Option.map (Set.union state)
                            |> Option.defaultValue state)
                        direct

                if Map.tryFind key verifiedDispositionSummaries <> Some resolved then
                    verifiedDispositionSummaries <- Map.add key resolved verifiedDispositionSummaries
                    dispositionChanged <- true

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

        let bodyUsings =
            (allBodies
             |> List.map (fun body -> body.FunctionId, (body.Parameters |> List.map _.IsUsing)))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.ParameterUsings))
            |> Map.ofList

        let bodyRelations =
            (allBodies |> List.map (fun body -> body.FunctionId, body.Relations))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.Relations))
            |> Map.ofList

        let bodyDispositions =
            (allBodies
             |> List.map (fun body -> body.FunctionId, body.TakeFailureDispositions))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.TakeFailureDispositions))
            |> Map.ofList

        let bodyReceivers =
            (allBodies |> List.map (fun body -> body.FunctionId, body.HasReceiver))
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

        let primitiveConst typeId (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant _ -> typeId = builtins.I32 && value.Type = typeId
            | HirUnsignedConstant number ->
                value.Type = typeId
                && ((typeId = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                    || typeId = builtins.USize)
            | HirBooleanConstant _ -> typeId = builtins.Bool && value.Type = typeId
            | HirUnitConstant -> typeId = builtins.Unit && value.Type = typeId
            | _ -> false

        let effectiveMethodRelations selected method' =
            RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
            |> Result.toOption

        let validRelationApplication (method': HirInterfaceMethod) application =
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
                    interface'.AssociatedRelations.Length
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
                    || (interface'.AssociatedConsts
                        |> List.exists (fun (typeId, value) ->
                            not (validType typeId) || value |> Option.exists (primitiveConst typeId >> not)))
                    || (interface'.Methods
                        |> List.exists (fun method' ->
                            not method'.Parameters.IsEmpty
                            || method'.HasDefault
                            || method'.ParameterNames.Length <> method'.ParameterTypes.Length
                            || method'.ParameterUsings.Length <> method'.ParameterTypes.Length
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
                                   |> List.exists (fun (_, values) ->
                                       values.IsEmpty
                                       || values <> (values |> List.distinct |> List.sort)
                                       || values
                                          |> List.exists (function
                                              | Returned -> false
                                              | Transferred typeId -> not (validType typeId)
                                              | Discharged target ->
                                                  directDisposition target <> Some(Discharged target)
                                              | Committed target ->
                                                  directDisposition target <> Some(Committed target))))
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
                            || (method'.NoPanic && not method'.NoAlloc)
                            || method'.NoPanic <> method'.NoTrap
                            || (List.zip method'.ParameterUsings method'.ParameterModes
                                |> List.exists (fun (using', mode) -> using' && mode <> Look))
                            || not (validType method'.ResultType)
                            || method'.ResultType = builtins.Allocator
                            || method'.FailureType
                               |> Option.exists (fun typeId ->
                                   not (validType typeId) || typeId = builtins.Allocator || isBox typeId)
                            || List.zip3 method'.ParameterTypes method'.ParameterUsings method'.ParameterModes
                               |> List.exists (fun (typeId, using', mode) ->
                                   (typeId = builtins.Allocator && (not using' || mode <> Look))
                                   || (isBox typeId && mode <> Take))
                            || (method'.ParameterTypes |> List.exists (validType >> not))))))
            || (program.Conformances
                |> List.exists (fun conformance ->
                    match Map.tryFind conformance.InterfaceId interfacesById with
                    | None -> true
                    | Some interface' ->
                        let slots = conformance.MethodBindings |> List.map fst

                        let substitution =
                            (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                            @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                        not (validType conformance.TargetTypeId)
                        || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                        || List.contains builtins.Allocator conformance.InterfaceArguments
                        || (conformance.InterfaceArguments |> List.exists (validType >> not))
                        || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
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
                        || (conformance.AssociatedConsts
                            |> List.exists (fun value ->
                                not (validType value.Type) || not (primitiveConst value.Type value)))
                        || (conformance.MethodBindings
                            |> List.exists (fun (slot, target) ->
                                match Map.tryFind slot interfaceMethods with
                                | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                    Map.tryFind target bodyUsings <> Some method'.ParameterUsings
                                    || Map.tryFind target bodyDispositions
                                       <> Some(
                                           method'.TakeFailureDispositions
                                           |> List.map (fun (index, values) ->
                                               index,
                                               values
                                               |> List.map (function
                                                   | Transferred typeId ->
                                                       Transferred(substitute substitution typeId)
                                                   | value -> value))
                                       )
                                    || (effectiveMethodRelations conformance.AssociatedRelations method'
                                        |> Option.bind (fun expected ->
                                            if
                                                method'.HasReceiver && Map.tryFind target bodyReceivers = Some false
                                            then
                                                RelationDescriptor.receiverAsFirstParameter expected
                                                |> Result.toOption
                                            else
                                                Some expected)
                                        |> Option.forall (fun expected ->
                                            Map.tryFind target bodyRelations
                                            |> Option.exists (RelationDescriptor.refines expected)
                                            |> not))
                                    || ((method'.Pure || method'.NoAlloc) && not (effectBodySafe Set.empty target))
                                    || ((method'.NoPanic || method'.NoTrap) && not (cleanupBodySafe Set.empty target))
                                    || Map.tryFind target bodySignatures
                                       <> Some(
                                           method'.ParameterModes,
                                           method'.ParameterTypes |> List.map (substitute substitution),
                                           substitute substitution method'.ResultType,
                                           method'.FailureType |> Option.map (substitute substitution)
                                       )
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
            | HirInterfaceCall(_, _, _, _, _, arguments) -> arguments |> List.collect expressionDefinitions
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _) -> expressionDefinitions operand
            | HirBinary(left, _, right) -> expressionDefinitions left @ expressionDefinitions right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> expressionDefinitions)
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

            let genericTypes =
                (program.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (program.FunctionTemplates
                   |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (program.Interfaces
                   |> List.collect (fun interface' ->
                       interface'.SelfTypeId
                       :: ((interface'.Parameters |> List.map _.TypeId)
                           @ (interface'.AssociatedTypes |> List.map fst)
                           @ (interface'.Methods
                              |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))
                |> Set.ofList

            let rec isConcrete visiting typeId =
                if genericTypes.Contains typeId then
                    false
                elif Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId applications with
                    | None -> true
                    | Some application -> application.Arguments |> List.forall (isConcrete (Set.add typeId visiting))

            let applicationLocals =
                program.FunctionApplications
                |> List.collect (fun value -> value.LocalIds |> List.map snd)

            let bodyLocals =
                allBodies
                |> List.collect (fun body ->
                    (body.Parameters |> List.map _.LocalId)
                    @ (body.Statements |> List.collect statementDefinitions))
                |> Set.ofList

            functionTemplates.Count = program.FunctionTemplates.Length
            && (program.FunctionApplications |> List.map _.FunctionId |> Set.ofList |> Set.count) = program.FunctionApplications.Length
            && (program.FunctionApplications |> List.map _.BodyId |> Set.ofList |> Set.count) = program.FunctionApplications.Length
            && (program.FunctionApplications
                |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
                |> Set.ofList
                |> Set.count) = program.FunctionApplications.Length
            && (applicationLocals |> Set.ofList |> Set.count) = applicationLocals.Length
            && (Set.intersect bodyLocals (applicationLocals |> Set.ofList) |> Set.isEmpty)
            && (program.FunctionApplications
                |> List.forall (fun application ->
                    match Map.tryFind application.TemplateFunctionId functionTemplates with
                    | None -> false
                    | Some template ->
                        let locals =
                            (template.Body.Parameters |> List.map _.LocalId)
                            @ (template.Body.Statements |> List.collect statementDefinitions)
                            |> Set.ofList

                        application.Arguments.Length = template.Parameters.Length
                        && not (List.contains builtins.Allocator application.Arguments)
                        && application.Concrete = (application.Arguments |> List.forall (isConcrete Set.empty))
                        && application.LocalIds.Length = locals.Count
                        && (application.LocalIds |> List.map fst |> Set.ofList) = locals
                        && (application.LocalIds |> List.map snd |> Set.ofList |> Set.count) = application.LocalIds.Length))

        let validImportedFunctions =
            program.ImportedFunctions
            |> List.forall (fun import ->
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
                && import.ParameterUsings.Length = import.ParameterModes.Length
                && import.ParameterModes.Length = import.ParameterTypes.Length
                && import.ParameterTypes |> List.forall validType
                && validType import.ResultType
                && import.FailureType |> Option.forall validType
                && (import.TakeFailureDispositions |> List.map fst) = requiredIndices
                && (import.TakeFailureDispositions
                    |> List.forall (fun (_, values) ->
                        not values.IsEmpty
                        && values = (values |> List.distinct |> List.sort)
                        && (values
                            |> List.forall (function
                                | Returned -> true
                                | Transferred typeId -> validType typeId
                                | Discharged target -> directDisposition target = Some(Discharged target)
                                | Committed target -> directDisposition target = Some(Committed target)))))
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

        let rec validTransferExpression allowTransfer (expression: HirExpression) =
            let all allow values =
                values |> List.forall (validTransferExpression allow)

            let rec containsTransfer (value: HirExpression) =
                let many values = values |> List.exists containsTransfer

                match value.Kind with
                | HirTransfer _
                | HirPass(_, Take, true, _, _) -> true
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _) -> containsTransfer nested
                | HirCall(_, _, _, values)
                | HirBoxCreate(_, _, values)
                | HirInterfaceCall(_, _, _, _, _, values)
                | HirSumCase(_, _, values) -> many values
                | HirBinary(left, _, right) -> containsTransfer left || containsTransfer right
                | HirProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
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
                | HirBoxCreate _
                | HirInterfaceCall _
                | HirMatch _
                | HirCatch _
                | HirAttempt _
                | HirTryResult _ -> true
                | HirBinary(_, (HirDivide | HirRemainder), _) -> true
                | HirTransfer(_, _, nested)
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _) -> mayExit nested
                | HirBinary(left, _, right) -> mayExit left || mayExit right
                | HirProduct(_, fields) -> fields |> List.exists (snd >> mayExit)
                | HirSumCase(_, _, values) -> many values
                | _ -> false

            let ordered (values: HirExpression list) =
                values
                |> List.mapi (fun index value ->
                    not (containsTransfer value)
                    || (values
                        |> List.mapi (fun otherIndex other -> otherIndex, other)
                        |> List.forall (fun (otherIndex, other) -> otherIndex = index || not (mayExit other))))
                |> List.forall id

            match expression.Kind with
            | HirTransfer(retires, cleanup, value) ->
                allowTransfer
                && not (dispositionCopy Set.empty expression.Type)
                && value.Type = expression.Type
                && (match retires, cleanup, value.Kind with
                    | true, _, HirLocal _ -> true
                    | false, None, _ -> true
                    | _ -> false)
                && validTransferExpression false value
            | HirOpaquePack(_, value) -> validTransferExpression allowTransfer value
            | HirErasedPack(_, _, value) -> validTransferExpression false value
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values) -> ordered values && all false values
            | HirSumCase(_, _, values) -> ordered values && all true values
            | HirUnary(HirListIntoIter, value) -> validTransferExpression true value
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _) -> validTransferExpression false value
            | HirBinary(left, _, right) -> validTransferExpression false left && validTransferExpression false right
            | HirProduct(_, fields) ->
                let values = fields |> List.map snd
                ordered values && List.forall (validTransferExpression true) values
            | HirMatch(subject, _, arms, _) ->
                validTransferExpression false subject
                && (arms
                    |> List.forall (fun arm ->
                        arm.Condition |> Option.forall (validTransferExpression false)
                        && validTransferExpression false arm.Value))
            | HirFail(_, value, _, _)
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _) -> validTransferExpression false value
            | HirCatch(value, _, handler, _) ->
                validTransferExpression false value && validTransferExpression false handler
            | _ -> true

        let rec validTransferStatement statement =
            match statement with
            | HirReturn(_, value, _) -> validTransferExpression true value
            | HirLocalDeclaration(_, _, value, _)
            | HirUse(_, _, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _) -> validTransferExpression false value
            | HirFieldAssignment(target, value, _) ->
                validTransferExpression false target && validTransferExpression false value
            | HirIf(condition, yes, no, _) ->
                validTransferExpression false condition
                && List.forall validTransferStatement yes
                && List.forall validTransferStatement no
            | HirWhile(condition, body, _) ->
                validTransferExpression false condition
                && List.forall validTransferStatement body
            | HirLoop(body, _)
            | HirBlock(body, _) -> List.forall validTransferStatement body
            | _ -> true

        let invalidTransferPlacement =
            allBodies
            |> List.exists (fun body -> body.Statements |> List.forall validTransferStatement |> not)

        let rec verifyPattern subjectType locals pattern =
            match pattern with
            | HirWildcard -> Ok locals
            | HirBinding local when not (Map.containsKey local locals) -> Ok(Map.add local (subjectType, false) locals)
            | HirInt32Pattern _ when subjectType = builtins.I32 -> Ok locals
            | HirInt32RangePattern(lower, upper, inclusive) when
                subjectType = builtins.I32 && (lower < upper || (inclusive && lower = upper))
                ->
                Ok locals
            | HirBooleanPattern _ when subjectType = builtins.Bool -> Ok locals
            | HirCasePattern(typeId, caseId, payload) when typeId = subjectType ->
                match Map.tryFind caseId cases with
                | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                    List.zip case.Fields payload
                    |> List.fold
                        (fun state (field, pattern) ->
                            state |> Result.bind (fun locals -> verifyPattern field.Type locals pattern))
                        (Ok locals)
                | _ -> Error "HIR013 invalid case pattern"
            | HirProductPattern(typeId, values) when typeId = subjectType ->
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    (definition.Kind = HirStruct || definition.Kind = HirViewStruct)
                    && definition.Fields.Length = values.Length
                    ->
                    List.zip definition.Fields values
                    |> List.fold
                        (fun state (field, (fieldId, pattern)) ->
                            if field.FieldId <> fieldId then
                                Error "HIR021 invalid product pattern field"
                            else
                                state |> Result.bind (fun locals -> verifyPattern field.Type locals pattern))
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
            | HirInterfaceCall(_, _, _, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
            | HirBoxCreate(_, HirCapture, arguments) -> builtins.AllocError :: many arguments
            | HirFail(_, value, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirTryResult(value, _, _, _, _, _, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _)
            | HirIs(operand, _, _, _) -> capturedFailures operand
            | HirBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | HirProduct(_, values) -> values |> List.collect (snd >> capturedFailures)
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

        let rec verifyExpression (locals: Map<LocalId, TypeId * bool>) (expression: HirExpression) =
            if not (validType expression.Type) then
                Error "HIR001 invalid or unsupported type identity"
            elif not (validOrigin expression.Origin) then
                Error "HIR002 invalid source origin"
            else
                match expression.Kind with
                | HirInt32Constant _ when expression.Type = builtins.I32 -> Ok()
                | HirUnsignedConstant number when
                    (expression.Type = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                    || expression.Type = builtins.USize
                    ->
                    Ok()
                | HirBooleanConstant _ when expression.Type = builtins.Bool -> Ok()
                | HirUnitConstant when expression.Type = builtins.Unit -> Ok()
                | HirPanic
                | HirTrap -> Ok()
                | HirLocal local when Map.tryFind local locals |> Option.exists (fst >> (=) expression.Type) -> Ok()
                | HirTransfer(retires, cleanup, operand) when operand.Type = expression.Type ->
                    match retires, cleanup, operand.Kind with
                    | true, _, HirLocal _ when not (dispositionCopy Set.empty expression.Type) ->
                        verifyExpression locals operand
                    | false, None, _ -> verifyExpression locals operand
                    | _ -> Error "HIR048 invalid storage transfer"
                | HirCall(target, failureType, failure, arguments) ->
                    match Map.tryFind target callSignatures with
                    | Some(parameterModes, parameterTypes, resultType, declaredFailure) when
                        resultType = expression.Type
                        && declaredFailure = failureType
                        && (match failureType, failure with
                            | None, None -> true
                            | Some source, Some(HirPropagate conversion) -> validSourceConversion source conversion
                            | Some _, Some HirCapture -> true
                            | _ -> false)
                        && parameterModes.Length = arguments.Length
                        && parameterTypes.Length = arguments.Length
                        ->
                        arguments
                        |> List.sortBy (fun argument ->
                            match argument.Kind with
                            | HirPass(index, _, _, _, _) -> index
                            | _ -> -1)
                        |> List.mapi (fun index argument ->
                            let expectedMode = parameterModes[index]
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
                                        | _ -> false))
                                && (mode <> Change
                                    || (match passed.Kind with
                                        | HirLocal local -> Map.tryFind local locals |> Option.exists snd
                                        | _ -> false))
                                ->
                                verifyExpression locals passed
                            | _ -> Error "HIR026 invalid call passing mode")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "HIR026 invalid call signature"
                | HirBoxCreate(payloadType, failure, arguments) ->
                    match Map.tryFind expression.Type typeDefinitions with
                    | Some definition when definition.Kind = HirBox payloadType && arguments.Length = 2 ->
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
                                && allocator.Type = builtins.Allocator
                                && selected.Type = builtins.Allocator
                                && (not retires
                                    || (match passed.Kind with
                                        | HirLocal _ -> true
                                        | _ -> false))
                                ->
                                verifyExpression locals passed
                                |> Result.bind (fun () -> verifyExpression locals selected)
                            | _ -> Error "HIR041 invalid Box.Create arguments"
                        | _ -> Error "HIR041 invalid Box.Create arguments"
                    | Some definition when definition.Kind = HirList payloadType && arguments.Length = 2 ->
                        let validFailure =
                            match failure with
                            | HirCapture -> true
                            | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion

                        match arguments with
                        | [ capacity; allocator ] when validFailure ->
                            match capacity.Kind, allocator.Kind with
                            | HirPass(0, Look, false, _, selectedCapacity),
                              HirPass(1, Look, false, _, selectedAllocator) when
                                capacity.Type = builtins.USize
                                && selectedCapacity.Type = builtins.USize
                                && allocator.Type = builtins.Allocator
                                && selectedAllocator.Type = builtins.Allocator
                                ->
                                verifyExpression locals selectedCapacity
                                |> Result.bind (fun () -> verifyExpression locals selectedAllocator)
                            | _ -> Error "HIR041 invalid List.Create arguments"
                        | _ -> Error "HIR041 invalid List.Create arguments"
                    | _ -> Error "HIR041 invalid Box.Create type"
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
                | HirInterfaceCall(subject, interfaceId, target, failureType, failure, arguments) when
                    validType subject
                    && (Map.tryFind subject opaqueByType
                        |> Option.forall (fun opaque -> opaque.InterfaceId = interfaceId))
                    && (Map.tryFind subject erasedByType
                        |> Option.forall (fun erased -> erased.InterfaceId = interfaceId))
                    ->
                    match Map.tryFind target interfaceMethods with
                    | Some(owner, interface', method') when owner = interfaceId ->
                        let substitution = Map.ofList [ interface'.SelfTypeId, subject ]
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
                                            | _ -> false))
                                    && (mode <> Change
                                        || (match passed.Kind with
                                            | HirLocal local -> Map.tryFind local locals |> Option.exists snd
                                            | _ -> false))
                                    ->
                                    verifyExpression locals passed
                                | _ -> Error "HIR024 invalid interface call passing mode")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok())
                    | _ -> Error "HIR024 invalid interface call signature"
                | HirUnary(HirNegate, operand) when expression.Type = builtins.I32 && operand.Type = builtins.I32 ->
                    verifyExpression locals operand
                | HirUnary(HirUSizeFromU8, operand) when expression.Type = builtins.USize && operand.Type = builtins.U8 ->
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
                | HirUnary(HirMutableSpanAsSpan, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirMutableSpan payload }, Some { Kind = HirSpan viewed } when payload = viewed ->
                        verifyExpression locals operand
                    | _ -> Error "HIR055 invalid MutableSpan.AsSpan"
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
                    | Some payload, Some result when
                        (match
                            result.Cases |> List.tryFind (fun case -> case.Name = "None"),
                            result.Cases |> List.tryFind (fun case -> case.Name = "Some")
                         with
                         | Some none, Some some ->
                             none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                         | _ -> false)
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR055 invalid Span iterator Next"
                | HirUnary((HirListCount | HirListCapacity | HirListIsEmpty as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = HirList _ } when
                        ((operation = HirListIsEmpty && expression.Type = builtins.Bool)
                         || (operation <> HirListIsEmpty && expression.Type = builtins.USize))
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
                    | _ -> Error "HIR056 invalid List span construction"
                | HirUnary(HirListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                    | Some { Kind = HirList payload }, Some { Kind = HirList result } when payload = result ->
                        verifyExpression locals operand
                    | _ -> Error "HIR056 invalid List.IntoIter"
                | HirUnary(HirListNext, operand) ->
                    let validOption payload =
                        Map.tryFind expression.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    match Map.tryFind operand.Type typeDefinitions, operand.Kind with
                    | Some { Kind = HirList payload }, HirLocal local when
                        Map.tryFind local locals |> Option.exists snd && validOption payload
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR056 invalid List iterator Next"
                | HirBinary(left, operation, right) when
                    operation = HirSpanGetChecked
                    || operation = HirMutableSpanGetChecked
                    || operation = HirMutableSpanGetMutChecked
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
                        | Some { Kind = HirMutableSpan payload }, HirMutableSpanGetMutChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = HirMutView payload)
                            |> Option.map _.TypeId
                        | _ -> None

                    let validOption payload =
                        Map.tryFind expression.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    match expectedPayload with
                    | Some payload when right.Type = builtins.USize && validOption payload ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR055 invalid Span checked access"
                | HirBinary(left, HirListAddReserved, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = HirList payload }, HirPass(0, Take, _, _, passed) when
                        right.Type = payload && passed.Type = payload && expression.Type = builtins.Unit
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals passed)
                    | _ -> Error "HIR056 invalid List.AddReserved"
                | HirBinary(left, operation, right) ->
                    let integer typeId =
                        typeId = builtins.I32 || typeId = builtins.U8 || typeId = builtins.USize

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
                        (definition.Kind = HirStruct || definition.Kind = HirViewStruct)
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
                | HirField(receiver, field) ->
                    let owner =
                        Map.tryFind receiver.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirStruct
                            | HirViewStruct -> Some receiver.Type
                            | HirView payload
                            | HirMutView payload -> Some payload
                            | _ -> None)

                    match owner, Map.tryFind field fields with
                    | Some projectedOwner, Some(fieldOwner, fieldType) when
                        fieldOwner = projectedOwner && fieldType = expression.Type
                        ->
                        verifyExpression locals receiver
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
                                        match condition.Kind with
                                        | HirIs(conditionSubject, conditionLocal, conditionPattern, resultLocal) when
                                            conditionLocal <> resultLocal
                                            && not (isBox conditionSubject.Type)
                                            && not (Map.containsKey conditionLocal armLocals)
                                            && not (Map.containsKey resultLocal armLocals)
                                            ->
                                            verifyExpression armLocals conditionSubject
                                            |> Result.bind (fun () ->
                                                verifyPattern conditionSubject.Type armLocals conditionPattern)
                                        | HirIs _ -> Error "HIR018 invalid match condition"
                                        | _ ->
                                            verifyExpression armLocals condition |> Result.map (fun () -> armLocals)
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
                | _ -> Error "HIR003 malformed expression"

        let rec verifyStatements
            (resultType: TypeId)
            (failureType: TypeId option)
            (locals: Map<LocalId, TypeId * bool>)
            (loopDepth: int)
            (statements: HirStatement list)
            =
            let rec validDeferExpression (expression: HirExpression) =
                (expression.Type = builtins.I32
                 || expression.Type = builtins.U8
                 || expression.Type = builtins.USize
                 || expression.Type = builtins.Bool)
                && (match expression.Kind with
                    | HirInt32Constant _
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
                | HirInterfaceCall(_, _, _, _, _, values)
                | HirSumCase(_, _, values) -> any values
                | HirTransfer(_, _, value)
                | HirOpaquePack(_, value)
                | HirErasedPack(_, _, value)
                | HirPass(_, _, _, _, value)
                | HirUnary(_, value)
                | HirField(value, _)
                | HirIs(value, _, _, _) -> containsLocal value
                | HirBinary(left, _, right) -> containsLocal left || containsLocal right
                | HirProduct(_, fields) -> fields |> List.exists (snd >> containsLocal)
                | HirMatch(subject, _, arms, _) ->
                    containsLocal subject
                    || (arms
                        |> List.exists (fun arm ->
                            (arm.Condition |> Option.exists containsLocal) || containsLocal arm.Value))
                | HirFail(_, value, _, _)
                | HirTryResult(value, _, _, _, _, _, _, _)
                | HirAttempt(value, _, _, _, _) -> containsLocal value
                | HirCatch(value, _, handler, _) -> containsLocal value || containsLocal handler
                | _ -> false

            let verifyCondition (condition: HirExpression) =
                match condition.Kind with
                | HirIs(subject, subjectLocal, pattern, resultLocal) when
                    condition.Type = builtins.Bool
                    && not (isBox subject.Type)
                    && subjectLocal <> resultLocal
                    && not (Map.containsKey subjectLocal locals)
                    && not (Map.containsKey resultLocal locals)
                    ->
                    verifyExpression locals subject
                    |> Result.bind (fun () -> verifyPattern subject.Type locals pattern)
                | _ -> verifyExpression locals condition |> Result.map (fun () -> locals)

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
                        && dispositionCopy Set.empty value.Type
                        && not (isBox value.Type)
                        && not (isMustDrop Set.empty value.Type)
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
                    | HirExpressionStatement(value, origin) when
                        validOrigin origin
                        && (Map.tryFind value.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirBox _
                                | HirList _ -> true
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
                        verifyCondition condition
                        |> Result.bind (fun trueLocals ->
                            verifyStatements resultType failureType trueLocals loopDepth whenTrue
                            |> Result.map ignore)
                        |> Result.bind (fun () ->
                            verifyStatements resultType failureType locals loopDepth whenFalse
                            |> Result.map (fun _ -> locals))
                    | HirWhile(condition, body, origin) when validOrigin origin && condition.Type = builtins.Bool ->
                        verifyCondition condition
                        |> Result.bind (fun bodyLocals ->
                            verifyStatements resultType failureType bodyLocals (loopDepth + 1) body
                            |> Result.map (fun _ -> locals))
                    | HirLoop(body, origin) when validOrigin origin ->
                        verifyStatements resultType failureType locals (loopDepth + 1) body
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
                        && not (containsLocal value)
                        && isMustDrop Set.empty value.Type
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
                        ->
                        verifyExpression locals value
                        |> Result.map (fun () -> Map.add local (value.Type, false) locals)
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
            | HirBoxCreate(_, HirPropagate conversion, arguments) ->
                match ambient with
                | Some target when validConversion builtins.AllocError target conversion -> many arguments
                | _ -> Error "HIR034 invalid propagated failure target"
            | HirBoxCreate(_, HirCapture, arguments) when allowCapture -> many arguments
            | HirBoxCreate _ -> Error "HIR035 captured failure edge escaped its boundary"
            | HirCall(_, Some source, Some(HirPropagate conversion), arguments) ->
                match ambient with
                | Some target when validConversion source target conversion -> many arguments
                | _ -> Error "HIR034 invalid propagated failure target"
            | HirCall(_, Some _, Some HirCapture, arguments) when allowCapture -> many arguments
            | HirCall _ -> Error "HIR035 captured failure edge escaped its boundary"
            | HirInterfaceCall(_, _, _, None, None, arguments) -> many arguments
            | HirInterfaceCall(_, _, _, Some source, Some(HirPropagate conversion), arguments) ->
                match ambient with
                | Some target when validConversion source target conversion -> many arguments
                | _ -> Error "HIR034 invalid propagated interface failure target"
            | HirInterfaceCall(_, _, _, Some _, Some HirCapture, arguments) when allowCapture -> many arguments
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
            | HirMatch(subject, _, arms, _) ->
                verifyFailureExpression ambient allowCapture subject
                |> Result.bind (fun () ->
                    arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ])
                    |> many)
            | HirIs(subject, _, _, _) -> verifyFailureExpression ambient allowCapture subject
            | HirFail(_, value, source, failure) ->
                match failure, ambient with
                | HirCapture, _ when allowCapture && source = value.Type ->
                    verifyFailureExpression ambient allowCapture value
                | HirPropagate conversion, Some target when
                    source = target && validConversion value.Type target conversion
                    ->
                    verifyFailureExpression ambient allowCapture value
                | _ -> Error "HIR033 invalid function failure edge"
            | HirCatch(value, _, handler, _) ->
                match capturedFailure value with
                | Some failureType when not (dispositionCopy Set.empty failureType) ->
                    Error "HIR050 catch discards a non-Copy failure carrier"
                | _ ->
                    verifyFailureExpression ambient true value
                    |> Result.bind (fun () -> verifyFailureExpression ambient allowCapture handler)
            | HirAttempt(value, _, _, _, _) ->
                match capturedFailure value with
                | Some failureType when not (dispositionCopy Set.empty failureType) ->
                    Error "HIR050 attempt discards a non-Copy failure carrier"
                | _ -> verifyFailureExpression ambient true value
            | HirTryResult(value, _, _, _, errorField, _, source, failure) ->
                match Map.tryFind errorField fields, failure, ambient with
                | Some(_, errorType), HirCapture, _ when allowCapture && source = errorType ->
                    verifyFailureExpression ambient allowCapture value
                | Some(_, errorType), HirPropagate conversion, Some target when
                    source = errorType && validConversion source target conversion
                    ->
                    verifyFailureExpression ambient allowCapture value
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
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _) -> expression value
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

        let rec isCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.U8
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length = 0UL || isCopy (Set.add typeId visiting) array.ElementTypeId
                | None -> false
                | Some definition ->
                    match definition.Kind with
                    | HirBox _
                    | HirList _ -> false
                    | HirErasedInterface _ -> false
                    | _ when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | _ ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)

        let rec ownershipExpression
            (required: Set<LocalId>)
            (locals: Map<LocalId, TypeId * bool>)
            (available: Set<LocalId>)
            (expression: HirExpression)
            =
            let mustDropRequired =
                required
                |> Set.filter (fun local ->
                    Map.tryFind local locals
                    |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId))

            let fold state (values: HirExpression list) =
                values
                |> List.fold
                    (fun state value ->
                        state
                        |> Result.bind (fun available -> ownershipExpression required locals available value))
                    state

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

                                let rec rootLocal (value: HirExpression) =
                                    match value.Kind with
                                    | HirLocal local -> Some local
                                    | HirField(receiver, _) -> rootLocal receiver
                                    | HirErasedPack(_, _, packed) -> rootLocal packed
                                    | _ -> None

                                let root = rootLocal passed

                                let conflict =
                                    root
                                    |> Option.bind (fun local ->
                                        Map.tryFind local seen
                                        |> Option.bind (fun (previousMode, previousRetires, previousCopy) ->
                                            if
                                                previousMode = Change
                                                || previousRetires
                                                || ((mode = Change || retires) && not previousCopy)
                                            then
                                                Some "HIR027 conflicting call authority"
                                            else
                                                None))

                                match conflict with
                                | Some problem -> Error problem
                                | None ->
                                    ownershipExpression required locals available passed
                                    |> Result.bind (fun available ->
                                        match mode, retires, passed.Kind with
                                        | Take, true, HirLocal local ->
                                            Ok(Set.remove local available, Map.add local (mode, retires, false) seen)
                                        | Take, false, HirLocal _ when not (isCopy Set.empty passed.Type) ->
                                            Error "HIR027 implicit Take requires Copy"
                                        | Take, _, HirField _ -> Error "HIR027 field Take requires place analysis"
                                        | Take, true, _ -> Error "HIR027 retiring Take requires a local"
                                        | Look, true, _
                                        | Change, true, _ -> Error "HIR027 non-Take argument retires"
                                        | _ ->
                                            let add local =
                                                let copy = isCopy Set.empty passed.Type

                                                match Map.tryFind local seen with
                                                | Some(previousMode, previousRetires, previousCopy) ->
                                                    Map.add
                                                        local
                                                        ((if mode = Change then Change else previousMode),
                                                         previousRetires || retires,
                                                         previousCopy && copy)
                                                        seen
                                                | None -> Map.add local (mode, retires, copy) seen

                                            Ok(available, root |> Option.map add |> Option.defaultValue seen))
                            | _ -> Error "HIR027 call argument has no passing form"))
                    (Ok(available, Map.empty))
                |> Result.map fst

            match expression.Kind with
            | HirLocal local when available.Contains local -> Ok available
            | HirLocal _ -> Error "HIR027 use of retired local"
            | HirTransfer(retires, _, operand) ->
                ownershipExpression required locals available operand
                |> Result.bind (fun available ->
                    match retires, operand.Kind with
                    | true, HirLocal local when not (isCopy Set.empty operand.Type) -> Ok(Set.remove local available)
                    | false, _ -> Ok available
                    | _ -> Error "HIR027 invalid storage transfer")
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand) -> ownershipExpression required locals available operand
            | HirCall(_, _, failure, values) ->
                arguments values
                |> Result.bind (fun available ->
                    match failure with
                    | Some(HirPropagate _) when not (Set.intersect required available |> Set.isEmpty) ->
                        Error "HIR046 fallible Take owner escapes call failure"
                    | _ -> Ok available)
            | HirBoxCreate(_, failure, values) ->
                arguments values
                |> Result.bind (fun available ->
                    match failure with
                    | HirPropagate _ when not (Set.intersect required available |> Set.isEmpty) ->
                        Error "HIR046 fallible Take owner escapes allocation failure"
                    | _ -> Ok available)
            | HirInterfaceCall(_, _, _, _, failure, values) ->
                arguments values
                |> Result.bind (fun available ->
                    match failure with
                    | Some(HirPropagate _) when not (Set.intersect required available |> Set.isEmpty) ->
                        Error "HIR046 fallible Take owner escapes interface-call failure"
                    | _ -> Ok available)
            | HirPass _ -> Error "HIR027 passing form outside call"
            | HirUnary(_, operand)
            | HirField(operand, _) -> ownershipExpression required locals available operand
            | HirBinary(left, HirListAddReserved, right) ->
                ownershipExpression required locals available left
                |> Result.bind (fun available -> arguments [ right ] |> Result.map (fun next -> next))
            | HirBinary(left, _, right) ->
                ownershipExpression required locals available left
                |> Result.bind (fun available -> ownershipExpression required locals available right)
            | HirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
            | HirSumCase(_, _, values) -> values |> fold (Ok available)
            | HirIs(subject, _, _, _) -> ownershipExpression required locals available subject
            | HirMatch(subject, _, arms, _) ->
                ownershipExpression required locals available subject
                |> Result.bind (fun initial ->
                    let outer = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                    arms
                    |> List.map (fun arm ->
                        verifyPattern subject.Type locals arm.Pattern
                        |> Result.bind (fun armLocals ->
                            let armAvailable =
                                armLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq |> Set.union initial

                            let afterCondition =
                                match arm.Condition with
                                | Some condition ->
                                    ownershipExpression required armLocals armAvailable condition
                                    |> Result.bind (fun available ->
                                        match condition.Kind with
                                        | HirIs(conditionSubject, _, conditionPattern, _) ->
                                            verifyPattern conditionSubject.Type armLocals conditionPattern
                                            |> Result.map (fun conditionLocals ->
                                                conditionLocals
                                                |> Map.toSeq
                                                |> Seq.map fst
                                                |> Set.ofSeq
                                                |> Set.union available)
                                        | _ -> Ok available)
                                | None -> Ok armAvailable

                            let valueLocals =
                                match arm.Condition with
                                | Some { Kind = HirIs(conditionSubject, _, conditionPattern, _) } ->
                                    verifyPattern conditionSubject.Type armLocals conditionPattern
                                    |> Result.defaultValue armLocals
                                | _ -> armLocals

                            afterCondition
                            |> Result.bind (fun afterCondition ->
                                if not (Set.isSubset initial afterCondition) then
                                    Error "HIR027 match condition retires outer local"
                                else
                                    ownershipExpression required valueLocals afterCondition arm.Value
                                    |> Result.map (Set.intersect outer))))
                    |> List.fold
                        (fun state arm ->
                            state
                            |> Result.bind (fun joined ->
                                arm
                                |> Result.map (fun available ->
                                    Some(
                                        joined
                                        |> Option.map (Set.intersect available)
                                        |> Option.defaultValue available
                                    ))))
                        (Ok(None: Set<LocalId> option))
                    |> Result.bind (function
                        | Some available -> Ok available
                        | None -> Error "HIR027 match has no ownership exit"))
            | HirFail(_, value, _, HirPropagate _) ->
                ownershipExpression required locals available value
                |> Result.bind (fun available ->
                    if Set.intersect required available |> Set.isEmpty then
                        Ok available
                    else
                        Error "HIR046 MustDrop parameter escapes failure")
            | HirFail(_, value, _, HirCapture) -> ownershipExpression required locals available value
            | HirPanic ->
                if Set.intersect mustDropRequired available |> Set.isEmpty then
                    Ok available
                else
                    Error "HIR046 MustDrop parameter escapes panic"
            | HirCatch(value, errorLocal, handler, _) ->
                ownershipExpression required locals available value
                |> Result.bind (fun available ->
                    match capturedFailure value with
                    | Some failureType ->
                        ownershipExpression
                            required
                            (Map.add errorLocal (failureType, false) locals)
                            (Set.add errorLocal available)
                            handler
                        |> Result.bind (fun afterHandler ->
                            let afterHandler = Set.remove errorLocal afterHandler |> Set.intersect available

                            if afterHandler = available then
                                Ok afterHandler
                            else
                                Error "HIR046 catch conditionally consumes MustDrop ownership")
                    | _ -> Error "HIR030 catch requires one captured failure edge")
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _) -> ownershipExpression required locals available value
            | _ -> Ok available

        let rec expressionStops (expression: HirExpression) =
            match expression.Kind with
            | HirFail _ -> true
            | HirPanic
            | HirTrap -> true
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _)
            | HirIs(operand, _, _, _) -> expressionStops operand
            | HirBinary(left, _, right) -> expressionStops left || expressionStops right
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments)
            | HirSumCase(_, _, arguments) -> arguments |> List.exists expressionStops
            | HirProduct(_, fields) -> fields |> List.exists (snd >> expressionStops)
            | HirMatch(subject, _, arms, _) ->
                expressionStops subject
                || (arms |> List.forall (fun arm -> expressionStops arm.Value))
            | HirCatch(value, _, handler, _) -> expressionStops value && expressionStops handler
            | HirAttempt _
            | HirTryResult _ -> false
            | _ -> false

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

        let rec verifyCleanupExpression (state: Map<CleanupId, LocalId>) (expression: HirExpression) =
            let many state values =
                values
                |> List.fold
                    (fun result value -> result |> Result.bind (fun state -> verifyCleanupExpression state value))
                    (Ok state)

            match expression.Kind with
            | HirTransfer(retires, cleanup, transferred) ->
                verifyCleanupExpression state transferred
                |> Result.bind (fun state ->
                    match retires, cleanup, transferred.Kind with
                    | true, Some cleanupId, HirLocal owner when Map.tryFind cleanupId state = Some owner ->
                        Ok(Map.remove cleanupId state)
                    | true, None, HirLocal owner when state |> Map.exists (fun _ active -> active = owner) ->
                        Error "HIR047 active cleanup owner transfers without disarm"
                    | true, None, HirLocal _ -> Ok state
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
                        | _ -> None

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
            | HirInterfaceCall(_, _, _, _, _, values)
            | HirSumCase(_, _, values) -> many state values
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _) -> verifyCleanupExpression state value
            | HirBinary(left, _, right) ->
                verifyCleanupExpression state left
                |> Result.bind (fun state -> verifyCleanupExpression state right)
            | HirProduct(_, fields) -> many state (fields |> List.map snd)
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
                                |> Result.bind (fun value ->
                                    if value <> initial then
                                        Error "HIR047 match arm conditionally disarms cleanup"
                                    else
                                        Ok())))
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok())
                    |> Result.map (fun () -> initial))
            | HirCatch(value, _, handler, _) ->
                verifyCleanupExpression state value
                |> Result.bind (fun valueState ->
                    verifyCleanupExpression valueState handler
                    |> Result.bind (fun handlerState ->
                        if handlerState <> valueState then
                            Error "HIR047 catch handler conditionally disarms cleanup"
                        else
                            Ok valueState))
            | HirFail(_, value, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _)
            | HirAttempt(value, _, _, _, _) -> verifyCleanupExpression state value
            | _ -> Ok state

        let rec cleanupOwnerUsed (state: Map<CleanupId, LocalId>) (expression: HirExpression) =
            let any values =
                values |> List.exists (cleanupOwnerUsed state)

            match expression.Kind with
            | HirLocal local -> state |> Map.exists (fun _ owner -> owner = local)
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values)
            | HirSumCase(_, _, values) -> any values
            | HirTransfer(_, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _) -> cleanupOwnerUsed state value
            | HirBinary(left, _, right) -> cleanupOwnerUsed state left || cleanupOwnerUsed state right
            | HirProduct(_, fields) -> fields |> List.exists (snd >> cleanupOwnerUsed state)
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
                    | HirBlock(body, _) -> verifyCleanupStatements state body |> scoped state
                    | _ -> Ok state

                next
                |> Result.bind (fun next ->
                    if ownershipStops statement then
                        Ok next
                    else
                        verifyCleanupStatements next rest)

        let rec verifyOwnershipStatements required locals available statements =
            let scoped originalLocals result =
                result
                |> Result.map (fun (_, available) ->
                    originalLocals, Set.intersect available (originalLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq))

            match statements with
            | [] -> Ok(locals, available)
            | statement :: rest ->
                let next =
                    match statement with
                    | HirLocalDeclaration(local, mutable', value, _) ->
                        ownershipExpression required locals available value
                        |> Result.map (fun available ->
                            Map.add local (value.Type, mutable') locals, Set.add local available)
                    | HirUse(_, local, _, value, _) ->
                        ownershipExpression required locals available value
                        |> Result.map (fun available ->
                            Map.add local (value.Type, false) locals, Set.add local available)
                    | HirAssignment(local, value, _) ->
                        ownershipExpression required locals available value
                        |> Result.map (fun available -> locals, Set.add local available)
                    | HirFieldAssignment(target, value, _) ->
                        ownershipExpression required locals available target
                        |> Result.bind (fun available -> ownershipExpression required locals available value)
                        |> Result.map (fun available -> locals, available)
                    | HirExpressionStatement(value, _) ->
                        ownershipExpression required locals available value
                        |> Result.bind (fun available ->
                            if
                                (match value.Kind with
                                 | HirTrap -> false
                                 | _ -> expressionStops value)
                                && not (
                                    Set.intersect
                                        (required
                                         |> Set.filter (fun local ->
                                             Map.tryFind local locals
                                             |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId)))
                                        available
                                    |> Set.isEmpty
                                )
                            then
                                Error "HIR046 MustDrop parameter escapes a controlled exit"
                            else
                                Ok(locals, available))
                    | HirReturn(_, value, _) ->
                        ownershipExpression required locals available value
                        |> Result.bind (fun available ->
                            let mustDropRequired =
                                required
                                |> Set.filter (fun local ->
                                    Map.tryFind local locals
                                    |> Option.exists (fun (typeId, _) -> isMustDrop Set.empty typeId))

                            if not (Set.intersect mustDropRequired available |> Set.isEmpty) then
                                Error "HIR046 MustDrop parameter escapes return"
                            else
                                Ok(locals, available))
                    | HirIf(condition, yes, no, _) ->
                        ownershipExpression required locals available condition
                        |> Result.bind (fun afterCondition ->
                            let conditionLocals =
                                match condition.Kind with
                                | HirIs(subject, _, pattern, _) ->
                                    verifyPattern subject.Type locals pattern |> Result.defaultValue locals
                                | _ -> locals

                            let trueAvailable =
                                conditionLocals
                                |> Map.toSeq
                                |> Seq.map fst
                                |> Set.ofSeq
                                |> Set.union afterCondition

                            verifyOwnershipStatements required conditionLocals trueAvailable yes
                            |> Result.bind (fun (_, afterTrue) ->
                                verifyOwnershipStatements required locals afterCondition no
                                |> Result.map (fun (_, afterFalse) ->
                                    let after =
                                        match ownershipSequenceStops yes, ownershipSequenceStops no with
                                        | true, false -> afterFalse
                                        | false, true -> afterTrue
                                        | false, false -> Set.intersect afterTrue afterFalse
                                        | true, true -> afterCondition

                                    locals, Set.intersect after (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq))))
                    | HirWhile(condition, body, _) ->
                        ownershipExpression required locals available condition
                        |> Result.bind (fun afterCondition ->
                            if not (Set.isSubset available afterCondition) then
                                Error "HIR027 loop condition retires outer local"
                            else
                                verifyOwnershipStatements required locals afterCondition body
                                |> Result.bind (fun (_, afterBody) ->
                                    if not (Set.isSubset afterCondition afterBody) then
                                        Error "HIR027 loop body retires outer local"
                                    else
                                        Ok(locals, Set.intersect available afterBody)))
                    | HirLoop(body, _) ->
                        verifyOwnershipStatements required locals available body
                        |> Result.bind (fun (_, afterBody) ->
                            if not (Set.isSubset available afterBody) then
                                Error "HIR027 loop body retires outer local"
                            else
                                Ok(locals, Set.intersect available afterBody))
                    | HirDefer(_, _, captures, _) ->
                        captures
                        |> List.fold
                            (fun state (local, _, _, _) ->
                                state
                                |> Result.bind (fun available ->
                                    if Set.contains local available then
                                        Ok available
                                    else
                                        Error "HIR027 deferred capture is unavailable"))
                            (Ok available)
                        |> Result.map (fun available -> locals, available)
                    | HirBlock(body, _) -> verifyOwnershipStatements required locals available body |> scoped locals
                    | _ -> Ok(locals, available)

                next
                |> Result.bind (fun (nextLocals, nextAvailable) ->
                    if ownershipStops statement then
                        Ok(nextLocals, nextAvailable)
                    else
                        verifyOwnershipStatements required nextLocals nextAvailable rest)

        let rec deferredReads (expression: HirExpression) =
            let many values = values |> List.collect deferredReads

            match expression.Kind with
            | HirLocal local -> [ local ]
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values)
            | HirSumCase(_, _, values) -> many values
            | HirTransfer(_, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _) -> deferredReads value
            | HirBinary(left, _, right) -> deferredReads left @ deferredReads right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> deferredReads)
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
            let many values = values |> List.collect retiredLocals

            match expression.Kind with
            | HirTransfer(true, _, { Kind = HirLocal local })
            | HirPass(_, Take, true, _, { Kind = HirLocal local }) -> [ local ]
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values)
            | HirSumCase(_, _, values) -> many values
            | HirTransfer(_, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _) -> retiredLocals value
            | HirBinary(left, _, right) -> retiredLocals left @ retiredLocals right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> retiredLocals)
            | HirMatch(subject, _, arms, _) ->
                retiredLocals subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map retiredLocals |> Option.defaultValue [])
                       @ retiredLocals arm.Value))
            | HirIs(value, _, _, _)
            | HirFail(_, value, _, _)
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _) -> retiredLocals value
            | HirCatch(value, _, handler, _) -> retiredLocals value @ retiredLocals handler
            | _ -> []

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
                    | HirLoop(body, _)
                    | HirBlock(body, _) -> verifyDeferredLiveness pinned body |> Result.map (fun _ -> pinned)
                    | HirDefer(_, _, captures, _) ->
                        captures
                        |> List.map (fun (local, _, _, _) -> local)
                        |> Set.ofList
                        |> Set.union pinned
                        |> Ok
                    | _ -> Ok pinned

                next |> Result.bind (fun nextPinned -> verifyDeferredLiveness nextPinned rest)

        let rec hasValueCycle visiting typeId =
            if Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    hasValueCycle (Set.add typeId visiting) array.ElementTypeId
                | None -> false
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

        let rec containsBox visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = HirBox _ }
                | Some { Kind = HirList _ } -> true
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> containsBox (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length <> 0UL && containsBox (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        if program.ModuleName = "" || allBodies.IsEmpty then
            Error "HIR005 program is empty"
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
        elif (declaredTypeNames |> Set.ofList |> Set.count) <> declaredTypeNames.Length then
            Error "HIR011 duplicate type name"
        elif invalidFixedArrays then
            Error "HIR012 invalid fixed-array type"
        elif
            userTypes.Count <> typeIdentityCount
            || (Set.intersect
                    userTypes
                    (Set.ofList
                        [ builtins.I32
                          builtins.U8
                          builtins.USize
                          builtins.Bool
                          builtins.Unit
                          builtins.Allocator
                          builtins.Box
                          builtins.AllocError
                          builtins.View
                          builtins.MutView
                          builtins.Span
                          builtins.MutableSpan
                          builtins.List ])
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
            Error "HIR012 invalid type definition"
        elif
            programTypes
            |> List.exists (fun definition ->
                let allFields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                allFields.Length <> (allFields |> List.map _.FieldId |> Set.ofList |> Set.count)
                || definition.Cases.Length
                   <> (definition.Cases |> List.map _.CaseId |> Set.ofList |> Set.count)
                || (allFields
                    |> List.exists (fun field ->
                        not (validType field.Type)
                        || field.Type = builtins.Allocator
                        || containsBox Set.empty field.Type))
                || (match definition.Kind with
                    | HirStruct
                    | HirViewStruct -> not definition.Cases.IsEmpty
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
                    | HirErasedInterface _ -> not definition.Fields.IsEmpty || not definition.Cases.IsEmpty
                    | HirBox payload ->
                        not definition.Fields.IsEmpty
                        || not definition.Cases.IsEmpty
                        || not (validType payload)
                        || payload = builtins.Allocator
                        || containsBox Set.empty payload
                    | HirList payload ->
                        not definition.Fields.IsEmpty
                        || not definition.Cases.IsEmpty
                        || not (validType payload)
                        || payload = builtins.Allocator
                        || containsBox Set.empty payload
                    | HirView payload
                    | HirMutView payload
                    | HirSpan payload
                    | HirMutableSpan payload ->
                        not definition.Fields.IsEmpty
                        || not definition.Cases.IsEmpty
                        || not (validType payload)
                        || payload = builtins.Allocator))
            || (programTypes
                |> List.exists (fun definition -> hasValueCycle Set.empty definition.TypeId))
        then
            Error "HIR012 invalid type definition"
        elif invalidHiddenInterfaceMetadata then
            Error "HIR052 hidden type in interface or conformance metadata"
        elif invalidInferredRelations then
            Error "HIR053 invalid inferred relation summary"
        elif invalidInterfaceMetadata then
            Error "HIR022 invalid interface or conformance identity"
        elif invalidOpaqueMetadata then
            Error "HIR050 invalid opaque static metadata"
        elif invalidOpaquePackOrigins then
            Error "HIR050 invalid opaque static pack origin"
        elif invalidOpaqueTypePositions then
            Error "HIR050 invalid opaque static type position"
        elif invalidErasedMetadata then
            Error "HIR052 invalid erased interface metadata"
        elif invalidErasedPackOrigins then
            Error "HIR052 invalid erased interface pack origin"
        elif invalidErasedTypePositions then
            Error "HIR052 invalid erased interface type position"
        elif
            allBodies
            |> List.exists (fun body ->
                (body.Pure && not body.NoAlloc)
                || ((body.Pure || body.NoAlloc) && not (effectBodySafe Set.empty body.FunctionId)))
        then
            Error "HIR051 function exceeds declared effect ceiling"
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
            || (requireExecutableEntry
                && (not (functions.Contains program.MainFunctionId)
                    || match
                        program.Bodies
                        |> List.tryFind (fun body -> body.FunctionId = program.MainFunctionId)
                       with
                       | Some body when body.ResultType = builtins.I32 && body.FailureType.IsNone ->
                           match body.Parameters with
                           | [] -> false
                           | [ parameter ] ->
                               not (
                                   parameter.IsUsing
                                   && parameter.Mode = Look
                                   && parameter.Type = builtins.Allocator
                               )
                           | _ -> true
                       | _ -> true))
        then
            Error "HIR006 invalid function identity"
        else
            allBodies
            |> List.map (fun body ->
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
                        (parameter.IsUsing && parameter.Mode <> Look)
                        || (parameter.Type = builtins.Allocator
                            && (not parameter.IsUsing || parameter.Mode <> Look))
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
                                Map.add parameter.LocalId (parameter.Type, parameter.Mode = Change) state)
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
                    |> Result.bind (fun _ -> verifyFailureStatements body.FailureType body.Statements)
                    |> Result.bind (fun _ -> verifyCleanupStatements Map.empty body.Statements)
                    |> Result.bind (fun _ -> verifyOwnershipStatements required locals available body.Statements)
                    |> Result.bind (fun _ -> verifyDeferredLiveness Set.empty body.Statements)
                    |> Result.map ignore)
            |> List.tryFind Result.isError
            |> Option.defaultValue (Ok())
            |> Result.map (fun () -> VerifiedHir program)

    let verify builtins program = verifyCore true builtins program
    let verifyLibrary builtins program = verifyCore false builtins program

    let value (VerifiedHir program) = program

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
            | HirField(nested, _) -> expression nested
            | HirCall(_, _, _, values)
            | HirInterfaceCall(_, _, _, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirSumCase(_, _, values) -> many values
            | HirBinary(left, _, right) -> many [ left; right ]
            | HirProduct(_, fields) -> fields |> List.map snd |> many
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
                | HirBlock(nested, _) -> statements nested
                | HirDefer(_, _, captures, _) -> captures |> List.map (fun (local, _, _, _) -> local)
                | HirUse(_, local, _, value, _) -> local :: expression value
                | _ -> [])

        (body.Parameters |> List.map _.LocalId) @ statements body.Statements
        |> List.distinct

    let bodyTypes (body: HirBody) =
        let rec expression (value: HirExpression) =
            let many values = values |> List.collect expression

            value.Type
            :: (match value.Kind with
                | HirCall(_, typeArgument, _, arguments) -> (typeArgument |> Option.toList) @ many arguments
                | HirInterfaceCall(subject, _, _, typeArgument, _, arguments) ->
                    subject :: (typeArgument |> Option.toList) @ many arguments
                | HirBoxCreate(typeId, _, arguments)
                | HirSumCase(typeId, _, arguments) -> typeId :: many arguments
                | HirOpaquePack(typeId, nested)
                | HirErasedPack(typeId, _, nested)
                | HirProduct(typeId, [ (_, nested) ]) -> typeId :: expression nested
                | HirTransfer(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _) -> expression nested
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirProduct(typeId, fields) -> typeId :: (fields |> List.map snd |> many)
                | HirMatch(subject, _, arms, _) ->
                    expression subject
                    @ (arms
                       |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ] |> many))
                | HirIs(subject, _, _, _) -> expression subject
                | HirFail(_, nested, failureType, _) -> failureType :: expression nested
                | HirAttempt(nested, _, _, _, _) -> expression nested
                | HirTryResult(nested, _, _, _, _, _, failureType, _) -> failureType :: expression nested
                | _ -> [])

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
                | HirBlock(nested, _) -> statements nested
                | HirDefer(_, _, captures, _) -> captures |> List.map (fun (_, _, typeId, _) -> typeId)
                | _ -> [])

        [ yield! body.OwnerTypeId |> Option.toList
          yield! body.Parameters |> List.map _.Type
          yield body.ResultType
          yield! body.FailureType |> Option.toList
          yield! statements body.Statements ]
        |> List.distinct

    let bodyCallTargets (body: HirBody) =
        let rec expression (value: HirExpression) =
            let many values = values |> List.collect expression

            match value.Kind with
            | HirCall(target, _, _, arguments) -> target :: many arguments
            | HirInterfaceCall(_, _, _, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _)
            | HirAttempt(nested, _, _, _, _) -> expression nested
            | HirBinary(left, _, right)
            | HirCatch(left, _, right, _) -> many [ left; right ]
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirMatch(subject, _, arms, _) ->
                subject
                :: (arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                |> many
            | HirFail(_, nested, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _) -> expression nested
            | _ -> []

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
            | HirBlock(body, _) -> statements body
            | HirDefer(_, target, _, _)
            | HirUse(_, _, target, _, _) -> [ target ]
            | _ -> []

        and statements values = values |> List.collect statement

        statements body.Statements |> List.distinct

    let exitFacts (VerifiedHir program) =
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
            | HirCall(target, _, failure, arguments) ->
                let panic, trap, calls = many arguments

                let conversions =
                    match failure with
                    | Some(HirPropagate(HirFailureFrom functionId)) -> [ functionId ]
                    | _ -> []

                panic,
                trap,
                (Map.tryFind target applications |> Option.defaultValue target) :: conversions
                @ calls
            | HirInterfaceCall(_, _, slot, _, failure, arguments) ->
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
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _)
            | HirAttempt(value, _, _, _, _) -> expressionFacts value
            | HirFail(_, value, _, failure)
            | HirTryResult(value, _, _, _, _, _, _, failure) ->
                let panic, trap, calls = expressionFacts value

                match failure with
                | HirPropagate(HirFailureFrom functionId) -> panic, trap, functionId :: calls
                | _ -> panic, trap, calls
            | HirBinary(left, operation, right) ->
                let panic, trap, calls = many [ left; right ]
                panic, trap || operation = HirDivide || operation = HirRemainder, calls
            | HirProduct(_, fields) -> fields |> List.map snd |> many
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
                let next =
                    facts
                    |> Map.fold
                        (fun state functionId value ->
                            let direct, calls = fact value

                            if direct || calls |> List.exists functions.Contains then
                                Set.add functionId state
                            else
                                state)
                        functions

                changed <- next <> functions
                functions <- next

            program.FunctionApplications
            |> List.fold
                (fun (state: Set<FunctionId>) application ->
                    if state.Contains application.TemplateFunctionId then
                        Set.add application.FunctionId state
                    else
                        state)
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

    let dump (VerifiedHir program) =
        let rec expression (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant number -> $"const.i32 {number}"
            | HirUnsignedConstant number -> $"const.u {number}"
            | HirBooleanConstant boolean -> $"const.bool {boolean.ToString().ToLowerInvariant()}"
            | HirUnitConstant -> "const.unit"
            | HirLocal local -> $"local#{LocalId.value local}"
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
            | HirInterfaceCall(subject, interfaceId, target, failureType, failure, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                let edge = if failure.IsSome then " fails" else ""
                $"interface{edge} type#{TypeId.value subject} interface#{InterfaceId.value interfaceId} func#{FunctionId.value target}({rendered})"
            | HirOpaquePack(implementer, value) -> $"opaque type#{TypeId.value implementer} ({expression value})"
            | HirErasedPack(implementer, interfaceId, value) ->
                $"erase type#{TypeId.value implementer} interface#{InterfaceId.value interfaceId} ({expression value})"
            | HirUnary(_, operand) -> $"neg ({expression operand})"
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
                $"{prefix}use#{CleanupId.value cleanupId} local#{LocalId.value local} func#{FunctionId.value target} = {expression value}\n"
            | HirBlock(body, _) -> body |> List.map (statement indent) |> String.concat ""

        program.Bodies
        |> List.map (fun body ->
            let bodyText = body.Statements |> List.map (statement 1) |> String.concat ""
            $"hir body#{BodyId.value body.BodyId} func#{FunctionId.value body.FunctionId}\n{bodyText}")
        |> String.concat ""
