// What this file is:
// PatternBinding owns source-pattern shape admission and completed pattern facts.
// What it does:
// Validates scalar, tuple, product and case patterns against demanded definitions,
// admits binding locals and prepares ordered child patterns for the ordinary driver.
// Also prepares owner-pattern children and filters live payload/parameter exits,
// gives arm-value discovery its pattern scope and preserves borrowed disposition
// through local projections and completed match-result publication.
// Shares Copy-view join adaptation with structural discovery and the body driver.
// Why and how:
// Preparation has no declaration or body callback. The driver retains declaration
// demand and view-type interning at each recursive child, binds all siblings even
// after an error, then selects the first diagnostic. Product fields keep definition
// order; tuple children keep the element types supplied by their tuple definition.
// Owner checks retain cleanup demands even for leaves; the driver short-circuits
// Copy and child-completion queries in the original definition order.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

type internal PreparedPattern =
    | ReadyPattern of BoundPattern
    | ProductChildren of TypeId * (FieldId * TypeId * PatternSyntax option) list
    | CaseChildren of TypeId * CaseId * (TypeId * PatternSyntax) list
    | AlternativeChildren of PatternSyntax * PatternSyntax * TextRange

[<RequireQualifiedAccess>]
module internal PatternBinding =
    // Each member is tested in its original product/case context. Earlier members
    // of that alternative precede it even when the arm has a guard: the guard runs
    // once after the first successful member, never as a retry of the alternative.
    let alternativeCoverageChecks checkWork (definition: TypeId -> SemanticTypeDefinition option) syntax pattern =
        let rec sources =
            function
            | AlternativePattern(left, right, _) -> sources left @ sources right
            | syntax -> [ syntax ]

        let rec members =
            function
            | BoundAlternativePattern patterns -> List.collect members patterns
            | pattern -> [ pattern ]

        let rec walk context earlier syntax pattern =
            seq {
                checkWork ()

                match syntax, pattern with
                | AlternativePattern _, BoundAlternativePattern _ ->
                    let mutable prior = earlier

                    for source, member' in List.zip (sources syntax) (members pattern) do
                        let candidate = context (PatternCoverage.ofBound member')
                        yield PatternSyntax.range source, candidate, prior
                        yield! walk context prior source member'
                        prior <- prior @ [ candidate ]
                | CasePattern(_, _, sources, _), BoundCasePattern(_, case, patterns) ->
                    let children = List.map PatternCoverage.ofBound patterns

                    for index, (source, pattern) in List.zip sources patterns |> List.indexed do
                        let replace child =
                            context (
                                CoverCase(
                                    case,
                                    children |> List.mapi (fun i value -> if i = index then child else value)
                                )
                            )

                        yield! walk replace earlier source pattern
                | TuplePattern(sources, _), BoundProductPattern(_, fields) ->
                    let children =
                        fields
                        |> List.map (fun (field, pattern) -> field, PatternCoverage.ofBound pattern)

                    for (source, (field, pattern)) in List.zip sources fields do
                        let replace child =
                            context (
                                CoverProduct(
                                    children
                                    |> List.map (fun (id, value) -> id, if id = field then child else value)
                                )
                            )

                        yield! walk replace earlier source pattern
                | ProductPattern(_, sources, _, _), BoundProductPattern(owner, fields) ->
                    let children =
                        fields
                        |> List.map (fun (field, pattern) -> field, PatternCoverage.ofBound pattern)

                    for name, source in sources do
                        match
                            name
                            |> Option.bind (fun name ->
                                definition owner
                                |> Option.bind (fun owner ->
                                    owner.Fields |> List.tryFind (fun field -> field.Name = name.Text)))
                        with
                        | Some field ->
                            match List.tryFind (fst >> (=) field.FieldId) fields with
                            | Some(_, pattern) ->
                                let replace child =
                                    context (
                                        CoverProduct(
                                            children
                                            |> List.map (fun (id, value) ->
                                                id, if id = field.FieldId then child else value)
                                        )
                                    )

                                yield! walk replace earlier source pattern
                            | None -> ()
                        | None -> ()
                | _ -> ()
            }

        walk id [] syntax pattern

    // A join forwards one disposition on every producing edge. A terminal arm
    // has no descriptor; mixed borrowed/owned precision is not supported.
    let private joinBorrowing tree range (arms: Map<int, bool>) =
        let dispositions = arms |> Map.toList |> List.map snd |> List.distinct

        match dispositions with
        | [] -> Ok false
        | [ borrowed ] -> Ok borrowed
        | _ -> Error(BindingModel.diagnostic "SEM207" tree range "match result cannot mix borrowed and owned values")

    let rec borrowedValue
        (state: BodyBindingState)
        isBorrowedType
        isWriteToken
        (definition: TypeId -> SemanticTypeDefinition option)
        borrowedJoin
        (expression: BoundExpression)
        =
        let nested = borrowedValue state isBorrowedType isWriteToken definition borrowedJoin

        match expression.Kind with
        | BoundLocal local ->
            borrowedJoin local
            || (state.BodyParameters
                |> List.exists (fun parameter ->
                    parameter.LocalId = local
                    && parameter.Mode <> Take
                    && isBorrowedType parameter.Type))
            || (state.Locals.Values
                |> Seq.exists (fun binding -> binding.Id = local && binding.Borrowed && isBorrowedType binding.Type))
        | BoundField(receiver, _) ->
            (isWriteToken expression.Type
             && (BoundFlow.placeRoot receiver).IsSome
             && not (
                 definition receiver.Type
                 |> Option.exists (fun definition ->
                     match definition.Kind with
                     | TupleType _ -> true
                     | _ -> false)
             ))
            || nested receiver
        | BoundMatch(_, _, _, resultLocal) -> borrowedJoin resultLocal
        | BoundBlockValue(_, tail) -> nested tail
        | BoundBinary(receiver, BoundFixedArrayIndex, _)
        | BoundUnary(BoundViewRead, receiver) -> nested receiver
        | BoundTransfer(false, _, receiver)
        | BoundPass(_, _, false, _, receiver)
        | BoundOpaquePack(_, receiver)
        | BoundErasedPack(_, _, receiver) -> nested receiver
        | _ -> false

    let publishMatchResult
        (state: BodyBindingState)
        tree
        range
        (armBorrowing: Dictionary<int, bool>)
        (unreachable: HashSet<int>)
        (borrowedJoins: HashSet<LocalId>)
        resultType
        arms
        subject
        =
        armBorrowing
        |> Seq.choose (fun pair ->
            if unreachable.Contains pair.Key then
                None
            else
                Some(pair.Key, pair.Value))
        |> Map.ofSeq
        |> joinBorrowing tree range
        |> Result.map (fun borrowed ->
            let subjectLocal, next = SemanticContext.addLocal state.Context
            state.Context <- next
            let resultLocal, next = SemanticContext.addLocal state.Context
            state.Context <- next

            if borrowed then
                borrowedJoins.Add resultLocal |> ignore

            { Kind = BoundMatch(subject, subjectLocal, arms, resultLocal)
              Type = resultType
              Origin = range })

    let terminalRoot isNeverType (expression: BoundExpression) =
        match expression.Kind with
        | BoundBlockValue(statements, tail) ->
            BoundFlow.sequenceDivergesWithFacts isNeverType statements
            || BoundFlow.expressionDivergesWithFacts isNeverType tail
        | BoundFail _
        | BoundPanic
        | BoundTrap -> true
        | _ -> isNeverType expression.Type

    // Untaken held tokens are reborrows (BA10/OD2b), even when their holder
    // is owned. A taken pattern retains its ordinary ownership transition.
    let borrowBindings (state: BodyBindingState) previousIds (borrowedSubject, heldToken) isWriteToken =
        state.Locals.Values
        |> Seq.filter (fun binding ->
            not (Set.contains binding.Id previousIds)
            && (borrowedSubject || (heldToken && isWriteToken binding.Type)))
        |> Seq.iter (fun binding -> binding.Borrowed <- true)

    // Type evidence and constant lookup share this pattern-name owner. Runtime
    // bindings must mask an outer const even when both have the same type.
    let rec foldBindings checkWork bind locals pattern =
        checkWork ()

        match pattern with
        | BindingPattern(name, _)
        | TypeAscribedPattern(name, _, _, _) -> bind locals name
        | AlternativePattern(left, right, _) ->
            foldBindings checkWork bind (foldBindings checkWork bind locals left) right
        | CasePattern(_, _, children, _)
        | TuplePattern(children, _) -> List.fold (foldBindings checkWork bind) locals children
        | ProductPattern(_, fields, _, _) -> fields |> List.map snd |> List.fold (foldBindings checkWork bind) locals
        | _ -> locals

    // Unknown iteration subjects cannot capture an outer same-named type.
    let maskEvidence checkWork locals pattern =
        foldBindings checkWork (fun scope name -> Map.remove name.Text scope) locals pattern
    // Discovery projects only declared child types into an immutable arm scope.
    // Ordinary prepare below remains responsible for pattern validity and locals.
    let rec evidenceScope
        checkWork
        (definition: TypeId -> SemanticTypeDefinition option)
        view
        resolveAnnotation
        locals
        subjectType
        syntax
        =
        checkWork ()

        let owner, lend =
            match definition subjectType |> Option.map _.Kind with
            | Some(ViewType payload) -> payload, view false
            | Some(MutViewType payload) -> payload, view true
            | _ -> subjectType, id

        let children =
            match syntax, definition owner with
            | TuplePattern(patterns, _), Some { Kind = TupleType types } when patterns.Length = types.Length ->
                List.zip types patterns
            | CasePattern(_, Some name, patterns, _), Some owner ->
                owner.Cases
                |> List.tryFind (fun case -> case.Name = name.Text && case.Fields.Length = patterns.Length)
                |> Option.map (fun case -> List.zip (case.Fields |> List.map _.Type) patterns)
                |> Option.defaultValue []
            | ProductPattern(_, fields, _, _), Some owner ->
                fields
                |> List.choose (fun (name, pattern) ->
                    name
                    |> Option.bind (fun name ->
                        owner.Fields
                        |> List.tryFind (fun field -> field.Name = name.Text)
                        |> Option.map (fun field -> field.Type, pattern)))
            | _ -> []

        match syntax with
        | BindingPattern(name, _) -> Map.add name.Text subjectType locals
        | AlternativePattern(left, _, _) ->
            evidenceScope checkWork definition view resolveAnnotation locals subjectType left
        | TypeAscribedPattern(name, _, annotation, _) ->
            match resolveAnnotation annotation with
            | Some member' when owner = member' -> Map.add name.Text subjectType locals
            | Some member' when
                definition owner
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | FailureSetType members -> List.contains member' members
                    | _ -> false)
                ->
                Map.add name.Text (lend member') locals
            | _ -> locals
        | _ ->
            children
            |> List.fold
                (fun scope (typeId, pattern) ->
                    evidenceScope checkWork definition view resolveAnnotation scope (lend typeId) pattern)
                locals

    // The discovery scope of one match or catch arm: the pattern's bindings first mask
    // any outer name they shadow, then take the declared child types the subject
    // exposes. Branch refinements and resource states never enter discovery.
    let armEvidence checkWork definition view resolveAnnotation locals subjectType pattern =
        evidenceScope
            checkWork
            definition
            view
            resolveAnnotation
            (maskEvidence checkWork locals pattern)
            subjectType
            pattern

    type JoinProducer =
        | KnownProducer of TypeId
        | ValueProducer
        | UndiscoveredProducer

    // Classify only the already discovered type or a proven value shape. Case,
    // product and closure construction produce values while their types may
    // need context; other unknown producers may still return a view.
    let rec joinProducer checkWork syntax discovered =
        checkWork ()

        match discovered with
        | Some typeId -> KnownProducer typeId
        | None ->
            match syntax with
            | GroupedExpression(value, _)
            | PassingExpression(_, value, _)
            | LabeledExpression(_, value, _)
            | UnsafeExpression(_, value, _)
            | TryExpression(value, _)
            | AwaitExpression(value, _) -> joinProducer checkWork value None
            | CaseExpression _
            | CallExpression(CaseExpression _, _, _)
            | ProductExpression _
            | ClosureExpression _ -> ValueProducer
            | _ when NumericBinding.isIntegerSyntax syntax -> ValueProducer
            | _ -> UndiscoveredProducer

    // Producing edges only: a known value or defaultable integer proves a mixed
    // join. An undiscovered producer may still be a view, so a Copy-view anchor
    // stays undecided until ordinary binding resolves that edge. All-view joins,
    // MutView and non-Copy payloads retain their existing authority.
    let copyViewJoinAdapter checkWork (definition: TypeId -> SemanticTypeDefinition option) isCopy evidence =
        let copyPayload typeId =
            checkWork ()

            match definition typeId |> Option.map _.Kind with
            | Some(ViewType payload) when isCopy payload -> Some payload
            | _ -> None

        let mixed =
            evidence
            |> List.exists (function
                | KnownProducer typeId -> (copyPayload typeId).IsNone
                | ValueProducer -> true
                | UndiscoveredProducer -> false)

        let undiscovered = List.contains UndiscoveredProducer evidence

        fun typeId ->
            match copyPayload typeId with
            | Some payload when mixed -> Some payload
            | Some _ when undiscovered -> None
            | _ -> Some typeId

    // A nominal result type. After the default batch, a nominal arm (such as
    // `Option.Some(42)`, solved to Option[i32]) anchors contextual sibling arms; a bare
    // defaulted integer is not an anchor, only the default itself.
    let rec nominalAnchor checkWork (definition: TypeId -> SemanticTypeDefinition option) typeId =
        checkWork ()

        match definition typeId |> Option.map _.Kind with
        | Some StructType
        | Some ViewStructType
        | Some EnumType
        | Some FlagsEnumType
        | Some UnionType
        | Some(OpaqueType _) -> true
        | Some(ViewType payload)
        | Some(MutViewType payload) -> nominalAnchor checkWork definition payload
        | _ -> false

    open BindingModel

    // A pattern literal decodes with the expression rules for its subject: integer
    // literals through the one IntegerLiteral owner at the subject's width (a sign only
    // for signed subjects), Rune and byte literals through the character-literal owner.
    let private scalarBound
        (tree: SyntaxTree)
        (builtins: BuiltinTypes)
        describe
        subjectType
        (literal: ScalarPatternLiteral)
        =
        let wrongType found =
            Error(
                diagnostic
                    "SEM049"
                    tree
                    literal.Range
                    $"pattern literal has the wrong type: {TypeDisplay.mismatch describe subjectType found}"
            )

        match literal.Token.Kind with
        | Character
        | ByteCharacter ->
            NumericBinding.characterLiteral builtins tree literal.Token
            |> Result.bind (fun bound ->
                match bound.Kind with
                | BoundUnsignedConstant value when bound.Type = subjectType -> Ok(UnsignedPatternValue value)
                | _ -> wrongType bound.Type)
        | _ ->
            match NumericBinding.integerWidth builtins subjectType, IntegerLiteral.tryValue literal.Token.Text with
            | None, _ -> wrongType builtins.I32
            // Like `-N` in an expression, the magnitude binds at the subject type first;
            // only an in-range magnitude reports the missing negation.
            | Some _, magnitude when literal.Negative && NumericBinding.isUnsignedInteger builtins subjectType ->
                match magnitude |> Option.bind (bigint >> ScalarPattern.value builtins subjectType) with
                | Some _ -> Error(diagnostic "SEM016" tree literal.Range "negation requires a signed integer")
                | None ->
                    Error(
                        NumericBinding.outOfRangeText tree literal.Token.Range literal.Token.Text builtins subjectType
                    )
            | Some _, magnitude ->
                let text =
                    if literal.Negative then
                        "-" + literal.Token.Text
                    else
                        literal.Token.Text

                magnitude
                |> Option.bind (fun magnitude ->
                    let position = bigint magnitude
                    ScalarPattern.value builtins subjectType (if literal.Negative then -position else position))
                |> function
                    | Some value -> Ok value
                    | None -> Error(NumericBinding.outOfRangeText tree literal.Range text builtins subjectType)

    let prepare
        (tree: SyntaxTree)
        (bodyState: BodyBindingState)
        (builtins: BuiltinTypes)
        describe
        subjectType
        patternSubjectType
        (definition: SemanticTypeDefinition option)
        (names: Token -> TypeId -> bool)
        allowBindings
        allowOpaqueProduct
        annotatedType
        syntax
        =
        // A pattern qualifier names the matched value's type by identity: the declaration its name
        // binds in the pattern's module, never another declaration of the same spelling.
        let mismatch id (name: Token) (definition: SemanticTypeDefinition) =
            let message =
                if name.Text = definition.Name then
                    $"pattern type '{name.Text}' names another declaration than the matched value's type '{definition.Name}'"
                else
                    $"pattern type '{name.Text}' does not match '{definition.Name}'"

            Error(diagnostic id tree name.Range message)

        match syntax with
        | AlternativePattern(left, right, range) -> Ok(AlternativeChildren(left, right, range))
        | WildcardPattern _ -> Ok(ReadyPattern BoundWildcard)
        | TypeAscribedPattern(token, take, _, range) ->
            match annotatedType, definition with
            | Some member',
              Some { Kind = FailureSetType members
                     Cases = cases } when List.contains member' members ->
                let case =
                    cases |> List.find (fun case -> case.Fields |> List.map _.Type = [ member' ])

                Ok(CaseChildren(patternSubjectType, case.CaseId, [ member', BindingPattern(token, take) ]))
            | Some member', _ when member' = patternSubjectType ->
                if allowBindings then
                    match BodyState.addLocal bodyState tree token.Text subjectType false token.Range with
                    | Some local -> Ok(ReadyPattern(BoundBinding(local, take, token.Range)))
                    | None -> Error(diagnostic "SEM047" tree token.Range $"duplicate pattern binding '{token.Text}'")
                else
                    Error(diagnostic "SEM048" tree token.Range "'is' patterns cannot introduce bindings")
            | Some member', _ ->
                Error(
                    diagnostic
                        "SEM386"
                        tree
                        range
                        $"type-ascribed arm selects '{describe member'}', which is not a member of '{describe patternSubjectType}'"
                )
            | None, _ -> Error(diagnostic "SEM386" tree range "type-ascribed arm has no resolved member type")
        | BindingPattern(token, take) when allowBindings ->
            match BodyState.addLocal bodyState tree token.Text subjectType false token.Range with
            | Some local -> Ok(ReadyPattern(BoundBinding(local, take, token.Range)))
            | None -> Error(diagnostic "SEM047" tree token.Range $"duplicate pattern binding '{token.Text}'")
        | BindingPattern(token, _) ->
            Error(diagnostic "SEM048" tree token.Range "'is' patterns cannot introduce bindings")
        | ScalarRangePattern(lower, Some upper, inclusive, range) ->
            match
                scalarBound tree builtins describe subjectType lower,
                scalarBound tree builtins describe subjectType upper
            with
            | Ok lower, Ok upper ->
                let last =
                    if inclusive then
                        Some upper
                    else
                        ScalarPattern.predecessor builtins subjectType upper

                match last with
                | Some last when ScalarPattern.admits builtins subjectType lower last ->
                    Ok(ReadyPattern(BoundScalarPattern(subjectType, lower, last)))
                | _ -> Error(diagnostic "SEM074" tree range "scalar pattern range is empty")
            | Error problem, _
            | _, Error problem -> Error problem
        | ScalarRangePattern(_, None, _, range) ->
            Error(diagnostic "SEM049" tree range "pattern range requires an upper bound")
        | ScalarPattern literal ->
            scalarBound tree builtins describe subjectType literal
            |> Result.map (fun value -> ReadyPattern(BoundScalarPattern(subjectType, value, value)))
        | BooleanPattern(_, value) when subjectType = builtins.Bool -> Ok(ReadyPattern(BoundBooleanPattern value))
        | BooleanPattern(token, _) ->
            Error(
                diagnostic
                    "SEM049"
                    tree
                    token.Range
                    $"pattern literal has the wrong type: {TypeDisplay.mismatch describe subjectType builtins.Bool}"
            )
        | TuplePattern(syntaxElements, range) ->
            match definition with
            | Some { Kind = TupleType elementTypes
                     Fields = fields } when elementTypes.Length = syntaxElements.Length ->
                Ok(
                    ProductChildren(
                        patternSubjectType,
                        List.zip3 fields elementTypes syntaxElements
                        |> List.map (fun (field, elementType, pattern) -> field.FieldId, elementType, Some pattern)
                    )
                )
            | Some { Kind = TupleType elementTypes } ->
                Error(
                    diagnostic
                        "SEM069"
                        tree
                        range
                        $"tuple pattern expects {elementTypes.Length} elements, found {syntaxElements.Length}"
                )
            | _ -> Error(diagnostic "SEM069" tree range "tuple pattern requires a tuple type")
        | ProductPattern(typeName, syntaxFields, hasRest, range) ->
            match definition with
            | None -> Error(diagnostic "SEM069" tree range "product pattern requires a product type")
            | Some definition when
                definition.Kind <> StructType
                && definition.Kind <> ViewStructType
                && not (
                    match definition.Kind with
                    | OpaqueType _ -> allowOpaqueProduct
                    | _ -> false
                )
                ->
                Error(diagnostic "SEM069" tree range "product pattern requires a product type")
            | Some definition when not (names typeName definition.TypeId) -> mismatch "SEM070" typeName definition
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
                            Ok(
                                ProductChildren(
                                    definition.TypeId,
                                    definition.Fields
                                    |> List.map (fun field ->
                                        field.FieldId, field.Type, Map.tryFind field.Name byName |> Option.map snd)
                                )
                            )
        | CasePattern(typeName, caseName, payload, range) ->
            match definition, caseName with
            | None, _ -> Error(diagnostic "SEM050" tree range "case pattern requires a sum type")
            | _, None -> Error(diagnostic "SEM051" tree range "case name is missing")
            | Some { Kind = FailureSetType _ }, Some caseName when not (SyntheticOrigin.isSynthetic caseName.Range) ->
                Error(diagnostic "SEM386" tree range "failure-set members require type-ascribed arms")
            | Some definition, Some caseName ->
                match typeName with
                | Some name when not (names name definition.TypeId) -> mismatch "SEM052" name definition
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
                        Ok(
                            CaseChildren(
                                definition.TypeId,
                                case.CaseId,
                                List.zip case.Fields payload
                                |> List.map (fun (field, pattern) -> field.Type, pattern)
                            )
                        )

    let rec patternHasBinding pattern =
        match pattern with
        | BoundBinding _ -> true
        | BoundCasePattern(_, _, payload) -> payload |> List.exists patternHasBinding
        | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> patternHasBinding)
        | BoundAlternativePattern members -> List.exists patternHasBinding members
        | _ -> false

    // A pattern that takes its subject apart: a case or a product pattern.
    let decomposes pattern =
        match pattern with
        | BoundCasePattern _
        | BoundProductPattern _ -> true
        | BoundAlternativePattern _ -> true
        | BoundBinding _
        | BoundWildcard
        | BoundScalarPattern _
        | BoundBooleanPattern _ -> false

    let ownerCleanupSafe checkCleanup allowRootCleanup bodyIsCleanup ownerType subjectType hasCleanup =
        not checkCleanup
        || not hasCleanup
        || (allowRootCleanup && bodyIsCleanup && ownerType = Some subjectType)

    let ownerProduct cleanupSafe (definition: SemanticTypeDefinition option) fields =
        match definition with
        | Some definition when
            (definition.Kind = StructType
             || (match definition.Kind with
                 | TupleType _ -> true
                 | _ -> false))
            && not definition.Fields.IsEmpty
            && cleanupSafe
            ->
            let byField = fields |> Map.ofList

            if byField.Count <> fields.Length then
                None
            else
                Some(
                    definition.Fields
                    |> List.map (fun field -> field.Type, Map.tryFind field.FieldId byField)
                )
        | _ -> None

    let ownerCase cleanupSafe (definition: SemanticTypeDefinition option) caseId =
        match definition with
        | Some definition when SemanticTypeKind.isUnion definition.Kind && cleanupSafe ->
            definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId)
        | _ -> None

    // Called only after the case's all-Copy query fails. The all-Copy fast path
    // intentionally does not require a matching payload count.
    let ownerCaseChildren (case: SemanticCase) (payload: BoundPattern list) =
        if payload.Length <> case.Fields.Length then
            None
        else
            Some(
                List.zip case.Fields payload
                |> List.map (fun (field, nested) -> field.Type, nested)
            )

    let pendingOwners (state: BodyBindingState) (candidates: Set<LocalId>) outgoing =
        state.Locals
        |> Seq.choose (fun (KeyValue(name, local)) ->
            if
                candidates.Contains local.Id
                && Some local.Id <> outgoing
                && local.Available
                && not local.Borrowed
                && not (state.RepresentedPatternSubjects.Contains local.Id)
                && not (state.DeferredLocals.Contains local.Id)
                && not (state.ArmedUses.ContainsKey local.Id)
            then
                Some(name, local)
            else
                None)

    let ownerExitDiagnostic tree range name =
        diagnostic "SEM170" tree range $"MustDrop payload '{name}' is not consumed or transferred"

    let pendingParameter (state: BodyBindingState) (parameter: BoundParameter) =
        not (state.RepresentedPatternSubjects.Contains parameter.LocalId)
        && not (state.DeferredLocals.Contains parameter.LocalId)
        && (state.Locals.Values
            |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available))

    /// The diverging exits on which only `use`/`defer` registrations run: an operation that
    /// may panic (decision MP1) and a suspension point, where a cancellation exits (decision
    /// EI-CANCEL-MUSTDROP).
    type ExitEdge =
        | PanicEdge
        | CancellationEdge

    // A MustDrop owner live on a diverging exit edge: nothing reclaims it there, because
    // only `use`/`defer` registrations run on the edge. A value without an exact @cleanup
    // (an open generic value, a generic `List[T]` whose payload is in MustDrop scope)
    // cannot be registered (SEM165), so the advice offers `use` only when `registrable`
    // (BORROW-CLOSEOUT-002 C6 C, rev-final-s2 r2 N3) and otherwise asks for a transfer.
    let exitEdgeDiagnostic edge registrable tree range owner (introduced: TextRange option) =
        let message =
            match edge, registrable with
            | PanicEdge, true ->
                $"MustDrop owner '{owner}' is still live where this operation may panic; consume it first or register it with `use retained = take {owner};`"
            | PanicEdge, false ->
                $"MustDrop owner '{owner}' is still live where this operation may panic; consume or transfer it first (its type has no exact @cleanup for `use` to register)"
            | CancellationEdge, true ->
                $"MustDrop owner '{owner}' is still live at this suspension, where a cancellation exits; consume it before the suspension or, when its type has an exact @cleanup, register it with `use retained = take {owner};`"
            | CancellationEdge, false ->
                $"MustDrop owner '{owner}' is still live at this suspension, where a cancellation exits; consume or transfer it before the suspension (its type has no exact @cleanup for `use` to register)"

        { diagnostic "SEM170" tree range message with
            Related =
                introduced
                |> Option.map (fun span ->
                    [ { Span = span
                        Label = $"'{owner}' becomes live here" } ])
                |> Option.defaultValue [] }

    let parameterExitDiagnostic tree range hasFailure (parameter: BoundParameter) =
        diagnostic
            (if hasFailure then "SEM174" else "SEM170")
            tree
            range
            (if hasFailure then
                 $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, Committed, or Reclaimed disposition on this failure edge"
             else
                 $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
