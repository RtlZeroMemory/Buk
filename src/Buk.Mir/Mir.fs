namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

type MirPhase =
    | SemanticGeneric
    | Instantiated
    | Specialized
    | Primitive
    | CodegenReady

type SemanticGenericState = class end
type InstantiatedState = class end
type SpecializedState = class end
type PrimitiveState = class end
type CodegenReadyState = class end
type BlockId = private BlockId of int

[<RequireQualifiedAccess>]
module BlockId =
    let create value = BlockId value
    let value (BlockId value) = value

type MirUnaryOperator = MirNegate

type MirBinaryOperator =
    | MirAdd
    | MirSubtract
    | MirMultiply
    | MirDivide
    | MirRemainder
    | MirEqual
    | MirNotEqual
    | MirLess
    | MirLessEqual
    | MirGreater
    | MirGreaterEqual
    | MirAnd

type MirValueKind =
    | MirInt32Constant of int32
    | MirBooleanConstant of bool
    | MirLoadLocal of LocalId
    | MirPass of PassingMode * bool * MirValue
    | MirCall of FunctionId * MirValue list
    | MirInterfaceCall of TypeId * InterfaceId * FunctionId * MirValue list
    | MirUnary of MirUnaryOperator * MirValue
    | MirBinary of MirValue * MirBinaryOperator * MirValue
    | MirProduct of TypeId * (FieldId * MirValue) list
    | MirField of MirValue * FieldId
    | MirSumCase of TypeId * CaseId * MirValue list
    | MirCaseTest of MirValue * CaseId
    | MirCasePayload of MirValue * CaseId * FieldId
    | MirInvokeSuccess of BlockId
    | MirInvokeFailure of BlockId

and MirValue = { Kind: MirValueKind; Type: TypeId }

type MirInstruction =
    | MirDeclareLocal of LocalId * bool * TypeId
    | MirStoreLocal of LocalId * MirValue
    | MirEvaluate of MirValue

type MirTerminator =
    | MirReturn of MirValue
    | MirFail of MirValue
    | MirInvoke of FunctionId * MirValue list * BlockId * BlockId
    | MirTryResult of MirValue * CaseId * BlockId * CaseId * BlockId
    | MirGoto of BlockId
    | MirBranch of MirValue * BlockId * BlockId
    | MirUnreachable

type MirBlock =
    { Id: BlockId
      Instructions: MirInstruction list
      Terminator: MirTerminator option }

type MirParameter =
    { LocalId: LocalId
      Mode: PassingMode
      Type: TypeId }

type MirFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Parameters: MirParameter list
      ResultType: TypeId
      FailureType: TypeId option
      Blocks: MirBlock list }

type MirFieldDefinition = { FieldId: FieldId; Type: TypeId }

type MirTypeKind =
    | MirStruct
    | MirViewStruct
    | MirEnum
    | MirFlagsEnum
    | MirUnion

type MirCaseDefinition =
    { CaseId: CaseId
      Name: string
      Fields: MirFieldDefinition list }

type MirTypeDefinition =
    { TypeId: TypeId
      Name: string
      Kind: MirTypeKind
      Fields: MirFieldDefinition list
      Cases: MirCaseDefinition list }

type MirGenericParameter = { TypeId: TypeId }

type MirTypeTemplate =
    { Definition: MirTypeDefinition
      Parameters: MirGenericParameter list }

type MirTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type MirFunctionTemplate =
    { Function: MirFunction
      Parameters: MirGenericParameter list }

type MirFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      Arguments: TypeId list
      LocalIds: (LocalId * LocalId) list
      Concrete: bool }

type MirConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

type MirInterfaceMethod =
    { FunctionId: FunctionId
      Parameters: MirGenericParameter list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      HasDefault: bool }

type MirInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      FailureConversion: bool
      Parameters: MirGenericParameter list
      Constraints: MirConstraint list
      AssociatedTypes: (TypeId * TypeId option) list
      AssociatedConsts: (TypeId * MirValue option) list
      Methods: MirInterfaceMethod list }

type MirConformance =
    { ConformanceId: ConformanceId
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: TypeId list
      AssociatedConsts: MirValue list
      MethodBindings: (FunctionId * FunctionId) list }

type UncheckedMir =
    { Phase: MirPhase
      ModuleName: string
      MainFunctionId: FunctionId
      Types: MirTypeDefinition list
      TypeTemplates: MirTypeTemplate list
      TypeApplications: MirTypeApplication list
      FunctionTemplates: MirFunctionTemplate list
      FunctionApplications: MirFunctionApplication list
      Interfaces: MirInterface list
      Conformances: MirConformance list
      Functions: MirFunction list }

type MirBody<'phase> = private MirBody of BuiltinTypes * UncheckedMir
type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState>

type private BlockDraft =
    { Id: BlockId
      Instructions: ResizeArray<MirInstruction>
      mutable Terminator: MirTerminator option }

