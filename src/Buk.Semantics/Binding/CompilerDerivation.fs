// What this file is:
// CompilerDerivation is the finite Era 1 declaration generator.
// What it does:
// Expands compiler-known derive selectors into ordinary conformance syntax and
// retains source-case names for normalized coherence diagnostics.
// Why and how:
// Generated declarations use the target's lexical module and attribute origin.
// They enter the existing declaration, body and projection owners without new
// authority or semantic IDs. General Meta later replaces this generator.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal CompilerDerivation =
    open BindingModel

    let private token range text =
        { Kind = Identifier
          Text = text
          Range = range }

    let private namedType range name arguments =
        { Boundary = NamedTypeSyntax
          Name = Some(token range name)
          Arguments = arguments
          Associated = None
          FixedArray = None
          Range = range }

    let private parameterName =
        function
        | TypeParameterSyntax name
        | ConstParameterSyntax(name, _)
        | ConstructorParameterSyntax(name, _) -> name

    let private targetType range (target: TypeDeclarationSyntax) =
        let arguments =
            target.GenericParameters
            |> List.map (fun parameter ->
                { Tokens =
                    [ { parameterName parameter with
                          Range = range } ]
                  Range = range })

        namedType range target.Name.Value.Text arguments

    let private permissionConstraints range (target: TypeDeclarationSyntax) =
        target.GenericParameters
        |> List.choose (function
            | TypeParameterSyntax name ->
                Some
                    { Subject = namedType range name.Text []
                      Interfaces = [ namedType range "MustDrop" [] ]
                      Range = range }
            | _ -> None)

    let private fromConformance (tree: SyntaxTree) range target (case: CaseSyntax) =
        let payload = case.Payload.Head
        // Retain the already parsed payload token subtree, including nested brackets.
        let payloadTokens =
            tree.Lexemes
            |> Array.choose (function
                | Token value when
                    value.Range.Start >= payload.Range.Start
                    && TextRange.finish value.Range <= TextRange.finish payload.Range
                    ->
                    Some value
                | _ -> None)
            |> Array.toList

        let owner = targetType range target
        let value = NameExpression(token range "value")

        let constructor =
            CaseExpression(case.Name |> Option.map (fun name -> { name with Range = range }), range)

        let body =
            CallExpression(constructor, [ PassingExpression(Take, value, range) ], range)

        { GenericParameters = target.GenericParameters
          Target = owner
          Interface =
            namedType
                range
                "From"
                [ { Tokens = payloadTokens
                    Range = range } ]
          Constraints = target.Constraints @ permissionConstraints range target
          AssociatedTypes = []
          AssociatedConsts = []
          AssociatedRelations = []
          Methods =
            [ { Attributes = []
                Visibility = None
                Name = Some(token range "From")
                GenericParameters = []
                Receiver = None
                Parameters =
                  [ { Role = Ordinary
                      Mode = Take
                      Type = payload
                      Name = Some(token range "value")
                      Range = range } ]
                ReturnType = Some owner
                FailureType = None
                InferredFailure = None
                Execution = None
                Effects = []
                Constraints = []
                DeclarationOnly = false
                Body = [ ReturnStatement(Some body, range) ]
                Range = range } ]
          DeclarationOnly = false
          Range = range }

    let private memberValue range owner name =
        MemberExpression(owner, Some(token range name), range)

    let private callMember range owner name arguments =
        CallExpression(memberValue range owner name, arguments, range)

    let private value range name = NameExpression(token range name)

    let private caseValue range name =
        CaseExpression(Some(token range name), range)

    let private arm range pattern expression =
        { Pattern = pattern
          Condition = None
          Value = expression
          Range = range }

    let private casePattern range (case: CaseSyntax) prefix =
        let names = case.Payload |> List.mapi (fun index _ -> prefix + string index)

        CasePattern(
            None,
            case.Name |> Option.map (fun name -> { name with Range = range }),
            names |> List.map (fun name -> BindingPattern(token range name, false)),
            range
        ),
        (names |> List.map (value range))

    let private equality range pairs =
        pairs
        |> List.fold
            (fun result (left, right) ->
                BinaryExpression(result, And, BinaryExpression(left, EqualTo, right, range), range))
            (BooleanExpression(
                { token range "true" with
                    Kind = TrueKeyword },
                true
            ))

    let private ordering range pairs =
        // Each Compare is evaluated once. Only Equal evaluates the next field;
        // the selected non-equal Ordering is returned unchanged.
        pairs
        |> List.foldBack (fun (left, right) next ->
            let compared = callMember range left "Compare" [ right ]

            MatchExpression(
                compared,
                [ arm range (CasePattern(None, Some(token range "Equal"), [], range)) next
                  arm range (BindingPattern(token range "ordering", false)) (value range "ordering") ],
                range
            ))
        <| caseValue range "Equal"

    let private hashFields range state fields =
        fields
        |> List.fold (fun state field -> callMember range field "Hash" [ state ]) state

    let private structuralConformance
        (references: Dictionary<TypeSyntax, AuthenticatedTypeIdentity>)
        range
        (target: TypeDeclarationSyntax)
        selector
        =
        let owner = targetType range target
        let self, other = value range "self", value range "other"

        let referenced name identity =
            let syntax = namedType range name []
            references.Add(syntax, identity)
            syntax

        let resultType, parameters, methodName =
            match selector with
            | "Eq" ->
                namedType range "bool" [],
                [ { Role = Ordinary
                    Mode = Look
                    Type = owner
                    Name = Some(token range "other")
                    Range = range } ],
                "Equals"
            | "Hash" ->
                let state = referenced "HashState" HashStateType

                state,
                [ { Role = Ordinary
                    Mode = Look
                    Type = state
                    Name = Some(token range "state")
                    Range = range } ],
                "Hash"
            | "Ord" ->
                referenced "Ordering" OrderingType,
                [ { Role = Ordinary
                    Mode = Look
                    Type = owner
                    Name = Some(token range "other")
                    Range = range } ],
                "Compare"
            | _ -> invalidOp "unrecognized structural derive selector"

        let fields =
            target.Fields
            |> List.map (fun field ->
                memberValue range self field.Name.Value.Text, memberValue range other field.Name.Value.Text)

        // One `CaseTag<Name>: u32` constant per union case, its declaration index.
        let caseTags () =
            target.Cases
            |> List.mapi (fun index case ->
                ConstantStatement
                    { Visibility = None
                      Name = Some(token range ("CaseTag" + case.Name.Value.Text))
                      Type = Some(namedType range "u32" [])
                      Value =
                        IntegerExpression(
                            { token range (string index) with
                                Kind = Integer }
                        )
                      Range = range })

        let body, constants =
            if target.Kind = StructDeclaration then
                (match selector with
                 | "Eq" -> equality range fields
                 | "Hash" -> fields |> List.map fst |> hashFields range (value range "state")
                 | _ -> ordering range fields),
                []
            elif selector = "Hash" then
                let constants = caseTags ()

                let arms =
                    target.Cases
                    |> List.map (fun case ->
                        let pattern, fields = casePattern range case "payload"

                        let state =
                            callMember
                                range
                                (value range "state")
                                "Mix"
                                [ value range ("CaseTag" + case.Name.Value.Text) ]

                        arm range pattern (hashFields range state fields))

                MatchExpression(self, arms, range), constants
            else
                // Linear in the case count (FR1 S4): Eq compares the payloads of one same-case
                // pair and answers false for any other pair; Ord first orders the case tags
                // (declaration index), so its payload match meets only same-case pairs.
                let differentCase =
                    if target.Cases.Length < 2 then
                        []
                    elif selector = "Eq" then
                        [ arm
                              range
                              (WildcardPattern range)
                              (BooleanExpression(
                                  { token range "false" with
                                      Kind = FalseKeyword },
                                  false
                              )) ]
                    else
                        [ arm range (WildcardPattern range) (caseValue range "Equal") ]

                let arms =
                    target.Cases
                    |> List.map (fun case ->
                        let pattern, left = casePattern range case "left"
                        let otherPattern, right = casePattern range case "right"

                        let result =
                            if selector = "Eq" then
                                equality range (List.zip left right)
                            else
                                ordering range (List.zip left right)

                        arm
                            range
                            pattern
                            (MatchExpression(other, arm range otherPattern result :: differentCase, range)))

                let tagOf subject =
                    MatchExpression(
                        subject,
                        target.Cases
                        |> List.map (fun case ->
                            arm
                                range
                                (CasePattern(
                                    None,
                                    case.Name |> Option.map (fun name -> { name with Range = range }),
                                    case.Payload |> List.map (fun _ -> WildcardPattern range),
                                    range
                                ))
                                (value range ("CaseTag" + case.Name.Value.Text))),
                        range
                    )

                let tagOrder =
                    if selector = "Eq" || target.Cases.Length < 2 then
                        []
                    else
                        let tagType = Some(namedType range "u32" [])

                        let returnWhen operator result =
                            IfStatement(
                                BinaryExpression(value range "selfTag", operator, value range "otherTag", range),
                                [ ReturnStatement(Some(caseValue range result), range) ],
                                [],
                                false,
                                range
                            )

                        caseTags ()
                        @ [ BindingStatement(Immutable, Some(token range "selfTag"), tagType, tagOf self, range)
                            BindingStatement(Immutable, Some(token range "otherTag"), tagType, tagOf other, range)
                            returnWhen LessThan "Less"
                            returnWhen GreaterThan "Greater" ]

                MatchExpression(self, arms, range), tagOrder

        { GenericParameters = target.GenericParameters
          Target = owner
          Interface = namedType range selector []
          Constraints = target.Constraints @ permissionConstraints range target
          AssociatedTypes = []
          AssociatedConsts = []
          AssociatedRelations = []
          Methods =
            [ { Attributes = []
                Visibility = None
                Name = Some(token range methodName)
                GenericParameters = []
                Receiver = Some Look
                Parameters = parameters
                ReturnType = Some resultType
                FailureType = None
                InferredFailure = None
                Execution = None
                Effects = []
                Constraints = []
                DeclarationOnly = false
                Body =
                  match selector, target.Kind, target.Representation with
                  | "Ord", EnumDeclaration, Some representation ->
                      let converted operand =
                          callMember range (NameExpression representation.Name.Value) "From" [ operand ]

                      let left, right = converted self, converted other

                      [ IfStatement(
                            BinaryExpression(left, LessThan, right, range),
                            [ ReturnStatement(Some(caseValue range "Less"), range) ],
                            [],
                            false,
                            range
                        )
                        IfStatement(
                            BinaryExpression(left, GreaterThan, right, range),
                            [ ReturnStatement(Some(caseValue range "Greater"), range) ],
                            [],
                            false,
                            range
                        )
                        ReturnStatement(Some(caseValue range "Equal"), range) ]
                  | _ -> constants @ [ ReturnStatement(Some body, range) ]
                Range = range } ]
          DeclarationOnly = false
          Range = range }

    type Expansion =
        { Tree: SyntaxTree
          FromCases: Dictionary<ConformanceSyntax, string>
          Structural: Dictionary<ConformanceSyntax, TypeDeclarationSyntax * string>
          TypeReferences: Dictionary<TypeSyntax, AuthenticatedTypeIdentity>
          Requirements: Dictionary<ConformanceSyntax, SemanticGenericParameter list * SemanticConstraint list>
          Problems: Diagnostic list
          Fixes: CanonicalFixCandidate list }

    let expand (tree: SyntaxTree) =
        let declarations = ResizeArray<ConformanceSyntax>()
        let cases = Dictionary<ConformanceSyntax, string>(HashIdentity.Reference)

        let structural =
            Dictionary<ConformanceSyntax, TypeDeclarationSyntax * string>(HashIdentity.Reference)

        let references =
            Dictionary<TypeSyntax, AuthenticatedTypeIdentity>(HashIdentity.Reference)

        let problems = ResizeArray<Diagnostic>()
        let fixes = ResizeArray<CanonicalFixCandidate>()

        for target in (if tree.Diagnostics.IsEmpty then tree.Types else []) do
            for attribute in target.Attributes do
                if
                    attribute.Text.StartsWith("derive(", StringComparison.Ordinal)
                    && attribute.Text.EndsWith(')')
                then
                    let selectors =
                        attribute.Text.Substring(7, attribute.Text.Length - 8).Split(',')
                        |> Array.toList

                    let selected = HashSet<string>(StringComparer.Ordinal)

                    let removeVacuous removed message =
                        let remaining =
                            selectors |> List.filter (fun value -> not (Set.contains value removed))

                        let start =
                            tree.Lexemes
                            |> Array.choose (function
                                | Token value when value.Kind = At && value.Range.Start < attribute.Range.Start ->
                                    Some value.Range.Start
                                | _ -> None)
                            |> Array.last

                        fixes.Add
                            { Id = "CAN014"
                              Range = TextRange.create start (TextRange.finish attribute.Range - start)
                              Applicability = MachineApplicable
                              Replacement =
                                if remaining.IsEmpty then
                                    ""
                                else
                                    "@derive(" + String.concat ", " remaining + ")"
                              Message = message
                              Facts = [ "proof", "vacuous-derived-producer" ] }

                    for selector in selectors do
                        if not (selected.Add selector) then
                            problems.Add(
                                diagnostic "SEM381" tree attribute.Range $"duplicate derive selector '{selector}'"
                            )
                        elif
                            target.Kind = UnionDeclaration
                            && target.Cases.IsEmpty
                            && Set.contains selector (set [ "From"; "Eq"; "Hash"; "Ord" ])
                        then
                            problems.Add(
                                diagnostic
                                    "SEM382"
                                    tree
                                    attribute.Range
                                    $"derive '{selector}' is vacuous on a zero-case union"
                            )

                            removeVacuous
                                (set [ "From"; "Eq"; "Hash"; "Ord" ])
                                "remove vacuous zero-case union derive selectors"
                        elif selector = "From" && target.Kind = UnionDeclaration then
                            let eligible = target.Cases |> List.filter (fun case -> case.Payload.Length = 1)

                            if eligible.IsEmpty then
                                problems.Add(
                                    diagnostic
                                        "SEM382"
                                        tree
                                        attribute.Range
                                        "From derive has no eligible unary payload case"
                                )

                                removeVacuous (Set.singleton "From") "remove the vacuous From derive selector"
                            else
                                for case in eligible do
                                    let declaration = fromConformance tree attribute.Range target case
                                    declarations.Add declaration
                                    cases.Add(declaration, case.Name.Value.Text)
                        elif
                            (selector = "Eq" || selector = "Hash" || selector = "Ord")
                            && (target.Kind = StructDeclaration
                                || target.Kind = UnionDeclaration
                                || target.Kind = EnumDeclaration
                                || (target.Kind = FlagsEnumDeclaration && selector <> "Ord"))
                        then
                            let declaration = structuralConformance references attribute.Range target selector
                            declarations.Add declaration
                            structural.Add(declaration, (target, selector))
                        else
                            problems.Add(
                                diagnostic
                                    "SEM381"
                                    tree
                                    attribute.Range
                                    $"derive '{selector}' is not admitted for this target"
                            )
                elif attribute.Text = "derive" then
                    problems.Add(diagnostic "SEM381" tree attribute.Range "derive requires at least one selector")

        { Tree =
            { tree with
                Conformances = (declarations |> Seq.toList) @ tree.Conformances }
          FromCases = cases
          Structural = structural
          TypeReferences = references
          Requirements = Dictionary(HashIdentity.Reference)
          Problems = problems |> Seq.toList
          Fixes = fixes |> Seq.toList }

    // These equations reserve finite producers, never conformance evidence.
    // Their least fixed point contains only constraints on the target's own
    // binders. Recursive edges reuse a producer's current requirement set;
    // ordinary conformance admission and body checking prove the final output.
    type RequirementEquation =
        { Syntax: ConformanceSyntax
          Target: TypeId
          Parameters: SemanticGenericParameter list
          Interface: InterfaceId
          Operations: (string * SemanticConstraint) list }

    let synthesizeRequirements
        (checkWork: unit -> unit)
        (catalog: SemanticTypeCatalog.Catalog)
        (substitute: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (rules: TypeNormalization.ConformanceRule list)
        (equations: RequirementEquation list)
        (expansion: Expansion)
        =
        let requirements =
            Dictionary<ConformanceSyntax, SemanticConstraint list>(HashIdentity.Reference)

        for equation in equations do
            requirements.Add(equation.Syntax, [])

        let substituted bindings (constraint': SemanticConstraint) =
            { constraint' with
                Subject = substitute bindings constraint'.Subject
                Arguments = constraint'.Arguments |> List.map (substitute bindings) }

        let matching parameters head interfaceId arguments (requirement: SemanticConstraint) =
            TypeNormalization.matchPattern
                catalog
                head
                arguments
                interfaceId
                requirement.Subject
                requirement.Arguments
                requirement.InterfaceId
                parameters

        let problems = ResizeArray<ConformanceSyntax * string * SemanticConstraint>()
        let mutable changed = true

        while changed do
            checkWork ()
            changed <- false
            problems.Clear()

            for equation in equations do
                let own = equation.Parameters |> List.map _.TypeId |> Set.ofList

                let rec reduce visiting (requirement: SemanticConstraint) =
                    checkWork ()

                    if own.Contains requirement.Subject then
                        Some [ requirement ]
                    elif
                        BuiltinPredicateIdentity.tryInterface requirement.InterfaceId = Some
                            BuiltinPredicateIdentity.MustDrop
                    then
                        Some []
                    elif Set.contains requirement visiting then
                        None
                    else
                        let visiting = Set.add requirement visiting

                        let generated =
                            equations
                            |> List.choose (fun candidate ->
                                matching candidate.Parameters candidate.Target candidate.Interface [] requirement
                                |> Option.map (fun bindings ->
                                    requirements[candidate.Syntax] |> List.map (substituted bindings)))

                        let ordinary =
                            rules
                            |> List.choose (fun candidate ->
                                matching
                                    candidate.Parameters
                                    candidate.Target
                                    candidate.InterfaceId
                                    candidate.Arguments
                                    requirement
                                |> Option.map (fun bindings -> candidate, bindings))

                        let subsumes
                            (left: TypeNormalization.ConformanceRule, _)
                            (right: TypeNormalization.ConformanceRule, _)
                            =
                            TypeNormalization.matchPattern
                                catalog
                                left.Target
                                left.Arguments
                                left.InterfaceId
                                right.Target
                                right.Arguments
                                right.InterfaceId
                                left.Parameters
                            |> Option.isSome

                        let parents =
                            ordinary
                            |> List.map (fun ((rule, _) as candidate) ->
                                rule.ConformanceId,
                                (Specialization.immediateParents subsumes candidate ordinary
                                 |> List.filter (fun parent -> not (subsumes candidate parent))
                                 |> function
                                     | [ parent, _ ] -> Some parent.ConformanceId
                                     | _ -> None))
                            |> Map.ofList

                        let selected =
                            Specialization.selectMostSpecific
                                (fun id -> Map.find id parents)
                                (ordinary |> List.map (fun (rule, _) -> rule.ConformanceId))
                            |> Option.bind (fun id ->
                                ordinary |> List.tryFind (fun (rule, _) -> rule.ConformanceId = id))

                        let next =
                            match generated, selected with
                            | [ constraints ], None -> Some constraints
                            | [], Some(rule, bindings) -> Some(rule.Prerequisites |> List.map (substituted bindings))
                            | _ -> None

                        next
                        |> Option.bind (fun constraints ->
                            let reduced = constraints |> List.map (reduce visiting)

                            if reduced |> List.exists Option.isNone then
                                None
                            else
                                Some(reduced |> List.choose id |> List.concat |> List.distinct))

                let inferred = ResizeArray<SemanticConstraint>()

                for path, requirement in equation.Operations do
                    match reduce Set.empty requirement with
                    | Some constraints -> inferred.AddRange constraints
                    | None -> problems.Add(equation.Syntax, path, requirement)

                let next = inferred |> Seq.distinct |> Seq.sort |> Seq.toList

                if requirements[equation.Syntax] <> next then
                    requirements[equation.Syntax] <- next
                    changed <- true

        for equation in equations do
            expansion.Requirements[equation.Syntax] <- equation.Parameters, requirements[equation.Syntax]

        problems |> Seq.toList
