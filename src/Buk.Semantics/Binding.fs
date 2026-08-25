namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Globalization
open Buk.Base
open Buk.SourceSyntax

type BoundUnaryOperator = BoundNegate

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
    | BoundBooleanConstant of bool
    | BoundLocal of LocalId
    | BoundCall of FunctionId * BoundExpression list
    | BoundUnary of BoundUnaryOperator * BoundExpression
    | BoundBinary of BoundExpression * BoundBinaryOperator * BoundExpression
    | BoundProduct of TypeId * (FieldId * BoundExpression) list
    | BoundField of BoundExpression * FieldId
    | BoundSumCase of TypeId * CaseId * BoundExpression list
    | BoundMatch of BoundExpression * LocalId * BoundMatchArm list * LocalId
    | BoundIs of BoundExpression * LocalId * BoundPattern * LocalId

and BoundExpression =
    { Kind: BoundExpressionKind
      Type: TypeId
      Origin: TextRange }

type BoundStatement =
    | BoundLocalDeclaration of LocalId * bool * BoundExpression * TextRange
    | BoundAssignment of LocalId * BoundExpression * TextRange
    | BoundExpressionStatement of BoundExpression * TextRange
    | BoundReturn of BoundExpression * TextRange
    | BoundIf of BoundExpression * BoundStatement list * BoundStatement list * TextRange
    | BoundWhile of BoundExpression * BoundStatement list * TextRange
    | BoundLoop of BoundStatement list * TextRange
    | BoundBreak of TextRange
    | BoundContinue of TextRange
    | BoundBlock of BoundStatement list * TextRange

type BoundParameter =
    { LocalId: LocalId
      Name: string
      Type: TypeId
      Origin: TextRange }

type BoundBody =
    { ResultType: TypeId
      Parameters: BoundParameter list
      Statements: BoundStatement list }

type BoundFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      Parameters: BoundParameter list
      ResultType: TypeId
      Body: BoundBody
      Origin: TextRange }

type SemanticTypeKind =
    | StructType
    | ViewStructType
    | EnumType
    | FlagsEnumType
    | UnionType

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
      Fields: SemanticField list
      Cases: SemanticCase list
      Origin: TextRange }

and SemanticCase =
    { CaseId: CaseId
      Name: string
      Fields: SemanticField list
      Origin: TextRange }

type BoundModule =
    { ModuleId: ModuleId
      Name: string
      FileId: SourceFileId
      Types: SemanticTypeDefinition list
      Functions: BoundFunction list }

type ExecutableProgram =
    { Module: BoundModule
      Main: BoundFunction }

type private FunctionHeader =
    { Syntax: FunctionSyntax
      FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      ParameterTypes: TypeId list
      ResultType: TypeId }

type private TypeHeader =
    { Syntax: TypeDeclarationSyntax
      TypeId: TypeId
      Name: string }

type private LocalBinding =
    { Id: LocalId
      Type: TypeId
      Mutable: bool }

