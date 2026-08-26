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
    | MirPass of int * PassingMode * bool * MirValue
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
    | MirRegisterDefer of CleanupId * (LocalId * MirValue) list
    | MirRunDefers of CleanupId list
    | MirStorageReclaim of LocalId * TypeId

type MirTerminator =
    | MirReturn of MirValue
    | MirFail of MirValue
    | MirInvoke of FunctionId * MirValue list * BlockId * BlockId
    | MirInvokeNoPanic of FunctionId * MirValue list * BlockId
    | MirInvokePanic of FunctionId * MirValue list * BlockId * BlockId
    | MirInvokeFailurePanic of FunctionId * MirValue list * BlockId * BlockId * BlockId
    | MirInterfaceInvokePanic of TypeId * InterfaceId * FunctionId * MirValue list * BlockId * BlockId
    | MirBoxCreate of TypeId * TypeId * MirValue list * BlockId * BlockId
    | MirSystemBoxAllocate of TypeId * TypeId * MirValue list * BlockId * BlockId
    | MirTryResult of MirValue * CaseId * BlockId * CaseId * BlockId
    | MirPanic
    | MirTrap
    | MirGoto of BlockId
    | MirBranch of MirValue * BlockId * BlockId
    | MirUnreachable

type MirBlock =
    { Id: BlockId
      Instructions: MirInstruction list
      Terminator: MirTerminator option }

