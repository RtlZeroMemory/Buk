namespace Buk.Semantics

open Buk.Base

type HirUnaryOperator = HirNegate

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
    | HirBooleanConstant of bool
    | HirLocal of LocalId
    | HirPass of PassingMode * bool * HirExpression
    | HirCall of FunctionId * HirExpression list
    | HirInterfaceCall of TypeId * InterfaceId * FunctionId * HirExpression list
    | HirUnary of HirUnaryOperator * HirExpression
    | HirBinary of HirExpression * HirBinaryOperator * HirExpression
    | HirProduct of TypeId * (FieldId * HirExpression) list
    | HirField of HirExpression * FieldId
    | HirSumCase of TypeId * CaseId * HirExpression list
    | HirMatch of HirExpression * LocalId * HirMatchArm list * LocalId
    | HirIs of HirExpression * LocalId * HirPattern * LocalId

and HirExpression =
    { Kind: HirExpressionKind
      Type: TypeId
      Origin: TextRange }

type HirStatement =
    | HirLocalDeclaration of LocalId * bool * HirExpression * TextRange
    | HirAssignment of LocalId * HirExpression * TextRange
    | HirExpressionStatement of HirExpression * TextRange
    | HirReturn of HirExpression * TextRange
    | HirIf of HirExpression * HirStatement list * HirStatement list * TextRange
    | HirWhile of HirExpression * HirStatement list * TextRange
    | HirLoop of HirStatement list * TextRange
    | HirBreak of TextRange
    | HirContinue of TextRange
    | HirBlock of HirStatement list * TextRange

type HirParameter =
    { LocalId: LocalId
      Mode: PassingMode
      Type: TypeId
      Origin: TextRange }

type HirBody =
    { BodyId: BodyId
      FunctionId: FunctionId
      Parameters: HirParameter list
      ResultType: TypeId
      Statements: HirStatement list
      Origin: TextRange }

type HirFieldDefinition = { FieldId: FieldId; Type: TypeId }

type HirTypeKind =
    | HirStruct
    | HirViewStruct
    | HirEnum
    | HirFlagsEnum
    | HirUnion

type HirCaseDefinition =
    { CaseId: CaseId
      Fields: HirFieldDefinition list }

type HirTypeDefinition =
    { TypeId: TypeId
      Kind: HirTypeKind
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
      Parameters: HirGenericParameter list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      HasDefault: bool }

type HirInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      Parameters: HirGenericParameter list
      Constraints: HirConstraint list
      AssociatedTypes: (TypeId * TypeId option) list
      AssociatedConsts: (TypeId * HirExpression option) list
      Methods: HirInterfaceMethod list }

type HirConformance =
    { ConformanceId: ConformanceId
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      AssociatedTypes: TypeId list
      AssociatedConsts: HirExpression list
      MethodBindings: (FunctionId * FunctionId) list }

type HirProgram =
    { ModuleName: string
      MainFunctionId: FunctionId
      Types: HirTypeDefinition list
      TypeTemplates: HirTypeTemplate list
      TypeApplications: HirTypeApplication list
      FunctionTemplates: HirFunctionTemplate list
      FunctionApplications: HirFunctionApplication list
      Interfaces: HirInterface list
      Conformances: HirConformance list
      Bodies: HirBody list }

type VerifiedHir = private VerifiedHir of HirProgram