[<RequireQualifiedAccess>]
module Pipeline =
    let private verifyValue
        (builtins: BuiltinTypes)
        (validTypes: Set<TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fields: Map<FieldId, TypeId * TypeId>)
        (cases: Map<CaseId, TypeId * MirCaseDefinition>)
        (signatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (substituteType: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (locals: Map<LocalId, TypeId>)
        (mutableLocals: Set<LocalId>)
        (assigned: Set<LocalId>)
        (caseFacts: Set<MirValue * CaseId>)
        (invokeValues: Map<BlockId, TypeId * TypeId * BlockId * BlockId>)
        (currentBlock: BlockId)
        (value: MirValue)
        =
        let rec verify (value: MirValue) =
            if not (validTypes.Contains value.Type) then
                Error "MIR001 invalid value type"
            else
                match value.Kind with
                | MirInt32Constant _ when value.Type = builtins.I32 -> Ok()
                | MirBooleanConstant _ when value.Type = builtins.Bool -> Ok()
                | MirLoadLocal local when Map.tryFind local locals = Some value.Type && assigned.Contains local -> Ok()
                | MirCall(target, arguments) ->
                    match Map.tryFind target signatures with
                    | Some(parameterModes, parameterTypes, resultType, None) when
                        resultType = value.Type
                        && parameterModes.Length = arguments.Length
                        && parameterTypes.Length = arguments.Length
                        ->
                        List.zip3 parameterModes parameterTypes arguments
                        |> List.map (fun (expectedMode, expectedType, argument) ->
                            match argument.Kind with
                            | MirPass(mode, retires, passed) when
                                mode = expectedMode
                                && (mode = Take || not retires)
                                && argument.Type = expectedType
                                && passed.Type = expectedType
                                && (mode <> Change
                                    || (match passed.Kind with
                                        | MirLoadLocal local -> mutableLocals.Contains local
                                        | _ -> false))
                                ->
                                verify passed
                            | _ -> Error "MIR002 call argument passing mode mismatch")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR003 invalid call target or signature"
                | MirInterfaceCall(subject, interfaceId, target, arguments) when validTypes.Contains subject ->
                    match Map.tryFind target interfaceMethods with
                    | Some(owner, interface', method') when owner = interfaceId ->
                        let substitution = Map.ofList [ interface'.SelfTypeId, subject ]

                        let parameterTypes =
                            method'.ParameterTypes |> List.map (substituteType substitution)

                        let resultType = substituteType substitution method'.ResultType

                        if
                            resultType <> value.Type
                            || method'.ParameterModes.Length <> arguments.Length
                            || parameterTypes.Length <> arguments.Length
                        then
                            Error "MIR031 invalid interface call signature"
                        else
                            List.zip3 method'.ParameterModes parameterTypes arguments
                            |> List.map (fun (expectedMode, expectedType, argument) ->
                                match argument.Kind with
                                | MirPass(mode, retires, passed) when
                                    mode = expectedMode
                                    && (mode = Take || not retires)
                                    && argument.Type = expectedType
                                    && passed.Type = expectedType
                                    && (mode <> Change
                                        || (match passed.Kind with
                                            | MirLoadLocal local -> mutableLocals.Contains local
                                            | _ -> false))
                                    ->
                                    verify passed
                                | _ -> Error "MIR031 invalid interface call passing mode")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok())
                    | _ -> Error "MIR031 invalid interface call signature"
                | MirUnary(MirNegate, operand) when value.Type = builtins.I32 && operand.Type = builtins.I32 ->
                    verify operand
                | MirBinary(left, operation, right) when left.Type = right.Type ->
                    let arithmetic =
                        match operation with
                        | MirAdd
                        | MirSubtract
                        | MirMultiply
                        | MirDivide
                        | MirRemainder -> true
                        | _ -> false

                    let logical = operation = MirAnd
                    let comparison = not arithmetic && not logical

                    if arithmetic && (left.Type <> builtins.I32 || value.Type <> builtins.I32) then
                        Error "MIR004 invalid arithmetic"
                    elif logical && (left.Type <> builtins.Bool || value.Type <> builtins.Bool) then
                        Error "MIR024 invalid logical operation"
                    elif
                        comparison
                        && (value.Type <> builtins.Bool
                            || (left.Type <> builtins.I32 && left.Type <> builtins.Bool))
                    then
                        Error "MIR005 invalid comparison"
                    else
                        verify left |> Result.bind (fun () -> verify right)
                | MirProduct(typeId, values) when typeId = value.Type ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some definition when
                        (definition.Kind = MirStruct || definition.Kind = MirViewStruct)
                        && definition.Fields.Length = values.Length
                        ->
                        List.zip definition.Fields values
                        |> List.map (fun (field, (fieldId, fieldValue)) ->
                            if field.FieldId <> fieldId || field.Type <> fieldValue.Type then
                                Error "MIR016 invalid product field"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR017 invalid product type"
                | MirField(receiver, field) ->
                    match Map.tryFind receiver.Type typeDefinitions with
                    | Some definition when definition.Kind = MirStruct || definition.Kind = MirViewStruct ->
                        match definition.Fields |> List.tryFind (fun candidate -> candidate.FieldId = field) with
                        | Some definition when definition.Type = value.Type -> verify receiver
                        | _ -> Error "MIR018 invalid field projection"
                    | _ -> Error "MIR018 invalid field projection"
                | MirSumCase(typeId, caseId, payload) when typeId = value.Type ->
                    match Map.tryFind caseId cases with
                    | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                        List.zip case.Fields payload
                        |> List.map (fun (field, fieldValue) ->
                            if field.Type <> fieldValue.Type then
                                Error "MIR020 invalid case payload"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR021 invalid sum construction"
                | MirCaseTest(receiver, caseId) when value.Type = builtins.Bool ->
                    match Map.tryFind caseId cases with
                    | Some(owner, _) when owner = receiver.Type -> verify receiver
                    | _ -> Error "MIR023 invalid case test"
                | MirCasePayload(receiver, caseId, fieldId) ->
                    match Map.tryFind caseId cases, Map.tryFind fieldId fields with
                    | Some(owner, case), Some(fieldOwner, fieldType) when
                        owner = receiver.Type
                        && fieldOwner = owner
                        && fieldType = value.Type
                        && (case.Fields |> List.exists (fun field -> field.FieldId = fieldId))
                        ->
                        if caseFacts.Contains(receiver, caseId) then
                            verify receiver
                        else
                            Error "MIR026 case payload lacks dominating tag proof"
                    | _ -> Error "MIR022 invalid case payload projection"
                | MirInvokeSuccess predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(successType, _, successTarget, _) when
                        successTarget = currentBlock && successType = value.Type
                        ->
                        Ok()
                    | _ -> Error "MIR034 invalid invoke success edge value"
                | MirInvokeFailure predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(_, failureType, _, failureTarget) when
                        failureTarget = currentBlock && failureType = value.Type
                        ->
                        Ok()
                    | _ -> Error "MIR035 invalid invoke failure edge value"
                | _ -> Error "MIR006 malformed value"

        verify value

    let private materializeApplications concreteOnly (body: UncheckedMir) =
        let templates =
            body.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            body.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let rec substitute substitution typeId =
            match Map.tryFind typeId substitution with
            | Some replacement -> replacement
            | None ->
                match Map.tryFind typeId applications with
                | None -> typeId
                | Some application ->
                    let arguments = application.Arguments |> List.map (substitute substitution)

                    applicationsByKey
                    |> Map.tryFind (application.TemplateTypeId, arguments)
                    |> Option.map _.TypeId
                    |> Option.defaultValue typeId

        body.TypeApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            templates
            |> Map.tryFind application.TemplateTypeId
            |> Option.bind (fun template ->
                let fields =
                    template.Definition.Fields
                    @ (template.Definition.Cases |> List.collect _.Fields)
                    |> List.map _.FieldId
                    |> Set.ofList

                let cases = template.Definition.Cases |> List.map _.CaseId |> Set.ofList
                let fieldIds = application.FieldIds |> Map.ofList
                let caseIds = application.CaseIds |> Map.ofList

                if
                    application.Arguments.Length <> template.Parameters.Length
                    || fieldIds.Count <> fields.Count
                    || caseIds.Count <> cases.Count
                    || (fields |> Set.exists (fieldIds.ContainsKey >> not))
                    || (cases |> Set.exists (caseIds.ContainsKey >> not))
                then
                    None
                else
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    let lowerField (field: MirFieldDefinition) =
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
                                    Fields = case.Fields |> List.map lowerField }) }
                    |> Some))

    let private materializeFunctions concreteOnly (body: UncheckedMir) =
        let typeApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let typeApplicationsByKey =
            body.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let functionTemplates =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template)
            |> Map.ofList

        let functionApplications =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        let functionApplicationsByKey =
            body.FunctionApplications
            |> List.map (fun application -> (application.TemplateFunctionId, application.Arguments), application)
            |> Map.ofList

        let rec substituteType substitution typeId =
            match Map.tryFind typeId substitution with
            | Some replacement -> replacement
            | None ->
                match Map.tryFind typeId typeApplications with
                | None -> typeId
                | Some application ->
                    let arguments = application.Arguments |> List.map (substituteType substitution)

                    typeApplicationsByKey
                    |> Map.tryFind (application.TemplateTypeId, arguments)
                    |> Option.map _.TypeId
                    |> Option.defaultValue typeId

        let substituteFunction substitution functionId =
            match Map.tryFind functionId functionApplications with
            | None -> functionId
            | Some application ->
                let arguments = application.Arguments |> List.map (substituteType substitution)

                functionApplicationsByKey
                |> Map.tryFind (application.TemplateFunctionId, arguments)
                |> Option.map _.FunctionId
                |> Option.defaultValue functionId

        let substituteField originalOwner replacementOwner fieldId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement ->
                original.FieldIds
                |> List.tryFind (snd >> (=) fieldId)
                |> Option.bind (fun (templateField, _) ->
                    replacement.FieldIds |> List.tryFind (fst >> (=) templateField))
                |> Option.map snd
                |> Option.defaultValue fieldId
            | _ -> fieldId

        let substituteCase originalOwner replacementOwner caseId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement ->
                original.CaseIds
                |> List.tryFind (snd >> (=) caseId)
                |> Option.bind (fun (templateCase, _) -> replacement.CaseIds |> List.tryFind (fst >> (=) templateCase))
                |> Option.map snd
                |> Option.defaultValue caseId
            | _ -> caseId

        body.FunctionApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            functionTemplates
            |> Map.tryFind application.TemplateFunctionId
            |> Option.bind (fun template ->
                if application.Arguments.Length <> template.Parameters.Length then
                    None
                else
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    let locals = application.LocalIds |> Map.ofList

                    let local localId =
                        Map.tryFind localId locals |> Option.defaultValue localId

                    let rec value (input: MirValue) =
                        let replacementType = substituteType substitution input.Type

                        let kind =
                            match input.Kind with
                            | MirLoadLocal localId -> MirLoadLocal(local localId)
                            | MirPass(mode, retires, passed) -> MirPass(mode, retires, value passed)
                            | MirCall(functionId, arguments) ->
                                MirCall(substituteFunction substitution functionId, arguments |> List.map value)
                            | MirInterfaceCall(subject, interfaceId, functionId, arguments) ->
                                MirInterfaceCall(
                                    substituteType substitution subject,
                                    interfaceId,
                                    functionId,
                                    arguments |> List.map value
                                )
                            | MirUnary(operation, operand) -> MirUnary(operation, value operand)
                            | MirBinary(left, operation, right) -> MirBinary(value left, operation, value right)
                            | MirProduct(typeId, fields) ->
                                let owner = substituteType substitution typeId

                                MirProduct(
                                    owner,
                                    fields
                                    |> List.map (fun (fieldId, fieldValue) ->
                                        substituteField typeId owner fieldId, value fieldValue)
                                )
                            | MirField(receiver, fieldId) ->
                                let replacement = value receiver
                                MirField(replacement, substituteField receiver.Type replacement.Type fieldId)
                            | MirSumCase(typeId, caseId, payload) ->
                                let owner = substituteType substitution typeId
                                MirSumCase(owner, substituteCase typeId owner caseId, payload |> List.map value)
                            | MirCaseTest(receiver, caseId) ->
                                let replacement = value receiver
                                MirCaseTest(replacement, substituteCase receiver.Type replacement.Type caseId)
                            | MirCasePayload(receiver, caseId, fieldId) ->
                                let replacement = value receiver

                                MirCasePayload(
                                    replacement,
                                    substituteCase receiver.Type replacement.Type caseId,
                                    substituteField receiver.Type replacement.Type fieldId
                                )
                            | constant -> constant

                        { Kind = kind; Type = replacementType }

                    let instruction =
                        function
                        | MirDeclareLocal(localId, mutable', typeId) ->
                            MirDeclareLocal(local localId, mutable', substituteType substitution typeId)
                        | MirStoreLocal(localId, stored) -> MirStoreLocal(local localId, value stored)
                        | MirEvaluate evaluated -> MirEvaluate(value evaluated)

                    let terminator =
                        function
                        | MirReturn returned -> MirReturn(value returned)
                        | MirFail failed -> MirFail(value failed)
                        | MirInvoke(target, arguments, success, failure) ->
                            MirInvoke(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirTryResult(result, okCase, success, errorCase, failure) ->
                            let replacement = value result

                            MirTryResult(
                                replacement,
                                substituteCase result.Type replacement.Type okCase,
                                success,
                                substituteCase result.Type replacement.Type errorCase,
                                failure
                            )
                        | MirBranch(condition, yes, no) -> MirBranch(value condition, yes, no)
                        | other -> other

                    { FunctionId = application.FunctionId
                      BodyId = application.BodyId
                      Parameters =
                        template.Function.Parameters
                        |> List.map (fun parameter ->
                            { LocalId = local parameter.LocalId
                              Mode = parameter.Mode
                              Type = substituteType substitution parameter.Type })
                      ResultType = substituteType substitution template.Function.ResultType
                      FailureType = template.Function.FailureType |> Option.map (substituteType substitution)
                      Blocks =
                        template.Function.Blocks
                        |> List.map (fun block ->
                            { block with
                                Instructions = block.Instructions |> List.map instruction
                                Terminator = block.Terminator |> Option.map terminator }) }
                    |> Some))

    let verifyUnchecked (expectedPhase: MirPhase) (builtins: BuiltinTypes) (body: UncheckedMir) =
        if body.Phase <> expectedPhase then
            Error $"MIR007 phase mismatch: expected {expectedPhase}, found {body.Phase}"
        elif body.ModuleName = "" || body.Functions.IsEmpty then
            Error "MIR008 module has no functions"
        else
            let effectiveTypes =
                if expectedPhase = SemanticGeneric then
                    body.Types @ materializeApplications false body
                else
                    body.Types

            let effectiveFunctions =
                if expectedPhase = SemanticGeneric then
                    body.Functions
                    @ (body.FunctionTemplates |> List.map _.Function)
                    @ materializeFunctions false body
                else
                    body.Functions

            let invalidGenericMetadata =
                let validMapping expected mappings =
                    List.length mappings = List.length expected
                    && (mappings |> List.map fst |> Set.ofList) = (expected |> Set.ofList)
                    && (mappings |> List.map snd |> Set.ofList |> Set.count) = List.length mappings

                let concreteTypes =
                    body.Types
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let invalidConcreteApplications =
                    expectedPhase <> SemanticGeneric
                    && ((body.TypeApplications
                         |> List.exists (fun application ->
                             Map.containsKey application.TypeId concreteTypes <> application.Concrete))
                        || (materializeApplications true body
                            |> List.exists (fun definition ->
                                Map.tryFind definition.TypeId concreteTypes <> Some definition)))

                let typeIdentities =
                    (body.Types |> List.map _.TypeId)
                    @ (body.TypeApplications
                       |> List.choose (fun application ->
                           if expectedPhase = SemanticGeneric || not application.Concrete then
                               Some application.TypeId
                           else
                               None))
                    @ (body.TypeTemplates
                       |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.FunctionTemplates
                       |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.Interfaces
                       |> List.collect (fun interface' ->
                           interface'.SelfTypeId
                           :: ((interface'.Parameters |> List.map _.TypeId)
                               @ (interface'.AssociatedTypes |> List.map fst)
                               @ (interface'.Methods
                                  |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))

                let invalidTypeIdentities =
                    (typeIdentities |> Set.ofList |> Set.count) <> typeIdentities.Length
                    || typeIdentities
                       |> List.exists (fun typeId -> typeId = builtins.I32 || typeId = builtins.Bool)

                let typeTemplates =
                    body.TypeTemplates
                    |> List.map (fun template -> template.Definition.TypeId, template)
                    |> Map.ofList

                let functionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template -> template.Function.FunctionId, template)
                    |> Map.ofList

                invalidTypeIdentities
                || invalidConcreteApplications
                || (expectedPhase <> SemanticGeneric
                    && (not body.FunctionTemplates.IsEmpty || not body.FunctionApplications.IsEmpty))
                || typeTemplates.Count <> body.TypeTemplates.Length
                || functionTemplates.Count <> body.FunctionTemplates.Length
                || (body.TypeApplications |> List.map _.TypeId |> Set.ofList |> Set.count)
                   <> body.TypeApplications.Length
                || (body.TypeApplications
                    |> List.map (fun application -> application.TemplateTypeId, application.Arguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.TypeApplications.Length
                || (body.TypeApplications
                    |> List.exists (fun application ->
                        match Map.tryFind application.TemplateTypeId typeTemplates with
                        | None -> true
                        | Some template ->
                            let fields =
                                template.Definition.Fields
                                @ (template.Definition.Cases |> List.collect _.Fields)
                                |> List.map _.FieldId

                            application.Arguments.Length <> template.Parameters.Length
                            || not (validMapping fields application.FieldIds)
                            || not (validMapping (template.Definition.Cases |> List.map _.CaseId) application.CaseIds)))
                || (body.FunctionApplications |> List.map _.FunctionId |> Set.ofList |> Set.count)
                   <> body.FunctionApplications.Length
                || (body.FunctionApplications
                    |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.FunctionApplications.Length
                || (body.FunctionApplications
                    |> List.exists (fun application ->
                        match Map.tryFind application.TemplateFunctionId functionTemplates with
                        | None -> true
                        | Some template ->
                            application.Arguments.Length <> template.Parameters.Length
                            || (application.LocalIds |> List.map fst |> Set.ofList |> Set.count)
                               <> application.LocalIds.Length
                            || (application.LocalIds |> List.map snd |> Set.ofList |> Set.count)
                               <> application.LocalIds.Length))

            let typeApplications =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let typeTemplates =
                body.TypeTemplates
                |> List.map (fun template -> template.Definition.TypeId, template)
                |> Map.ofList

            let typeApplicationsByKey =
                body.TypeApplications
                |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
                |> Map.ofList

            let rec substituteType substitution typeId =
                match Map.tryFind typeId substitution with
                | Some replacement -> replacement
                | None ->
                    match Map.tryFind typeId typeApplications with
                    | None -> typeId
                    | Some application ->
                        let arguments = application.Arguments |> List.map (substituteType substitution)

                        typeApplicationsByKey
                        |> Map.tryFind (application.TemplateTypeId, arguments)
                        |> Option.map _.TypeId
                        |> Option.defaultValue typeId

            let validTypes =
                effectiveTypes
                |> List.map _.TypeId
                |> Set.ofList
                |> Set.add builtins.I32
                |> Set.add builtins.Bool

            let validTypes =
                if expectedPhase = SemanticGeneric || expectedPhase = Instantiated then
                    (body.TypeTemplates
                     |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.FunctionTemplates
                       |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.TypeApplications |> List.map _.TypeId)
                    @ (body.Interfaces
                       |> List.collect (fun interface' ->
                           interface'.SelfTypeId
                           :: ((interface'.Parameters |> List.map _.TypeId)
                               @ (interface'.AssociatedTypes |> List.map fst)
                               @ (interface'.Methods
                                  |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))
                    |> List.fold (fun types typeId -> Set.add typeId types) validTypes
                else
                    validTypes

            let typeDefinitions =
                effectiveTypes
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let validResultApplication typeId =
                match Map.tryFind typeId typeApplications with
                | None -> false
                | Some application ->
                    match Map.tryFind application.TemplateTypeId typeTemplates with
                    | Some template when
                        template.Definition.Name = "Result"
                        && template.Definition.Kind = MirUnion
                        && template.Definition.Fields.IsEmpty
                        && template.Parameters.Length = 2
                        && template.Parameters[0].TypeId <> template.Parameters[1].TypeId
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
                effectiveTypes
                |> List.collect (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
                |> Map.ofList

            let cases =
                effectiveTypes
                |> List.collect (fun definition ->
                    definition.Cases
                    |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
                |> Map.ofList

            let signatures =
                effectiveFunctions
                |> List.map (fun function' ->
                    function'.FunctionId,
                    (function'.Parameters |> List.map _.Mode,
                     function'.Parameters |> List.map _.Type,
                     function'.ResultType,
                     function'.FailureType))
                |> Map.ofList

            let bodyIds = effectiveFunctions |> List.map _.BodyId |> Set.ofList

            let localIds =
                effectiveFunctions
                |> List.collect (fun function' ->
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect (fun block ->
                           block.Instructions
                           |> List.choose (function
                               | MirDeclareLocal(local, _, _) -> Some local
                               | _ -> None))))

            let interfaceIds = body.Interfaces |> List.map _.InterfaceId |> Set.ofList
            let conformanceIds = body.Conformances |> List.map _.ConformanceId |> Set.ofList

            let interfacesById =
                body.Interfaces
                |> List.map (fun value -> value.InterfaceId, value)
                |> Map.ofList

            let interfaceMethods =
                body.Interfaces
                |> List.collect (fun interface' ->
                    interface'.Methods
                    |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
                |> Map.ofList

            let primitiveConst typeId (value: MirValue) =
                match value.Kind with
                | MirInt32Constant _ -> typeId = builtins.I32 && value.Type = typeId
                | MirBooleanConstant _ -> typeId = builtins.Bool && value.Type = typeId
                | _ -> false

            let invalidInterfaceMetadata =
                ((expectedPhase = Specialized
                  || expectedPhase = Primitive
                  || expectedPhase = CodegenReady)
                 && (not body.Interfaces.IsEmpty || not body.Conformances.IsEmpty))
                || interfaceIds.Count <> body.Interfaces.Length
                || conformanceIds.Count <> body.Conformances.Length
                || (body.Conformances
                    |> List.map (fun conformance ->
                        conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.Conformances.Length
                || interfaceMethods.Count
                   <> (body.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
                || (body.Interfaces
                    |> List.exists (fun interface' ->
                        (not interface'.Parameters.IsEmpty
                         && not (
                             interface'.FailureConversion
                             && interface'.Parameters.Length = 1
                             && interface'.Constraints.IsEmpty
                             && interface'.AssociatedTypes.IsEmpty
                             && interface'.AssociatedConsts.IsEmpty
                             && interface'.Methods.Length = 1
                             && interface'.Methods.Head.Parameters.IsEmpty
                             && interface'.Methods.Head.ParameterModes = [ Look ]
                             && interface'.Methods.Head.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                             && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                             && interface'.Methods.Head.FailureType.IsNone
                             && not interface'.Methods.Head.HasDefault
                         ))
                        || not interface'.Constraints.IsEmpty
                        || (interface'.AssociatedTypes
                            |> List.exists (fun (identity, defaultType) ->
                                not (validTypes.Contains identity)
                                || defaultType |> Option.exists (validTypes.Contains >> not)))
                        || (interface'.AssociatedConsts
                            |> List.exists (fun (typeId, value) ->
                                not (validTypes.Contains typeId)
                                || value |> Option.exists (primitiveConst typeId >> not)))
                        || (interface'.Methods
                            |> List.exists (fun method' ->
                                not method'.Parameters.IsEmpty
                                || method'.HasDefault
                                || method'.ParameterModes.Length <> method'.ParameterTypes.Length
                                || not (validTypes.Contains method'.ResultType)
                                || method'.FailureType |> Option.exists (validTypes.Contains >> not)
                                || (method'.ParameterTypes |> List.exists (validTypes.Contains >> not))))))
                || (body.Conformances
                    |> List.exists (fun conformance ->
                        match Map.tryFind conformance.InterfaceId interfacesById with
                        | None -> true
                        | Some interface' ->
                            let slots = conformance.MethodBindings |> List.map fst

                            not (validTypes.Contains conformance.TargetTypeId)
                            || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                            || (conformance.InterfaceArguments |> List.exists (validTypes.Contains >> not))
                            || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
                            || conformance.AssociatedConsts.Length <> interface'.AssociatedConsts.Length
                            || slots.Length <> interface'.Methods.Length
                            || (slots |> Set.ofList)
                               <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                            || (conformance.AssociatedTypes |> List.exists (validTypes.Contains >> not))
                            || (conformance.AssociatedConsts
                                |> List.exists (fun value ->
                                    not (validTypes.Contains value.Type) || not (primitiveConst value.Type value)))
                            || (conformance.MethodBindings
                                |> List.exists (fun (slot, target) ->
                                    match Map.tryFind slot interfaceMethods with
                                    | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                        let substitution =
                                            (List.zip
                                                (interface'.Parameters |> List.map _.TypeId)
                                                conformance.InterfaceArguments)
                                            @ (List.zip
                                                (interface'.AssociatedTypes |> List.map fst)
                                                conformance.AssociatedTypes)
                                            |> Map.ofList
                                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                                        Map.tryFind target signatures
                                        <> Some(
                                            method'.ParameterModes,
                                            method'.ParameterTypes |> List.map (substituteType substitution),
                                            substituteType substitution method'.ResultType,
                                            method'.FailureType |> Option.map (substituteType substitution)
                                        )
                                    | _ -> true))))

            let rec hasValueCycle visiting typeId =
                if Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId typeDefinitions with
                    | None -> false
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

            if invalidGenericMetadata then
                Error "MIR030 invalid generic application metadata"
            elif
                typeDefinitions.Count <> effectiveTypes.Length
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        definition.TypeId = builtins.I32 || definition.TypeId = builtins.Bool))
                || cases.Count
                   <> (effectiveTypes |> List.sumBy (fun definition -> definition.Cases.Length))
                || fields.Count
                   <> (effectiveTypes
                       |> List.sumBy (fun definition ->
                           definition.Fields.Length
                           + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> not (validTypes.Contains field.Type))))
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        match definition.Kind with
                        | MirStruct
                        | MirViewStruct -> not definition.Cases.IsEmpty
                        | MirEnum ->
                            not definition.Fields.IsEmpty
                            || definition.Cases.IsEmpty
                            || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
                        | MirFlagsEnum -> true
                        | MirUnion -> not definition.Fields.IsEmpty || definition.Cases.IsEmpty))
                || (effectiveTypes
                    |> List.exists (fun definition -> hasValueCycle Set.empty definition.TypeId))
            then
                Error "MIR019 invalid type definitions"
            elif invalidInterfaceMetadata then
                Error "MIR027 invalid interface or conformance identity"
            elif
                signatures.Count <> effectiveFunctions.Length
                || bodyIds.Count <> effectiveFunctions.Length
                || (localIds |> Set.ofList |> Set.count) <> localIds.Length
                || not (signatures.ContainsKey body.MainFunctionId)
                || Map.tryFind body.MainFunctionId signatures <> Some([], [], builtins.I32, None)
            then
                Error "MIR009 invalid function identity"
            else
                let verifyFunction (function': MirFunction) =
                    let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

                    if
                        parameterLocals.Count <> function'.Parameters.Length
                        || (function'.Parameters
                            |> List.exists (fun parameter -> not (validTypes.Contains parameter.Type)))
                    then
                        Error "MIR025 invalid parameters"
                    elif not (validTypes.Contains function'.ResultType) then
                        Error "MIR010 invalid result type"
                    elif function'.FailureType |> Option.exists (validTypes.Contains >> not) then
                        Error "MIR036 invalid failure type"
                    elif function'.Blocks.IsEmpty then
                        Error "MIR011 function has no basic block"
                    else
                        let ids =
                            function'.Blocks |> List.map (fun block -> BlockId.value block.Id) |> Set.ofList

                        let declarations =
                            function'.Blocks
                            |> List.collect (fun block ->
                                block.Instructions
                                |> List.choose (function
                                    | MirDeclareLocal(local, mutable', type') -> Some(local, mutable', type')
                                    | _ -> None))

                        let localEntries =
                            (function'.Parameters
                             |> List.map (fun parameter -> parameter.LocalId, parameter.Mode = Change, parameter.Type))
                            @ declarations

                        let locals =
                            localEntries |> List.map (fun (local, _, type') -> local, type') |> Map.ofList

                        let mutableLocals =
                            localEntries
                            |> List.choose (fun (local, mutable', _) -> if mutable' then Some local else None)
                            |> Set.ofList

                        if
                            ids.Count <> function'.Blocks.Length
                            || locals.Count <> localEntries.Length
                            || (declarations
                                |> List.exists (fun (_, _, type') -> not (validTypes.Contains type')))
                        then
                            Error "MIR012 duplicate block identity"
                        else
                            let mutable problem: string option = None

                            let blocks =
                                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                            let predecessors =
                                function'.Blocks
                                |> List.collect (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(_, _, success, failure))
                                    | Some(MirTryResult(_, _, success, _, failure))
                                    | Some(MirBranch(_, success, failure)) -> [ success, block.Id; failure, block.Id ]
                                    | Some(MirGoto target) -> [ target, block.Id ]
                                    | _ -> [])
                                |> List.groupBy fst
                                |> List.map (fun (target, entries) -> target, entries |> List.map snd |> Set.ofList)
                                |> Map.ofList

                            let dedicatedEdges predecessor success failure =
                                success <> failure
                                && Map.tryFind success predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind failure predecessors = Some(Set.singleton predecessor)

                            let invokeValues =
                                function'.Blocks
                                |> List.choose (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(target, _, success, failure)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, Some failureType) ->
                                            Some(block.Id, (successType, failureType, success, failure))
                                        | _ -> None
                                    | _ -> None)
                                |> Map.ofList

                            let incoming =
                                Dictionary<BlockId, Set<LocalId> * Set<LocalId> * Set<MirValue * CaseId>>()

                            let queue = Queue<BlockId>()
                            let reached = HashSet<BlockId>()

                            let merge target (assigned, available, facts) =
                                match incoming.TryGetValue target with
                                | true, (knownAssigned, knownAvailable, knownFacts) ->
                                    let next =
                                        Set.intersect knownAssigned assigned,
                                        Set.intersect knownAvailable available,
                                        Set.intersect knownFacts facts

                                    if next <> (knownAssigned, knownAvailable, knownFacts) then
                                        incoming[target] <- next
                                        queue.Enqueue target
                                | _ ->
                                    incoming.Add(target, (assigned, available, facts))
                                    queue.Enqueue target

                            let verify currentBlock assigned facts value =
                                verifyValue
                                    builtins
                                    validTypes
                                    typeDefinitions
                                    fields
                                    cases
                                    signatures
                                    interfaceMethods
                                    substituteType
                                    locals
                                    mutableLocals
                                    assigned
                                    facts
                                    invokeValues
                                    currentBlock
                                    value

                            let rec usesLocal local (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal candidate -> candidate = local
                                | MirCall(_, arguments)
                                | MirInterfaceCall(_, _, _, arguments)
                                | MirSumCase(_, _, arguments) -> arguments |> List.exists (usesLocal local)
                                | MirUnary(_, operand)
                                | MirPass(_, _, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> usesLocal local operand
                                | MirBinary(left, _, right) -> usesLocal local left || usesLocal local right
                                | MirProduct(_, values) -> values |> List.exists (snd >> usesLocal local)
                                | _ -> false

                            let rec isCopy visiting typeId =
                                if typeId = builtins.I32 || typeId = builtins.Bool then
                                    true
                                elif Set.contains typeId visiting then
                                    true
                                else
                                    match Map.tryFind typeId typeDefinitions with
                                    | None -> false
                                    | Some definition ->
                                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                        |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)

                            let callAuthority (arguments: MirValue list) =
                                let seen = Dictionary<LocalId, PassingMode * bool * bool>()

                                let rec rootLocal (value: MirValue) =
                                    match value.Kind with
                                    | MirLoadLocal local -> Some local
                                    | MirField(receiver, _) -> rootLocal receiver
                                    | _ -> None

                                arguments
                                |> List.tryPick (fun argument ->
                                    match argument.Kind with
                                    | MirPass(mode, retires, passed) ->
                                        match rootLocal passed with
                                        | Some local ->
                                            match seen.TryGetValue local with
                                            | true, (previousMode, previousRetires, previousCopy) when
                                                previousMode = Change
                                                || previousRetires
                                                || ((mode = Change || retires) && not previousCopy)
                                                ->
                                                Some "MIR033 conflicting call authority"
                                            | _ ->
                                                let copy = isCopy Set.empty argument.Type

                                                seen[local] <-
                                                    match seen.TryGetValue local with
                                                    | true, (previousMode, previousRetires, previousCopy) ->
                                                        (if mode = Change then Change else previousMode),
                                                        previousRetires || retires,
                                                        previousCopy && copy
                                                    | _ -> mode, retires, copy

                                                None
                                        | None -> None
                                    | _ -> None)

                            let rec ownership available (value: MirValue) =
                                let fold state (values: MirValue list) =
                                    values
                                    |> List.fold
                                        (fun state value ->
                                            state |> Result.bind (fun available -> ownership available value))
                                        state

                                let arguments available (values: MirValue list) =
                                    match callAuthority values with
                                    | Some problem -> Error problem
                                    | None ->
                                        values
                                        |> List.fold
                                            (fun state (argument: MirValue) ->
                                                state
                                                |> Result.bind (fun available ->
                                                    match argument.Kind with
                                                    | MirPass(mode, retires, passed) ->
                                                        ownership available passed
                                                        |> Result.bind (fun available ->
                                                            match mode, retires, passed.Kind with
                                                            | Take, true, MirLoadLocal local ->
                                                                Ok(Set.remove local available)
                                                            | Take, false, MirLoadLocal _ when
                                                                not (isCopy Set.empty passed.Type)
                                                                ->
                                                                Error "MIR032 implicit Take requires Copy"
                                                            | Take, _, MirField _ ->
                                                                Error "MIR032 field Take requires place analysis"
                                                            | Take, true, _ ->
                                                                Error "MIR032 retiring Take requires a local"
                                                            | Look, true, _
                                                            | Change, true, _ ->
                                                                Error "MIR032 non-Take argument retires"
                                                            | _ -> Ok available)
                                                    | _ -> Error "MIR032 call argument has no passing form"))
                                            (Ok available)

                                match value.Kind with
                                | MirLoadLocal local when available.Contains local -> Ok available
                                | MirLoadLocal _ -> Error "MIR032 use of retired local"
                                | MirCall(_, values)
                                | MirInterfaceCall(_, _, _, values) -> arguments available values
                                | MirInvokeSuccess _
                                | MirInvokeFailure _ -> Ok available
                                | MirPass _ -> Error "MIR032 passing form outside call"
                                | MirUnary(_, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> ownership available operand
                                | MirBinary(left, _, right) ->
                                    ownership available left
                                    |> Result.bind (fun available -> ownership available right)
                                | MirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
                                | MirSumCase(_, _, values) -> values |> fold (Ok available)
                                | _ -> Ok available

                            let simulate propagate (block: MirBlock) initialAssigned initialAvailable initialFacts =
                                let mutable assigned = initialAssigned
                                let mutable available = initialAvailable
                                let mutable facts = initialFacts

                                for instruction in block.Instructions do
                                    if problem.IsNone then
                                        match instruction with
                                        | MirDeclareLocal(local, _, _) ->
                                            assigned <- Set.remove local assigned
                                            available <- Set.remove local available

                                            facts <-
                                                facts
                                                |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                                        | MirStoreLocal(local, value) when Map.tryFind local locals = Some value.Type ->
                                            if assigned.Contains local && not (mutableLocals.Contains local) then
                                                problem <- Some "MIR013 assignment requires mutable local"
                                            else
                                                match
                                                    verify block.Id assigned facts value, ownership available value
                                                with
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                                | Ok(), Ok nextAvailable ->
                                                    assigned <- Set.add local assigned
                                                    available <- Set.add local nextAvailable

                                                    facts <-
                                                        facts
                                                        |> Set.filter (fun (receiver, _) ->
                                                            not (usesLocal local receiver))
                                        | MirEvaluate value ->
                                            match verify block.Id assigned facts value, ownership available value with
                                            | Ok(), Ok nextAvailable -> available <- nextAvailable
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR013 invalid local instruction"

                                if problem.IsNone then
                                    match block.Terminator with
                                    | Some(MirReturn value) when value.Type = function'.ResultType ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirFail value) when function'.FailureType = Some value.Type ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirInvoke(target, arguments, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, Some _) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            let infallibleSignatures =
                                                Map.add target (modes, types, resultType, None) signatures

                                            match
                                                verifyValue
                                                    builtins
                                                    validTypes
                                                    typeDefinitions
                                                    fields
                                                    cases
                                                    infallibleSignatures
                                                    interfaceMethods
                                                    substituteType
                                                    locals
                                                    mutableLocals
                                                    assigned
                                                    facts
                                                    invokeValues
                                                    block.Id
                                                    callValue,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR037 invoke requires a failing function"
                                    | Some(MirTryResult(result, okCase, success, errorCase, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        ->
                                        match Map.tryFind okCase cases, Map.tryFind errorCase cases with
                                        | Some(okOwner, ok), Some(errorOwner, error) when
                                            okOwner = result.Type
                                            && errorOwner = result.Type
                                            && okCase <> errorCase
                                            && (match result.Kind with
                                                | MirLoadLocal _ -> true
                                                | _ -> false)
                                            && (Map.tryFind result.Type typeDefinitions
                                                |> Option.exists (fun definition ->
                                                    validResultApplication result.Type
                                                    && definition.Kind = MirUnion
                                                    && ok.Fields.Length = 1
                                                    && error.Fields.Length = 1
                                                    && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList
                                                        [ okCase; errorCase ]))
                                            ->
                                            match verify block.Id assigned facts result, ownership available result with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, Set.add (result, okCase) facts)

                                                merge
                                                    failure
                                                    (assigned, nextAvailable, Set.add (result, errorCase) facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR038 invalid try Result edges"
                                    | Some(MirGoto target) when ids.Contains(BlockId.value target) ->
                                        if propagate then
                                            merge target (assigned, available, facts)
                                    | Some(MirBranch(condition, whenTrue, whenFalse)) when
                                        condition.Type = builtins.Bool
                                        && ids.Contains(BlockId.value whenTrue)
                                        && ids.Contains(BlockId.value whenFalse)
                                        ->
                                        match
                                            verify block.Id assigned facts condition, ownership available condition
                                        with
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                        | Ok(), Ok nextAvailable when propagate ->
                                            match condition.Kind with
                                            | MirCaseTest(receiver, caseId) ->
                                                merge
                                                    whenTrue
                                                    (assigned, nextAvailable, Set.add (receiver, caseId) facts)

                                                merge
                                                    whenFalse
                                                    (assigned, nextAvailable, Set.remove (receiver, caseId) facts)
                                            | _ ->
                                                merge whenTrue (assigned, nextAvailable, facts)
                                                merge whenFalse (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                    | Some MirUnreachable -> ()
                                    | None -> problem <- Some "MIR014 block has no terminator"
                                    | _ -> problem <- Some "MIR015 invalid terminator"

                            let parameterAssignments = parameterLocals

                            incoming.Add(
                                function'.Blocks.Head.Id,
                                (parameterAssignments, parameterAssignments, Set.empty)
                            )

                            queue.Enqueue function'.Blocks.Head.Id

                            while queue.Count > 0 && problem.IsNone do
                                let blockId = queue.Dequeue()
                                reached.Add blockId |> ignore
                                let assigned, available, facts = incoming[blockId]
                                simulate true blocks[blockId] assigned available facts

                            if problem.IsNone then
                                let allAssigned = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                                for block in function'.Blocks do
                                    if problem.IsNone && not (reached.Contains block.Id) then
                                        simulate false block allAssigned allAssigned Set.empty

                            match problem with
                            | Some value -> Error value
                            | None -> Ok()

                effectiveFunctions
                |> List.map verifyFunction
                |> List.tryFind Result.isError
                |> Option.defaultValue (Ok())
                |> Result.map (fun () -> body)

    let private lowerFunction
        (builtins: BuiltinTypes)
        (fieldDefinitions: Map<FieldId, HirFieldDefinition>)
        (cases: Map<CaseId, HirCaseDefinition>)
        (body: HirBody)
        =
        let drafts = ResizeArray<BlockDraft>()

        let createBlock () =
            let block =
                { Id = BlockId.create drafts.Count
                  Instructions = ResizeArray()
                  Terminator = None }

            drafts.Add block
            block

        let boolValue value =
            { Kind = MirBooleanConstant value
              Type = builtins.Bool }

        let rec patternCondition subject pattern =
            match pattern with
            | HirWildcard
            | HirBinding _ -> boolValue true
            | HirInt32Pattern value ->
                { Kind =
                    MirBinary(
                        subject,
                        MirEqual,
                        { Kind = MirInt32Constant value
                          Type = builtins.I32 }
                    )
                  Type = builtins.Bool }
            | HirInt32RangePattern(lower, upper, inclusive) ->
                let constant value =
                    { Kind = MirInt32Constant value
                      Type = builtins.I32 }

                { Kind =
                    MirBinary(
                        { Kind = MirBinary(subject, MirGreaterEqual, constant lower)
                          Type = builtins.Bool },
                        MirAnd,
                        { Kind = MirBinary(subject, (if inclusive then MirLessEqual else MirLess), constant upper)
                          Type = builtins.Bool }
                    )
                  Type = builtins.Bool }
            | HirBooleanPattern value ->
                { Kind = MirBinary(subject, MirEqual, boolValue value)
                  Type = builtins.Bool }
            | HirCasePattern(_, caseId, _) ->
                { Kind = MirCaseTest(subject, caseId)
                  Type = builtins.Bool }
            | HirProductPattern _ -> boolValue true

        let rec bindPattern (block: BlockDraft) (subject: MirValue) (pattern: HirPattern) =
            match pattern with
            | HirWildcard
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ -> ()
            | HirBinding local ->
                block.Instructions.Add(MirDeclareLocal(local, false, subject.Type))
                block.Instructions.Add(MirStoreLocal(local, subject))
            | HirCasePattern(_, caseId, payload) ->
                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.iter (fun (field, pattern) ->
                    bindPattern
                        block
                        { Kind = MirCasePayload(subject, caseId, field.FieldId)
                          Type = field.Type }
                        pattern)
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.iter (fun (fieldId, pattern) ->
                    bindPattern
                        block
                        { Kind = MirField(subject, fieldId)
                          Type = fieldDefinitions[fieldId].Type }
                        pattern)

        let rec branchPattern (block: BlockDraft) subject pattern success failure =
            match pattern with
            | HirWildcard
            | HirBinding _ -> block.Terminator <- Some(MirGoto success)
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ ->
                block.Terminator <- Some(MirBranch(patternCondition subject pattern, success, failure))
            | HirCasePattern(_, caseId, payload) ->
                let payloadBlock = createBlock ()

                block.Terminator <-
                    Some(
                        MirBranch(
                            { Kind = MirCaseTest(subject, caseId)
                              Type = builtins.Bool },
                            payloadBlock.Id,
                            failure
                        )
                    )

                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.map (fun (field, pattern) ->
                    { Kind = MirCasePayload(subject, caseId, field.FieldId)
                      Type = field.Type },
                    pattern)
                |> branchPatterns payloadBlock success failure
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.map (fun (fieldId, pattern) ->
                    { Kind = MirField(subject, fieldId)
                      Type = fieldDefinitions[fieldId].Type },
                    pattern)
                |> branchPatterns block success failure

        and branchPatterns (block: BlockDraft) success failure patterns =
            match patterns with
            | [] -> block.Terminator <- Some(MirGoto success)
            | [ subject, pattern ] -> branchPattern block subject pattern success failure
            | (subject, pattern) :: rest ->
                let next = createBlock ()
                branchPattern block subject pattern next.Id failure
                branchPatterns next success failure rest

        let mutable capturedFailureTarget: (LocalId * BlockId * TypeId) option = None

        let rec capturedFailures (expression: HirExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | HirCall(_, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
            | HirFail(value, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirTryResult(value, _, _, _, _, _, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirCall(_, _, _, arguments)
            | HirInterfaceCall(_, _, _, arguments)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirPass(_, _, operand)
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

        let rec lowerExpressions block expressions =
            match expressions with
            | [] -> block, []
            | expression :: rest ->
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    block, [ value ]
                else
                    let block, values = lowerExpressions block rest
                    block, value :: values

        and lowerExpression (block: BlockDraft) (expression: HirExpression) : BlockDraft * MirValue =
            let result kind =
                block, { Kind = kind; Type = expression.Type }

            match expression.Kind with
            | HirInt32Constant value -> result (MirInt32Constant value)
            | HirBooleanConstant value -> result (MirBooleanConstant value)
            | HirLocal local -> result (MirLoadLocal local)
            | HirPass(mode, retires, passed) ->
                let block, passed = lowerExpression block passed

                block,
                { Kind = MirPass(mode, retires, passed)
                  Type = expression.Type }
            | HirCall(target, None, None, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirCall(target, arguments)
                      Type = expression.Type }
            | HirCall(target, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirInvoke(target, arguments, successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = failureType }

                    let failed =
                        match conversion with
                        | HirFailureIdentity -> failed
                        | HirFailureFrom functionId ->
                            { Kind =
                                MirCall(
                                    functionId,
                                    [ { Kind = MirPass(Look, false, failed)
                                        Type = failed.Type } ]
                                )
                              Type = body.FailureType |> Option.defaultValue failureType }

                    failureBlock.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCall(target, Some failureType, Some HirCapture, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id
                        block.Terminator <- Some(MirInvoke(target, arguments, successBlock.Id, failureBlock.Id))

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = failureType }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured failure call has the wrong boundary type"
                    | None -> invalidOp "captured failure call escaped catch/attempt HIR"
            | HirCall _ -> invalidOp "malformed HIR call failure metadata"
            | HirInterfaceCall(subject, interfaceId, target, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirInterfaceCall(subject, interfaceId, target, arguments)
                      Type = expression.Type }
            | HirUnary(HirNegate, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirNegate, operand)
                  Type = expression.Type }
            | HirBinary(left, operation, right) ->
                let block, left = lowerExpression block left

                let block, right =
                    if block.Terminator.IsSome then
                        block, left
                    else
                        lowerExpression block right

                let operation =
                    match operation with
                    | HirAdd -> MirAdd
                    | HirSubtract -> MirSubtract
                    | HirMultiply -> MirMultiply
                    | HirDivide -> MirDivide
                    | HirRemainder -> MirRemainder
                    | HirEqual -> MirEqual
                    | HirNotEqual -> MirNotEqual
                    | HirLess -> MirLess
                    | HirLessEqual -> MirLessEqual
                    | HirGreater -> MirGreater
                    | HirGreaterEqual -> MirGreaterEqual

                block,
                { Kind = MirBinary(left, operation, right)
                  Type = expression.Type }
            | HirProduct(typeId, fields) ->
                let block, values = lowerExpressions block (fields |> List.map snd)

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirProduct(typeId, List.zip (fields |> List.map fst) values)
                      Type = expression.Type }
            | HirField(receiver, field) ->
                let block, receiver = lowerExpression block receiver

                block,
                { Kind = MirField(receiver, field)
                  Type = expression.Type }
            | HirSumCase(typeId, caseId, payload) ->
                let block, payload = lowerExpressions block payload

                if block.Terminator.IsSome then
                    block,
                    { payload.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirSumCase(typeId, caseId, payload)
                      Type = expression.Type }
            | HirIs(subject, subjectLocal, pattern, resultLocal) ->
                let block, subject = lowerExpression block subject

                if block.Terminator.IsSome then
                    block, { subject with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                    block.Instructions.Add(MirStoreLocal(subjectLocal, subject))
                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, builtins.Bool))
                    let whenTrue, whenFalse, joinBlock = createBlock (), createBlock (), createBlock ()

                    branchPattern
                        block
                        { Kind = MirLoadLocal subjectLocal
                          Type = subject.Type }
                        pattern
                        whenTrue.Id
                        whenFalse.Id

                    whenTrue.Instructions.Add(MirStoreLocal(resultLocal, boolValue true))
                    whenTrue.Terminator <- Some(MirGoto joinBlock.Id)
                    whenFalse.Instructions.Add(MirStoreLocal(resultLocal, boolValue false))
                    whenFalse.Terminator <- Some(MirGoto joinBlock.Id)

                    joinBlock,
                    { Kind = MirLoadLocal resultLocal
                      Type = builtins.Bool }
            | HirFail(value, failureType, failure) ->
                let block, value = lowerExpression block value

                if block.Terminator.IsSome then
                    block, { value with Type = expression.Type }
                else
                    match failure, capturedFailureTarget with
                    | HirCapture, Some(errorLocal, failureTarget, targetType) when
                        failureType = value.Type && targetType = failureType
                        ->
                        block.Instructions.Add(MirStoreLocal(errorLocal, value))
                        block.Terminator <- Some(MirGoto failureTarget)
                        block, { value with Type = expression.Type }
                    | HirPropagate conversion, _ ->
                        let value =
                            match conversion with
                            | HirFailureIdentity -> value
                            | HirFailureFrom functionId ->
                                { Kind =
                                    MirCall(
                                        functionId,
                                        [ { Kind = MirPass(Look, false, value)
                                            Type = value.Type } ]
                                    )
                                  Type = failureType }

                        block.Terminator <- Some(MirFail value)
                        block, { value with Type = expression.Type }
                    | _ -> invalidOp "captured fail escaped its boundary"
            | HirCatch(value, errorLocal, handler, resultLocal) ->
                let failureType =
                    match capturedFailure value with
                    | Some value -> value
                    | None -> invalidOp "catch HIR has no stable captured failure type"

                block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                block.Instructions.Add(MirDeclareLocal(errorLocal, false, failureType))
                let failureBlock, joinBlock = createBlock (), createBlock ()
                let previousCapture = capturedFailureTarget
                capturedFailureTarget <- Some(errorLocal, failureBlock.Id, failureType)
                let successEnd, succeeded = lowerExpression block value
                capturedFailureTarget <- previousCapture
                let mutable hasSuccess = false

                if successEnd.Terminator.IsNone then
                    hasSuccess <- true
                    successEnd.Instructions.Add(MirStoreLocal(resultLocal, succeeded))
                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                let handlerEnd, handled = lowerExpression failureBlock handler

                if handlerEnd.Terminator.IsNone then
                    hasSuccess <- true
                    handlerEnd.Instructions.Add(MirStoreLocal(resultLocal, handled))
                    handlerEnd.Terminator <- Some(MirGoto joinBlock.Id)

                if not hasSuccess then
                    joinBlock.Terminator <- Some MirUnreachable

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | HirAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                let failureType =
                    match capturedFailure value with
                    | Some value -> value
                    | None -> invalidOp "attempt HIR has no stable captured failure type"

                block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                block.Instructions.Add(MirDeclareLocal(errorLocal, false, failureType))
                let failureBlock, joinBlock = createBlock (), createBlock ()
                let previousCapture = capturedFailureTarget
                capturedFailureTarget <- Some(errorLocal, failureBlock.Id, failureType)
                let successEnd, succeeded = lowerExpression block value
                capturedFailureTarget <- previousCapture

                if successEnd.Terminator.IsNone then
                    successEnd.Instructions.Add(
                        MirStoreLocal(
                            resultLocal,
                            { Kind = MirSumCase(expression.Type, okCase, [ succeeded ])
                              Type = expression.Type }
                        )
                    )

                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                failureBlock.Instructions.Add(
                    MirStoreLocal(
                        resultLocal,
                        { Kind =
                            MirSumCase(
                                expression.Type,
                                errorCase,
                                [ { Kind = MirLoadLocal errorLocal
                                    Type = failureType } ]
                            )
                          Type = expression.Type }
                    )
                )

                failureBlock.Terminator <- Some(MirGoto joinBlock.Id)

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | HirTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                let block, value = lowerExpression block value

                if block.Terminator.IsSome then
                    block, { value with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, value.Type))
                    block.Instructions.Add(MirStoreLocal(resultLocal, value))

                    let value =
                        { Kind = MirLoadLocal resultLocal
                          Type = value.Type }

                    let successBlock, failureBlock = createBlock (), createBlock ()
                    block.Terminator <- Some(MirTryResult(value, okCase, successBlock.Id, errorCase, failureBlock.Id))

                    let failed =
                        { Kind = MirCasePayload(value, errorCase, errorField)
                          Type = fieldDefinitions[errorField].Type }

                    match failure, capturedFailureTarget with
                    | HirCapture, Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        failureBlock.Instructions.Add(MirStoreLocal(errorLocal, failed))
                        failureBlock.Terminator <- Some(MirGoto failureTarget)
                    | HirPropagate conversion, _ ->
                        let failed =
                            match conversion with
                            | HirFailureIdentity -> failed
                            | HirFailureFrom functionId ->
                                { Kind =
                                    MirCall(
                                        functionId,
                                        [ { Kind = MirPass(Look, false, failed)
                                            Type = failed.Type } ]
                                    )
                                  Type = body.FailureType |> Option.defaultValue failed.Type }

                        failureBlock.Terminator <- Some(MirFail failed)
                    | _ -> invalidOp "captured try escaped its boundary"

                    successBlock,
                    { Kind = MirCasePayload(value, okCase, okField)
                      Type = expression.Type }
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                let block, subject = lowerExpression block subject

                if block.Terminator.IsSome then
                    block, { subject with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                    block.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                    let subject =
                        { Kind = MirLoadLocal subjectLocal
                          Type = subject.Type }

                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                    let joinBlock = createBlock ()
                    let mutable testBlock = block
                    let mutable hasSuccess = false

                    for arm in arms do
                        let armBlock = createBlock ()
                        let nextTest = createBlock ()

                        branchPattern testBlock subject arm.Pattern armBlock.Id nextTest.Id
                        bindPattern armBlock subject arm.Pattern

                        let valueStart =
                            match arm.Condition with
                            | None -> armBlock
                            | Some conditionExpression ->
                                let valueBlock = createBlock ()

                                match conditionExpression.Kind with
                                | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                                    let conditionEnd, conditionSubject = lowerExpression armBlock subjectExpression

                                    if conditionEnd.Terminator.IsNone then
                                        conditionEnd.Instructions.Add(
                                            MirDeclareLocal(subjectLocal, false, conditionSubject.Type)
                                        )

                                        conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, conditionSubject))

                                        let conditionSubject =
                                            { Kind = MirLoadLocal subjectLocal
                                              Type = conditionSubject.Type }

                                        branchPattern conditionEnd conditionSubject pattern valueBlock.Id nextTest.Id
                                        bindPattern valueBlock conditionSubject pattern
                                    else
                                        valueBlock.Terminator <- Some MirUnreachable
                                | _ ->
                                    let conditionEnd, condition = lowerExpression armBlock conditionExpression

                                    if conditionEnd.Terminator.IsNone then
                                        conditionEnd.Terminator <-
                                            Some(MirBranch(condition, valueBlock.Id, nextTest.Id))
                                    else
                                        valueBlock.Terminator <- Some MirUnreachable

                                valueBlock

                        if valueStart.Terminator.IsNone then
                            let valueEnd, value = lowerExpression valueStart arm.Value

                            if valueEnd.Terminator.IsNone then
                                hasSuccess <- true
                                valueEnd.Instructions.Add(MirStoreLocal(resultLocal, value))
                                valueEnd.Terminator <- Some(MirGoto joinBlock.Id)

                        testBlock <- nextTest

                    testBlock.Terminator <- Some MirUnreachable

                    if not hasSuccess then
                        joinBlock.Terminator <- Some MirUnreachable

                    joinBlock,
                    { Kind = MirLoadLocal resultLocal
                      Type = expression.Type }

        let rec lowerStatements (current: BlockDraft option) breakTarget continueTarget statements =
            match current, statements with
            | current, [] -> current
            | None, _ -> None
            | Some block, statement :: rest ->
                let next =
                    match statement with
                    | HirLocalDeclaration(local, mutable', value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsSome then
                            None
                        else
                            block.Instructions.Add(MirDeclareLocal(local, mutable', value.Type))
                            block.Instructions.Add(MirStoreLocal(local, value))
                            Some block
                    | HirAssignment(local, value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsSome then
                            None
                        else
                            block.Instructions.Add(MirStoreLocal(local, value))
                            Some block
                    | HirExpressionStatement(value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsSome then
                            None
                        else
                            block.Instructions.Add(MirEvaluate value)
                            Some block
                    | HirReturn(value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsNone then
                            block.Terminator <- Some(MirReturn value)

                        None
                    | HirIf(condition, whenTrue, whenFalse, _) ->
                        let conditionExpression = condition

                        let trueBlock, falseBlock, joinBlock =
                            createBlock (), createBlock (), createBlock ()

                        let mutable conditionContinues = true

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression block subjectExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                                conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                                let subject =
                                    { Kind = MirLoadLocal subjectLocal
                                      Type = subject.Type }

                                branchPattern conditionEnd subject pattern trueBlock.Id falseBlock.Id
                                bindPattern trueBlock subject pattern
                        | _ ->
                            let conditionEnd, condition = lowerExpression block conditionExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Terminator <- Some(MirBranch(condition, trueBlock.Id, falseBlock.Id))

                        if not conditionContinues then
                            trueBlock.Terminator <- Some MirUnreachable
                            falseBlock.Terminator <- Some MirUnreachable
                            joinBlock.Terminator <- Some MirUnreachable
                            None
                        else
                            let trueEnd = lowerStatements (Some trueBlock) breakTarget continueTarget whenTrue

                            let falseEnd =
                                lowerStatements (Some falseBlock) breakTarget continueTarget whenFalse

                            for ending in [ trueEnd; falseEnd ] do
                                match ending with
                                | Some value -> value.Terminator <- Some(MirGoto joinBlock.Id)
                                | None -> ()

                            if trueEnd.IsNone && falseEnd.IsNone then
                                joinBlock.Terminator <- Some MirUnreachable
                                None
                            else
                                Some joinBlock
                    | HirWhile(condition, body, _) ->
                        let conditionExpression = condition

                        let conditionBlock, bodyBlock, exitBlock =
                            createBlock (), createBlock (), createBlock ()

                        block.Terminator <- Some(MirGoto conditionBlock.Id)

                        let mutable conditionContinues = true

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression conditionBlock subjectExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                                conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                                let subject =
                                    { Kind = MirLoadLocal subjectLocal
                                      Type = subject.Type }

                                branchPattern conditionEnd subject pattern bodyBlock.Id exitBlock.Id
                                bindPattern bodyBlock subject pattern
                        | _ ->
                            let conditionEnd, condition = lowerExpression conditionBlock conditionExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Terminator <- Some(MirBranch(condition, bodyBlock.Id, exitBlock.Id))

                        if not conditionContinues then
                            bodyBlock.Terminator <- Some MirUnreachable
                            exitBlock.Terminator <- Some MirUnreachable
                            None
                        else
                            match
                                lowerStatements (Some bodyBlock) (Some exitBlock.Id) (Some conditionBlock.Id) body
                            with
                            | Some ending -> ending.Terminator <- Some(MirGoto conditionBlock.Id)
                            | None -> ()

                            Some exitBlock
                    | HirLoop(body, _) ->
                        let bodyBlock, exitBlock = createBlock (), createBlock ()
                        block.Terminator <- Some(MirGoto bodyBlock.Id)

                        match lowerStatements (Some bodyBlock) (Some exitBlock.Id) (Some bodyBlock.Id) body with
                        | Some ending -> ending.Terminator <- Some(MirGoto bodyBlock.Id)
                        | None -> ()

                        Some exitBlock
                    | HirBreak _ ->
                        match breakTarget with
                        | Some target ->
                            block.Terminator <- Some(MirGoto target)
                            None
                        | None -> None
                    | HirContinue _ ->
                        match continueTarget with
                        | Some target ->
                            block.Terminator <- Some(MirGoto target)
                            None
                        | None -> None
                    | HirBlock(statements, _) -> lowerStatements (Some block) breakTarget continueTarget statements

                lowerStatements next breakTarget continueTarget rest

        let entry = createBlock ()
        lowerStatements (Some entry) None None body.Statements |> ignore

        { FunctionId = body.FunctionId
          BodyId = body.BodyId
          Parameters =
            body.Parameters
            |> List.map (fun parameter ->
                { LocalId = parameter.LocalId
                  Mode = parameter.Mode
                  Type = parameter.Type })
          ResultType = body.ResultType
          FailureType = body.FailureType
          Blocks =
            drafts
            |> Seq.map (fun (block: BlockDraft) ->
                ({ Id = block.Id
                   Instructions = block.Instructions |> Seq.toList
                   Terminator = block.Terminator }
                : MirBlock))
            |> Seq.toList }

    let lower builtins (verifiedHir: VerifiedHir) =
        let hir = Hir.value verifiedHir

        let templates =
            hir.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            hir.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            hir.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let rec substitute substitution typeId =
            match Map.tryFind typeId substitution with
            | Some replacement -> replacement
            | None ->
                match Map.tryFind typeId applications with
                | None -> typeId
                | Some application ->
                    let arguments = application.Arguments |> List.map (substitute substitution)

                    applicationsByKey
                    |> Map.tryFind (application.TemplateTypeId, arguments)
                    |> Option.map _.TypeId
                    |> Option.defaultValue typeId

        let materializedApplications =
            hir.TypeApplications
            |> List.choose (fun application ->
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

        let allTypes = hir.Types @ materializedApplications

        let cases =
            allTypes
            |> List.collect _.Cases
            |> List.map (fun case -> case.CaseId, case)
            |> Map.ofList

        let fieldDefinitions =
            allTypes
            |> List.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> List.map (fun field -> field.FieldId, field)
            |> Map.ofList

        let lowerField (field: HirFieldDefinition) : MirFieldDefinition =
            { FieldId = field.FieldId
              Type = field.Type }

        let lowerConstant (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant number ->
                { Kind = MirInt32Constant number
                  Type = value.Type }
            | HirBooleanConstant boolean ->
                { Kind = MirBooleanConstant boolean
                  Type = value.Type }
            | _ -> failwith "verified associated const is not primitive"

        MirBody(
            builtins,
            { Phase = SemanticGeneric
              ModuleName = hir.ModuleName
              MainFunctionId = hir.MainFunctionId
              Types =
                hir.Types
                |> List.map (fun definition ->
                    { TypeId = definition.TypeId
                      Name = definition.Name
                      Kind =
                        match definition.Kind with
                        | HirStruct -> MirStruct
                        | HirViewStruct -> MirViewStruct
                        | HirEnum -> MirEnum
                        | HirFlagsEnum -> MirFlagsEnum
                        | HirUnion -> MirUnion
                      Fields = definition.Fields |> List.map lowerField
                      Cases =
                        definition.Cases
                        |> List.map (fun case ->
                            { CaseId = case.CaseId
                              Name = case.Name
                              Fields = case.Fields |> List.map lowerField }) })
              TypeTemplates =
                hir.TypeTemplates
                |> List.map (fun template ->
                    { Definition =
                        { TypeId = template.Definition.TypeId
                          Name = template.Definition.Name
                          Kind =
                            match template.Definition.Kind with
                            | HirStruct -> MirStruct
                            | HirViewStruct -> MirViewStruct
                            | HirEnum -> MirEnum
                            | HirFlagsEnum -> MirFlagsEnum
                            | HirUnion -> MirUnion
                          Fields = template.Definition.Fields |> List.map lowerField
                          Cases =
                            template.Definition.Cases
                            |> List.map (fun case ->
                                { CaseId = case.CaseId
                                  Name = case.Name
                                  Fields = case.Fields |> List.map lowerField }) }
                      Parameters = template.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId }) })
              TypeApplications =
                hir.TypeApplications
                |> List.map (fun application ->
                    { TypeId = application.TypeId
                      TemplateTypeId = application.TemplateTypeId
                      Arguments = application.Arguments
                      FieldIds = application.FieldIds
                      CaseIds = application.CaseIds
                      Concrete = application.Concrete })
              FunctionTemplates =
                hir.FunctionTemplates
                |> List.map (fun template ->
                    { Function = lowerFunction builtins fieldDefinitions cases template.Body
                      Parameters = template.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId }) })
              FunctionApplications =
                hir.FunctionApplications
                |> List.map (fun application ->
                    { FunctionId = application.FunctionId
                      BodyId = application.BodyId
                      TemplateFunctionId = application.TemplateFunctionId
                      Arguments = application.Arguments
                      LocalIds = application.LocalIds
                      Concrete = application.Concrete })
              Interfaces =
                hir.Interfaces
                |> List.map (fun interface' ->
                    { InterfaceId = interface'.InterfaceId
                      SelfTypeId = interface'.SelfTypeId
                      FailureConversion = interface'.FailureConversion
                      Parameters =
                        interface'.Parameters
                        |> List.map (fun parameter -> { TypeId = parameter.TypeId })
                      Constraints =
                        interface'.Constraints
                        |> List.map (fun constraint' ->
                            { Subject = constraint'.Subject
                              InterfaceId = constraint'.InterfaceId
                              Arguments = constraint'.Arguments })
                      AssociatedTypes = interface'.AssociatedTypes
                      AssociatedConsts =
                        interface'.AssociatedConsts
                        |> List.map (fun (typeId, value) -> typeId, (value |> Option.map lowerConstant))
                      Methods =
                        interface'.Methods
                        |> List.map (fun method' ->
                            { FunctionId = method'.FunctionId
                              Parameters =
                                method'.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId })
                              ParameterModes = method'.ParameterModes
                              ParameterTypes = method'.ParameterTypes
                              ResultType = method'.ResultType
                              FailureType = method'.FailureType
                              HasDefault = method'.HasDefault }) })
              Conformances =
                hir.Conformances
                |> List.map (fun conformance ->
                    { ConformanceId = conformance.ConformanceId
                      TargetTypeId = conformance.TargetTypeId
                      InterfaceId = conformance.InterfaceId
                      InterfaceArguments = conformance.InterfaceArguments
                      AssociatedTypes = conformance.AssociatedTypes
                      AssociatedConsts = conformance.AssociatedConsts |> List.map lowerConstant
                      MethodBindings = conformance.MethodBindings })
              Functions = hir.Bodies |> List.map (lowerFunction builtins fieldDefinitions cases) }
        )

    let private transition expected next (MirBody(builtins, body)) =
        verifyUnchecked expected builtins body
        |> Result.bind (fun _ ->
            let nextBody = { body with Phase = next } in

            verifyUnchecked next builtins nextBody
            |> Result.map (fun verified -> MirBody(builtins, verified)))

    let private resolveInterfaceCalls (body: UncheckedMir) =
        let conformances =
            body.Conformances
            |> List.map (fun conformance -> (conformance.TargetTypeId, conformance.InterfaceId), conformance)
            |> Map.ofList

        let rec mapResults transform values =
            match values with
            | [] -> Ok []
            | value :: rest ->
                transform value
                |> Result.bind (fun transformed ->
                    mapResults transform rest
                    |> Result.map (fun transformedRest -> transformed :: transformedRest))

        let rec value (input: MirValue) =
            let result kind = Ok { input with Kind = kind }

            match input.Kind with
            | MirPass(mode, retires, passed) ->
                value passed
                |> Result.bind (fun passed -> result (MirPass(mode, retires, passed)))
            | MirInterfaceCall(subject, interfaceId, slot, arguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    match Map.tryFind (subject, interfaceId) conformances with
                    | None ->
                        Error(
                            $"MIR028 no exact conformance for type #{TypeId.value subject} and interface #{InterfaceId.value interfaceId}"
                        )
                    | Some conformance ->
                        match conformance.MethodBindings |> List.tryFind (fst >> (=) slot) with
                        | Some(_, target) -> result (MirCall(target, arguments))
                        | None -> Error $"MIR029 conformance has no binding for method #{FunctionId.value slot}")
            | MirCall(target, arguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments -> result (MirCall(target, arguments)))
            | MirUnary(operation, operand) ->
                value operand
                |> Result.bind (fun operand -> result (MirUnary(operation, operand)))
            | MirBinary(left, operation, right) ->
                value left
                |> Result.bind (fun left ->
                    value right
                    |> Result.bind (fun right -> result (MirBinary(left, operation, right))))
            | MirProduct(typeId, fields) ->
                fields
                |> mapResults (fun (fieldId, fieldValue) ->
                    value fieldValue |> Result.map (fun fieldValue -> fieldId, fieldValue))
                |> Result.bind (fun fields -> result (MirProduct(typeId, fields)))
            | MirField(receiver, fieldId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirField(receiver, fieldId)))
            | MirSumCase(typeId, caseId, payload) ->
                mapResults value payload
                |> Result.bind (fun payload -> result (MirSumCase(typeId, caseId, payload)))
            | MirCaseTest(receiver, caseId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirCaseTest(receiver, caseId)))
            | MirCasePayload(receiver, caseId, fieldId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirCasePayload(receiver, caseId, fieldId)))
            | _ -> Ok input

        let instruction =
            function
            | MirStoreLocal(local, stored) -> value stored |> Result.map (fun stored -> MirStoreLocal(local, stored))
            | MirEvaluate evaluated -> value evaluated |> Result.map MirEvaluate
            | declaration -> Ok declaration

        let terminator =
            function
            | MirReturn returned -> value returned |> Result.map MirReturn
            | MirFail failed -> value failed |> Result.map MirFail
            | MirInvoke(target, arguments, success, failure) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvoke(target, arguments, success, failure))
            | MirTryResult(result, okCase, success, errorCase, failure) ->
                value result
                |> Result.map (fun result -> MirTryResult(result, okCase, success, errorCase, failure))
            | MirBranch(condition, yes, no) ->
                value condition |> Result.map (fun condition -> MirBranch(condition, yes, no))
            | other -> Ok other

        body.Functions
        |> mapResults (fun function' ->
            function'.Blocks
            |> mapResults (fun block ->
                mapResults instruction block.Instructions
                |> Result.bind (fun instructions ->
                    match block.Terminator with
                    | None ->
                        Ok
                            { block with
                                Instructions = instructions }
                    | Some current ->
                        terminator current
                        |> Result.map (fun current ->
                            { block with
                                Instructions = instructions
                                Terminator = Some current })))
            |> Result.map (fun blocks -> { function' with Blocks = blocks }))

    let instantiate body : Result<MirBody<InstantiatedState>, string> =
        let (MirBody(builtins, generic)) = body

        verifyUnchecked SemanticGeneric builtins generic
        |> Result.bind (fun _ ->
            let instantiated =
                { generic with
                    Phase = Instantiated
                    Types = generic.Types @ materializeApplications true generic
                    Functions = generic.Functions @ materializeFunctions true generic
                    FunctionTemplates = []
                    FunctionApplications = [] }

            verifyUnchecked Instantiated builtins instantiated
            |> Result.map (fun verified -> MirBody(builtins, verified)))

    let specialize body : Result<MirBody<SpecializedState>, string> =
        let (MirBody(builtins, instantiated)) = body

        verifyUnchecked Instantiated builtins instantiated
        |> Result.bind (fun _ ->
            resolveInterfaceCalls instantiated
            |> Result.bind (fun functions ->
                let specialized =
                    { instantiated with
                        Phase = Specialized
                        Interfaces = []
                        Conformances = []
                        Functions = functions }

                verifyUnchecked Specialized builtins specialized
                |> Result.map (fun verified -> MirBody(builtins, verified))))

    let primitive body : Result<MirBody<PrimitiveState>, string> = transition Specialized Primitive body

    let codegenReady body =
        transition Primitive CodegenReady body
        |> Result.map (fun verified -> VerifiedCodegenReady verified)

    let value (VerifiedCodegenReady(MirBody(_, body))) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _))) = builtins

    let fingerprint (MirBody(_, body)) =
        ContentHash.ofString (sprintf "%A" body)

    let dump (VerifiedCodegenReady(MirBody(_, body))) =
        let value (value: MirValue) = sprintf "%A" value.Kind

        let terminator =
            function
            | Some(MirReturn result) -> $"return {value result}"
            | Some(MirFail result) -> $"fail {value result}"
            | Some(MirInvoke(target, _, success, failure)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirTryResult(_, _, success, _, failure)) ->
                $"try-result bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirGoto target) -> $"goto bb{BlockId.value target}"
            | Some(MirBranch(condition, yes, no)) ->
                $"branch {value condition} bb{BlockId.value yes} bb{BlockId.value no}"
            | Some MirUnreachable -> "unreachable"
            | None -> "invalid"

        let functions =
            body.Functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block -> $"bb{BlockId.value block.Id}: {terminator block.Terminator}")
                    |> String.concat "\n" in

                $"func#{FunctionId.value function'.FunctionId}\n{blocks}\n")
            |> String.concat ""

        $"mir CodegenReady {body.ModuleName}\n{functions}"

    let tryAdmitUnchecked builtins body =
        verifyUnchecked CodegenReady builtins body |> Result.map ignore
