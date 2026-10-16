// What this file is:
// ExpressionInference owns structural equations for selected local type inference.
// What it does:
// Matches actual and expected callable, tuple, fixed-array and application shapes, combines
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
        (neverType: TypeId option)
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

        // An infallible callable argument for `fails E` is evidence only when no
        // other equation determines E: it then contributes the empty failure.
        let absentFailures = HashSet<TypeId>()

        let rec infer visiting expected actual =
            checkWork ()

            if genericIds.Contains expected then
                [ expected, actual ]
            elif Set.contains expected visiting then
                []
            else
                match
                    tryCallable expected,
                    tryCallable actual,
                    tryTuple expected,
                    tryTuple actual,
                    SemanticTypeCatalog.tryFixedArray catalog expected,
                    SemanticTypeCatalog.tryFixedArray catalog actual
                with
                | _, _, _, _, Some expectedArray, Some actualArray when expectedArray.Length = actualArray.Length ->
                    infer (Set.add expected visiting) expectedArray.ElementTypeId actualArray.ElementTypeId
                | _, _, Some expectedElements, Some actualElements, _, _ when
                    expectedElements.Length = actualElements.Length
                    ->
                    List.zip expectedElements actualElements
                    |> List.collect (fun (nestedExpected, nestedActual) ->
                        infer (Set.add expected visiting) nestedExpected nestedActual)
                | Some expectedCallable, Some actualCallable, _, _, _, _ when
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
                      | Some nestedExpected, None when genericIds.Contains nestedExpected ->
                          absentFailures.Add nestedExpected |> ignore
                      | _ -> () ]
                | _ when (SemanticTypeCatalog.tryFailureSet catalog expected).IsSome ->
                    // A set is unordered: identical members match by identity and the one
                    // remaining generic member takes the remaining actual members. An empty
                    // remainder is evidence only like an infallible callable (Never).
                    let expectedMembers = (SemanticTypeCatalog.tryFailureSet catalog expected).Value

                    let actualMembers =
                        SemanticTypeCatalog.tryFailureSet catalog actual
                        |> Option.defaultValue [ actual ]

                    let shared = Set.intersect (Set.ofList expectedMembers) (Set.ofList actualMembers)

                    match
                        expectedMembers |> List.filter (shared.Contains >> not),
                        actualMembers |> List.filter (shared.Contains >> not)
                    with
                    | [ parameter ], [] when genericIds.Contains parameter ->
                        absentFailures.Add parameter |> ignore
                        []
                    | [ parameter ], [ single ] when genericIds.Contains parameter -> [ parameter, single ]
                    | [ parameter ], several when genericIds.Contains parameter ->
                        let set, next =
                            SemanticTypeCatalog.requestFailureSet catalog context.Value neverType several

                        context.Value <- next
                        [ parameter, set ]
                    | _ -> []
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

        let absentClasses = absentFailures |> Seq.map representative |> Set.ofSeq

        let arguments =
            genericParameters
            |> List.map (fun parameter ->
                inferred
                |> List.tryFind (fst >> (=) (representative parameter.TypeId))
                |> Option.bind (snd >> List.tryHead)
                |> Option.map snd
                |> Option.orElseWith (fun () ->
                    if absentClasses.Contains(representative parameter.TypeId) then
                        neverType
                    else
                        None))

        if conflict then
            // Keep the first exact candidate with the conflict. Discovery may use it
            // as value-binding context for fixed arguments, never as an admitted call.
            Error(diagnostic "SEM083" tree diagnosticRange $"{diagnosticName} has conflicting type evidence", arguments)
        else
            Ok arguments

    // Function calls retain the same argument/result equation order and diagnostic.
    // Selected aggregate owners can supply field/payload equations directly above.
    let inferArguments
        checkWork
        neverType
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
            neverType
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
                           match SemanticTypeCatalog.tryFixedArray catalog current with
                           | Some array -> contains (Set.add current visiting) array.ElementTypeId
                           | None ->
                               match SemanticTypeCatalog.tryFailureSet catalog current with
                               | Some members -> members |> List.exists (contains (Set.add current visiting))
                               | None ->
                                   match applications.TryGetValue current with
                                   | true, application ->
                                       genericIds.Contains(
                                           (SemanticTypeCatalog.templateId builtins) application.Template
                                       )
                                       || (application.Arguments |> List.exists (contains (Set.add current visiting)))
                                   | _ -> false)

        contains Set.empty typeId

    // A delayed literal default is recorded as inference evidence under one role
    // per literal kind. Every conflict that cites the default (SEM083 here, the
    // later SEM019 in argument binding) derives its related note from that role.
    let private integerDefaultRole = "integer default: i32"
    let private floatDefaultRole = "float default: f64"

    let numericDefaultNote role =
        if role = integerDefaultRole then
            Some "integer literal defaulted to i32 before this conflict"
        elif role = floatDefaultRole then
            Some "float literal defaulted to f64 before this conflict"
        else
            None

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
          FormatProduct: AuthenticatedTypeIdentity -> TypeId list -> TypeId option
          IsCopy: TypeId -> bool
          Definition: TypeId -> SemanticTypeDefinition option
          AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
          Applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>
          ResolveType: Set<string> -> Map<string, BoundExpression> -> ExpressionSyntax -> TypeId option
          ContextualNominal: ExpressionSyntax -> TypeId option -> TypeId option
          ResolveAnnotation: Set<string> -> Map<string, BoundExpression> -> TypeSyntax -> TypeId option
          SelectCall:
              Set<string>
                  -> Map<string, BoundExpression>
                  -> Map<string, TypeId>
                  -> ExpressionSyntax
                  -> (FunctionHeader * TypeId option list) option
          SelectMember: TypeId -> Token -> FunctionHeader option
          UnaryResult: ExpressionSyntax -> TypeId -> Token -> TypeId option
          IndexResult: TypeId -> BracketItemSyntax -> TypeId option
          FixedArrayShape: TypeId -> SemanticFixedArray option
          FixedArray: TypeId -> ConstantExtent -> TypeId
          RuntimeNames: Set<string>
          BindConstant: Set<string> -> Map<string, BoundExpression> -> ConstantSyntax -> BoundExpression option
          RepeatExtent: Set<string> -> Map<string, BoundExpression> -> ExpressionSyntax -> ConstantExtent option
          Substitute: (TypeId * TypeId) list -> TypeId -> TypeId
          Infer:
              FunctionHeader
                  -> TypeId option list
                  -> TypeId option list
                  -> (int * TypeId) list
                  -> TypeId option
                  -> Result<TypeId option list, Diagnostic * TypeId option list>
          Contains: Set<TypeId> -> TypeId -> bool
          Tuple: TypeId list -> TypeId
          Callable: CallableContract -> TypeId
          Record: ExpressionInferenceFact -> unit
          Nominal:
              Set<string>
                  -> Map<string, BoundExpression>
                  -> ExpressionSyntax
                  -> (TypeHeader * SemanticTypeDefinition * TypeId option list) option
          ApplyNominal: TypeHeader -> TypeId list -> TypeId
          InferNominal:
              TypeHeader
                  -> TypeId option list
                  -> TypeId option list
                  -> (TypeId * TypeId) list
                  -> Result<TypeId option list, Diagnostic> }

    // Unresolved components remain discovery facts, never semantic types. An
    // integer may default only after every producing sibling supplied evidence;
    // a bind-only value keeps that position open for ordinary binding.
    type private JoinEvidence =
        | Missing
        | Integer
        | Floating
        | Value
        | Unresolved
        | Fixed of TypeId
        | Components of JoinEvidence list

    // TypeIds alone cannot distinguish a runtime parameter from an equal-typed
    // constant it shadows. This immutable scope also qualifies array evidence.
    type private DiscoveryScope =
        { Types: Map<string, TypeId>
          RuntimeNames: Set<string>
          Constants: Map<string, BoundExpression> }

    let private scope (queries: Discovery) locals =
        { Types = locals
          RuntimeNames = queries.RuntimeNames
          Constants = Map.empty }

    // One region owns its pending slots. Solved slots never re-run discovery;
    // unresolved slots are retried only after a substitution grows. Nested work
    // uses the same request callback, so neither nesting nor wide calls reset it.
    let private discovery queries entryRange =
        let mutable problem = None
        let mutable inferenceTypes = Set.empty
        let numericDefaults = Dictionary<TextRange, string>()

        let defaultsIn range =
            numericDefaults
            |> Seq.filter (fun item ->
                item.Key.Start >= range.Start
                && TextRange.finish item.Key <= TextRange.finish range)
            |> Seq.sortBy (fun item -> item.Key.Start)

        // Facts live only in this discovery region. Independent slots never
        // rewalk solved children; completed arrays are reusable only for the
        // same scope, inference domain, expected type and default eligibility.
        let arrayChildren =
            Dictionary<struct (TextRange * DiscoveryScope * Set<TypeId>), TypeId option list>()

        let arrayResults =
            Dictionary<struct (TextRange * DiscoveryScope * Set<TypeId> * TypeId option * bool), TypeId>()

        let repeatExtents =
            Dictionary<struct (TextRange * DiscoveryScope * Set<TypeId>), ConstantExtent>()

        let constants =
            Dictionary<struct (TextRange * DiscoveryScope * Set<TypeId>), BoundExpression>()

        let bindLocal locals (name: Token) typeId =
            { Types =
                match typeId with
                | Some typeId -> Map.add name.Text typeId locals.Types
                | None -> Map.remove name.Text locals.Types
              RuntimeNames = Set.add name.Text locals.RuntimeNames
              Constants = Map.remove name.Text locals.Constants }

        let bindConstant locals (syntax: ConstantSyntax) =
            match syntax.Name with
            | None -> locals
            | Some name ->
                let key = struct (syntax.Range, locals, inferenceTypes)

                let value =
                    match constants.TryGetValue key with
                    | true, value -> Some value
                    | _ ->
                        queries.BindConstant locals.RuntimeNames locals.Constants syntax
                        |> Option.map (fun value ->
                            constants[key] <- value
                            value)

                match value with
                | Some value ->
                    { Types = Map.add name.Text value.Type locals.Types
                      RuntimeNames = Set.remove name.Text locals.RuntimeNames
                      Constants = Map.add name.Text value locals.Constants }
                | None -> bindLocal locals name None

        let maskScope locals pattern =
            { Types = PatternBinding.maskEvidence queries.CheckWork locals.Types pattern
              RuntimeNames =
                PatternBinding.foldBindings
                    queries.CheckWork
                    (fun names name -> Set.add name.Text names)
                    locals.RuntimeNames
                    pattern
              Constants =
                PatternBinding.foldBindings
                    queries.CheckWork
                    (fun constants name -> Map.remove name.Text constants)
                    locals.Constants
                    pattern }

        let armScope locals subjectType pattern =
            let masked = maskScope locals pattern

            { masked with
                Types =
                    PatternBinding.armEvidence
                        queries.CheckWork
                        queries.Definition
                        queries.View
                        (queries.ResolveAnnotation masked.RuntimeNames masked.Constants)
                        locals.Types
                        subjectType
                        pattern }

        let resolveAnnotation locals syntax =
            queries.ResolveAnnotation locals.RuntimeNames locals.Constants syntax

        let concrete genericIds typeId =
            not (queries.Contains (Set.difference genericIds queries.RigidTypes) typeId)

        let readyContext genericIds syntax slot =
            match syntax, queries.Definition slot with
            | ClosureExpression _, Some { Kind = CallableType contract } ->
                contract.ParameterTypes |> List.forall (concrete genericIds), Some slot
            | _ -> true, (if concrete genericIds slot then Some slot else None)

        let isNever typeId =
            Map.tryFind NeverType queries.AuthenticatedTypes = Some typeId

        let rec typeEvidence typeId =
            queries.CheckWork()

            match queries.Definition typeId |> Option.map _.Kind with
            | Some(TupleType elements) -> Components(List.map typeEvidence elements)
            | _ -> Fixed typeId

        let rec evidenceType evidence =
            queries.CheckWork()

            match evidence with
            | Missing
            | Integer
            | Floating
            | Value
            | Unresolved -> None
            | Fixed typeId -> Some typeId
            | Components elements ->
                let types = List.map evidenceType elements

                if List.forall Option.isSome types then
                    Some(queries.Tuple(List.choose id types))
                else
                    None

        let rec mergeEvidence first next =
            queries.CheckWork()

            match first, next with
            | Missing, _ -> next
            | _, Missing -> first
            | (Integer | Floating | Value | Unresolved), Fixed _ -> next
            | (Integer | Floating), Unresolved -> Unresolved
            | (Integer | Floating | Unresolved), Value -> Value
            | (Integer | Floating | Value | Unresolved), Components elements ->
                Components(List.map (mergeEvidence first) elements)
            | Components elements, (Value | Unresolved) ->
                Components(List.map (fun element -> mergeEvidence element next) elements)
            | Components first, Components next when first.Length = next.Length ->
                Components(List.map2 mergeEvidence first next)
            // Keep the first fixed evidence. Ordinary binding reports a later
            // contradiction at its source; discovery never widens a fixed type.
            | _ -> first

        // Match Copy-view adaptation is shared with the scalar binder. Apply it
        // at each structural position; explicit context and all-view joins keep
        // their authority. Missing denotes a terminal edge, not a literal.
        let rec adaptEvidence expected evidence producing =
            queries.CheckWork()

            match expected, evidence with
            | Fixed _, _ -> evidence
            | _, Components elements ->
                let contexts =
                    match expected with
                    | Components contexts when contexts.Length = elements.Length -> contexts
                    | _ -> List.replicate elements.Length Missing

                Components(
                    List.mapi
                        (fun index element ->
                            let children =
                                producing
                                |> List.map (function
                                    | Components children when children.Length = elements.Length -> children[index]
                                    | Missing -> Missing
                                    | _ -> Unresolved)

                            adaptEvidence contexts[index] element children)
                        elements
                )
            | _, Fixed _ ->
                let producers =
                    producing
                    |> List.filter ((<>) Missing)
                    |> List.map (function
                        | Fixed typeId -> PatternBinding.KnownProducer typeId
                        | Integer
                        | Floating
                        | Value -> PatternBinding.ValueProducer
                        | _ -> PatternBinding.UndiscoveredProducer)

                let adapt =
                    PatternBinding.copyViewJoinAdapter queries.CheckWork queries.Definition queries.IsCopy producers

                producing
                |> List.choose (function
                    | Fixed typeId -> Some typeId
                    | _ -> None)
                |> List.tryHead
                |> Option.map (fun typeId -> adapt typeId |> Option.map Fixed |> Option.defaultValue Unresolved)
                |> Option.defaultValue evidence
            | _ -> evidence

        let rec expression allowIntegerDefault locals expected syntax =
            queries.CheckWork()

            match syntax with
            | NameExpression name -> Map.tryFind name.Text locals.Types
            | IntegerExpression token ->
                expected
                |> Option.filter (NumericBinding.isInteger queries.Builtins)
                |> Option.orElseWith (fun () ->
                    if allowIntegerDefault then
                        numericDefaults[token.Range] <- integerDefaultRole
                        Some queries.Builtins.I32
                    else
                        None)
            | FloatExpression token ->
                expected
                |> Option.filter (NumericBinding.isFloat queries.Builtins)
                |> Option.orElseWith (fun () ->
                    if allowIntegerDefault then
                        numericDefaults[token.Range] <- floatDefaultRole
                        Some queries.Builtins.F64
                    else
                        None)
            | BooleanExpression _ -> Some queries.Builtins.Bool
            | CharacterExpression token when token.Kind = ByteCharacter -> Some queries.Builtins.U8
            | CharacterExpression _ -> Some queries.Builtins.Rune
            | StringExpression _ -> Some queries.Builtins.StringView
            | InterpolationExpression(parts, _) ->
                let first = queries.FormatProduct FormatValueType [ queries.Builtins.StringView ]

                parts
                |> List.fold
                    (fun prefix part ->
                        prefix
                        |> Option.bind (fun prefix ->
                            let value, presentation =
                                match part with
                                | FormatText _ -> Some queries.Builtins.StringView, FormatValueType
                                | FormatHole(value, spec, _) ->
                                    expression allowIntegerDefault locals None value,
                                    (if spec.IsSome then FormatSpecValueType else FormatValueType)

                            value
                            |> Option.bind (fun typeId ->
                                let captured =
                                    if queries.IsCopy typeId then
                                        typeId
                                    else
                                        queries.View false typeId

                                queries.FormatProduct presentation [ captured ]
                                |> Option.bind (fun next -> queries.FormatProduct FormatPairType [ prefix; next ]))))
                    first
            | PassingExpression(_, value, _)
            | LabeledExpression(_, value, _)
            | UnsafeExpression(_, value, _)
            // A `try` operand propagates its failure; its value is the operand's success value.
            | TryExpression(value, _)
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
                    match expected |> Option.filter (NumericBinding.isNumeric queries.Builtins) with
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
                            NumericBinding.isNumeric queries.Builtins leftType
                            && NumericBinding.isNumericSyntax right
                            ->
                            expression allowIntegerDefault locals (Some leftType) right
                        | None, Some rightType when
                            NumericBinding.isNumeric queries.Builtins rightType
                            && NumericBinding.isNumericSyntax left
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
                match queries.Nominal locals.RuntimeNames locals.Constants owner with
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
                | None -> queries.ResolveType locals.RuntimeNames locals.Constants owner
            | WithUpdateExpression(_, owner, _, _) -> expression allowIntegerDefault locals expected owner
            | FixedArrayExpression(values, _) ->
                array allowIntegerDefault locals expected syntax values (KnownExtent(uint64 values.Length))
            | FixedArrayRepeatExpression(value, length, range) ->
                let key = struct (range, locals, inferenceTypes)

                let extent =
                    match repeatExtents.TryGetValue key with
                    | true, extent -> Some extent
                    | _ ->
                        queries.RepeatExtent locals.RuntimeNames locals.Constants length
                        |> Option.map (fun extent ->
                            repeatExtents[key] <- extent
                            extent)

                extent
                |> Option.bind (array allowIntegerDefault locals expected syntax [ value ])
            | BracketExpression(owner, [ item ], _) ->
                expression allowIntegerDefault locals None owner
                |> Option.bind (fun ownerType -> queries.IndexResult ownerType item)
            | TupleExpression _ ->
                structuralEvidence
                    allowIntegerDefault
                    locals
                    (expected |> Option.map typeEvidence |> Option.defaultValue Missing)
                    syntax
                |> evidenceType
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
                    match queries.Nominal locals.RuntimeNames locals.Constants owner with
                    | Some(header, _, explicit) -> nominal allowIntegerDefault locals header explicit expected [] range
                    | None -> queries.ResolveType locals.RuntimeNames locals.Constants owner
            | CaseExpression _ -> expected
            | CallExpression(CaseExpression _, _, _) -> expected
            | CallExpression(callee, values, range) ->
                // Share the receiver's immutable evidence across contract selection
                // and the call's slot zero. A receiver chain is discovered once per
                // pass; selecting a member must not recursively expand it again.
                let memberReceiver =
                    match callee with
                    | MemberExpression(owner, Some name, _) ->
                        expression allowIntegerDefault locals None owner
                        |> Option.map (fun ownerType -> owner, name, ownerType)
                    | _ -> None

                let unaryResult =
                    match memberReceiver, values with
                    | Some(owner, name, ownerType), [] -> queries.UnaryResult owner ownerType name
                    | _ -> None

                let selected =
                    if unaryResult.IsSome then
                        None
                    else
                        memberReceiver
                        |> Option.bind (fun (owner, name, ownerType) ->
                            queries.SelectMember ownerType name
                            |> Option.map (fun target ->
                                target,
                                List.replicate target.GenericParameters.Length None,
                                Some ownerType,
                                owner :: values))
                        |> Option.orElseWith (fun () ->
                            queries.SelectCall locals.RuntimeNames locals.Constants locals.Types callee
                            |> Option.map (fun (target, explicit) -> target, explicit, None, values))

                match unaryResult, selected with
                | Some result, _ -> Some result
                | None, Some(selected, explicit, receiver, values) ->
                    call allowIntegerDefault locals receiver selected explicit expected values range
                    |> Option.bind (fun (_, result) ->
                        let genericIds = selected.GenericParameters |> List.map _.TypeId |> Set.ofList

                        if concrete genericIds result then Some result else None)
                | None, None ->
                    match callee with
                    | MemberExpression(owner, Some name, _) ->
                        match queries.Nominal locals.RuntimeNames locals.Constants owner with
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
                            |> Option.orElseWith (fun () ->
                                queries.ResolveType locals.RuntimeNames locals.Constants owner)
                    | _ -> None
            | ClosureExpression(_, parameters, body, _) ->
                match expected |> Option.bind queries.Definition with
                | Some { Kind = CallableType contract } when
                    parameters.Length = contract.ParameterTypes.Length
                    && (List.zip parameters contract.ParameterTypes
                        |> List.forall (fun (parameter, typeId) ->
                            match parameter.Type with
                            | None -> true
                            | Some annotation -> resolveAnnotation locals annotation = Some typeId))
                    ->
                    let scope =
                        List.zip parameters contract.ParameterTypes
                        |> List.fold
                            (fun scope (parameter, typeId) -> bindLocal scope parameter.Name (Some typeId))
                            locals

                    let resultContext =
                        if concrete inferenceTypes contract.ResultType then
                            Some contract.ResultType
                        else
                            None

                    ClosureBinding.resultEvidence
                        queries.CheckWork
                        (expression allowIntegerDefault)
                        bindLocal
                        bindConstant
                        maskScope
                        resolveAnnotation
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
                    |> Option.orElseWith (fun () ->
                        arms
                        |> List.tryPick (fun arm ->
                            expression false (maskScope locals arm.Pattern) None arm.Value
                            |> Option.filter (isNever >> not)))
                    |> Option.orElseWith (fun () ->
                        if allowIntegerDefault then
                            expression true locals None operand
                        else
                            None)
            | ArmBlockExpression(statements, tail, _) ->
                if List.exists (ClosureBinding.statementSyntaxDiverges queries.CheckWork) statements then
                    None
                else
                    let scope = armBlockScope allowIntegerDefault locals statements

                    match tail with
                    | Some tail -> expression allowIntegerDefault scope expected tail
                    | None -> Some queries.Builtins.Unit
            | MatchExpression(subject, arms, _) ->
                match expected with
                | Some _ -> expected
                | None ->
                    let subjectType = expression false locals None subject

                    let scopeForArm arm =
                        subjectType
                        |> Option.map (fun subjectType -> armScope locals subjectType arm.Pattern)
                        |> Option.defaultWith (fun () -> maskScope locals arm.Pattern)

                    // A `fail`, `panic` or `trap` arm supplies no type and needs none, as
                    // in the binder's join.
                    let diverges (arm: MatchArmSyntax) =
                        ClosureBinding.terminalSyntax queries.CheckWork arm.Value

                    let anchor, _ =
                        joinEvidence
                            allowIntegerDefault
                            Missing
                            (arms |> List.map (fun arm -> scopeForArm arm, arm.Value))

                    evidenceType anchor
                    |> Option.filter (fun anchor ->
                        arms
                        |> List.forall (fun arm ->
                            diverges arm
                            || expression allowIntegerDefault (scopeForArm arm) (Some anchor) arm.Value = Some anchor))
            | _ -> None

        and armBlockScope allow locals statements =
            (locals, statements)
            ||> List.fold (fun scope statement ->
                queries.CheckWork()

                match statement with
                | BindingStatement(_, Some name, annotation, value, _) ->
                    let expected = annotation |> Option.bind (resolveAnnotation scope)
                    bindLocal scope name (expression allow scope expected value)
                | TupleBindingStatement(_, names, value, _) ->
                    match expression allow scope None value |> Option.bind queries.Definition with
                    | Some { Kind = TupleType types } when names.Length = types.Length ->
                        (scope, List.zip names types)
                        ||> List.fold (fun scope (name, typeId) -> bindLocal scope name (Some typeId))
                    | _ -> (scope, names) ||> List.fold (fun scope name -> bindLocal scope name None)
                | ConstantStatement constant -> bindConstant scope constant
                | _ -> scope)

        and array allow locals expected syntax values extent =
            let range = expressionRange syntax
            let key = struct (range, locals, inferenceTypes)
            let resultKey = struct (range, locals, inferenceTypes, expected, allow)

            match arrayResults.TryGetValue resultKey with
            | true, result -> Some result
            | _ ->
                let prior =
                    match arrayChildren.TryGetValue key with
                    | true, children -> children
                    | _ -> List.replicate values.Length None

                let initial =
                    List.map2
                        (fun known value ->
                            known
                            |> Option.orElseWith (fun () ->
                                expression false locals None value |> Option.filter (concrete inferenceTypes)))
                        prior
                        values

                arrayChildren[key] <- initial

                let context =
                    expected
                    |> Option.bind queries.FixedArrayShape
                    |> Option.map _.ElementTypeId
                    |> Option.orElseWith (fun () ->
                        match initial |> List.choose id |> List.distinct with
                        | [ anchor ] -> Some anchor
                        | _ -> None)

                let completed =
                    if context.IsSome || allow then
                        List.map2
                            (fun known value ->
                                known |> Option.orElseWith (fun () -> expression allow locals context value))
                            initial
                            values
                    else
                        initial

                let element =
                    match completed |> List.choose id |> List.distinct with
                    // A fixed element anchors bind-only siblings too. The shape
                    // contains no holes; ordinary binding still checks every value.
                    | [ element ] -> Some element
                    | [] when values.IsEmpty -> context
                    | _ -> None

                element
                |> Option.filter (concrete inferenceTypes)
                |> Option.map (fun element ->
                    let result = queries.FixedArray element extent
                    arrayResults[resultKey] <- result
                    result)

        // Discover structural positions before any default, then revisit them
        // with the joined component context. Nested matches share that context
        // without interning a tuple containing unresolved slots. A defaulted
        // nested arm can therefore never replace a sibling's fixed component.
        and structuralEvidence allow locals expected syntax =
            queries.CheckWork()

            match syntax with
            | GroupedExpression(value, _)
            | PassingExpression(_, value, _)
            | LabeledExpression(_, value, _)
            | UnsafeExpression(_, value, _)
            | TryExpression(value, _)
            | AwaitExpression(value, _) -> structuralEvidence allow locals expected value
            | TupleExpression(values, _) ->
                let contexts =
                    match expected with
                    | Components elements when elements.Length = values.Length -> elements
                    | Unresolved -> List.replicate values.Length Unresolved
                    | _ -> List.replicate values.Length Missing

                Components(List.map2 (structuralEvidence allow locals) contexts values)
            | ArmBlockExpression(statements, tail, _) ->
                if List.exists (ClosureBinding.statementSyntaxDiverges queries.CheckWork) statements then
                    Missing
                else
                    let scope = armBlockScope allow locals statements

                    match tail with
                    | Some tail -> structuralEvidence allow scope expected tail
                    | None -> typeEvidence queries.Builtins.Unit
            | MatchExpression(subject, arms, _) ->
                let subjectType = expression false locals None subject

                arms
                |> List.map (fun arm ->
                    let scope =
                        subjectType
                        |> Option.map (fun subjectType -> armScope locals subjectType arm.Pattern)
                        |> Option.defaultWith (fun () -> maskScope locals arm.Pattern)

                    scope, arm.Value)
                |> joinEvidence allow expected
                |> fst
            | _ ->
                match
                    expression
                        (allow && expected <> Unresolved && expected <> Value)
                        locals
                        (evidenceType expected)
                        syntax
                with
                | Some typeId when isNever typeId -> Missing
                | Some typeId -> typeEvidence typeId
                | None ->
                    match syntax with
                    | FailExpression _
                    | PanicExpression _
                    | TrapExpression _ -> Missing
                    | _ when NumericBinding.isIntegerSyntax syntax -> Integer
                    | _ when NumericBinding.isFloatSyntax syntax -> Floating
                    | _ ->
                        match PatternBinding.joinProducer queries.CheckWork syntax None with
                        | PatternBinding.ValueProducer -> Value
                        | _ -> Unresolved

        and joinEvidence allow expected arms =
            queries.CheckWork()

            let initial =
                arms
                |> List.map (fun (locals, value) -> structuralEvidence false locals expected value)

            let anchor =
                List.fold mergeEvidence expected initial
                |> fun evidence -> adaptEvidence expected evidence initial

            if allow then
                let completed =
                    arms
                    |> List.map (fun (locals, value) -> structuralEvidence true locals anchor value)

                // Completion must not turn a still-undecided view/value edge
                // into an anchor just because the known view was rediscovered.
                let result =
                    List.fold mergeEvidence anchor completed
                    |> fun evidence -> adaptEvidence expected evidence initial

                result, initial
            else
                anchor, initial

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
                let mutable fixedConflict = false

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
                    | Error(_, fixedArguments) when
                        expected.IsNone
                        && explicit |> List.forall Option.isNone
                        && layout.Ordered.Length > 1
                        && layout.Ordered
                           |> List.forall (fun (index, syntax) ->
                               let _, operand = ArgumentBinding.passing syntax

                               evidence.ContainsKey index
                               && not (NumericBinding.isNumericSyntax operand)
                               && match operand with
                                  | ClosureExpression _ -> false
                                  | _ -> true)
                        ->
                        // Fixed values cannot be retyped. Preserve their first exact
                        // solution solely as argument context: ordinary source-order
                        // binding reports SEM019 at the contradictory value. Literal,
                        // callback, explicit and result conflicts retain SEM083 here.
                        fixedConflict <- true
                        inferred <- fixedArguments
                    | Error(error, _) ->
                        let defaults =
                            if error.Id = "SEM083" then
                                defaultsIn range
                                |> Seq.choose (fun item ->
                                    numericDefaultNote item.Value
                                    |> Option.map (fun label -> { Span = item.Key; Label = label }))
                                |> Seq.toList
                            else
                                []

                        problem <-
                            Some
                                { error with
                                    Range = Some range
                                    Related = error.Related @ defaults }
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
                    && not fixedConflict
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

                                      yield $"{role}: {target.ParameterNames[index]}", expressionRange syntax
                              for item in defaultsIn range do
                                  yield item.Value, item.Key ] }

                // MapIterator[Self, Item, ...] stays open until the callback
                // result fills Item. Keep Self/associated substitutions so the
                // callback parameter is Counter.Item, not the template slot.
                Some(inferred, result)

        expression, call, joinEvidence, evidenceType, (fun () -> problem)

    let discoverCall queries locals receiver target explicitArguments expected arguments range =
        let _, call, _, _, problem = discovery queries range

        let result =
            call true (scope queries locals) receiver target explicitArguments expected arguments range

        match problem (), result with
        | Some error, _ -> Error error
        | None, Some(inferred, _) -> Ok inferred
        | None, None -> Ok explicitArguments

    let discoverExpression queries locals expected syntax =
        let expression, _, _, _, problem = discovery queries (expressionRange syntax)
        let result = expression true (scope queries locals) expected syntax

        match problem () with
        | Some error -> Error error
        | None -> Ok result

    let discoverExpressionWithoutIntegerDefaults queries locals expected syntax =
        let expression, _, _, _, problem = discovery queries (expressionRange syntax)
        let result = expression false (scope queries locals) expected syntax

        match problem () with
        | Some error -> Error error
        | None -> Ok result

    // A structural anchor is available only when a tuple contains fixed evidence
    // before defaults and no bind-only position remains. A literal-only tuple is
    // not an anchor; ordinary binding retains its existing scheduling boundary.
    let discoverTupleJoinAnchor queries arms range =
        let _, _, join, toType, problem = discovery queries range

        let arms =
            arms
            |> List.map (fun (locals, pattern, value) ->
                let scope = scope queries locals

                let runtimeNames =
                    PatternBinding.foldBindings
                        queries.CheckWork
                        (fun names name -> Set.add name.Text names)
                        scope.RuntimeNames
                        pattern

                { scope with
                    RuntimeNames = runtimeNames },
                value)

        let evidence, initial = join false Missing arms

        let rec hasFixed evidence =
            queries.CheckWork()

            match evidence with
            | Fixed _ -> true
            | Components elements -> List.exists hasFixed elements
            | Missing
            | Integer
            | Floating
            | Value
            | Unresolved -> false

        let result =
            match evidence with
            | Components _ when List.exists hasFixed initial -> join true evidence arms |> fst |> toType
            | _ -> None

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