[<RequireQualifiedAccess>]
module Hir =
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
            | BoundBooleanConstant value -> HirBooleanConstant value
            | BoundLocal local -> HirLocal local
            | BoundPass(mode, retires, value) -> HirPass(mode, retires, lowerExpression value)
            | BoundCall(target, arguments) -> HirCall(target, arguments |> List.map lowerExpression)
            | BoundInterfaceCall(subject, interfaceId, target, arguments) ->
                HirInterfaceCall(subject, interfaceId, target, arguments |> List.map lowerExpression)
            | BoundUnary(BoundNegate, operand) -> HirUnary(HirNegate, lowerExpression operand)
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

        { Kind = kind
          Type = expression.Type
          Origin = expression.Origin }

    let rec private lowerStatement (statement: BoundStatement) : HirStatement =
        match statement with
        | BoundLocalDeclaration(local, mutable', value, origin) ->
            HirLocalDeclaration(local, mutable', lowerExpression value, origin)
        | BoundAssignment(local, value, origin) -> HirAssignment(local, lowerExpression value, origin)
        | BoundExpressionStatement(value, origin) -> HirExpressionStatement(lowerExpression value, origin)
        | BoundReturn(value, origin) -> HirReturn(lowerExpression value, origin)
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
        | BoundBlock(body, origin) -> HirBlock(List.map lowerStatement body, origin)

    let private lowerTypeDefinition (definition: SemanticTypeDefinition) =
        { TypeId = definition.TypeId
          Kind =
            match definition.Kind with
            | StructType -> HirStruct
            | ViewStructType -> HirViewStruct
            | EnumType -> HirEnum
            | FlagsEnumType -> HirFlagsEnum
            | UnionType -> HirUnion
          Fields =
            definition.Fields
            |> List.map (fun field ->
                { FieldId = field.FieldId
                  Type = field.Type })
          Cases =
            definition.Cases
            |> List.map (fun case ->
                { CaseId = case.CaseId
                  Fields =
                    case.Fields
                    |> List.map (fun field ->
                        { FieldId = field.FieldId
                          Type = field.Type }) }) }

    let lower (program: ExecutableProgram) : HirProgram =
        let lowerBody (function': BoundFunction) =
            { BodyId = function'.BodyId
              FunctionId = function'.FunctionId
              Parameters =
                function'.Parameters
                |> List.map (fun parameter ->
                    { LocalId = parameter.LocalId
                      Mode = parameter.Mode
                      Type = parameter.Type
                      Origin = parameter.Origin })
              ResultType = function'.ResultType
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
          Interfaces =
            program.Module.Interfaces
            |> List.map (fun interface' ->
                { InterfaceId = interface'.InterfaceId
                  SelfTypeId = interface'.SelfTypeId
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
                  Methods =
                    interface'.Methods
                    |> List.map (fun method' ->
                        { FunctionId = method'.FunctionId
                          Parameters =
                            method'.GenericParameters
                            |> List.map (fun parameter -> { TypeId = parameter.TypeId })
                          ParameterModes = method'.ParameterModes
                          ParameterTypes = method'.ParameterTypes
                          ResultType = method'.ResultType
                          HasDefault = method'.HasDefault }) })
          Conformances =
            program.Module.Conformances
            |> List.map (fun conformance ->
                { ConformanceId = conformance.ConformanceId
                  TargetTypeId = conformance.TargetTypeId
                  InterfaceId = conformance.InterfaceId
                  AssociatedTypes = conformance.AssociatedTypes |> List.map snd
                  AssociatedConsts = conformance.AssociatedConsts |> List.map (snd >> lowerExpression)
                  MethodBindings = conformance.MethodBindings })
          Bodies = program.Module.Functions |> List.map lowerBody }

    let createUnchecked moduleName main types bodies =
        { ModuleName = moduleName
          MainFunctionId = main
          Types = types
          TypeTemplates = []
          TypeApplications = []
          FunctionTemplates = []
          FunctionApplications = []
          Interfaces = []
          Conformances = []
          Bodies = bodies }

    let verify (builtins: BuiltinTypes) program =
        let allBodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let functions =
            (allBodies |> List.map _.FunctionId)
            @ (program.FunctionApplications |> List.map _.FunctionId)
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
                    | None -> false
                    | Some template ->
                        let fields =
                            template.Definition.Fields
                            @ (template.Definition.Cases |> List.collect _.Fields)
                            |> List.map _.FieldId

                        application.Arguments.Length = template.Parameters.Length
                        && validMapping fields application.FieldIds
                        && validMapping (template.Definition.Cases |> List.map _.CaseId) application.CaseIds))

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
            (if validApplicationMetadata then
                 program.TypeApplications
             else
                 [])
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

        let programTypes = program.Types @ materializedApplications

        let userTypes =
            (programTypes |> List.map _.TypeId)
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
            |> Set.ofList

        let typeIdentityCount =
            programTypes.Length
            + (program.TypeTemplates |> List.sumBy (fun template -> template.Parameters.Length))
            + (program.FunctionTemplates
               |> List.sumBy (fun template -> template.Parameters.Length))
            + (program.Interfaces
               |> List.sumBy (fun interface' ->
                   1
                   + interface'.Parameters.Length
                   + interface'.AssociatedTypes.Length
                   + (interface'.Methods |> List.sumBy (fun method' -> method'.Parameters.Length))))

        let typeDefinitions =
            programTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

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
            type' = builtins.I32 || type' = builtins.Bool || userTypes.Contains type'

        let interfaceIds = program.Interfaces |> List.map _.InterfaceId |> Set.ofList
        let conformanceIds = program.Conformances |> List.map _.ConformanceId |> Set.ofList

        let interfacesById =
            program.Interfaces
            |> List.map (fun value -> value.InterfaceId, value)
            |> Map.ofList

        let interfaceMethods =
            program.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let bodySignatures =
            allBodies
            |> List.map (fun body ->
                body.FunctionId,
                (body.Parameters |> List.map _.Mode, body.Parameters |> List.map _.Type, body.ResultType))
            |> Map.ofList

        let callSignatures =
            let templates =
                program.FunctionTemplates
                |> List.map (fun template -> template.Body.FunctionId, template)
                |> Map.ofList

            program.FunctionApplications
            |> List.choose (fun application ->
                Map.tryFind application.TemplateFunctionId templates
                |> Option.map (fun template ->
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    application.FunctionId,
                    (template.Body.Parameters |> List.map _.Mode,
                     template.Body.Parameters |> List.map (_.Type >> substitute substitution),
                     substitute substitution template.Body.ResultType)))
            |> List.fold
                (fun signatures (functionId, signature) -> Map.add functionId signature signatures)
                bodySignatures

        let primitiveConst typeId (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant _ -> typeId = builtins.I32 && value.Type = typeId
            | HirBooleanConstant _ -> typeId = builtins.Bool && value.Type = typeId
            | _ -> false

        let invalidInterfaceMetadata =
            interfaceIds.Count <> program.Interfaces.Length
            || conformanceIds.Count <> program.Conformances.Length
            || (program.Conformances
                |> List.map (fun conformance -> conformance.TargetTypeId, conformance.InterfaceId)
                |> Set.ofList
                |> Set.count)
               <> program.Conformances.Length
            || interfaceMethods.Count
               <> (program.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            || (program.Interfaces
                |> List.exists (fun interface' ->
                    not interface'.Parameters.IsEmpty
                    || not interface'.Constraints.IsEmpty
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
                            || method'.ParameterModes.Length <> method'.ParameterTypes.Length
                            || not (validType method'.ResultType)
                            || (method'.ParameterTypes |> List.exists (validType >> not))))))
            || (program.Conformances
                |> List.exists (fun conformance ->
                    match Map.tryFind conformance.InterfaceId interfacesById with
                    | None -> true
                    | Some interface' ->
                        let slots = conformance.MethodBindings |> List.map fst

                        not (validType conformance.TargetTypeId)
                        || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
                        || conformance.AssociatedConsts.Length <> interface'.AssociatedConsts.Length
                        || slots.Length <> interface'.Methods.Length
                        || (slots |> Set.ofList)
                           <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                        || (conformance.AssociatedTypes |> List.exists (validType >> not))
                        || (conformance.AssociatedConsts
                            |> List.exists (fun value ->
                                not (validType value.Type) || not (primitiveConst value.Type value)))
                        || (conformance.MethodBindings
                            |> List.exists (fun (slot, target) ->
                                match Map.tryFind slot interfaceMethods with
                                | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                    let substitution =
                                        List.zip
                                            (interface'.AssociatedTypes |> List.map fst)
                                            conformance.AssociatedTypes
                                        |> Map.ofList
                                        |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                                    Map.tryFind target bodySignatures
                                    <> Some(
                                        method'.ParameterModes,
                                        method'.ParameterTypes |> List.map (substitute substitution),
                                        substitute substitution method'.ResultType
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
            | HirCall(_, arguments) -> arguments |> List.collect expressionDefinitions
            | HirInterfaceCall(_, _, _, arguments) -> arguments |> List.collect expressionDefinitions
            | HirPass(_, _, operand)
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
            | _ -> []

        let rec statementDefinitions (statement: HirStatement) =
            match statement with
            | HirLocalDeclaration(local, _, value, _) -> local :: expressionDefinitions value
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(value, _) -> expressionDefinitions value
            | HirIf(condition, whenTrue, whenFalse, _) ->
                expressionDefinitions condition
                @ (whenTrue |> List.collect statementDefinitions)
                @ (whenFalse |> List.collect statementDefinitions)
            | HirWhile(condition, body, _) ->
                expressionDefinitions condition @ (body |> List.collect statementDefinitions)
            | HirLoop(body, _)
            | HirBlock(body, _) -> body |> List.collect statementDefinitions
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
                        && application.Concrete = (application.Arguments |> List.forall (isConcrete Set.empty))
                        && application.LocalIds.Length = locals.Count
                        && (application.LocalIds |> List.map fst |> Set.ofList) = locals
                        && (application.LocalIds |> List.map snd |> Set.ofList |> Set.count) = application.LocalIds.Length))

        let bodyIds =
            (allBodies |> List.map _.BodyId)
            @ (program.FunctionApplications |> List.map _.BodyId)
            |> Set.ofList

        let localDefinitions =
            allBodies
            |> List.collect (fun body ->
                (body.Parameters |> List.map _.LocalId)
                @ (body.Statements |> List.collect statementDefinitions))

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

        let rec verifyExpression (locals: Map<LocalId, TypeId * bool>) (expression: HirExpression) =
            if not (validType expression.Type) then
                Error "HIR001 invalid or unsupported type identity"
            elif not (validOrigin expression.Origin) then
                Error "HIR002 invalid source origin"
            else
                match expression.Kind with
                | HirInt32Constant _ when expression.Type = builtins.I32 -> Ok()
                | HirBooleanConstant _ when expression.Type = builtins.Bool -> Ok()
                | HirLocal local when Map.tryFind local locals |> Option.exists (fst >> (=) expression.Type) -> Ok()
                | HirCall(target, arguments) ->
                    match Map.tryFind target callSignatures with
                    | Some(parameterModes, parameterTypes, resultType) when
                        resultType = expression.Type
                        && parameterModes.Length = arguments.Length
                        && parameterTypes.Length = arguments.Length
                        ->
                        List.zip3 parameterModes parameterTypes arguments
                        |> List.map (fun (expectedMode, expectedType, argument) ->
                            match argument.Kind with
                            | HirPass(mode, retires, passed) when
                                mode = expectedMode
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
                | HirInterfaceCall(subject, interfaceId, target, arguments) when validType subject ->
                    match Map.tryFind target interfaceMethods with
                    | Some(owner, interface', method') when owner = interfaceId ->
                        let substitution = Map.ofList [ interface'.SelfTypeId, subject ]
                        let parameterTypes = method'.ParameterTypes |> List.map (substitute substitution)
                        let resultType = substitute substitution method'.ResultType

                        if
                            resultType <> expression.Type
                            || method'.ParameterModes.Length <> arguments.Length
                            || parameterTypes.Length <> arguments.Length
                        then
                            Error "HIR024 invalid interface call signature"
                        else
                            List.zip3 method'.ParameterModes parameterTypes arguments
                            |> List.map (fun (expectedMode, expectedType, argument) ->
                                match argument.Kind with
                                | HirPass(mode, retires, passed) when
                                    mode = expectedMode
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
                | HirUnary(_, operand) when expression.Type = builtins.I32 -> verifyExpression locals operand
                | HirBinary(left, _, right) ->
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
                    match Map.tryFind field fields with
                    | Some(owner, fieldType) when owner = receiver.Type && fieldType = expression.Type ->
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
                | _ -> Error "HIR003 malformed expression"

        let rec verifyStatements
            (resultType: TypeId)
            (locals: Map<LocalId, TypeId * bool>)
            (loopDepth: int)
            (statements: HirStatement list)
            =
            let verifyCondition (condition: HirExpression) =
                match condition.Kind with
                | HirIs(subject, subjectLocal, pattern, resultLocal) when
                    condition.Type = builtins.Bool
                    && subjectLocal <> resultLocal
                    && not (Map.containsKey subjectLocal locals)
                    && not (Map.containsKey resultLocal locals)
                    ->
                    verifyExpression locals subject
                    |> Result.bind (fun () -> verifyPattern subject.Type locals pattern)
                | _ -> verifyExpression locals condition |> Result.map (fun () -> locals)

            match statements with
            | [] -> Ok locals
            | statement :: rest ->
                let next =
                    match statement with
                    | HirLocalDeclaration(local, mutable', value, origin) when
                        validOrigin origin && not (Map.containsKey local locals)
                        ->
                        verifyExpression locals value
                        |> Result.map (fun () -> Map.add local (value.Type, mutable') locals)
                    | HirAssignment(local, value, origin) when
                        validOrigin origin
                        && (Map.tryFind local locals
                            |> Option.exists (fun (type', mutable') -> mutable' && type' = value.Type))
                        ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirExpressionStatement(value, origin) when validOrigin origin ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirReturn(value, origin) when validOrigin origin && value.Type = resultType ->
                        verifyExpression locals value |> Result.map (fun () -> locals)
                    | HirIf(condition, whenTrue, whenFalse, origin) when
                        validOrigin origin && condition.Type = builtins.Bool
                        ->
                        verifyCondition condition
                        |> Result.bind (fun trueLocals ->
                            verifyStatements resultType trueLocals loopDepth whenTrue |> Result.map ignore)
                        |> Result.bind (fun () ->
                            verifyStatements resultType locals loopDepth whenFalse
                            |> Result.map (fun _ -> locals))
                    | HirWhile(condition, body, origin) when validOrigin origin && condition.Type = builtins.Bool ->
                        verifyCondition condition
                        |> Result.bind (fun bodyLocals ->
                            verifyStatements resultType bodyLocals (loopDepth + 1) body
                            |> Result.map (fun _ -> locals))
                    | HirLoop(body, origin) when validOrigin origin ->
                        verifyStatements resultType locals (loopDepth + 1) body
                        |> Result.map (fun _ -> locals)
                    | HirBreak origin when validOrigin origin && loopDepth > 0 -> Ok locals
                    | HirContinue origin when validOrigin origin && loopDepth > 0 -> Ok locals
                    | HirBlock(body, origin) when validOrigin origin ->
                        verifyStatements resultType locals loopDepth body
                        |> Result.map (fun _ -> locals)
                    | _ -> Error "HIR004 malformed statement"

                next
                |> Result.bind (fun nextLocals -> verifyStatements resultType nextLocals loopDepth rest)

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

        let rec ownershipExpression
            (locals: Map<LocalId, TypeId * bool>)
            (available: Set<LocalId>)
            (expression: HirExpression)
            =
            let fold state (values: HirExpression list) =
                values
                |> List.fold
                    (fun state value ->
                        state
                        |> Result.bind (fun available -> ownershipExpression locals available value))
                    state

            let arguments (values: HirExpression list) =
                values
                |> List.fold
                    (fun state (argument: HirExpression) ->
                        state
                        |> Result.bind (fun (available, seen) ->
                            match argument.Kind with
                            | HirPass(mode, retires, passed) ->
                                let directLocal =
                                    match passed.Kind with
                                    | HirLocal local -> Some local
                                    | _ -> None

                                let rec rootLocal (value: HirExpression) =
                                    match value.Kind with
                                    | HirLocal local -> Some local
                                    | HirField(receiver, _) -> rootLocal receiver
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
                                    ownershipExpression locals available passed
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
            | HirCall(_, values)
            | HirInterfaceCall(_, _, _, values) -> arguments values
            | HirPass _ -> Error "HIR027 passing form outside call"
            | HirUnary(_, operand)
            | HirField(operand, _) -> ownershipExpression locals available operand
            | HirBinary(left, _, right) ->
                ownershipExpression locals available left
                |> Result.bind (fun available -> ownershipExpression locals available right)
            | HirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
            | HirSumCase(_, _, values) -> values |> fold (Ok available)
            | HirIs(subject, _, _, _) -> ownershipExpression locals available subject
            | HirMatch(subject, _, arms, _) ->
                ownershipExpression locals available subject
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
                                    ownershipExpression armLocals armAvailable condition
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
                                    ownershipExpression valueLocals afterCondition arm.Value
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
            | _ -> Ok available

        let rec ownershipStops statement =
            match statement with
            | HirReturn _
            | HirBreak _
            | HirContinue _ -> true
            | HirIf(_, yes, no, _) -> ownershipSequenceStops yes && ownershipSequenceStops no
            | HirBlock(statements, _) -> ownershipSequenceStops statements
            | _ -> false

        and ownershipSequenceStops statements =
            statements |> List.exists ownershipStops

        let rec verifyOwnershipStatements locals available statements =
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
                        ownershipExpression locals available value
                        |> Result.map (fun available ->
                            Map.add local (value.Type, mutable') locals, Set.add local available)
                    | HirAssignment(local, value, _) ->
                        ownershipExpression locals available value
                        |> Result.map (fun available -> locals, Set.add local available)
                    | HirExpressionStatement(value, _)
                    | HirReturn(value, _) ->
                        ownershipExpression locals available value
                        |> Result.map (fun available -> locals, available)
                    | HirIf(condition, yes, no, _) ->
                        ownershipExpression locals available condition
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

                            verifyOwnershipStatements conditionLocals trueAvailable yes
                            |> Result.bind (fun (_, afterTrue) ->
                                verifyOwnershipStatements locals afterCondition no
                                |> Result.map (fun (_, afterFalse) ->
                                    let after =
                                        match ownershipSequenceStops yes, ownershipSequenceStops no with
                                        | true, false -> afterFalse
                                        | false, true -> afterTrue
                                        | false, false -> Set.intersect afterTrue afterFalse
                                        | true, true -> afterCondition

                                    locals, Set.intersect after (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq))))
                    | HirWhile(condition, body, _) ->
                        ownershipExpression locals available condition
                        |> Result.bind (fun afterCondition ->
                            if not (Set.isSubset available afterCondition) then
                                Error "HIR027 loop condition retires outer local"
                            else
                                verifyOwnershipStatements locals afterCondition body
                                |> Result.bind (fun (_, afterBody) ->
                                    if not (Set.isSubset afterCondition afterBody) then
                                        Error "HIR027 loop body retires outer local"
                                    else
                                        Ok(locals, Set.intersect available afterBody)))
                    | HirLoop(body, _) ->
                        verifyOwnershipStatements locals available body
                        |> Result.bind (fun (_, afterBody) ->
                            if not (Set.isSubset available afterBody) then
                                Error "HIR027 loop body retires outer local"
                            else
                                Ok(locals, Set.intersect available afterBody))
                    | HirBlock(body, _) -> verifyOwnershipStatements locals available body |> scoped locals
                    | _ -> Ok(locals, available)

                next
                |> Result.bind (fun (nextLocals, nextAvailable) ->
                    if ownershipStops statement then
                        Ok(nextLocals, nextAvailable)
                    else
                        verifyOwnershipStatements nextLocals nextAvailable rest)

        let rec hasValueCycle visiting typeId =
            if Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId typeDefinitions with
                | None -> false
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

        if program.ModuleName = "" || program.Bodies.IsEmpty then
            Error "HIR005 program is empty"
        elif not validApplicationMetadata then
            Error "HIR023 invalid generic type application metadata"
        elif not validFunctionApplicationMetadata then
            Error "HIR025 invalid generic function application metadata"
        elif userTypes.Count <> typeIdentityCount then
            Error "HIR011 duplicate type identity"
        elif
            bodyIds.Count <> allBodies.Length + program.FunctionApplications.Length
            || (localDefinitions |> Set.ofList |> Set.count) <> localDefinitions.Length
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
                || (allFields |> List.exists (fun field -> not (validType field.Type)))
                || (match definition.Kind with
                    | HirStruct
                    | HirViewStruct -> not definition.Cases.IsEmpty
                    | HirEnum ->
                        not definition.Fields.IsEmpty
                        || definition.Cases.IsEmpty
                        || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
                    | HirFlagsEnum -> true
                    | HirUnion -> not definition.Fields.IsEmpty || definition.Cases.IsEmpty))
            || (programTypes
                |> List.exists (fun definition -> hasValueCycle Set.empty definition.TypeId))
        then
            Error "HIR012 invalid type definition"
        elif invalidInterfaceMetadata then
            Error "HIR022 invalid interface or conformance identity"
        elif
            functions.Count
            <> allBodies.Length
               + program.FunctionApplications.Length
               + (program.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            || not (functions.Contains program.MainFunctionId)
        then
            Error "HIR006 invalid function identity"
        else
            allBodies
            |> List.map (fun body ->
                if not (validType body.ResultType) || not (validOrigin body.Origin) then
                    Error "HIR007 invalid body"
                else
                    let locals =
                        body.Parameters
                        |> List.fold
                            (fun state parameter ->
                                Map.add parameter.LocalId (parameter.Type, parameter.Mode = Change) state)
                            Map.empty

                    let available = body.Parameters |> List.map _.LocalId |> Set.ofList

                    verifyStatements body.ResultType locals 0 body.Statements
                    |> Result.bind (fun _ -> verifyOwnershipStatements locals available body.Statements)
                    |> Result.map ignore)
            |> List.tryFind Result.isError
            |> Option.defaultValue (Ok())
            |> Result.map (fun () -> VerifiedHir program)

    let value (VerifiedHir program) = program

    let fingerprint program =
        ContentHash.ofString (sprintf "%A" program)

    let dump (VerifiedHir program) =
        let rec expression (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant number -> $"const.i32 {number}"
            | HirBooleanConstant boolean -> $"const.bool {boolean.ToString().ToLowerInvariant()}"
            | HirLocal local -> $"local#{LocalId.value local}"
            | HirPass(mode, retires, value) ->
                let marker = if retires then "!" else ""
                $"{mode.ToString().ToLowerInvariant()}{marker} ({expression value})"
            | HirCall(target, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                $"call func#{FunctionId.value target}({rendered})"
            | HirInterfaceCall(subject, interfaceId, target, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                $"interface type#{TypeId.value subject} interface#{InterfaceId.value interfaceId} func#{FunctionId.value target}({rendered})"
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

        let rec statement indent (value: HirStatement) =
            let prefix = String.replicate indent "  "

            match value with
            | HirLocalDeclaration(local, _, value, _) -> $"{prefix}local#{LocalId.value local} = {expression value}\n"
            | HirAssignment(local, value, _) -> $"{prefix}local#{LocalId.value local} <- {expression value}\n"
            | HirExpressionStatement(value, _) -> $"{prefix}{expression value}\n"
            | HirReturn(value, _) -> $"{prefix}return {expression value}\n"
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
            | HirBlock(body, _) -> body |> List.map (statement indent) |> String.concat ""

        program.Bodies
        |> List.map (fun body ->
            let bodyText = body.Statements |> List.map (statement 1) |> String.concat ""
            $"hir body#{BodyId.value body.BodyId} func#{FunctionId.value body.FunctionId}\n{bodyText}")
        |> String.concat ""
