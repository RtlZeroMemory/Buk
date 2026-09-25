// What this file is:
// ExpressionInference owns structural equations for selected local type inference.
// What it does:
// Matches actual and expected callable, tuple and application shapes, combines
// explicit/argument/result evidence, stages type-only syntax summaries, and
// activates fresh callbacks only after their input contracts become known.
// Why and how:
// This is the existing finite local algorithm, including unique constructor-slot
// selection and explicit-argument precedence. It reads the live source application
// index and shared catalog; only the catalog interns inferred constructor identities.
// The caller adopts the context cell in finally, including allocations preceding
// failure. The monotone region loop shares request work/cancellation with nested
// calls. Ordinary BodyBinding alone evaluates values and forms captures.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax
open System.Collections.Generic

[<RequireQualifiedAccess>]
module internal ExpressionInference =
    open BindingModel

    // Equations describe already selected shapes; this traversal never evaluates source.
    // A self equation leaves its slot open rather than claiming a concrete solution.
    let inferEquations
        (checkWork: unit -> unit)
        rigidTypes
        catalog
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        builtins
        (context: SemanticContext ref)
        (tree: SyntaxTree)
        (genericParameters: SemanticGenericParameter list)
        diagnosticRange
        diagnosticName
        explicitArguments
        priorInferred
        equations
        =
        let requestConstructor templateTypeId arguments =
            let typeId, next =
                SemanticTypeCatalog.requestConstructor catalog context.Value templateTypeId arguments

            context.Value <- next
            typeId

        let genericIds = genericParameters |> List.map _.TypeId |> Set.ofList

        let tryCallable typeId =
            SemanticTypeCatalog.tryCallable catalog typeId

        let tryTuple typeId =
            SemanticTypeCatalog.tryTuple catalog typeId

        let rec infer visiting expected actual =
            checkWork ()

            if genericIds.Contains expected then
                [ expected, actual ]
            elif Set.contains expected visiting then
                []
            else
                match tryCallable expected, tryCallable actual, tryTuple expected, tryTuple actual with
                | _, _, Some expectedElements, Some actualElements when expectedElements.Length = actualElements.Length ->
                    List.zip expectedElements actualElements
                    |> List.collect (fun (nestedExpected, nestedActual) ->
                        infer (Set.add expected visiting) nestedExpected nestedActual)
                | Some expectedCallable, Some actualCallable, _, _ when
                    (match expectedCallable.Invocation, actualCallable.Invocation with
                     | Look, Look
                     | Change, (Look | Change)
                     | Take, _ -> true
                     | _ -> false)
                    && expectedCallable.ParameterModes = actualCallable.ParameterModes
                    && expectedCallable.ParameterTypes.Length = actualCallable.ParameterTypes.Length
                    && (expectedCallable.FailureType.IsSome = actualCallable.FailureType.IsSome
                        || (actualCallable.FailureType.IsNone
                            && expectedCallable.FailureType |> Option.exists genericIds.Contains))
                    ->
                    [ yield!
                          List.zip expectedCallable.ParameterTypes actualCallable.ParameterTypes
                          |> List.collect (fun (nestedExpected, nestedActual) ->
                              infer (Set.add expected visiting) nestedExpected nestedActual)
                      yield! infer (Set.add expected visiting) expectedCallable.ResultType actualCallable.ResultType
                      match expectedCallable.FailureType, actualCallable.FailureType with
                      | Some nestedExpected, Some nestedActual ->
                          yield! infer (Set.add expected visiting) nestedExpected nestedActual
                      | _ -> () ]
                | _ ->
                    match applications.TryGetValue expected, applications.TryGetValue actual with
                    | (true, ({ Template = ParameterTemplate parameter } as expectedApplication)),
                      (true, actualApplication) when
                        genericIds.Contains parameter.TypeId
                        && match parameter.Kind with
                           | ConstructorKind arity ->
                               arity = expectedApplication.Arguments.Length
                               && arity <= actualApplication.Arguments.Length
                           | _ -> false
                        ->
                        let rec compatible visiting expected actual =
                            checkWork ()

                            expected = actual
                            || genericIds.Contains expected
                            || (not (Set.contains expected visiting)
                                && match applications.TryGetValue expected, applications.TryGetValue actual with
                                   | (true, expectedApplication), (true, actualApplication) ->
                                       (SemanticTypeCatalog.templateId builtins) expectedApplication.Template = (SemanticTypeCatalog.templateId
                                           builtins)
                                           actualApplication.Template
                                       && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                       && (List.zip expectedApplication.Arguments actualApplication.Arguments
                                           |> List.forall (fun (nestedExpected, nestedActual) ->
                                               compatible (Set.add expected visiting) nestedExpected nestedActual))
                                   | _ -> false)

                        let rec choose count start =
                            checkWork ()

                            if count = 0 then
                                [ [] ]
                            else
                                [ for index in start .. actualApplication.Arguments.Length - count do
                                      for rest in choose (count - 1) (index + 1) do
                                          yield index :: rest ]

                        let candidates =
                            choose expectedApplication.Arguments.Length 0
                            |> List.filter (fun indexes ->
                                List.zip
                                    expectedApplication.Arguments
                                    (indexes |> List.map (fun index -> actualApplication.Arguments[index]))
                                |> List.forall (fun (nestedExpected, nestedActual) ->
                                    compatible Set.empty nestedExpected nestedActual))

                        match candidates with
                        | [ indexes ] ->
                            let openIndexes = indexes |> Set.ofList

                            let constructor =
                                requestConstructor
                                    ((SemanticTypeCatalog.templateId builtins) actualApplication.Template)
                                    (actualApplication.Arguments
                                     |> List.mapi (fun index argument ->
                                         if openIndexes.Contains index then None else Some argument))

                            (parameter.TypeId, constructor)
                            :: (List.zip
                                    expectedApplication.Arguments
                                    (indexes |> List.map (fun index -> actualApplication.Arguments[index]))
                                |> List.collect (fun (nestedExpected, nestedActual) ->
                                    infer (Set.add expected visiting) nestedExpected nestedActual))
                        | _ -> []
                    | (true, expectedApplication), (true, actualApplication) when
                        (SemanticTypeCatalog.templateId builtins) expectedApplication.Template = (SemanticTypeCatalog.templateId
                            builtins)
                            actualApplication.Template
                        && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                        ->
                        List.zip expectedApplication.Arguments actualApplication.Arguments
                        |> List.collect (fun (nestedExpected, nestedActual) ->
                            infer (Set.add expected visiting) nestedExpected nestedActual)
                    | _ -> []

        let explicit =
            List.zip genericParameters explicitArguments
            |> List.choose (fun (parameter, argument) ->
                argument |> Option.map (fun argument -> parameter.TypeId, argument))

        let prior =
            List.zip genericParameters priorInferred
            |> List.choose (fun (parameter, argument) ->
                argument
                |> Option.filter (fun argument -> argument <> parameter.TypeId || Set.contains argument rigidTypes)
                |> Option.map (fun argument -> parameter.TypeId, argument))

        // Generic-to-generic equations describe one equality class. Merge the
        // class before considering concrete evidence so argument order cannot
        // decide which member receives a delayed literal default.
        let parent = Dictionary<TypeId, TypeId>()
        genericIds |> Seq.iter (fun typeId -> parent[typeId] <- typeId)

        let rec representative typeId =
            let next = parent[typeId]

            if next = typeId then
                typeId
            else
                let root = representative next
                parent[typeId] <- root
                root

        let unite left right =
            let left = representative left
            let right = representative right

            if left <> right then
                parent[right] <- left

        let evidence =
            explicit
            @ prior
            @ (equations
               |> List.collect (fun (expected, actual) -> infer Set.empty expected actual))

        evidence
        |> List.iter (fun (expected, actual) ->
            if
                genericIds.Contains expected
                && genericIds.Contains actual
                && not (Set.contains actual rigidTypes)
            then
                unite expected actual)

        let inferred =
            evidence
            |> List.choose (fun (expected, actual) ->
                if
                    genericIds.Contains expected
                    && (not (genericIds.Contains actual) || Set.contains actual rigidTypes)
                then
                    Some(representative expected, actual)
                else
                    None)
            |> List.groupBy fst

        let conflict =
            inferred
            |> List.exists (snd >> List.map snd >> List.distinct >> List.length >> (<) 1)

        let arguments =
            genericParameters
            |> List.map (fun parameter ->
                inferred
                |> List.tryFind (fst >> (=) (representative parameter.TypeId))
                |> Option.bind (snd >> List.tryHead)
                |> Option.map snd)

        if conflict then
            Error(diagnostic "SEM083" tree diagnosticRange $"{diagnosticName} has conflicting type evidence")
        else
            Ok arguments

    // Function calls retain the same argument/result equation order and diagnostic.
    // Selected aggregate owners can supply field/payload equations directly above.
    let inferArguments
        checkWork
        rigidTypes
        catalog
        applications
        builtins
        context
        tree
        (template: FunctionHeader)
        explicitArguments
        priorInferred
        actualTypes
        expectedResult
        =
        let equations =
            [ yield!
                  actualTypes
                  |> List.map (fun (index, actual) -> template.ParameterTypes[index], actual)
              match expectedResult with
              | Some expected -> yield template.ResultType, expected
              | None -> () ]

        inferEquations
            checkWork
            rigidTypes
            catalog
            applications
            builtins
            context
            tree
            template.GenericParameters
            template.Syntax.Range
            $"generic function '{template.Name}'"
            explicitArguments
            priorInferred
            equations

    let containsInferenceType
        (checkWork: unit -> unit)
        catalog
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        builtins
        (genericIds: Set<TypeId>)
        typeId
        =
        let tryCallable typeId =
            SemanticTypeCatalog.tryCallable catalog typeId

        let tryTuple typeId =
            SemanticTypeCatalog.tryTuple catalog typeId

        let rec contains visiting current =
            checkWork ()

            genericIds.Contains current
            || (not (Set.contains current visiting)
                && match tryCallable current with
                   | Some contract ->
                       [ yield! contract.ParameterTypes
                         yield contract.ResultType
                         yield! contract.FailureType |> Option.toList ]
                       |> List.exists (contains (Set.add current visiting))
                   | None ->
                       match tryTuple current with
                       | Some elements -> elements |> List.exists (contains (Set.add current visiting))
                       | None ->
                           match applications.TryGetValue current with
                           | true, application ->
                               genericIds.Contains((SemanticTypeCatalog.templateId builtins) application.Template)
                               || (application.Arguments |> List.exists (contains (Set.add current visiting)))
                           | _ -> false)

        contains Set.empty typeId

    let completeArguments tree (target: FunctionHeader) (arguments: TypeId option list) =
        let missing: string list =
            List.zip target.GenericParameters arguments
            |> List.choose (fun (parameter, argument) -> if argument.IsNone then Some parameter.Name else None)

        if missing.IsEmpty then
            Ok(arguments |> List.choose id)
        else
            let names = String.concat ", " missing

            Error(
                diagnostic
                    "SEM083"
                    tree
                    target.Syntax.Range
                    $"generic function '{target.Name}' requires type arguments ({names})"
            )

    // Only declaration/type requests cross into discovery. There is deliberately
    // no value binder here: a name's type does not grant access to its value.
    type Discovery =
        { Tree: SyntaxTree
          Builtins: BuiltinTypes
          CheckWork: unit -> unit
          RigidTypes: Set<TypeId>
          ExpectedOrigin: TextRange option
          View: bool -> TypeId -> TypeId
          IsCopy: TypeId -> bool
          Definition: TypeId -> SemanticTypeDefinition option
          AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
          Applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>
          ResolveType: ExpressionSyntax -> TypeId option
          ContextualNominal: ExpressionSyntax -> TypeId option -> TypeId option
          ResolveAnnotation: TypeSyntax -> TypeId option
          SelectCall: Map<string, TypeId> -> ExpressionSyntax -> (FunctionHeader * TypeId option list) option
          SelectMember: TypeId -> Token -> FunctionHeader option
          Substitute: (TypeId * TypeId) list -> TypeId -> TypeId
          Infer:
              FunctionHeader
                  -> TypeId option list
                  -> TypeId option list
                  -> (int * TypeId) list
                  -> TypeId option
                  -> Result<TypeId option list, Diagnostic>
          Contains: Set<TypeId> -> TypeId -> bool
          Tuple: TypeId list -> TypeId
          Callable: CallableContract -> TypeId
          Record: ExpressionInferenceFact -> unit
          Nominal: ExpressionSyntax -> (TypeHeader * SemanticTypeDefinition * TypeId option list) option
          ApplyNominal: TypeHeader -> TypeId list -> TypeId
          InferNominal:
              TypeHeader
                  -> TypeId option list
                  -> TypeId option list
                  -> (TypeId * TypeId) list
                  -> Result<TypeId option list, Diagnostic> }

    // One region owns its pending slots. Solved slots never re-run discovery;
    // unresolved slots are retried only after a substitution grows. Nested work
    // uses the same request callback, so neither nesting nor wide calls reset it.
    let private discovery queries entryRange =
        let mutable problem = None
        let mutable inferenceTypes = Set.empty

        let concrete genericIds typeId =
            not (queries.Contains (Set.difference genericIds queries.RigidTypes) typeId)

        let readyContext genericIds syntax slot =
            match syntax, queries.Definition slot with
            | ClosureExpression _, Some { Kind = CallableType contract } ->
                contract.ParameterTypes |> List.forall (concrete genericIds), Some slot
            | _ -> true, (if concrete genericIds slot then Some slot else None)

        let isNever typeId =
            Map.tryFind NeverType queries.AuthenticatedTypes = Some typeId

        let rec expression allowIntegerDefault locals expected syntax =
            queries.CheckWork()

            let definition typeId =
                queries.Definition typeId |> Option.map _.Kind

            match syntax with
            | NameExpression name -> Map.tryFind name.Text locals
            | IntegerExpression _ ->
                expected
                |> Option.filter (NumericBinding.isInteger queries.Builtins)
                |> Option.orElseWith (fun () ->
                    if allowIntegerDefault then
                        Some queries.Builtins.I32
                    else
                        None)
            | BooleanExpression _ -> Some queries.Builtins.Bool
            | CharacterExpression token when token.Kind = ByteCharacter -> Some queries.Builtins.U8
            | CharacterExpression _ -> Some queries.Builtins.Rune
            | StringExpression _ -> Some queries.Builtins.StringView
            | PassingExpression(_, value, _)
            | LabeledExpression(_, value, _)
            | UnsafeExpression(_, value, _)
            | AwaitExpression(value, _) -> expression allowIntegerDefault locals expected value
            | UnaryExpression(Not, _, _) -> Some queries.Builtins.Bool
            | UnaryExpression((Negate | BitNot), value, _)
            | GroupedExpression(value, _) -> expression allowIntegerDefault locals expected value
            | BinaryExpression(left, operation, right, _) ->
                match operation with
                | And
                | Or
                | EqualTo
                | NotEqualTo
                | LessThan
                | LessThanOrEqual
                | GreaterThan
                | GreaterThanOrEqual -> Some queries.Builtins.Bool
                | _ ->
                    match expected |> Option.filter (NumericBinding.isInteger queries.Builtins) with
                    | Some expected ->
                        match
                            expression allowIntegerDefault locals (Some expected) left,
                            expression allowIntegerDefault locals (Some expected) right
                        with
                        | Some leftType, Some rightType when leftType = rightType -> Some leftType
                        | _ -> None
                    | None ->
                        let leftType = expression allowIntegerDefault locals None left
                        let rightType = expression allowIntegerDefault locals None right

                        match leftType, rightType with
                        | Some leftType, Some rightType when leftType = rightType -> Some leftType
                        | Some leftType, None when
                            NumericBinding.isInteger queries.Builtins leftType
                            && NumericBinding.isIntegerSyntax right
                            ->
                            expression allowIntegerDefault locals (Some leftType) right
                        | None, Some rightType when
                            NumericBinding.isInteger queries.Builtins rightType
                            && NumericBinding.isIntegerSyntax left
                            ->
                            expression allowIntegerDefault locals (Some rightType) left
                        | _ -> None
            | RangeExpression(left, right, _, _) ->
                let expectedPayload =
                    RangeIdentity.endpointType
                        queries.Builtins
                        queries.AuthenticatedTypes
                        queries.Applications
                        queries.Definition
                        expected
                    |> Option.orElseWith (fun () ->
                        expected |> Option.filter (NumericBinding.isInteger queries.Builtins))

                match expectedPayload with
                | Some payload ->
                    match
                        expression allowIntegerDefault locals (Some payload) left,
                        expression allowIntegerDefault locals (Some payload) right
                    with
                    | Some leftType, Some rightType when leftType = rightType -> expected
                    | _ -> None
                | None ->
                    let leftType = expression allowIntegerDefault locals None left
                    let rightType = expression allowIntegerDefault locals None right

                    match leftType, rightType with
                    | Some leftType, Some rightType when
                        leftType = rightType && NumericBinding.isInteger queries.Builtins leftType
                        ->
                        None
                    | Some leftType, None when
                        NumericBinding.isInteger queries.Builtins leftType
                        && NumericBinding.isIntegerSyntax right
                        ->
                        expression allowIntegerDefault locals (Some leftType) right
                        |> Option.bind (fun _ -> None)
                    | None, Some rightType when
                        NumericBinding.isInteger queries.Builtins rightType
                        && NumericBinding.isIntegerSyntax left
                        ->
                        expression allowIntegerDefault locals (Some rightType) left
                        |> Option.bind (fun _ -> None)
                    | _ -> None
            | ProductExpression(owner, fields, range) ->
                match queries.Nominal owner with
                | Some(header, definition, explicit) ->
                    let fields =
                        fields
                        |> List.choose (fun (name, value) ->
                            name
                            |> Option.bind (fun name ->
                                definition.Fields
                                |> List.tryFind (fun field -> field.Name = name.Text)
                                |> Option.map (fun field -> field.Type, value)))

                    nominal allowIntegerDefault locals header explicit expected fields range
                | None -> queries.ResolveType owner
            | WithUpdateExpression(_, owner, _, _) -> expression allowIntegerDefault locals expected owner
            | TupleExpression(values, _) ->
                let expectedElements =
                    expected
                    |> Option.bind definition
                    |> Option.bind (function
                        | TupleType elements when elements.Length = values.Length -> Some elements
                        | _ -> None)

                let values =
                    values
                    |> List.mapi (fun index value ->
                        expression
                            allowIntegerDefault
                            locals
                            (expectedElements |> Option.map (fun elements -> elements[index]))
                            value)

                if values |> List.forall Option.isSome then
                    Some(queries.Tuple(values |> List.choose id))
                else
                    None
            | MemberExpression(owner, Some name, range) ->
                match expression allowIntegerDefault locals None owner with
                | Some ownerType ->
                    let payload, lend =
                        match queries.Definition ownerType |> Option.map _.Kind with
                        | Some(ViewType payload) -> payload, queries.View false
                        | Some(MutViewType payload) -> payload, queries.View true
                        | _ -> ownerType, id

                    queries.Definition payload
                    |> Option.bind (fun owner -> owner.Fields |> List.tryFind (fun field -> field.Name = name.Text))
                    |> Option.map (fun field ->
                        match queries.Definition field.Type |> Option.map _.Kind with
                        | Some(ViewType _)
                        | Some(MutViewType _) -> field.Type
                        | _ when queries.IsCopy field.Type -> field.Type
                        | _ -> lend field.Type)
                | None ->
                    match queries.Nominal owner with
                    | Some(header, _, explicit) -> nominal allowIntegerDefault locals header explicit expected [] range
                    | None -> queries.ResolveType owner
            | CaseExpression _ -> expected
            | CallExpression(CaseExpression _, _, _) -> expected
            | CallExpression(callee, values, range) ->
                let selected =
                    match callee with
                    | MemberExpression(owner, Some name, _) ->
                        expression allowIntegerDefault locals None owner
                        |> Option.bind (fun ownerType -> queries.SelectMember ownerType name)
                        |> Option.map (fun target ->
                            target, List.replicate target.GenericParameters.Length None, owner :: values)
                    | _ -> None

                match
                    selected
                    |> Option.orElseWith (fun () ->
                        queries.SelectCall locals callee
                        |> Option.map (fun (target, explicit) -> target, explicit, values))
                with
                | Some(selected, explicit, values) ->
                    call allowIntegerDefault locals None selected explicit expected values range
                    |> Option.bind (fun (_, result) ->
                        let genericIds = selected.GenericParameters |> List.map _.TypeId |> Set.ofList

                        if concrete genericIds result then Some result else None)
                | None ->
                    match callee with
                    | MemberExpression(owner, Some name, _) ->
                        match queries.Nominal owner with
                        | Some(header, definition, explicit) ->
                            match
                                definition.Cases
                                |> List.tryFind (fun case ->
                                    case.Name = name.Text && case.Fields.Length = values.Length)
                            with
                            | Some case ->
                                nominal
                                    allowIntegerDefault
                                    locals
                                    header
                                    explicit
                                    expected
                                    (List.zip (case.Fields |> List.map _.Type) values)
                                    range
                            | None -> nominal allowIntegerDefault locals header explicit expected [] range
                        | None ->
                            queries.ContextualNominal owner expected
                            |> Option.orElseWith (fun () -> queries.ResolveType owner)
                    | _ -> None
            | ClosureExpression(_, parameters, body, _) ->
                match expected |> Option.bind queries.Definition with
                | Some { Kind = CallableType contract } when
                    parameters.Length = contract.ParameterTypes.Length
                    && (List.zip parameters contract.ParameterTypes
                        |> List.forall (fun (parameter, typeId) ->
                            match parameter.Type with
                            | None -> true
                            | Some annotation -> queries.ResolveAnnotation annotation = Some typeId))
                    ->
                    let scope =
                        List.zip parameters contract.ParameterTypes
                        |> List.fold (fun scope (parameter, typeId) -> Map.add parameter.Name.Text typeId scope) locals

                    let resultContext =
                        if concrete inferenceTypes contract.ResultType then
                            Some contract.ResultType
                        else
                            None

                    ClosureBinding.resultEvidence
                        queries.CheckWork
                        (expression allowIntegerDefault)
                        queries.ResolveAnnotation
                        queries.Definition
                        queries.Builtins.Unit
                        scope
                        resultContext
                        body
                    |> Option.map (fun result -> queries.Callable { contract with ResultType = result })
                | _ -> None
            // A catch has its handled expression's success type. When that type is still
            // open (a call solved only from an integer literal), the first handler arm
            // with a concrete type other than Never supplies it before the default batch,
            // the join the binder applies to the handled expression.
            | CatchExpression(operand, arms, _) ->
                match expected with
                | Some _ -> expected
                | None ->
                    expression false locals None operand
                    |> Option.filter (isNever >> not)
                    |> Option.orElseWith (fun () ->
                        arms
                        |> List.tryPick (fun arm ->
                            expression
                                false
                                (PatternBinding.maskEvidence queries.CheckWork locals arm.Pattern)
                                None
                                arm.Value
                            |> Option.filter (isNever >> not)))
                    |> Option.orElseWith (fun () ->
                        if allowIntegerDefault then
                            expression true locals None operand
                        else
                            None)
            | MatchExpression(subject, arms, _) ->
                match expected with
                | Some _ -> expected
                | None ->
                    let subjectType = expression false locals None subject

                    let armScope arm =
                        subjectType
                        |> Option.map (fun subjectType ->
                            PatternBinding.armEvidence
                                queries.CheckWork
                                queries.Definition
                                queries.View
                                locals
                                subjectType
                                arm.Pattern)
                        |> Option.defaultWith (fun () ->
                            PatternBinding.maskEvidence queries.CheckWork locals arm.Pattern)

                    let discover allow expected =
                        arms |> List.map (fun arm -> expression allow (armScope arm) expected arm.Value)

                    // Never is the bottom of the join, as in the binder: a `fail`, `panic`
                    // or `trap` arm and an arm of type Never supply no type and need none.
                    let diverges (arm: MatchArmSyntax) result =
                        match arm.Value with
                        | FailExpression _
                        | PanicExpression _
                        | TrapExpression _ -> true
                        | _ -> result |> Option.exists isNever

                    let candidates results =
                        List.zip arms results
                        |> List.choose (fun (arm, result) -> if diverges arm result then None else result)
                        |> List.distinct

                    let visible results =
                        List.zip arms results
                        |> List.forall (fun (arm, result) -> diverges arm result || Option.isSome result)

                    let initial = discover false None

                    match candidates initial with
                    | [ anchor ] ->
                        let completed = discover false (Some anchor)

                        if
                            List.zip arms completed
                            |> List.forall (fun (arm, result) -> diverges arm result || result = Some anchor)
                        then
                            Some anchor
                        else
                            None
                    | [] when allowIntegerDefault ->
                        // The default batch types the match only when every arm is visible
                        // here; an arm known only once bound may anchor the literals, so the
                        // binder's own join decides instead of a premature i32. A match whose
                        // arms all diverge has type Never.
                        let defaulted = discover true None

                        match candidates defaulted with
                        | [ result ] when visible defaulted -> Some result
                        | [] when visible defaulted -> Map.tryFind NeverType queries.AuthenticatedTypes
                        | _ -> None
                    | _ -> None
            | _ -> None

        and nominal allowIntegerDefault locals (header: TypeHeader) explicit expected fields range =
            let genericIds = header.Parameters |> List.map _.TypeId |> Set.ofList
            let previousTypes = inferenceTypes
            inferenceTypes <- Set.union inferenceTypes genericIds
            let shape = queries.ApplyNominal header (header.Parameters |> List.map _.TypeId)
            let mutable inferred = List.replicate header.Parameters.Length None
            let mutable progress = true
            let equations = ResizeArray<TypeId * TypeId>()
            expected |> Option.iter (fun expected -> equations.Add(shape, expected))
            let found = HashSet<int>()

            while progress && problem.IsNone do
                queries.CheckWork()
                let before = inferred
                let count = equations.Count

                match queries.InferNominal header explicit inferred (List.ofSeq equations) with
                | Ok result -> inferred <- result
                | Error error -> problem <- Some { error with Range = Some range }

                let supplied =
                    List.zip header.Parameters inferred
                    |> List.choose (fun (parameter, value) ->
                        value |> Option.map (fun value -> parameter.TypeId, value))

                for index, (field, value) in List.indexed fields do
                    if not (found.Contains index) then
                        let fieldType = queries.Substitute supplied field

                        let ready, context = readyContext genericIds value fieldType

                        match
                            if ready then
                                expression false locals context value
                            else
                                None
                        with
                        | Some actual ->
                            equations.Add(field, actual)
                            found.Add index |> ignore
                        | _ -> ()

                let propagated = before <> inferred || count <> equations.Count

                if not propagated && allowIntegerDefault then
                    for index, (field, value) in List.indexed fields do
                        if not (found.Contains index) then
                            let fieldType = queries.Substitute supplied field
                            let ready, context = readyContext genericIds value fieldType

                            match if ready then expression true locals context value else None with
                            | Some actual ->
                                equations.Add(field, actual)
                                found.Add index |> ignore
                            | None -> ()

                    progress <- count <> equations.Count
                else
                    progress <- propagated

            inferenceTypes <- previousTypes

            if List.forall Option.isSome inferred then
                queries.Record
                    { Region = range
                      SelectedName = header.Name
                      Substitutions =
                        List.zip header.Parameters inferred
                        |> List.choose (fun (parameter, value) ->
                            value |> Option.map (fun value -> parameter.Name, value))
                      Evidence =
                        [ if expected.IsSome && range = entryRange then
                              for origin in Option.toList queries.ExpectedOrigin do
                                  yield "expected nominal result", origin
                          for index, (_, value) in List.indexed fields do
                              if found.Contains index then
                                  yield "field or payload", expressionRange value ] }

                Some(queries.ApplyNominal header (List.choose id inferred))
            else
                None

        and call allowIntegerDefault locals receiver (target: FunctionHeader) explicit expected arguments range =
            let explicit = if target.GenericParameters.IsEmpty then [] else explicit

            let name =
                target.Syntax.Name
                |> Option.defaultValue
                    { Kind = Identifier
                      Text = target.Name
                      Range = target.Syntax.Range }

            match
                ArgumentBinding.layout
                    queries.Tree
                    target.Syntax.Range
                    name
                    target.ParameterNames
                    target.ParameterRoles
                    target.ParameterModes
                    target.ParameterTypes
                    arguments
            with
            | Error error ->
                problem <- Some error
                None
            | Ok layout ->
                let genericIds = target.GenericParameters |> List.map _.TypeId |> Set.ofList
                let previousTypes = inferenceTypes
                inferenceTypes <- Set.union inferenceTypes genericIds
                let evidence = Dictionary<int, TypeId>()

                receiver |> Option.iter (fun typeId -> evidence[0] <- typeId)
                let mutable inferred = List.replicate target.GenericParameters.Length None
                let mutable progress = true

                while progress && problem.IsNone do
                    queries.CheckWork()
                    let before = inferred
                    let count = evidence.Count

                    match
                        queries.Infer
                            target
                            explicit
                            inferred
                            (evidence
                             |> Seq.map (fun pair -> pair.Key, pair.Value)
                             |> Seq.sortBy fst
                             |> Seq.toList)
                            expected
                    with
                    | Error error -> problem <- Some { error with Range = Some range }
                    | Ok result -> inferred <- result

                    let supplied =
                        List.zip target.GenericParameters inferred
                        |> List.choose (fun (parameter, value) ->
                            value |> Option.map (fun value -> parameter.TypeId, value))

                    for index, syntax in layout.Ordered do
                        if not (evidence.ContainsKey index) && problem.IsNone then
                            let slot = queries.Substitute supplied target.ParameterTypes[index]
                            let _, operand = ArgumentBinding.passing syntax

                            let ready, context = readyContext genericIds operand slot

                            if ready then
                                let discovered = expression false locals context operand

                                discovered
                                |> Option.filter (fun typeId ->
                                    match operand with
                                    | ClosureExpression _ -> true
                                    | _ -> concrete genericIds typeId)
                                |> Option.iter (fun typeId -> evidence[index] <- typeId)

                    let propagated = inferred <> before || evidence.Count <> count

                    if not propagated && allowIntegerDefault then
                        // At the fixed point, default every currently ready unresolved
                        // operand together. Evidence exposed by that batch resumes the
                        // ordinary loop and may make a later callback batch ready.
                        for index, syntax in layout.Ordered do
                            if not (evidence.ContainsKey index) && problem.IsNone then
                                let slot = queries.Substitute supplied target.ParameterTypes[index]
                                let _, operand = ArgumentBinding.passing syntax
                                let ready, context = readyContext genericIds operand slot

                                if ready then
                                    expression true locals context operand
                                    |> Option.filter (fun typeId ->
                                        match operand with
                                        | ClosureExpression _ -> true
                                        | _ -> concrete genericIds typeId)
                                    |> Option.iter (fun typeId -> evidence[index] <- typeId)

                        progress <- evidence.Count <> count
                    else
                        progress <- propagated

                let supplied =
                    List.zip target.GenericParameters inferred
                    |> List.choose (fun (parameter, value) ->
                        value |> Option.map (fun value -> parameter.TypeId, value))

                let result = queries.Substitute supplied target.ResultType
                inferenceTypes <- previousTypes

                if
                    problem.IsNone
                    && not target.GenericParameters.IsEmpty
                    && List.forall Option.isSome inferred
                then
                    queries.Record
                        { Region = range
                          SelectedName = target.Name
                          Substitutions =
                            List.zip target.GenericParameters inferred
                            |> List.choose (fun (parameter, value) ->
                                value |> Option.map (fun value -> parameter.Name, value))
                          Evidence =
                            [ if expected.IsSome && range = entryRange then
                                  for origin in Option.toList queries.ExpectedOrigin do
                                      yield "expected result", origin
                              for index, syntax in layout.Ordered do
                                  if evidence.ContainsKey index then
                                      let role =
                                          match ArgumentBinding.passing syntax |> snd with
                                          | ClosureExpression _ -> "callback result"
                                          | _ -> "argument"

                                      yield $"{role}: {target.ParameterNames[index]}", expressionRange syntax ] }

                // MapIterator[Self, Item, ...] stays open until the callback
                // result fills Item. Keep Self/associated substitutions so the
                // callback parameter is Counter.Item, not the template slot.
                Some(inferred, result)

        expression, call, (fun () -> problem)

    let discoverCall queries locals receiver target explicitArguments expected arguments range =
        let _, call, problem = discovery queries range

        let result =
            call true locals receiver target explicitArguments expected arguments range

        match problem (), result with
        | Some error, _ -> Error error
        | None, Some(inferred, _) -> Ok inferred
        | None, None -> Ok explicitArguments

    let discoverExpression queries locals expected syntax =
        let expression, _, problem = discovery queries (expressionRange syntax)
        let result = expression true locals expected syntax

        match problem () with
        | Some error -> Error error
        | None -> Ok result

    let discoverExpressionWithoutIntegerDefaults queries locals expected syntax =
        let expression, _, problem = discovery queries (expressionRange syntax)
        let result = expression false locals expected syntax

        match problem () with
        | Some error -> Error error
        | None -> Ok result

    // The caller allocates the domain only after this slot is admitted.
    let generativeSlot tree range (target: FunctionHeader) (explicitArguments: TypeId option list) =
        match target.GenerativeParameter with
        | None -> Ok None
        | Some parameter ->
            let index =
                target.GenericParameters
                |> List.map _.TypeId
                |> ScopedRuntimeDomain.tryMarkerIndex parameter
                |> Option.get

            if explicitArguments[index].IsSome then
                Error(
                    diagnostic
                        "SEM309"
                        tree
                        range
                        $"generative parameter '{target.GenericParameters[index].Name}' is compiler-created"
                )
            else
                Ok(Some index)

    let inferenceTypes (target: FunctionHeader) =
        target.GenericParameters
        |> List.choose (fun parameter ->
            if target.GenerativeParameter = Some parameter.TypeId then
                None
            else
                Some parameter.TypeId)
        |> Set.ofList

    let suppliedArguments (target: FunctionHeader) explicitArguments =
        List.zip target.GenericParameters explicitArguments
        |> List.choose (fun (parameter, argument) ->
            argument |> Option.map (fun argument -> parameter.TypeId, argument))

    let generativeDomain (target: FunctionHeader) explicitArguments =
        target.GenerativeParameter
        |> Option.bind (fun parameter ->
            target.GenericParameters
            |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
            |> Option.bind (fun index -> explicitArguments |> List.tryItem index)
            |> Option.flatten)

    // Last indexed pass wins, and absent slots retain the original target type.
    let actualArgumentTypes (target: FunctionHeader) (values: BoundExpression list) =
        values
        |> List.choose (fun value ->
            match value.Kind with
            | BoundPass(index, _, _, _, _) -> Some(index, value.Type)
            | _ -> None)
        |> Map.ofList
        |> fun byIndex ->
            [ 0 .. target.ParameterTypes.Length - 1 ]
            |> List.map (fun index ->
                index, (Map.tryFind index byIndex |> Option.defaultValue target.ParameterTypes[index]))
