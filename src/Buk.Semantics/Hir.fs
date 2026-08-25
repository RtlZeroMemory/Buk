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
    | HirCall of FunctionId * HirExpression list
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

type HirProgram =
    { ModuleName: string
      MainFunctionId: FunctionId
      Types: HirTypeDefinition list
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
            | BoundCall(target, arguments) -> HirCall(target, arguments |> List.map lowerExpression)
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

    let lower (program: ExecutableProgram) : HirProgram =
        { ModuleName = program.Module.Name
          MainFunctionId = program.Main.FunctionId
          Types =
            program.Module.Types
            |> List.map (fun definition ->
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
                                  Type = field.Type }) }) })
          Bodies =
            program.Module.Functions
            |> List.map (fun function' ->
                { BodyId = function'.BodyId
                  FunctionId = function'.FunctionId
                  Parameters =
                    function'.Parameters
                    |> List.map (fun parameter ->
                        { LocalId = parameter.LocalId
                          Type = parameter.Type
                          Origin = parameter.Origin })
                  ResultType = function'.ResultType
                  Statements = function'.Body.Statements |> List.map lowerStatement
                  Origin = function'.Origin }) }

    let createUnchecked moduleName main types bodies =
        { ModuleName = moduleName
          MainFunctionId = main
          Types = types
          Bodies = bodies }

    let verify (builtins: BuiltinTypes) program =
        let functions = program.Bodies |> List.map _.FunctionId |> Set.ofList
        let userTypes = program.Types |> List.map _.TypeId |> Set.ofList

        let typeDefinitions =
            program.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fields =
            program.Types
            |> List.collect (fun definition ->
                (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
            |> Map.ofList

        let cases =
            program.Types
            |> List.collect (fun definition ->
                definition.Cases
                |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
            |> Map.ofList

        let validType type' =
            type' = builtins.I32 || type' = builtins.Bool || userTypes.Contains type'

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

        let bodyIds = program.Bodies |> List.map _.BodyId |> Set.ofList

        let localDefinitions =
            program.Bodies
            |> List.collect (fun body ->
                (body.Parameters |> List.map _.LocalId)
                @ (body.Statements |> List.collect statementDefinitions))

        let rec verifyPattern subjectType locals pattern =
            match pattern with
            | HirWildcard -> Ok locals
            | HirBinding local when not (Map.containsKey local locals) -> Ok(Map.add local subjectType locals)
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

        let rec verifyExpression (locals: Map<LocalId, TypeId>) (expression: HirExpression) =
            if not (validType expression.Type) then
                Error "HIR001 invalid or unsupported type identity"
            elif not (validOrigin expression.Origin) then
                Error "HIR002 invalid source origin"
            else
                match expression.Kind with
                | HirInt32Constant _ when expression.Type = builtins.I32 -> Ok()
                | HirBooleanConstant _ when expression.Type = builtins.Bool -> Ok()
                | HirLocal local when Map.containsKey local locals && locals[local] = expression.Type -> Ok()
                | HirCall(target, arguments) when functions.Contains target ->
                    arguments
                    |> List.map (verifyExpression locals)
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok())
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
            (locals: Map<LocalId, TypeId>)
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
                    | HirLocalDeclaration(local, _, value, origin) when
                        validOrigin origin && not (Map.containsKey local locals)
                        ->
                        verifyExpression locals value
                        |> Result.map (fun () -> Map.add local value.Type locals)
                    | HirAssignment(local, value, origin) when
                        validOrigin origin && Map.containsKey local locals && locals[local] = value.Type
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
        elif userTypes.Count <> program.Types.Length then
            Error "HIR011 duplicate type identity"
        elif
            bodyIds.Count <> program.Bodies.Length
            || (localDefinitions |> Set.ofList |> Set.count) <> localDefinitions.Length
        then
            Error "HIR020 duplicate semantic identity"
        elif
            fields.Count
            <> (program.Types
                |> List.sumBy (fun definition ->
                    definition.Fields.Length
                    + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
            || cases.Count
               <> (program.Types |> List.sumBy (fun definition -> definition.Cases.Length))
        then
            Error "HIR012 invalid type definition"
        elif
            program.Types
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
            || (program.Types
                |> List.exists (fun definition -> hasValueCycle Set.empty definition.TypeId))
        then
            Error "HIR012 invalid type definition"
        elif
            functions.Count <> program.Bodies.Length
            || not (functions.Contains program.MainFunctionId)
        then
            Error "HIR006 invalid function identity"
        else
            program.Bodies
            |> List.map (fun body ->
                if not (validType body.ResultType) || not (validOrigin body.Origin) then
                    Error "HIR007 invalid body"
                else
                    let locals =
                        body.Parameters
                        |> List.fold (fun state parameter -> Map.add parameter.LocalId parameter.Type state) Map.empty

                    verifyStatements body.ResultType locals 0 body.Statements |> Result.map ignore)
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
            | HirCall(target, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                $"call func#{FunctionId.value target}({rendered})"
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