type MirParameter =
    { LocalId: LocalId
      IsUsing: bool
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
    | MirBox of TypeId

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
      ParameterNames: string list
      ParameterUsings: bool list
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
                        arguments
                        |> List.sortBy (fun argument ->
                            match argument.Kind with
                            | MirPass(index, _, _, _) -> index
                            | _ -> -1)
                        |> List.mapi (fun index argument ->
                            let expectedMode = parameterModes[index]
                            let expectedType = parameterTypes[index]

                            match argument.Kind with
                            | MirPass(parameterIndex, mode, retires, passed) when
                                parameterIndex = index
                                && mode = expectedMode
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
                    | _ -> Error $"MIR003 invalid call target or signature #{FunctionId.value target}"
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
                            arguments
                            |> List.sortBy (fun argument ->
                                match argument.Kind with
                                | MirPass(index, _, _, _) -> index
                                | _ -> -1)
                            |> List.mapi (fun index argument ->
                                let expectedMode = method'.ParameterModes[index]
                                let expectedType = parameterTypes[index]

                                match argument.Kind with
                                | MirPass(parameterIndex, mode, retires, passed) when
                                    parameterIndex = index
                                    && mode = expectedMode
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

    let private materializeApplications (builtins: BuiltinTypes) concreteOnly (body: UncheckedMir) =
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
            if application.TemplateTypeId = builtins.Box && application.Arguments.Length = 1 then
                Some
                    { TypeId = application.TypeId
                      Name = "Box"
                      Kind = MirBox application.Arguments.Head
                      Fields = []
                      Cases = [] }
            else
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
                            | MirPass(index, mode, retires, passed) -> MirPass(index, mode, retires, value passed)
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
                        | MirRegisterDefer(cleanupId, actions) ->
                            MirRegisterDefer(
                                cleanupId,
                                actions |> List.map (fun (localId, stored) -> local localId, value stored)
                            )
                        | MirRunDefers cleanupIds -> MirRunDefers cleanupIds
                        | MirStorageReclaim(localId, typeId) ->
                            MirStorageReclaim(local localId, substituteType substitution typeId)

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
                        | MirInvokeNoPanic(target, arguments, success) ->
                            MirInvokeNoPanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success
                            )
                        | MirInvokePanic(target, arguments, success, panic) ->
                            MirInvokePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                panic
                            )
                        | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                            MirInvokeFailurePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure,
                                panic
                            )
                        | MirInterfaceInvokePanic(subject, interfaceId, target, arguments, success, panic) ->
                            MirInterfaceInvokePanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                panic
                            )
                        | MirBoxCreate(payloadType, boxType, arguments, success, failure) ->
                            MirBoxCreate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure) ->
                            MirSystemBoxAllocate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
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
                              IsUsing = parameter.IsUsing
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
        let verifyCleanupFlow (function': MirFunction) =
            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let incoming = Dictionary<BlockId, (CleanupId * (LocalId * MirValue) list) list>()
            let queue = Queue<BlockId>()
            let registrations = HashSet<CleanupId>()
            let mutable problem = None

            for block in function'.Blocks do
                for instruction in block.Instructions do
                    match instruction with
                    | MirRegisterDefer(cleanupId, actions) when
                        expectedPhase <> Primitive && expectedPhase <> CodegenReady
                        ->
                        if actions.IsEmpty || not (registrations.Add cleanupId) then
                            problem <- Some "MIR048 invalid defer registration"
                    | MirRunDefers cleanupIds when expectedPhase <> Primitive && expectedPhase <> CodegenReady ->
                        if cleanupIds.IsEmpty then
                            problem <- Some "MIR049 invalid defer run"
                    | MirRegisterDefer _
                    | MirRunDefers _ -> problem <- Some "MIR050 semantic defer reached primitive MIR"
                    | _ -> ()

            let merge target stack =
                match incoming.TryGetValue target with
                | true, known when known <> stack -> problem <- Some "MIR049 defer stack mismatch"
                | true, _ -> ()
                | _ ->
                    incoming[target] <- stack
                    queue.Enqueue target

            let rec valueLocals (value: MirValue) =
                let many values = values |> List.collect valueLocals

                match value.Kind with
                | MirLoadLocal local -> [ local ]
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values)
                | MirSumCase(_, _, values) -> many values
                | MirPass(_, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> valueLocals nested
                | MirBinary(left, _, right) -> valueLocals left @ valueLocals right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> valueLocals)
                | _ -> []

            let rec retiredLocals (value: MirValue) =
                let many values = values |> List.collect retiredLocals

                match value.Kind with
                | MirPass(_, Take, true, { Kind = MirLoadLocal local }) -> [ local ]
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values)
                | MirSumCase(_, _, values) -> many values
                | MirPass(_, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> retiredLocals nested
                | MirBinary(left, _, right) -> retiredLocals left @ retiredLocals right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> retiredLocals)
                | _ -> []

            let pinnedLocals stack =
                stack
                |> List.collect (fun (_, actions) ->
                    actions |> List.collect (fun (local, value) -> local :: valueLocals value))
                |> Set.ofList

            let instructionRetirements =
                function
                | MirStoreLocal(_, value)
                | MirEvaluate value -> retiredLocals value
                | _ -> []

            let terminatorRetirements =
                function
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _)) -> retiredLocals value
                | Some(MirInvoke(_, arguments, _, _))
                | Some(MirInvokeNoPanic(_, arguments, _))
                | Some(MirInvokePanic(_, arguments, _, _))
                | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _))
                | Some(MirBoxCreate(_, _, arguments, _, _))
                | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> arguments |> List.collect retiredLocals
                | _ -> []

            let drain () =
                while queue.Count > 0 && problem.IsNone do
                    let block = blocks[queue.Dequeue()]
                    let mutable stack = incoming[block.Id]

                    for instruction in block.Instructions do
                        if problem.IsNone then
                            if instructionRetirements instruction |> List.exists (pinnedLocals stack).Contains then
                                problem <- Some "MIR051 active defer local is retired"

                            match instruction with
                            | MirRegisterDefer(cleanupId, actions) -> stack <- (cleanupId, actions) :: stack
                            | MirRunDefers cleanupIds when cleanupIds.Length <= stack.Length ->
                                if (stack |> List.take cleanupIds.Length |> List.map fst) <> cleanupIds then
                                    problem <- Some "MIR049 defer run is not exact LIFO"
                                else
                                    stack <- List.skip cleanupIds.Length stack
                            | MirRunDefers _ -> problem <- Some "MIR049 defer run exceeds active stack"
                            | _ -> ()

                    if problem.IsNone then
                        if
                            terminatorRetirements block.Terminator
                            |> List.exists (pinnedLocals stack).Contains
                        then
                            problem <- Some "MIR051 active defer local is retired"

                        let successors =
                            match block.Terminator with
                            | Some(MirInvoke(_, _, success, failure))
                            | Some(MirBoxCreate(_, _, _, success, failure))
                            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                            | Some(MirTryResult(_, _, success, _, failure))
                            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
                            | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                            | Some(MirInvokePanic(_, _, success, panic))
                            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) -> [ success; panic ]
                            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                            | Some(MirGoto target) -> [ target ]
                            | Some(MirReturn _) when not stack.IsEmpty ->
                                problem <- Some "MIR049 return bypasses active defer"
                                []
                            | _ -> []

                        successors |> List.iter (fun target -> merge target stack)

            if problem.IsNone then
                incoming[function'.Blocks.Head.Id] <- []
                queue.Enqueue function'.Blocks.Head.Id
                drain ()

            for block in function'.Blocks do
                if problem.IsNone && not (incoming.ContainsKey block.Id) then
                    incoming[block.Id] <- []
                    queue.Enqueue block.Id
                    drain ()

            match problem with
            | Some value -> Error value
            | None -> Ok()

        if body.Phase <> expectedPhase then
            Error $"MIR007 phase mismatch: expected {expectedPhase}, found {body.Phase}"
        elif body.ModuleName = "" || body.Functions.IsEmpty then
            Error "MIR008 module has no functions"
        else
            let effectiveTypes =
                if expectedPhase = SemanticGeneric then
                    body.Types @ materializeApplications builtins false body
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
                        || (materializeApplications builtins true body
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
                       |> List.exists (fun typeId ->
                           typeId = builtins.I32
                           || typeId = builtins.Bool
                           || typeId = builtins.Allocator
                           || typeId = builtins.Box
                           || typeId = builtins.AllocError)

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
                        | None when application.TemplateTypeId = builtins.Box ->
                            application.Arguments.Length <> 1
                            || (application.Arguments.Head <> builtins.I32
                                && application.Arguments.Head <> builtins.Bool)
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None -> true
                        | Some template ->
                            let fields =
                                template.Definition.Fields
                                @ (template.Definition.Cases |> List.collect _.Fields)
                                |> List.map _.FieldId

                            application.Arguments.Length <> template.Parameters.Length
                            || List.contains builtins.Allocator application.Arguments
                            || (application.Arguments
                                |> List.exists (fun typeId ->
                                    body.TypeApplications
                                    |> List.exists (fun nested ->
                                        nested.TypeId = typeId && nested.TemplateTypeId = builtins.Box)))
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
                            || List.contains builtins.Allocator application.Arguments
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
                |> Set.add builtins.Allocator
                |> Set.add builtins.AllocError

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

            let functionUsings =
                effectiveFunctions
                |> List.map (fun function' -> function'.FunctionId, (function'.Parameters |> List.map _.IsUsing))
                |> Map.ofList

            let mutable panicFunctions =
                effectiveFunctions
                |> List.choose (fun function' ->
                    if function'.Blocks |> List.exists (fun block -> block.Terminator = Some MirPanic) then
                        Some function'.FunctionId
                    else
                        None)
                |> Set.ofList

            let mutable panicChanged = true

            let panicSlots functions =
                body.Conformances
                |> List.collect _.MethodBindings
                |> List.choose (fun (slot, target) -> if Set.contains target functions then Some slot else None)
                |> Set.ofList

            while panicChanged do
                let slots = panicSlots panicFunctions

                let next =
                    effectiveFunctions
                    |> List.fold
                        (fun state function' ->
                            if
                                function'.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(target, _, _, _))
                                    | Some(MirInvokeFailurePanic(target, _, _, _, _)) ->
                                        panicFunctions.Contains target
                                    | Some(MirInterfaceInvokePanic(_, _, slot, _, _, _)) -> slots.Contains slot
                                    | _ -> false)
                            then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                panicChanged <- next <> panicFunctions
                panicFunctions <- next

            let panicInterfaceMethods = panicSlots panicFunctions

            let nonPanicSignatures =
                signatures
                |> Map.filter (fun functionId _ -> not (panicFunctions.Contains functionId))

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
                                || method'.ParameterNames.Length <> method'.ParameterTypes.Length
                                || method'.ParameterUsings.Length <> method'.ParameterTypes.Length
                                || method'.ParameterModes.Length <> method'.ParameterTypes.Length
                                || (List.zip method'.ParameterUsings method'.ParameterModes
                                    |> List.exists (fun (using', mode) -> using' && mode <> Look))
                                || not (validTypes.Contains method'.ResultType)
                                || method'.ResultType = builtins.Allocator
                                || method'.FailureType
                                   |> Option.exists (fun typeId ->
                                       not (validTypes.Contains typeId)
                                       || typeId = builtins.Allocator
                                       || (Map.tryFind typeId typeDefinitions
                                           |> Option.exists (fun definition ->
                                               match definition.Kind with
                                               | MirBox _ -> true
                                               | _ -> false)))
                                || List.zip3 method'.ParameterTypes method'.ParameterUsings method'.ParameterModes
                                   |> List.exists (fun (typeId, using', mode) ->
                                       (typeId = builtins.Allocator && (not using' || mode <> Look))
                                       || (mode <> Take
                                           && (Map.tryFind typeId typeDefinitions
                                               |> Option.exists (fun definition ->
                                                   match definition.Kind with
                                                   | MirBox _ -> true
                                                   | _ -> false))))
                                || (method'.ParameterTypes |> List.exists (validTypes.Contains >> not))))))
                || (body.Conformances
                    |> List.exists (fun conformance ->
                        match Map.tryFind conformance.InterfaceId interfacesById with
                        | None -> true
                        | Some interface' ->
                            let slots = conformance.MethodBindings |> List.map fst

                            not (validTypes.Contains conformance.TargetTypeId)
                            || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                            || List.contains builtins.Allocator conformance.InterfaceArguments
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

                                        Map.tryFind target functionUsings <> Some method'.ParameterUsings
                                        || Map.tryFind target signatures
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

            let rec containsBox visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirBox _ } -> true
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> containsBox (Set.add typeId visiting) field.Type)
                    | None -> false

            if invalidGenericMetadata then
                Error "MIR030 invalid generic application metadata"
            elif
                typeDefinitions.Count <> effectiveTypes.Length
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        definition.TypeId = builtins.I32
                        || definition.TypeId = builtins.Bool
                        || definition.TypeId = builtins.Allocator))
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
                        |> List.exists (fun field ->
                            not (validTypes.Contains field.Type)
                            || field.Type = builtins.Allocator
                            || containsBox Set.empty field.Type)))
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
                        | MirUnion -> not definition.Fields.IsEmpty || definition.Cases.IsEmpty
                        | MirBox payload ->
                            not definition.Fields.IsEmpty
                            || not definition.Cases.IsEmpty
                            || (payload <> builtins.I32 && payload <> builtins.Bool)))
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
                || (match
                        Map.tryFind body.MainFunctionId signatures, Map.tryFind body.MainFunctionId functionUsings
                    with
                    | Some([], [], result, None), Some [] when result = builtins.I32 -> false
                    | Some([ Look ], [ allocator ], result, None), Some [ true ] when
                        allocator = builtins.Allocator && result = builtins.I32
                        ->
                        false
                    | _ -> true)
            then
                Error "MIR009 invalid function identity"
            else
                let verifyFunction (function': MirFunction) =
                    let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

                    if
                        parameterLocals.Count <> function'.Parameters.Length
                        || (function'.Parameters
                            |> List.exists (fun parameter ->
                                not (validTypes.Contains parameter.Type)
                                || (parameter.IsUsing && parameter.Mode <> Look)
                                || (parameter.Type = builtins.Allocator
                                    && (not parameter.IsUsing || parameter.Mode <> Look))
                                || (Map.tryFind parameter.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirBox _ -> parameter.Mode <> Take
                                        | _ -> false))))
                    then
                        Error "MIR025 invalid parameters"
                    elif
                        not (validTypes.Contains function'.ResultType)
                        || function'.ResultType = builtins.Allocator
                    then
                        Error "MIR010 invalid result type"
                    elif
                        function'.FailureType
                        |> Option.exists (fun typeId ->
                            not (validTypes.Contains typeId)
                            || typeId = builtins.Allocator
                            || (Map.tryFind typeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _ -> true
                                    | _ -> false)))
                    then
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
                                |> List.exists (fun (_, _, type') ->
                                    not (validTypes.Contains type') || type' = builtins.Allocator))
                        then
                            Error "MIR012 duplicate block identity"
                        else
                            let mutable problem: string option = None

                            let blocks =
                                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                            let rec validCleanupValue (value: MirValue) =
                                (value.Type = builtins.I32 || value.Type = builtins.Bool)
                                && (match value.Kind with
                                    | MirInt32Constant _
                                    | MirBooleanConstant _
                                    | MirLoadLocal _ -> true
                                    | _ -> false)

                            let panicContinuation target =
                                Map.tryFind target blocks
                                |> Option.exists (fun block ->
                                    block.Terminator = Some MirPanic
                                    && (if expectedPhase = Primitive || expectedPhase = CodegenReady then
                                            block.Instructions
                                            |> List.forall (function
                                                | MirStorageReclaim _ -> true
                                                | MirStoreLocal(local, value) ->
                                                    mutableLocals.Contains local
                                                    && Map.tryFind local locals = Some value.Type
                                                    && validCleanupValue value
                                                | _ -> false)
                                        else
                                            block.Instructions.IsEmpty))

                            let predecessors =
                                function'.Blocks
                                |> List.collect (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(_, _, success, failure))
                                    | Some(MirBoxCreate(_, _, _, success, failure))
                                    | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                                    | Some(MirTryResult(_, _, success, _, failure))
                                    | Some(MirBranch(_, success, failure)) -> [ success, block.Id; failure, block.Id ]
                                    | Some(MirInvokePanic(_, _, success, panic)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirInvokeNoPanic(_, _, success)) -> [ success, block.Id ]
                                    | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) ->
                                        [ success, block.Id; failure, block.Id; panic, block.Id ]
                                    | Some(MirGoto target) -> [ target, block.Id ]
                                    | _ -> [])
                                |> List.groupBy fst
                                |> List.map (fun (target, entries) -> target, entries |> List.map snd |> Set.ofList)
                                |> Map.ofList

                            let dedicatedEdges predecessor success failure =
                                success <> failure
                                && Map.tryFind success predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind failure predecessors = Some(Set.singleton predecessor)

                            let dedicatedEdge predecessor successor =
                                Map.tryFind successor predecessors = Some(Set.singleton predecessor)

                            let dedicatedPanicEdges predecessor success failure panic =
                                success <> failure
                                && success <> panic
                                && failure <> panic
                                && Map.tryFind success predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind failure predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind panic predecessors = Some(Set.singleton predecessor)

                            let invokeValues =
                                function'.Blocks
                                |> List.choose (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(target, _, success, failure)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, Some failureType) ->
                                            Some(block.Id, (successType, failureType, success, failure))
                                        | _ -> None
                                    | Some(MirInvokeFailurePanic(target, _, success, failure, _)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, Some failureType) ->
                                            Some(block.Id, (successType, failureType, success, failure))
                                        | _ -> None
                                    | Some(MirInvokePanic(target, _, success, _)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, None) ->
                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirInvokeNoPanic(target, _, success)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, None) ->
                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, _, success, _)) ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(owner, interface', method') when owner = interfaceId ->
                                            let successType =
                                                substituteType
                                                    (Map.ofList [ interface'.SelfTypeId, subject ])
                                                    method'.ResultType

                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirBoxCreate(_, boxType, _, success, failure))
                                    | Some(MirSystemBoxAllocate(_, boxType, _, success, failure)) ->
                                        Some(block.Id, (boxType, builtins.AllocError, success, failure))
                                    | _ -> None)
                                |> Map.ofList

                            let incoming =
                                Dictionary<BlockId, Set<LocalId> * Set<LocalId> * Set<MirValue * CaseId>>()

                            let queue = Queue<BlockId>()
                            let reached = HashSet<BlockId>()

                            let storageAvailable available =
                                available
                                |> Set.filter (fun local ->
                                    Map.tryFind local locals
                                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirBox _ -> true
                                        | _ -> false))

                            let merge target (assigned, available, facts) =
                                match incoming.TryGetValue target with
                                | true, (knownAssigned, knownAvailable, knownFacts) ->
                                    if storageAvailable knownAvailable <> storageAvailable available then
                                        problem <- Some "MIR043 storage ownership differs across control-flow join"
                                    else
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

                            let rec hasUnauthenticatedPanicCall (value: MirValue) =
                                let nested values =
                                    values |> List.exists hasUnauthenticatedPanicCall

                                match value.Kind with
                                | MirInterfaceCall(subject, interfaceId, slot, arguments) ->
                                    let panics =
                                        match expectedPhase with
                                        | SemanticGeneric -> panicInterfaceMethods.Contains slot
                                        | Instantiated ->
                                            body.Conformances
                                            |> List.tryFind (fun conformance ->
                                                conformance.TargetTypeId = subject
                                                && conformance.InterfaceId = interfaceId)
                                            |> Option.bind (fun conformance ->
                                                conformance.MethodBindings
                                                |> List.tryFind (fst >> (=) slot)
                                                |> Option.map snd)
                                            |> Option.exists panicFunctions.Contains
                                        | _ -> false

                                    panics || nested arguments
                                | MirCall(_, arguments)
                                | MirSumCase(_, _, arguments) -> nested arguments
                                | MirPass(_, _, _, operand)
                                | MirUnary(_, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> hasUnauthenticatedPanicCall operand
                                | MirBinary(left, _, right) ->
                                    hasUnauthenticatedPanicCall left || hasUnauthenticatedPanicCall right
                                | MirProduct(_, fields) -> fields |> List.exists (snd >> hasUnauthenticatedPanicCall)
                                | _ -> false

                            let verify currentBlock assigned facts value =
                                if hasUnauthenticatedPanicCall value then
                                    Error "MIR039 panic-capable interface call requires a panic invoke"
                                else
                                    verifyValue
                                        builtins
                                        validTypes
                                        typeDefinitions
                                        fields
                                        cases
                                        nonPanicSignatures
                                        interfaceMethods
                                        substituteType
                                        locals
                                        mutableLocals
                                        assigned
                                        facts
                                        invokeValues
                                        currentBlock
                                        value

                            let verifyInvokeArguments
                                (currentBlock: BlockId)
                                (assigned: Set<LocalId>)
                                (facts: Set<MirValue * CaseId>)
                                (modes: PassingMode list)
                                (types: TypeId list)
                                (arguments: MirValue list)
                                =
                                if modes.Length <> arguments.Length || types.Length <> arguments.Length then
                                    Error "MIR002 call argument passing mode mismatch"
                                else
                                    arguments
                                    |> List.sortBy (fun argument ->
                                        match argument.Kind with
                                        | MirPass(index, _, _, _) -> index
                                        | _ -> -1)
                                    |> List.mapi (fun index argument ->
                                        let expectedMode = modes[index]
                                        let expectedType = types[index]

                                        match argument.Kind with
                                        | MirPass(parameterIndex, mode, retires, passed) when
                                            parameterIndex = index
                                            && mode = expectedMode
                                            && (mode = Take || not retires)
                                            && argument.Type = expectedType
                                            && passed.Type = expectedType
                                            && (mode <> Change
                                                || (match passed.Kind with
                                                    | MirLoadLocal local -> mutableLocals.Contains local
                                                    | _ -> false))
                                            ->
                                            verify currentBlock assigned facts passed
                                        | _ -> Error "MIR002 call argument passing mode mismatch")
                                    |> List.tryFind Result.isError
                                    |> Option.defaultValue (Ok())

                            let rec usesLocal local (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal candidate -> candidate = local
                                | MirCall(_, arguments)
                                | MirInterfaceCall(_, _, _, arguments)
                                | MirSumCase(_, _, arguments) -> arguments |> List.exists (usesLocal local)
                                | MirUnary(_, operand)
                                | MirPass(_, _, _, operand)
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
                                        match definition.Kind with
                                        | MirBox _ -> false
                                        | _ ->
                                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                            |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)

                            let isBox typeId =
                                Map.tryFind typeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _ -> true
                                    | _ -> false)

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
                                    | MirPass(_, mode, retires, passed) ->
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
                                                    | MirPass(_, mode, retires, passed) ->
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
                                let materializedBoxInvokes = HashSet<BlockId>()

                                let rec claimBoxInvokes (value: MirValue) =
                                    let all values = values |> List.forall claimBoxInvokes

                                    match value.Kind with
                                    | MirInvokeSuccess predecessor when isBox value.Type ->
                                        materializedBoxInvokes.Add predecessor
                                    | MirPass(_, _, _, operand)
                                    | MirUnary(_, operand)
                                    | MirField(operand, _)
                                    | MirCaseTest(operand, _)
                                    | MirCasePayload(operand, _, _) -> claimBoxInvokes operand
                                    | MirCall(_, arguments)
                                    | MirInterfaceCall(_, _, _, arguments)
                                    | MirSumCase(_, _, arguments) -> all arguments
                                    | MirBinary(left, _, right) -> claimBoxInvokes left && claimBoxInvokes right
                                    | MirProduct(_, values) -> values |> List.map snd |> all
                                    | _ -> true

                                for instruction in block.Instructions do
                                    if problem.IsNone then
                                        match instruction with
                                        | MirDeclareLocal(local, _, _) ->
                                            assigned <- Set.remove local assigned
                                            available <- Set.remove local available

                                            facts <-
                                                facts
                                                |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                                        | MirStoreLocal(local, value) when
                                            value.Type <> builtins.Allocator
                                            && Map.tryFind local locals = Some value.Type
                                            ->
                                            if not (claimBoxInvokes value) then
                                                problem <- Some "MIR046 Box invoke result is already materialized"
                                            elif
                                                isBox value.Type
                                                && (assigned.Contains local
                                                    || (match value.Kind with
                                                        | MirLoadLocal _ -> true
                                                        | _ -> false))
                                            then
                                                problem <- Some "MIR045 Box store requires a fresh owner"
                                            elif assigned.Contains local && not (mutableLocals.Contains local) then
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
                                        | MirEvaluate value when not (claimBoxInvokes value) ->
                                            problem <- Some "MIR046 Box invoke result is already materialized"
                                        | MirEvaluate value when
                                            Map.tryFind value.Type typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirBox _ -> true
                                                | _ -> false)
                                            ->
                                            problem <- Some "MIR044 owned Box value cannot be discarded"
                                        | MirEvaluate value ->
                                            match verify block.Id assigned facts value, ownership available value with
                                            | Ok(), Ok nextAvailable -> available <- nextAvailable
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | MirRegisterDefer(_, actions) when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && not actions.IsEmpty
                                            ->
                                            for local, value in actions do
                                                if problem.IsNone then
                                                    match
                                                        Map.tryFind local locals,
                                                        verify block.Id assigned facts value,
                                                        ownership available value
                                                    with
                                                    | Some typeId, Ok(), Ok _ when
                                                        mutableLocals.Contains local
                                                        && typeId = value.Type
                                                        && (typeId = builtins.I32 || typeId = builtins.Bool)
                                                        && validCleanupValue value
                                                        ->
                                                        ()
                                                    | _ -> problem <- Some "MIR048 invalid defer action"
                                        | MirRunDefers cleanupIds when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && not cleanupIds.IsEmpty
                                            ->
                                            ()
                                        | MirStorageReclaim(local, typeId) when
                                            (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                            && Map.tryFind local locals = Some typeId
                                            && (Map.tryFind typeId typeDefinitions
                                                |> Option.exists (fun definition ->
                                                    match definition.Kind with
                                                    | MirBox _ -> true
                                                    | _ -> false))
                                            && assigned.Contains local
                                            && available.Contains local
                                            ->
                                            available <- Set.remove local available
                                        | _ -> problem <- Some "MIR013 invalid local instruction"

                                if problem.IsNone then
                                    let terminatorValues =
                                        match block.Terminator with
                                        | Some(MirReturn value)
                                        | Some(MirFail value)
                                        | Some(MirTryResult(value, _, _, _, _))
                                        | Some(MirBranch(value, _, _)) -> [ value ]
                                        | Some(MirInvoke(_, arguments, _, _))
                                        | Some(MirInvokeNoPanic(_, arguments, _))
                                        | Some(MirInvokePanic(_, arguments, _, _))
                                        | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                                        | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _))
                                        | Some(MirBoxCreate(_, _, arguments, _, _))
                                        | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> arguments
                                        | _ -> []

                                    if not (terminatorValues |> List.forall claimBoxInvokes) then
                                        problem <- Some "MIR046 Box invoke result is already materialized"

                                if problem.IsNone then
                                    let hasUnreclaimedStorage available =
                                        (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && (available
                                            |> Set.exists (fun local ->
                                                Map.tryFind local locals
                                                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                                |> Option.exists (fun definition ->
                                                    match definition.Kind with
                                                    | MirBox _ -> true
                                                    | _ -> false)))

                                    match block.Terminator with
                                    | Some(MirReturn value) when value.Type = function'.ResultType ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok nextAvailable ->
                                            let nextAvailable =
                                                match value.Kind, Map.tryFind value.Type typeDefinitions with
                                                | MirLoadLocal local, Some { Kind = MirBox _ } ->
                                                    Set.remove local nextAvailable
                                                | _ -> nextAvailable

                                            if hasUnreclaimedStorage nextAvailable then
                                                problem <- Some "MIR042 final storage owner was not reclaimed"
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirFail value) when function'.FailureType = Some value.Type ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok nextAvailable when hasUnreclaimedStorage nextAvailable ->
                                            problem <- Some "MIR042 final storage owner was not reclaimed"
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some MirPanic when hasUnreclaimedStorage available ->
                                        problem <- Some "MIR042 final storage owner was not reclaimed"
                                    | Some MirPanic
                                    | Some MirTrap -> ()
                                    | Some(MirInvoke(target, arguments, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && not (panicFunctions.Contains target)
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, Some _) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR037 invoke requires a failing function"
                                    | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure)) when
                                        expectedPhase <> Primitive
                                        && expectedPhase <> CodegenReady
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && (payloadType = builtins.I32 || payloadType = builtins.Bool)
                                        && (Map.tryFind boxType typeDefinitions
                                            |> Option.exists (fun definition -> definition.Kind = MirBox payloadType))
                                        ->
                                        match
                                            verifyInvokeArguments
                                                block.Id
                                                assigned
                                                facts
                                                [ Take; Look ]
                                                [ payloadType; builtins.Allocator ]
                                                arguments,
                                            ownership
                                                available
                                                { Kind = MirCall(function'.FunctionId, arguments)
                                                  Type = boxType }
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure)) when
                                        (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && (payloadType = builtins.I32 || payloadType = builtins.Bool)
                                        && (Map.tryFind boxType typeDefinitions
                                            |> Option.exists (fun definition -> definition.Kind = MirBox payloadType))
                                        ->
                                        match
                                            verifyInvokeArguments
                                                block.Id
                                                assigned
                                                facts
                                                [ Take; Look ]
                                                [ payloadType; builtins.Allocator ]
                                                arguments,
                                            ownership
                                                available
                                                { Kind = MirCall(function'.FunctionId, arguments)
                                                  Type = boxType }
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirInvokeNoPanic(target, arguments, success)) when
                                        ids.Contains(BlockId.value success)
                                        && dedicatedEdge block.Id success
                                        && not (panicFunctions.Contains target)
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, None) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR003 invalid non-panic invoke target or signature"
                                    | Some(MirInvokePanic(target, arguments, success, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && panicFunctions.Contains target
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, None) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR039 panic invoke requires a panic-capable function"
                                    | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && panicInterfaceMethods.Contains slot
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(owner, interface', method') when owner = interfaceId ->
                                            let resultType =
                                                substituteType
                                                    (Map.ofList [ interface'.SelfTypeId, subject ])
                                                    method'.ResultType

                                            let parameterTypes =
                                                method'.ParameterTypes
                                                |> List.map (
                                                    substituteType (Map.ofList [ interface'.SelfTypeId, subject ])
                                                )

                                            let callValue =
                                                { Kind = MirInterfaceCall(subject, interfaceId, slot, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    method'.ParameterModes
                                                    parameterTypes
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ ->
                                            problem <-
                                                Some "MIR039 panic invoke requires a panic-capable interface method"
                                    | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedPanicEdges block.Id success failure panic
                                        && panicFunctions.Contains target
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, Some _) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ ->
                                            problem <-
                                                Some "MIR039 panic invoke requires a failing panic-capable function"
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
                                    | _ ->
                                        problem <- Some $"MIR015 invalid {expectedPhase} terminator {block.Terminator}"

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
                |> Result.bind (fun () ->
                    effectiveFunctions
                    |> List.map verifyCleanupFlow
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok()))
                |> Result.map (fun () -> body)

    let private lowerFunction
        (builtins: BuiltinTypes)
        (fieldDefinitions: Map<FieldId, HirFieldDefinition>)
        (cases: Map<CaseId, HirCaseDefinition>)
        (panicFunctions: Set<FunctionId>)
        (panicInterfaceMethods: Set<FunctionId>)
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
            | HirFail(_, value, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirTryResult(value, _, _, _, _, _, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirCall(_, _, _, arguments)
            | HirInterfaceCall(_, _, _, arguments)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirPass(_, _, _, operand)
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

        let lowerFailureConversion (block: BlockDraft) targetType failed conversion =
            match conversion with
            | HirFailureIdentity -> block, failed
            | HirFailureFrom functionId ->
                let arguments =
                    [ { Kind = MirPass(0, Look, false, failed)
                        Type = failed.Type } ]

                if panicFunctions.Contains functionId then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirInvokePanic(functionId, arguments, successBlock.Id, panicBlock.Id))
                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = targetType }
                else
                    block,
                    { Kind = MirCall(functionId, arguments)
                      Type = targetType }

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
            | HirPanic ->
                block.Terminator <- Some MirPanic
                result (MirInt32Constant 0)
            | HirTrap ->
                block.Terminator <- Some MirTrap
                result (MirInt32Constant 0)
            | HirLocal local -> result (MirLoadLocal local)
            | HirPass(index, mode, retires, passed) ->
                let block, passed = lowerExpression block passed

                block,
                { Kind = MirPass(index, mode, retires, passed)
                  Type = expression.Type }
            | HirCall(target, None, None, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                elif panicFunctions.Contains target then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirInvokePanic(target, arguments, successBlock.Id, panicBlock.Id))
                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirCall(target, arguments)
                      Type = expression.Type }
            | HirBoxCreate(payloadType, HirPropagate conversion, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirBoxCreate(payloadType, expression.Type, arguments, successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = builtins.AllocError }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue builtins.AllocError)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirBoxCreate(payloadType, HirCapture, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = builtins.AllocError ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        block.Terminator <-
                            Some(
                                MirBoxCreate(payloadType, expression.Type, arguments, successBlock.Id, failureBlock.Id)
                            )

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = builtins.AllocError }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured Box allocation has the wrong boundary type"
                    | None -> invalidOp "captured Box allocation escaped catch/attempt HIR"
            | HirCall(target, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    if panicFunctions.Contains target then
                        let panicBlock = createBlock ()

                        block.Terminator <-
                            Some(
                                MirInvokeFailurePanic(
                                    target,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id,
                                    panicBlock.Id
                                )
                            )

                        panicBlock.Terminator <- Some MirPanic
                    else
                        block.Terminator <- Some(MirInvoke(target, arguments, successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = failureType }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue failureType)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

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

                        if panicFunctions.Contains target then
                            let panicBlock = createBlock ()

                            block.Terminator <-
                                Some(
                                    MirInvokeFailurePanic(
                                        target,
                                        arguments,
                                        successBlock.Id,
                                        failureBlock.Id,
                                        panicBlock.Id
                                    )
                                )

                            panicBlock.Terminator <- Some MirPanic
                        else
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
                elif panicInterfaceMethods.Contains target then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(
                            MirInterfaceInvokePanic(
                                subject,
                                interfaceId,
                                target,
                                arguments,
                                successBlock.Id,
                                panicBlock.Id
                            )
                        )

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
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
            | HirFail(failureLocal, value, failureType, failure) ->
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
                        let failureEnd, value = lowerFailureConversion block failureType value conversion
                        failureEnd.Instructions.Add(MirDeclareLocal(failureLocal, false, value.Type))
                        failureEnd.Instructions.Add(MirStoreLocal(failureLocal, value))

                        failureEnd.Terminator <-
                            Some(
                                MirFail
                                    { Kind = MirLoadLocal failureLocal
                                      Type = value.Type }
                            )

                        failureEnd, { value with Type = expression.Type }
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
                        let failureEnd, failed =
                            lowerFailureConversion
                                failureBlock
                                (body.FailureType |> Option.defaultValue failed.Type)
                                failed
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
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

        let runDefers (block: BlockDraft) targetDepth active =
            let count = List.length active - targetDepth
            let cleanupIds = List.take count active

            if not cleanupIds.IsEmpty then
                block.Instructions.Add(MirRunDefers cleanupIds)

            List.skip count active

        let rec lowerStatements (current: BlockDraft option) breakTarget continueTarget scopeDepth active statements =
            match current, statements with
            | Some block, [] -> Some block, runDefers block scopeDepth active
            | None, _ -> None, active
            | Some block, statement :: rest ->
                let next, nextActive =
                    match statement with
                    | HirLocalDeclaration(local, mutable', value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsSome then
                            None, active
                        else
                            block.Instructions.Add(MirDeclareLocal(local, mutable', value.Type))
                            block.Instructions.Add(MirStoreLocal(local, value))
                            Some block, active
                    | HirAssignment(local, value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsSome then
                            None, active
                        else
                            block.Instructions.Add(MirStoreLocal(local, value))
                            Some block, active
                    | HirExpressionStatement(value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsSome then
                            None, active
                        else
                            block.Instructions.Add(MirEvaluate value)
                            Some block, active
                    | HirReturn(returnLocal, value, _) ->
                        let block, value = lowerExpression block value

                        if block.Terminator.IsNone then
                            if active.IsEmpty then
                                block.Terminator <- Some(MirReturn value)
                            else
                                block.Instructions.Add(MirDeclareLocal(returnLocal, false, value.Type))
                                block.Instructions.Add(MirStoreLocal(returnLocal, value))
                                runDefers block 0 active |> ignore

                                block.Terminator <-
                                    Some(
                                        MirReturn
                                            { Kind = MirLoadLocal returnLocal
                                              Type = value.Type }
                                    )

                        None, active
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
                            None, active
                        else
                            let trueEnd, _ =
                                lowerStatements
                                    (Some trueBlock)
                                    breakTarget
                                    continueTarget
                                    active.Length
                                    active
                                    whenTrue

                            let falseEnd, _ =
                                lowerStatements
                                    (Some falseBlock)
                                    breakTarget
                                    continueTarget
                                    active.Length
                                    active
                                    whenFalse

                            for ending in [ trueEnd; falseEnd ] do
                                match ending with
                                | Some value -> value.Terminator <- Some(MirGoto joinBlock.Id)
                                | None -> ()

                            if trueEnd.IsNone && falseEnd.IsNone then
                                joinBlock.Terminator <- Some MirUnreachable
                                None, active
                            else
                                Some joinBlock, active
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
                            None, active
                        else
                            match
                                lowerStatements
                                    (Some bodyBlock)
                                    (Some(exitBlock.Id, active.Length))
                                    (Some(conditionBlock.Id, active.Length))
                                    active.Length
                                    active
                                    body
                                |> fst
                            with
                            | Some ending -> ending.Terminator <- Some(MirGoto conditionBlock.Id)
                            | None -> ()

                            Some exitBlock, active
                    | HirLoop(body, _) ->
                        let bodyBlock, exitBlock = createBlock (), createBlock ()
                        block.Terminator <- Some(MirGoto bodyBlock.Id)

                        match
                            lowerStatements
                                (Some bodyBlock)
                                (Some(exitBlock.Id, active.Length))
                                (Some(bodyBlock.Id, active.Length))
                                active.Length
                                active
                                body
                            |> fst
                        with
                        | Some ending -> ending.Terminator <- Some(MirGoto bodyBlock.Id)
                        | None -> ()

                        Some exitBlock, active
                    | HirBreak _ ->
                        match breakTarget with
                        | Some(target, targetDepth) ->
                            runDefers block targetDepth active |> ignore
                            block.Terminator <- Some(MirGoto target)
                            None, active
                        | None -> None, active
                    | HirContinue _ ->
                        match continueTarget with
                        | Some(target, targetDepth) ->
                            runDefers block targetDepth active |> ignore
                            block.Terminator <- Some(MirGoto target)
                            None, active
                        | None -> None, active
                    | HirDefer(cleanupId, actions, _) ->
                        let mutable actionBlock = block

                        let loweredActions =
                            actions
                            |> List.map (function
                                | HirAssignment(local, value, _) ->
                                    let ending, lowered = lowerExpression actionBlock value
                                    actionBlock <- ending
                                    local, lowered
                                | _ -> failwith "verified defer action is not an assignment")

                        actionBlock.Instructions.Add(MirRegisterDefer(cleanupId, loweredActions))
                        Some actionBlock, cleanupId :: active
                    | HirBlock(statements, _) ->
                        lowerStatements (Some block) breakTarget continueTarget active.Length active statements

                lowerStatements next breakTarget continueTarget scopeDepth nextActive rest

        let entry = createBlock ()
        lowerStatements (Some entry) None None 0 [] body.Statements |> ignore

        { FunctionId = body.FunctionId
          BodyId = body.BodyId
          Parameters =
            body.Parameters
            |> List.map (fun parameter ->
                { LocalId = parameter.LocalId
                  IsUsing = parameter.IsUsing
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

        let applicationTargets =
            hir.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
            |> Map.ofList

        let interfaceTargets =
            hir.Conformances
            |> List.collect _.MethodBindings
            |> List.groupBy fst
            |> List.map (fun (slot, targets) -> slot, (targets |> List.map snd))
            |> Map.ofList

        let rec panicFacts (expression: HirExpression) =
            let many values =
                values
                |> List.map panicFacts
                |> List.fold
                    (fun (panics, calls) (nextPanics, nextCalls) -> panics || nextPanics, calls @ nextCalls)
                    (false, [])

            match expression.Kind with
            | HirPanic -> true, []
            | HirCall(target, _, failure, arguments) ->
                let panics, calls = many arguments

                let conversions =
                    match failure with
                    | Some(HirPropagate(HirFailureFrom functionId)) -> [ functionId ]
                    | _ -> []

                panics,
                (Map.tryFind target applicationTargets |> Option.defaultValue target)
                :: (conversions @ calls)
            | HirInterfaceCall(_, _, slot, arguments) ->
                let panics, calls = many arguments
                panics, (Map.tryFind slot interfaceTargets |> Option.defaultValue []) @ calls
            | HirPass(_, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _)
            | HirAttempt(value, _, _, _, _) -> panicFacts value
            | HirFail(_, value, _, failure) ->
                let panics, calls = panicFacts value

                match failure with
                | HirPropagate(HirFailureFrom functionId) -> panics, functionId :: calls
                | _ -> panics, calls
            | HirTryResult(value, _, _, _, _, _, _, failure) ->
                let panics, calls = panicFacts value

                match failure with
                | HirPropagate(HirFailureFrom functionId) -> panics, functionId :: calls
                | _ -> panics, calls
            | HirBinary(left, _, right) -> many [ left; right ]
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirSumCase(_, _, values) -> many values
            | HirMatch(subject, _, arms, _) ->
                subject
                :: (arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                |> many
            | HirCatch(value, _, handler, _) -> many [ value; handler ]
            | _ -> false, []

        let rec statementFacts statement =
            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> panicFacts value
            | HirIf(condition, yes, no, _) ->
                sequenceFacts (HirExpressionStatement(condition, condition.Origin) :: yes @ no)
            | HirWhile(condition, body, _) ->
                sequenceFacts (HirExpressionStatement(condition, condition.Origin) :: body)
            | HirLoop(body, _)
            | HirBlock(body, _) -> sequenceFacts body
            | _ -> false, []

        and sequenceFacts statements =
            statements
            |> List.map statementFacts
            |> List.fold
                (fun (panics, calls) (nextPanics, nextCalls) -> panics || nextPanics, calls @ nextCalls)
                (false, [])

        let bodies = hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body)

        let facts =
            bodies
            |> List.map (fun body -> body.FunctionId, sequenceFacts body.Statements)
            |> Map.ofList

        let mutable panicFunctions =
            facts
            |> Map.toSeq
            |> Seq.choose (fun (functionId, (panics, _)) -> if panics then Some functionId else None)
            |> Set.ofSeq

        let mutable changed = true

        while changed do
            let next =
                facts
                |> Map.fold
                    (fun state functionId (_, calls) ->
                        if calls |> List.exists panicFunctions.Contains then
                            Set.add functionId state
                        else
                            state)
                    panicFunctions

            changed <- next <> panicFunctions
            panicFunctions <- next

        panicFunctions <-
            hir.FunctionApplications
            |> List.fold
                (fun state application ->
                    if state.Contains application.TemplateFunctionId then
                        Set.add application.FunctionId state
                    else
                        state)
                panicFunctions

        let panicInterfaceMethods =
            hir.Conformances
            |> List.collect _.MethodBindings
            |> List.choose (fun (slot, target) -> if panicFunctions.Contains target then Some slot else None)
            |> Set.ofList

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
                        | HirBox payload -> MirBox payload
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
                            | HirBox payload -> MirBox payload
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
                    { Function =
                        lowerFunction
                            builtins
                            fieldDefinitions
                            cases
                            panicFunctions
                            panicInterfaceMethods
                            template.Body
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
                              ParameterNames = method'.ParameterNames
                              ParameterUsings = method'.ParameterUsings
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
              Functions =
                hir.Bodies
                |> List.map (lowerFunction builtins fieldDefinitions cases panicFunctions panicInterfaceMethods) }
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
            | MirPass(index, mode, retires, passed) ->
                value passed
                |> Result.bind (fun passed -> result (MirPass(index, mode, retires, passed)))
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
            | MirRegisterDefer(cleanupId, actions) ->
                actions
                |> mapResults (fun (local, stored) -> value stored |> Result.map (fun stored -> local, stored))
                |> Result.map (fun actions -> MirRegisterDefer(cleanupId, actions))
            | declaration -> Ok declaration

        let terminator =
            function
            | MirReturn returned -> value returned |> Result.map MirReturn
            | MirFail failed -> value failed |> Result.map MirFail
            | MirInvoke(target, arguments, success, failure) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvoke(target, arguments, success, failure))
            | MirInvokeNoPanic(target, arguments, success) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokeNoPanic(target, arguments, success))
            | MirInvokePanic(target, arguments, success, panic) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokePanic(target, arguments, success, panic))
            | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokeFailurePanic(target, arguments, success, failure, panic))
            | MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    match Map.tryFind (subject, interfaceId) conformances with
                    | None ->
                        Error(
                            $"MIR028 no exact conformance for type #{TypeId.value subject} and interface #{InterfaceId.value interfaceId}"
                        )
                    | Some conformance ->
                        match conformance.MethodBindings |> List.tryFind (fst >> (=) slot) with
                        | Some(_, target) -> Ok(MirInvokePanic(target, arguments, success, panic))
                        | None -> Error $"MIR029 conformance has no binding for method #{FunctionId.value slot}")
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
        |> Result.map (fun functions ->
            let reachesPanic (panicFunctions: Set<FunctionId>) (function': MirFunction) =
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let pending = Queue<BlockId>()
                let reached = HashSet<BlockId>()
                let mutable panics = false
                pending.Enqueue function'.Blocks.Head.Id

                let enqueue target =
                    if reached.Add target then
                        pending.Enqueue target

                while pending.Count > 0 && not panics do
                    let block = blocks[pending.Dequeue()]

                    match block.Terminator with
                    | Some MirPanic -> panics <- true
                    | Some(MirInvoke(_, _, success, failure)) ->
                        enqueue success
                        enqueue failure
                    | Some(MirBoxCreate(_, _, _, success, failure))
                    | Some(MirSystemBoxAllocate(_, _, _, success, failure)) ->
                        enqueue success
                        enqueue failure
                    | Some(MirInvokeNoPanic(_, _, success)) -> enqueue success
                    | Some(MirInvokePanic(target, _, success, panic)) ->
                        enqueue success

                        if panicFunctions.Contains target then
                            enqueue panic
                    | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                        enqueue success
                        enqueue failure

                        if panicFunctions.Contains target then
                            enqueue panic
                    | Some(MirTryResult(_, _, success, _, failure))
                    | Some(MirBranch(_, success, failure)) ->
                        enqueue success
                        enqueue failure
                    | Some(MirGoto target) -> enqueue target
                    | _ -> ()

                panics

            let mutable panicFunctions = Set.empty
            let mutable changed = true

            while changed do
                let next =
                    functions
                    |> List.fold
                        (fun state function' ->
                            if reachesPanic panicFunctions function' then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                changed <- next <> panicFunctions
                panicFunctions <- next

            functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block ->
                        let terminator =
                            match block.Terminator with
                            | Some(MirInvokePanic(target, arguments, success, _)) when
                                not (panicFunctions.Contains target)
                                ->
                                Some(MirInvokeNoPanic(target, arguments, success))
                            | Some(MirInvokeFailurePanic(target, arguments, success, failure, _)) when
                                not (panicFunctions.Contains target)
                                ->
                                Some(MirInvoke(target, arguments, success, failure))
                            | current -> current

                        { block with Terminator = terminator })

                let byId = blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
                let pending = Queue<BlockId>()
                let reached = HashSet<BlockId>()
                pending.Enqueue blocks.Head.Id

                while pending.Count > 0 do
                    let target = pending.Dequeue()

                    if reached.Add target then
                        match byId[target].Terminator with
                        | Some(MirInvoke(_, _, success, failure))
                        | Some(MirBoxCreate(_, _, _, success, failure))
                        | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                        | Some(MirTryResult(_, _, success, _, failure))
                        | Some(MirBranch(_, success, failure)) ->
                            pending.Enqueue success
                            pending.Enqueue failure
                        | Some(MirInvokeNoPanic(_, _, success)) -> pending.Enqueue success
                        | Some(MirInvokePanic(_, _, success, panic)) ->
                            pending.Enqueue success
                            pending.Enqueue panic
                        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) ->
                            pending.Enqueue success
                            pending.Enqueue failure
                            pending.Enqueue panic
                        | Some(MirGoto successor) -> pending.Enqueue successor
                        | _ -> ()

                { function' with
                    Blocks = blocks |> List.filter (fun block -> reached.Contains block.Id) }))

    let instantiate body : Result<MirBody<InstantiatedState>, string> =
        let (MirBody(builtins, generic)) = body

        verifyUnchecked SemanticGeneric builtins generic
        |> Result.bind (fun _ ->
            let instantiated =
                { generic with
                    Phase = Instantiated
                    Types = generic.Types @ materializeApplications builtins true generic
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

    let primitive (MirBody(builtins, body)) : Result<MirBody<PrimitiveState>, string> =
        verifyUnchecked Specialized builtins body
        |> Result.bind (fun _ ->
            let boxTypes =
                body.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirBox _ -> Some definition.TypeId
                    | _ -> None)
                |> Set.ofList

            let retirements available (value: MirValue) =
                let rec visit available (value: MirValue) =
                    match value.Kind with
                    | MirPass(_, Take, true, { Kind = MirLoadLocal local }) -> Set.remove local available
                    | MirPass(_, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> visit available nested
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values)
                    | MirSumCase(_, _, values) -> List.fold visit available values
                    | MirBinary(left, _, right) -> visit (visit available left) right
                    | MirProduct(_, values) -> values |> List.map snd |> List.fold visit available
                    | _ -> available

                visit available value

            let retireArguments available arguments =
                arguments |> List.fold retirements available

            let expandDefers (function': MirFunction) =
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let incoming = Dictionary<BlockId, (CleanupId * (LocalId * MirValue) list) list>()
                let rewritten = Dictionary<BlockId, MirBlock>()
                let queue = Queue<BlockId>()
                let mutable problem = None

                let merge target stack =
                    match incoming.TryGetValue target with
                    | true, known when known <> stack -> problem <- Some "MIR049 defer stack mismatch"
                    | true, _ -> ()
                    | _ ->
                        incoming[target] <- stack
                        queue.Enqueue target

                let processSeed seed =
                    if not (incoming.ContainsKey seed) then
                        incoming[seed] <- []
                        queue.Enqueue seed

                    while queue.Count > 0 && problem.IsNone do
                        let block = blocks[queue.Dequeue()]
                        let mutable stack = incoming[block.Id]
                        let instructions = ResizeArray<MirInstruction>()

                        for instruction in block.Instructions do
                            match instruction with
                            | MirRegisterDefer(cleanupId, actions) -> stack <- (cleanupId, actions) :: stack
                            | MirRunDefers cleanupIds when cleanupIds.Length <= stack.Length ->
                                let registrations = List.take cleanupIds.Length stack

                                if (registrations |> List.map fst) <> cleanupIds then
                                    problem <- Some "MIR049 defer run is not exact LIFO"
                                else
                                    registrations
                                    |> List.collect snd
                                    |> List.iter (fun (local, value) -> instructions.Add(MirStoreLocal(local, value)))

                                    stack <- List.skip cleanupIds.Length stack
                            | MirRunDefers _ -> problem <- Some "MIR049 defer run exceeds active stack"
                            | other -> instructions.Add other

                        match block.Terminator with
                        | Some(MirReturn _) when not stack.IsEmpty ->
                            problem <- Some "MIR049 return bypasses active defer"
                        | Some(MirFail _)
                        | Some MirPanic ->
                            stack
                            |> List.collect snd
                            |> List.iter (fun (local, value) -> instructions.Add(MirStoreLocal(local, value)))

                            stack <- []
                        | _ -> ()

                        rewritten[block.Id] <-
                            { block with
                                Instructions = instructions |> Seq.toList }

                        let successors =
                            match block.Terminator with
                            | Some(MirInvoke(_, _, success, failure))
                            | Some(MirBoxCreate(_, _, _, success, failure))
                            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                            | Some(MirTryResult(_, _, success, _, failure))
                            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
                            | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                            | Some(MirInvokePanic(_, _, success, panic))
                            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) -> [ success; panic ]
                            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                            | Some(MirGoto target) -> [ target ]
                            | _ -> []

                        successors |> List.iter (fun target -> merge target stack)

                processSeed function'.Blocks.Head.Id

                for block in function'.Blocks do
                    processSeed block.Id

                match problem with
                | Some value -> Error value
                | None ->
                    Ok
                        { function' with
                            Blocks = function'.Blocks |> List.map (fun block -> rewritten[block.Id]) }

            let addReclaims (function': MirFunction) =
                let localTypes =
                    (function'.Parameters
                     |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
                    @ (function'.Blocks
                       |> List.collect _.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                           | _ -> None))
                    |> Map.ofList

                let order =
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect _.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, _, _) -> Some local
                           | _ -> None))

                let incoming = Dictionary<BlockId, Set<LocalId>>()
                let beforeTerminator = Dictionary<BlockId, Set<LocalId>>()
                let queue = Queue<BlockId>()
                let entry = function'.Blocks.Head.Id

                incoming[entry] <-
                    function'.Parameters
                    |> List.choose (fun parameter ->
                        if parameter.Mode = Take && boxTypes.Contains parameter.Type then
                            Some parameter.LocalId
                        else
                            None)
                    |> Set.ofList

                queue.Enqueue entry

                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let merge target available =
                    match incoming.TryGetValue target with
                    | true, known ->
                        let next = Set.intersect known available

                        if next <> known then
                            incoming[target] <- next
                            queue.Enqueue target
                    | _ ->
                        incoming[target] <- available
                        queue.Enqueue target

                while queue.Count > 0 do
                    let block = blocks[queue.Dequeue()]
                    let mutable available = incoming[block.Id]

                    for instruction in block.Instructions do
                        match instruction with
                        | MirDeclareLocal(local, _, _) -> available <- Set.remove local available
                        | MirStoreLocal(local, value) ->
                            available <- retirements available value

                            if Map.tryFind local localTypes |> Option.exists boxTypes.Contains then
                                available <- Set.add local available
                        | MirEvaluate value -> available <- retirements available value
                        | MirStorageReclaim(local, _) -> available <- Set.remove local available
                        | MirRegisterDefer _
                        | MirRunDefers _ -> ()

                    beforeTerminator[block.Id] <- available

                    let propagate targets value =
                        let next = retirements available value
                        targets |> List.iter (fun target -> merge target next)

                    match block.Terminator with
                    | Some(MirInvoke(_, arguments, success, failure))
                    | Some(MirBoxCreate(_, _, arguments, success, failure))
                    | Some(MirSystemBoxAllocate(_, _, arguments, success, failure)) ->
                        let next = retireArguments available arguments
                        [ success; failure ] |> List.iter (fun target -> merge target next)
                    | Some(MirInvokeNoPanic(_, arguments, success)) ->
                        merge success (retireArguments available arguments)
                    | Some(MirInvokePanic(_, arguments, success, panic)) ->
                        let next = retireArguments available arguments
                        [ success; panic ] |> List.iter (fun target -> merge target next)
                    | Some(MirInvokeFailurePanic(_, arguments, success, failure, panic)) ->
                        let next = retireArguments available arguments
                        [ success; failure; panic ] |> List.iter (fun target -> merge target next)
                    | Some(MirTryResult(value, _, success, _, failure)) -> propagate [ success; failure ] value
                    | Some(MirBranch(value, yes, no)) -> propagate [ yes; no ] value
                    | Some(MirGoto target) -> merge target available
                    | _ -> ()

                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            match block.Terminator with
                            | Some(MirReturn value) ->
                                let available = retirements beforeTerminator[block.Id] value

                                let available =
                                    match value.Kind with
                                    | MirLoadLocal local when boxTypes.Contains value.Type ->
                                        Set.remove local available
                                    | _ -> available

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if available.Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some(MirFail value) ->
                                let available = retirements beforeTerminator[block.Id] value

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if available.Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some MirPanic ->
                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if beforeTerminator[block.Id].Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some MirTrap -> block
                            | _ -> block) }

            let specializedFunctions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Terminator =
                                        block.Terminator
                                        |> Option.map (function
                                            | MirBoxCreate(payloadType, boxType, arguments, success, failure) ->
                                                MirSystemBoxAllocate(
                                                    payloadType,
                                                    boxType,
                                                    arguments,
                                                    success,
                                                    failure
                                                )
                                            | other -> other) }) })

            specializedFunctions
            |> List.map expandDefers
            |> List.fold
                (fun state next ->
                    state
                    |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
                (Ok [])
            |> Result.bind (fun functions ->
                let primitive =
                    { body with
                        Phase = Primitive
                        Functions = functions |> List.rev |> List.map addReclaims }

                verifyUnchecked Primitive builtins primitive
                |> Result.map (fun verified -> MirBody(builtins, verified))))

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
            | Some(MirInvokeNoPanic(target, _, success)) ->
                $"invoke-no-panic func#{FunctionId.value target} bb{BlockId.value success}"
            | Some(MirInvokePanic(target, _, success, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure} panic bb{BlockId.value panic}"
            | Some(MirInterfaceInvokePanic(_, _, target, _, success, panic)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirBoxCreate(_, _, _, success, failure)) ->
                $"box-create bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSystemBoxAllocate(_, _, _, success, failure)) ->
                $"system-box-allocate bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirTryResult(_, _, success, _, failure)) ->
                $"try-result bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some MirPanic -> "panic"
            | Some MirTrap -> "trap"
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

    let tryAdmitSemanticGenericUnchecked forge (MirBody(builtins, body): MirBody<SemanticGenericState>) =
        verifyUnchecked SemanticGeneric builtins (forge body) |> Result.map ignore