[<RequireQualifiedAccess>]
module Binding =
    let private diagnostic id (tree: SyntaxTree) range message =
        { Id = id
          Category = Semantic
          Stage = "binding"
          FileId = Some tree.FileId
          Range = Some range
          Message = message
          Related = []
          Notes = [] }

    let private syntaxDiagnostics (tree: SyntaxTree) =
        tree.Diagnostics
        |> List.map (fun problem ->
            { Id = problem.Id
              Category = Syntax
              Stage = "syntax"
              FileId = Some tree.FileId
              Range = Some problem.Range
              Message = problem.Message
              Related = []
              Notes = [] })

    let private typeRange (syntax: TypeSyntax option) =
        syntax |> Option.map _.Range |> Option.defaultValue (TextRange.create 0 0)

    let private bindType
        (knownTypes: Map<string, TypeId>)
        (context: SemanticContext)
        (tree: SyntaxTree)
        (syntax: TypeSyntax option)
        =
        let builtins = SemanticContext.builtins context

        match syntax |> Option.bind _.Name |> Option.map _.Text with
        | Some "i32" -> Ok builtins.I32
        | Some "bool" -> Ok builtins.Bool
        | Some name when knownTypes.ContainsKey name -> Ok knownTypes[name]
        | Some name -> Error(diagnostic "SEM005" tree (typeRange syntax) $"unknown type '{name}'")
        | None -> Error(diagnostic "SEM005" tree (typeRange syntax) "missing type")

    let private expressionRange (expression: ExpressionSyntax) =
        match expression with
        | IntegerExpression token
        | BooleanExpression(token, _)
        | NameExpression token -> token.Range
        | UnaryExpression(_, _, range)
        | BinaryExpression(_, _, _, range)
        | CallExpression(_, _, range)
        | MemberExpression(_, _, range)
        | ProductExpression(_, _, range)
        | MatchExpression(_, _, range)
        | IsExpression(_, _, range)
        | InvalidExpression range -> range

    let private bindHeader
        (knownTypes: Map<string, TypeId>)
        (tree: SyntaxTree)
        (context: SemanticContext)
        (syntax: FunctionSyntax)
        =
        match syntax.Name with
        | None -> Error(diagnostic "SEM008" tree syntax.Range "function name is missing")
        | Some name ->
            let parameterTypes =
                syntax.Parameters
                |> List.map (fun (parameter: ParameterSyntax) -> bindType knownTypes context tree (Some parameter.Type))

            let resultType = bindType knownTypes context tree syntax.ReturnType

            let errors =
                parameterTypes
                |> List.choose (function
                    | Error problem -> Some problem
                    | Ok _ -> None)

            match errors, resultType with
            | problem :: _, _ -> Error problem
            | [], Error problem -> Error problem
            | [], Ok resultType ->
                let functionId, context = SemanticContext.addFunction context
                let bodyId, context = SemanticContext.addBody context

                Ok(
                    { Syntax = syntax
                      FunctionId = functionId
                      BodyId = bodyId
                      Name = name.Text
                      Exported = syntax.ExportKeyword.IsSome
                      ParameterTypes =
                        parameterTypes
                        |> List.choose (function
                            | Ok value -> Some value
                            | Error _ -> None)
                      ResultType = resultType },
                    context
                )

    let private bindBody
        (tree: SyntaxTree)
        (knownTypes: Map<string, TypeId>)
        (typeDefinitions: Map<TypeId, SemanticTypeDefinition>)
        (headers: Map<string, FunctionHeader>)
        (initialContext: SemanticContext)
        (header: FunctionHeader)
        =
        let builtins = SemanticContext.builtins initialContext
        let locals = Dictionary<string, LocalBinding>(StringComparer.Ordinal)
        let errors = ResizeArray<Diagnostic>()
        let mutable context = initialContext

        let addLocal name type' mutable' range =
            if locals.ContainsKey name then
                errors.Add(diagnostic "SEM011" tree range $"duplicate local binding '{name}'")
                None
            else
                let localId, next = SemanticContext.addLocal context
                context <- next

                locals.Add(
                    name,
                    { Id = localId
                      Type = type'
                      Mutable = mutable' }
                )

                Some localId

        let parameters =
            (header.Syntax.Parameters, header.ParameterTypes)
            ||> List.zip
            |> List.choose (fun (syntax, type') ->
                match syntax.Name with
                | None ->
                    errors.Add(diagnostic "SEM012" tree syntax.Range "parameter name is missing")
                    None
                | Some name ->
                    addLocal name.Text type' false syntax.Range
                    |> Option.map (fun localId ->
                        { LocalId = localId
                          Name = name.Text
                          Type = type'
                          Origin = syntax.Range }))

        let rec bindPattern subjectType allowBindings syntax =
            match syntax with
            | WildcardPattern _ -> Ok BoundWildcard
            | BindingPattern token when allowBindings ->
                match addLocal token.Text subjectType false token.Range with
                | Some local -> Ok(BoundBinding local)
                | None -> Error(diagnostic "SEM047" tree token.Range $"duplicate pattern binding '{token.Text}'")
            | BindingPattern token ->
                Error(diagnostic "SEM048" tree token.Range "'is' patterns cannot introduce bindings")
            | IntegerRangePattern(lower, Some upper, inclusive, range) when subjectType = builtins.I32 ->
                match
                    Int32.TryParse(lower.Text, NumberStyles.None, CultureInfo.InvariantCulture),
                    Int32.TryParse(upper.Text, NumberStyles.None, CultureInfo.InvariantCulture)
                with
                | (true, lower), (true, upper) when lower < upper || (inclusive && lower = upper) ->
                    Ok(BoundInt32RangePattern(lower, upper, inclusive))
                | (true, _), (true, _) -> Error(diagnostic "SEM074" tree range "integer pattern range is empty")
                | _ -> Error(diagnostic "SEM006" tree range "integer literal is outside i32 range")
            | IntegerRangePattern(lower, _, _, range) ->
                Error(
                    diagnostic
                        "SEM049"
                        tree
                        (if subjectType = builtins.I32 then range else lower.Range)
                        "pattern range has the wrong type or missing bound"
                )
            | IntegerPattern token when subjectType = builtins.I32 ->
                match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value -> Ok(BoundInt32Pattern value)
                | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
            | BooleanPattern(_, value) when subjectType = builtins.Bool -> Ok(BoundBooleanPattern value)
            | IntegerPattern token
            | BooleanPattern(token, _) ->
                Error(diagnostic "SEM049" tree token.Range "pattern literal has the wrong type")
            | ProductPattern(typeName, syntaxFields, hasRest, range) ->
                match Map.tryFind subjectType typeDefinitions with
                | None -> Error(diagnostic "SEM069" tree range "product pattern requires a product type")
                | Some definition when definition.Kind <> StructType && definition.Kind <> ViewStructType ->
                    Error(diagnostic "SEM069" tree range "product pattern requires a product type")
                | Some definition when definition.Name <> typeName.Text ->
                    Error(
                        diagnostic
                            "SEM070"
                            tree
                            typeName.Range
                            $"pattern type '{typeName.Text}' does not match '{definition.Name}'"
                    )
                | Some definition ->
                    let syntaxFields =
                        syntaxFields
                        |> List.choose (fun (name, pattern) -> name |> Option.map (fun name -> name, pattern))

                    let duplicate =
                        syntaxFields
                        |> List.groupBy (fst >> _.Text)
                        |> List.tryFind (fun (_, values) -> values.Length > 1)

                    match duplicate with
                    | Some(name, values) ->
                        Error(diagnostic "SEM071" tree (values[1] |> fst).Range $"duplicate field '{name}'")
                    | None ->
                        let byName =
                            syntaxFields
                            |> List.map (fun (name, pattern) -> name.Text, (name, pattern))
                            |> Map.ofList

                        match
                            byName
                            |> Map.toList
                            |> List.tryFind (fun (name, _) ->
                                definition.Fields |> List.exists (fun field -> field.Name = name) |> not)
                        with
                        | Some(name, (token, _)) ->
                            Error(diagnostic "SEM072" tree token.Range $"unknown field '{name}' on '{definition.Name}'")
                        | None ->
                            let missing =
                                definition.Fields
                                |> List.filter (fun field -> not (byName.ContainsKey field.Name))

                            if not hasRest && not missing.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM073"
                                        tree
                                        range
                                        $"product pattern is missing field '{missing.Head.Name}' or '..'"
                                )
                            else
                                let values =
                                    definition.Fields
                                    |> List.map (fun field ->
                                        match Map.tryFind field.Name byName with
                                        | Some(_, pattern) -> field, bindPattern field.Type allowBindings pattern
                                        | None -> field, Ok BoundWildcard)

                                match
                                    values
                                    |> List.tryPick (fun (_, value) ->
                                        match value with
                                        | Error problem -> Some problem
                                        | Ok _ -> None)
                                with
                                | Some problem -> Error problem
                                | None ->
                                    Ok(
                                        BoundProductPattern(
                                            definition.TypeId,
                                            values
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok pattern -> Some(field.FieldId, pattern)
                                                | Error _ -> None)
                                        )
                                    )
            | CasePattern(typeName, caseName, payload, range) ->
                match Map.tryFind subjectType typeDefinitions, caseName with
                | None, _ -> Error(diagnostic "SEM050" tree range "case pattern requires a sum type")
                | _, None -> Error(diagnostic "SEM051" tree range "case name is missing")
                | Some definition, Some caseName ->
                    match typeName with
                    | Some name when name.Text <> definition.Name ->
                        Error(
                            diagnostic
                                "SEM052"
                                tree
                                name.Range
                                $"pattern type '{name.Text}' does not match '{definition.Name}'"
                        )
                    | _ ->
                        match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM053"
                                    tree
                                    caseName.Range
                                    $"unknown case '{caseName.Text}' on '{definition.Name}'"
                            )
                        | Some case when case.Fields.Length <> payload.Length ->
                            Error(
                                diagnostic
                                    "SEM054"
                                    tree
                                    range
                                    $"case '{case.Name}' expects {case.Fields.Length} payload patterns, found {payload.Length}"
                            )
                        | Some case ->
                            let values =
                                List.zip case.Fields payload
                                |> List.map (fun (field, pattern) -> bindPattern field.Type allowBindings pattern)

                            match
                                values
                                |> List.tryPick (function
                                    | Error problem -> Some problem
                                    | Ok _ -> None)
                            with
                            | Some problem -> Error problem
                            | None ->
                                Ok(
                                    BoundCasePattern(
                                        definition.TypeId,
                                        case.CaseId,
                                        values
                                        |> List.choose (function
                                            | Ok value -> Some value
                                            | Error _ -> None)
                                    )
                                )

        let rec bindExpression (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
            let range = expressionRange syntax

            let binary (leftSyntax: ExpressionSyntax) operator (rightSyntax: ExpressionSyntax) =
                match bindExpression leftSyntax, bindExpression rightSyntax with
                | Ok left, Ok right when left.Type = right.Type ->
                    let arithmetic =
                        match operator with
                        | Add -> Some BoundAdd
                        | Subtract -> Some BoundSubtract
                        | Multiply -> Some BoundMultiply
                        | Divide -> Some BoundDivide
                        | Remainder -> Some BoundRemainder
                        | _ -> None

                    let comparison =
                        match operator with
                        | EqualTo -> Some BoundEqual
                        | NotEqualTo -> Some BoundNotEqual
                        | LessThan -> Some BoundLess
                        | LessThanOrEqual -> Some BoundLessEqual
                        | GreaterThan -> Some BoundGreater
                        | GreaterThanOrEqual -> Some BoundGreaterEqual
                        | _ -> None

                    match arithmetic, comparison with
                    | Some operation, _ when left.Type = builtins.I32 ->
                        Ok
                            { Kind = BoundBinary(left, operation, right)
                              Type = builtins.I32
                              Origin = range }
                    | _, Some operation when left.Type = builtins.I32 || left.Type = builtins.Bool ->
                        Ok
                            { Kind = BoundBinary(left, operation, right)
                              Type = builtins.Bool
                              Origin = range }
                    | _ -> Error(diagnostic "SEM013" tree range "operator is not defined for these operands")
                | Ok _, Ok _ -> Error(diagnostic "SEM014" tree range "operator operands must have the same type")
                | Error problem, _
                | _, Error problem -> Error problem

            let bindSumCase (definition: SemanticTypeDefinition) (caseName: Token) (arguments: ExpressionSyntax list) =
                match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                | None ->
                    Error(
                        diagnostic "SEM056" tree caseName.Range $"unknown case '{caseName.Text}' on '{definition.Name}'"
                    )
                | Some case when case.Fields.Length <> arguments.Length ->
                    Error(
                        diagnostic
                            "SEM057"
                            tree
                            range
                            $"case '{case.Name}' expects {case.Fields.Length} arguments, found {arguments.Length}"
                    )
                | Some case ->
                    let values = arguments |> List.map bindExpression

                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        let values =
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)

                        match
                            List.zip case.Fields values
                            |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                        with
                        | Some(field, _) ->
                            Error(diagnostic "SEM058" tree range $"payload '{field.Name}' has the wrong type")
                        | None ->
                            Ok
                                { Kind = BoundSumCase(definition.TypeId, case.CaseId, values)
                                  Type = definition.TypeId
                                  Origin = range }

            let bindEmptyCase (typeName: Token) (caseName: Token) =
                match
                    Map.tryFind typeName.Text knownTypes
                    |> Option.bind (fun id -> Map.tryFind id typeDefinitions)
                with
                | None -> Error(diagnostic "SEM055" tree range "case selection requires a sum type")
                | Some definition ->
                    match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                    | Some case when case.Fields.IsEmpty ->
                        Ok
                            { Kind = BoundSumCase(definition.TypeId, case.CaseId, [])
                              Type = definition.TypeId
                              Origin = range }
                    | Some case ->
                        Error(diagnostic "SEM060" tree range $"case '{case.Name}' requires payload arguments")
                    | None ->
                        Error(
                            diagnostic
                                "SEM056"
                                tree
                                caseName.Range
                                $"unknown case '{caseName.Text}' on '{definition.Name}'"
                        )

            match syntax with
            | IntegerExpression token ->
                match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value ->
                    Ok
                        { Kind = BoundInt32Constant value
                          Type = builtins.I32
                          Origin = token.Range }
                | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
            | BooleanExpression(token, value) ->
                Ok
                    { Kind = BoundBooleanConstant value
                      Type = builtins.Bool
                      Origin = token.Range }
            | NameExpression token ->
                match locals.TryGetValue token.Text with
                | true, local ->
                    Ok
                        { Kind = BoundLocal local.Id
                          Type = local.Type
                          Origin = token.Range }
                | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
            | UnaryExpression(Negate, operand, _) ->
                match bindExpression operand with
                | Ok operand when operand.Type = builtins.I32 ->
                    Ok
                        { Kind = BoundUnary(BoundNegate, operand)
                          Type = builtins.I32
                          Origin = range }
                | Ok _ -> Error(diagnostic "SEM016" tree range "negation requires i32")
                | Error problem -> Error problem
            | BinaryExpression(left, operator, right, _) -> binary left operator right
            | CallExpression(MemberExpression(NameExpression typeName, Some caseName, _), arguments, _) when
                knownTypes.ContainsKey typeName.Text
                ->
                match Map.tryFind knownTypes[typeName.Text] typeDefinitions with
                | None -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type")
                | Some definition -> bindSumCase definition caseName arguments
            | CallExpression(NameExpression name, arguments, _) ->
                match headers |> Map.tryFind name.Text with
                | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                | Some target when target.ParameterTypes.Length <> arguments.Length ->
                    Error(
                        diagnostic
                            "SEM018"
                            tree
                            range
                            $"function '{name.Text}' expects {target.ParameterTypes.Length} arguments, found {arguments.Length}"
                    )
                | Some target ->
                    let boundArguments = arguments |> List.map bindExpression

                    let problem =
                        boundArguments
                        |> List.tryPick (function
                            | Error value -> Some value
                            | Ok _ -> None)

                    match problem with
                    | Some problem -> Error problem
                    | None ->
                        let values =
                            boundArguments
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)

                        let mismatch =
                            List.zip values target.ParameterTypes
                            |> List.tryFindIndex (fun (value, expected) -> value.Type <> expected)

                        match mismatch with
                        | Some index ->
                            Error(
                                diagnostic
                                    "SEM019"
                                    tree
                                    range
                                    $"argument {index + 1} to '{name.Text}' has the wrong type"
                            )
                        | None ->
                            Ok
                                { Kind = BoundCall(target.FunctionId, values)
                                  Type = target.ResultType
                                  Origin = range }
            | CallExpression(_, _, _) -> Error(diagnostic "SEM031" tree range "call target must be a function name")
            | ProductExpression(typeName, fields, _) ->
                match Map.tryFind typeName.Text knownTypes with
                | None -> Error(diagnostic "SEM032" tree typeName.Range $"unknown product type '{typeName.Text}'")
                | Some typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | None ->
                        Error(diagnostic "SEM033" tree typeName.Range $"type '{typeName.Text}' is not constructible")
                    | Some definition when not definition.Cases.IsEmpty ->
                        Error(diagnostic "SEM059" tree range $"sum case construction requires '{definition.Name}.Case'")
                    | Some definition ->
                        let supplied =
                            fields
                            |> List.choose (fun (name, value) ->
                                name |> Option.map (fun name -> name.Text, (name, value)))

                        let duplicate =
                            supplied
                            |> List.groupBy fst
                            |> List.tryFind (fun (_, values) -> values.Length > 1)

                        match duplicate with
                        | Some(name, values) ->
                            let token, _ = values[1] |> snd
                            Error(diagnostic "SEM034" tree token.Range $"duplicate field '{name}'")
                        | None ->
                            let byName = supplied |> Map.ofList

                            let unknown =
                                byName
                                |> Map.toList
                                |> List.tryFind (fun (name, _) ->
                                    definition.Fields |> List.exists (fun field -> field.Name = name) |> not)

                            match unknown with
                            | Some(name, (token, _)) ->
                                Error(
                                    diagnostic
                                        "SEM035"
                                        tree
                                        token.Range
                                        $"unknown field '{name}' on '{definition.Name}'"
                                )
                            | None ->
                                let missing =
                                    definition.Fields
                                    |> List.tryFind (fun field -> not (byName.ContainsKey field.Name))

                                match missing with
                                | Some field ->
                                    Error(
                                        diagnostic
                                            "SEM036"
                                            tree
                                            range
                                            $"missing field '{field.Name}' on '{definition.Name}'"
                                    )
                                | None ->
                                    let boundFields =
                                        definition.Fields
                                        |> List.map (fun field ->
                                            let _, syntax = byName[field.Name]
                                            field, bindExpression syntax)

                                    match
                                        boundFields
                                        |> List.tryPick (fun (_, value) ->
                                            match value with
                                            | Error problem -> Some problem
                                            | Ok _ -> None)
                                    with
                                    | Some problem -> Error problem
                                    | None ->
                                        let values =
                                            boundFields
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok value -> Some(field, value)
                                                | Error _ -> None)

                                        match
                                            values |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                                        with
                                        | Some(field, _) ->
                                            Error(
                                                diagnostic
                                                    "SEM037"
                                                    tree
                                                    range
                                                    $"field '{field.Name}' has the wrong type"
                                            )
                                        | None ->
                                            Ok
                                                { Kind =
                                                    BoundProduct(
                                                        typeId,
                                                        values |> List.map (fun (field, value) -> field.FieldId, value)
                                                    )
                                                  Type = typeId
                                                  Origin = range }
            | MemberExpression(NameExpression typeName, Some caseName, _) when knownTypes.ContainsKey typeName.Text ->
                bindEmptyCase typeName caseName
            | MemberExpression(receiver, name, _) ->
                match name, bindExpression receiver with
                | None, _ -> Error(diagnostic "SEM038" tree range "member name is missing")
                | _, Error problem -> Error problem
                | Some name, Ok receiver ->
                    match
                        Map.tryFind receiver.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            definition.Fields |> List.tryFind (fun field -> field.Name = name.Text))
                    with
                    | None -> Error(diagnostic "SEM039" tree name.Range $"type has no field '{name.Text}'")
                    | Some field ->
                        Ok
                            { Kind = BoundField(receiver, field.FieldId)
                              Type = field.Type
                              Origin = range }
            | IsExpression(subject, pattern, _) ->
                match bindExpression subject with
                | Error problem -> Error problem
                | Ok subject ->
                    bindPattern subject.Type false pattern
                    |> Result.map (fun pattern ->
                        let subjectLocal, next = SemanticContext.addLocal context
                        context <- next
                        let resultLocal, next = SemanticContext.addLocal context
                        context <- next

                        { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                          Type = builtins.Bool
                          Origin = range })
            | MatchExpression(subject, arms, _) ->
                match bindExpression subject with
                | Error problem -> Error problem
                | Ok subject ->
                    let boundArms = ResizeArray<BoundMatchArm>()
                    let covered = HashSet<string>(StringComparer.Ordinal)
                    let coveredCases = HashSet<CaseId>()
                    let mutable wildcardCovered = false
                    let mutable productCovered = false

                    let rec coverageKey pattern =
                        match pattern with
                        | BoundWildcard
                        | BoundBinding _ -> "*"
                        | BoundInt32Pattern value -> $"i:{value}"
                        | BoundInt32RangePattern(lower, upper, inclusive) -> $"r:{lower}:{upper}:{inclusive}"
                        | BoundBooleanPattern value -> $"b:{value}"
                        | BoundCasePattern(_, caseId, payload) ->
                            let payloadKey = payload |> List.map coverageKey |> String.concat ","
                            $"c:{CaseId.value caseId}({payloadKey})"
                        | BoundProductPattern(typeId, fields) ->
                            let fieldKey =
                                fields
                                |> List.map (fun (fieldId, fieldPattern) ->
                                    $"{FieldId.value fieldId}:{coverageKey fieldPattern}")
                                |> String.concat ","

                            $"p:{TypeId.value typeId}({fieldKey})"

                    let rec payloadIrrefutable pattern =
                        match pattern with
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let irrefutable pattern =
                        match pattern with
                        | BoundCasePattern(_, _, payload) -> payload |> List.forall payloadIrrefutable
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let caseIdentity pattern =
                        match pattern with
                        | BoundCasePattern(_, caseId, _) -> Some caseId
                        | _ -> None

                    for arm in arms do
                        let before = locals.Keys |> Seq.toList |> Set.ofList

                        match bindPattern subject.Type true arm.Pattern with
                        | Error problem -> errors.Add problem
                        | Ok pattern ->
                            let bindArmCondition syntax =
                                match syntax with
                                | IsExpression(conditionSubjectSyntax, conditionPatternSyntax, _) ->
                                    match bindExpression conditionSubjectSyntax with
                                    | Error problem -> Error problem
                                    | Ok conditionSubject ->
                                        bindPattern conditionSubject.Type true conditionPatternSyntax
                                        |> Result.map (fun conditionPattern ->
                                            let subjectLocal, next = SemanticContext.addLocal context
                                            context <- next
                                            let resultLocal, next = SemanticContext.addLocal context
                                            context <- next

                                            { Kind =
                                                BoundIs(conditionSubject, subjectLocal, conditionPattern, resultLocal)
                                              Type = builtins.Bool
                                              Origin = expressionRange syntax })
                                | _ -> bindExpression syntax

                            let condition = arm.Condition |> Option.map bindArmCondition
                            let value = bindExpression arm.Value

                            match condition with
                            | Some(Ok condition) when condition.Type <> builtins.Bool ->
                                errors.Add(diagnostic "SEM061" tree condition.Origin "match arm condition must be bool")
                            | Some(Error problem) -> errors.Add problem
                            | _ -> ()

                            match value with
                            | Error problem -> errors.Add problem
                            | Ok value ->
                                let key = coverageKey pattern
                                let caseCovered = caseIdentity pattern |> Option.exists coveredCases.Contains

                                if wildcardCovered || productCovered || caseCovered || covered.Contains key then
                                    errors.Add(diagnostic "SEM062" tree arm.Range "unreachable match arm")
                                else
                                    if arm.Condition.IsNone then
                                        covered.Add key |> ignore
                                        wildcardCovered <- key = "*"

                                        match caseIdentity pattern with
                                        | Some caseId when irrefutable pattern -> coveredCases.Add caseId |> ignore
                                        | _ -> ()

                                        match pattern with
                                        | BoundProductPattern _ when irrefutable pattern -> productCovered <- true
                                        | _ -> ()

                                    boundArms.Add(
                                        { Pattern = pattern
                                          Condition =
                                            condition
                                            |> Option.bind (function
                                                | Ok value -> Some value
                                                | Error _ -> None)
                                          Value = value
                                          Origin = arm.Range }
                                    )

                        locals.Keys
                        |> Seq.filter (fun name -> not (before.Contains name))
                        |> Seq.toList
                        |> List.iter (locals.Remove >> ignore)

                    if boundArms.Count = 0 then
                        Error(diagnostic "SEM063" tree range "match must have at least one valid arm")
                    else
                        let resultType = boundArms[0].Value.Type

                        if boundArms |> Seq.exists (fun arm -> arm.Value.Type <> resultType) then
                            Error(diagnostic "SEM064" tree range "match arms must have the same result type")
                        else
                            let exhaustive =
                                if wildcardCovered then
                                    true
                                elif subject.Type = builtins.Bool then
                                    covered.Contains "b:True" && covered.Contains "b:False"
                                else
                                    match Map.tryFind subject.Type typeDefinitions with
                                    | Some definition when not definition.Cases.IsEmpty ->
                                        definition.Cases |> List.forall (fun case -> coveredCases.Contains case.CaseId)
                                    | Some definition when
                                        definition.Kind = StructType || definition.Kind = ViewStructType
                                        ->
                                        productCovered
                                    | _ -> false

                            if not exhaustive then
                                Error(diagnostic "SEM065" tree range "match is not exhaustive")
                            else
                                let subjectLocal, next = SemanticContext.addLocal context
                                context <- next
                                let resultLocal, next = SemanticContext.addLocal context
                                context <- next

                                Ok
                                    { Kind = BoundMatch(subject, subjectLocal, boundArms |> Seq.toList, resultLocal)
                                      Type = resultType
                                      Origin = range }
            | InvalidExpression _ -> Error(diagnostic "SEM020" tree range "invalid expression")

        let rec bindStatements (loopDepth: int) (statements: StatementSyntax list) : BoundStatement list =
            statements |> List.choose (bindStatement loopDepth)

        and bindScopedStatements loopDepth statements =
            let before = locals.Keys |> Seq.toList |> Set.ofList
            let bound = bindStatements loopDepth statements

            locals.Keys
            |> Seq.filter (before.Contains >> not)
            |> Seq.toList
            |> List.iter (locals.Remove >> ignore)

            bound

        and bindStatement (loopDepth: int) (statement: StatementSyntax) : BoundStatement option =
            let bindCondition syntax =
                match syntax with
                | IsExpression(subjectSyntax, patternSyntax, _) ->
                    match bindExpression subjectSyntax with
                    | Error problem -> Error problem
                    | Ok subject ->
                        bindPattern subject.Type true patternSyntax
                        |> Result.map (fun pattern ->
                            let subjectLocal, next = SemanticContext.addLocal context
                            context <- next
                            let resultLocal, next = SemanticContext.addLocal context
                            context <- next

                            { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                              Type = builtins.Bool
                              Origin = expressionRange syntax })
                | _ -> bindExpression syntax

            let restoreLocals (before: Set<string>) =
                locals.Keys
                |> Seq.filter (before.Contains >> not)
                |> Seq.toList
                |> List.iter (locals.Remove >> ignore)

            match statement with
            | BindingStatement(kind, name, annotation, value, range) ->
                match name, bindExpression value with
                | Some name, Ok value ->
                    let declared =
                        annotation
                        |> Option.map (fun syntax -> bindType knownTypes context tree (Some syntax))

                    match declared with
                    | Some(Error problem) ->
                        errors.Add problem
                        None
                    | Some(Ok type') when type' <> value.Type ->
                        errors.Add(
                            diagnostic "SEM022" tree range $"binding '{name.Text}' initializer has the wrong type"
                        )

                        None
                    | _ ->
                        addLocal name.Text value.Type (kind = Mutable) range
                        |> Option.map (fun id -> BoundLocalDeclaration(id, (kind = Mutable), value, range))
                | None, _ ->
                    errors.Add(diagnostic "SEM023" tree range "binding name is missing")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
            | AssignmentStatement(name, value, range) ->
                match locals.TryGetValue name.Text, bindExpression value with
                | (true, local), Ok value when not local.Mutable ->
                    errors.Add(diagnostic "SEM024" tree name.Range $"cannot assign immutable binding '{name.Text}'")
                    None
                | (true, local), Ok value when local.Type <> value.Type ->
                    errors.Add(diagnostic "SEM025" tree range $"assignment to '{name.Text}' has the wrong type")
                    None
                | (true, local), Ok value -> Some(BoundAssignment(local.Id, value, range))
                | (false, _), _ ->
                    errors.Add(diagnostic "SEM015" tree name.Range $"unknown value '{name.Text}'")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
            | ExpressionStatement(value, range) ->
                match bindExpression value with
                | Ok value -> Some(BoundExpressionStatement(value, range))
                | Error problem ->
                    errors.Add problem
                    None
            | ReturnStatement(Some value, range) ->
                match bindExpression value with
                | Ok value when value.Type = header.ResultType -> Some(BoundReturn(value, range))
                | Ok _ ->
                    errors.Add(diagnostic "SEM026" tree range "return value has the wrong type")
                    None
                | Error problem ->
                    errors.Add problem
                    None
            | ReturnStatement(None, range) ->
                errors.Add(diagnostic "SEM027" tree range "return value is required")
                None
            | IfStatement(condition, whenTrue, whenFalse, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let boundTrue = bindStatements loopDepth whenTrue
                    restoreLocals before
                    let boundFalse = bindScopedStatements loopDepth whenFalse
                    Some(BoundIf(condition, boundTrue, boundFalse, range))
                | Ok condition ->
                    restoreLocals before
                    errors.Add(diagnostic "SEM021" tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    errors.Add problem
                    None
            | WhileStatement(condition, body, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let boundBody = bindStatements (loopDepth + 1) body
                    restoreLocals before
                    Some(BoundWhile(condition, boundBody, range))
                | Ok condition ->
                    restoreLocals before
                    errors.Add(diagnostic "SEM021" tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    errors.Add problem
                    None
            | LoopStatement(body, range) -> Some(BoundLoop(bindScopedStatements (loopDepth + 1) body, range))
            | BreakStatement range when loopDepth > 0 -> Some(BoundBreak range)
            | ContinueStatement range when loopDepth > 0 -> Some(BoundContinue range)
            | BreakStatement range ->
                errors.Add(diagnostic "SEM028" tree range "break is only valid inside a loop")
                None
            | ContinueStatement range ->
                errors.Add(diagnostic "SEM029" tree range "continue is only valid inside a loop")
                None
            | BlockStatement(body, range) -> Some(BoundBlock(bindScopedStatements loopDepth body, range))

        let statements = bindStatements 0 header.Syntax.Body

        let rec diverges statement =
            match statement with
            | BoundReturn _ -> true
            | BoundIf(_, whenTrue, whenFalse, _) -> sequenceDiverges whenTrue && sequenceDiverges whenFalse
            | BoundBlock(statements, _) -> sequenceDiverges statements
            | _ -> false

        and sequenceDiverges statements = statements |> List.exists diverges

        if not (sequenceDiverges statements) then
            errors.Add(diagnostic "SEM030" tree header.Syntax.Range $"function '{header.Name}' may not return a value")

        if errors.Count > 0 then
            Error(errors |> Seq.toList)
        else
            Ok(
                { FunctionId = header.FunctionId
                  BodyId = header.BodyId
                  Name = header.Name
                  Exported = header.Exported
                  Parameters = parameters
                  ResultType = header.ResultType
                  Body =
                    { ResultType = header.ResultType
                      Parameters = parameters
                      Statements = statements }
                  Origin = header.Syntax.Range },
                context
            )

    let bindModule (context: SemanticContext) (tree: SyntaxTree) =
        if not (List.isEmpty tree.Diagnostics) then
            Error(syntaxDiagnostics tree)
        else
            match tree.ModulePath with
            | [] -> Error [ diagnostic "SEM007" tree (TextRange.create 0 0) "module declaration is missing" ]
            | modulePath ->
                let moduleName = modulePath |> List.map _.Text |> String.concat "."
                let moduleId, mutableContext = SemanticContext.addModule context
                let mutable currentContext = mutableContext
                let typeHeaders = ResizeArray<TypeHeader>()
                let headers = ResizeArray<FunctionHeader>()
                let errors = ResizeArray<Diagnostic>()

                for syntax in tree.Types do
                    match syntax.Name with
                    | None -> errors.Add(diagnostic "SEM040" tree syntax.Range "type name is missing")
                    | Some name ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        typeHeaders.Add(
                            { Syntax = syntax
                              TypeId = typeId
                              Name = name.Text }
                        )

                let duplicateTypes =
                    typeHeaders
                    |> Seq.groupBy _.Name
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)
                    |> Seq.toList

                for name, values in duplicateTypes do
                    errors.Add(
                        diagnostic
                            "SEM041"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate type '{name}'"
                    )

                let knownTypes =
                    typeHeaders
                    |> Seq.distinctBy _.Name
                    |> Seq.map (fun header -> header.Name, header.TypeId)
                    |> Map.ofSeq

                let typeDefinitions = ResizeArray<SemanticTypeDefinition>()

                if errors.Count = 0 then
                    for header in typeHeaders do
                        let fields = ResizeArray<SemanticField>()
                        let cases = ResizeArray<SemanticCase>()
                        let seen = HashSet<string>(StringComparer.Ordinal)

                        if header.Syntax.Kind = FlagsEnumDeclaration then
                            errors.Add(
                                diagnostic
                                    "SEM067"
                                    tree
                                    header.Syntax.Range
                                    "flags enum requires unsigned bit-value semantics not yet admitted"
                            )

                        for field in header.Syntax.Fields do
                            match field.Name, bindType knownTypes currentContext tree (Some field.Type) with
                            | None, _ -> errors.Add(diagnostic "SEM042" tree field.Range "field name is missing")
                            | _, Error problem -> errors.Add problem
                            | Some name, Ok type' when not (seen.Add name.Text) ->
                                errors.Add(diagnostic "SEM043" tree name.Range $"duplicate field '{name.Text}'")
                            | Some name, Ok type' ->
                                let fieldId, next = SemanticContext.addField currentContext
                                currentContext <- next

                                fields.Add(
                                    { FieldId = fieldId
                                      Name = name.Text
                                      Type = type'
                                      Origin = field.Range }
                                )

                        let seenCases = HashSet<string>(StringComparer.Ordinal)

                        for case in header.Syntax.Cases do
                            match case.Name with
                            | None -> errors.Add(diagnostic "SEM045" tree case.Range "case name is missing")
                            | Some name when not (seenCases.Add name.Text) ->
                                errors.Add(diagnostic "SEM046" tree name.Range $"duplicate case '{name.Text}'")
                            | Some name ->
                                let caseId, next = SemanticContext.addCase currentContext
                                currentContext <- next
                                let payload = ResizeArray<SemanticField>()

                                if header.Syntax.Kind <> UnionDeclaration && not case.Payload.IsEmpty then
                                    errors.Add(
                                        diagnostic "SEM068" tree case.Range "only union cases may carry payloads"
                                    )

                                for index, syntax in
                                    (if header.Syntax.Kind = UnionDeclaration then
                                         case.Payload
                                     else
                                         [])
                                    |> List.indexed do
                                    match bindType knownTypes currentContext tree (Some syntax) with
                                    | Error problem -> errors.Add problem
                                    | Ok type' ->
                                        let fieldId, next = SemanticContext.addField currentContext
                                        currentContext <- next

                                        payload.Add(
                                            { FieldId = fieldId
                                              Name = $"Item{index + 1}"
                                              Type = type'
                                              Origin = syntax.Range }
                                        )

                                cases.Add(
                                    { CaseId = caseId
                                      Name = name.Text
                                      Fields = payload |> Seq.toList
                                      Origin = case.Range }
                                )

                        typeDefinitions.Add(
                            { TypeId = header.TypeId
                              Name = header.Name
                              Exported = header.Syntax.ExportKeyword.IsSome
                              Kind =
                                match header.Syntax.Kind with
                                | StructDeclaration -> StructType
                                | ViewStructDeclaration -> ViewStructType
                                | EnumDeclaration -> EnumType
                                | FlagsEnumDeclaration -> FlagsEnumType
                                | UnionDeclaration -> UnionType
                              Fields = fields |> Seq.toList
                              Cases = cases |> Seq.toList
                              Origin = header.Syntax.Range }
                        )

                for syntax in tree.Functions do
                    match bindHeader knownTypes tree currentContext syntax with
                    | Ok(header, next) ->
                        headers.Add header
                        currentContext <- next
                    | Error problem -> errors.Add problem

                let duplicates =
                    headers
                    |> Seq.groupBy _.Name
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)
                    |> Seq.toList

                for name, values in duplicates do
                    errors.Add(
                        diagnostic
                            "SEM003"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate function '{name}'"
                    )

                let definitionsById =
                    typeDefinitions
                    |> Seq.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofSeq

                let rec hasValueCycle visiting typeId =
                    if Set.contains typeId visiting then
                        true
                    else
                        match Map.tryFind typeId definitionsById with
                        | None -> false
                        | Some definition ->
                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

                for definition in typeDefinitions do
                    if hasValueCycle Set.empty definition.TypeId then
                        errors.Add(
                            diagnostic
                                "SEM044"
                                tree
                                definition.Origin
                                $"type '{definition.Name}' has recursive value layout"
                        )

                if errors.Count > 0 then
                    Error(errors |> Seq.toList)
                else
                    let byName = headers |> Seq.map (fun header -> header.Name, header) |> Map.ofSeq
                    let functions = ResizeArray<BoundFunction>()

                    for header in headers do
                        match bindBody tree knownTypes definitionsById byName currentContext header with
                        | Ok(function', next) ->
                            functions.Add function'
                            currentContext <- next
                        | Error problems -> errors.AddRange problems

                    if errors.Count > 0 then
                        Error(errors |> Seq.toList)
                    else
                        Ok
                            { ModuleId = moduleId
                              Name = moduleName
                              FileId = tree.FileId
                              Types = typeDefinitions |> Seq.toList
                              Functions = functions |> Seq.toList }

[<RequireQualifiedAccess>]
module EntryPoint =
    let private diagnostic id (module': BoundModule) range message =
        { Id = id
          Category = Semantic
          Stage = "entry-point"
          FileId = Some module'.FileId
          Range = Some range
          Message = message
          Related = []
          Notes = [] }

    let validateExecutable i32 (module': BoundModule) =
        if module'.Name <> "Main" then
            Error [ diagnostic "SEM007" module' (TextRange.create 0 0) "entry source must declare module Main" ]
        else
            match module'.Functions |> List.filter (fun function' -> function'.Name = "Main") with
            | [] -> Error [ diagnostic "SEM001" module' (TextRange.create 0 0) "entry module has no Main function" ]
            | _ :: second :: _ ->
                Error [ diagnostic "SEM003" module' second.Origin "entry module has duplicate Main functions" ]
            | [ main ] when not main.Exported ->
                Error [ diagnostic "SEM002" module' main.Origin "Main must be exported" ]
            | [ main ] when not main.Parameters.IsEmpty ->
                Error [ diagnostic "SEM004" module' main.Origin "Main must not declare parameters" ]
            | [ main ] when main.ResultType <> i32 ->
                Error [ diagnostic "SEM005" module' main.Origin "Main must return i32" ]
            | [ main ] -> Ok { Module = module'; Main = main }
