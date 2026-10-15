// What this file is:
// ConformanceDeclarations owns source conformance completion and publication state.
// What it does:
// Prepares target/method facts and validates parent selection with ordered diagnostics; caches syntax-
// identity results, and tracks active demands, drafts, selected parents, defaults and
// the conformances fulfillment has completed (each exactly once).
// Why and how:
// Syntax keys retain reference identity. Draft publication precedes rule registration
// and method-header publication; result caching follows both. The driver resolves
// dependencies and leaves active membership in finally. Parent and default updates
// retain their original phase and ordering, without a resolver callback.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal ConformanceDeclarations =
    open BindingModel

    type State =
        private
            { Drafts: LayerList<ConformanceDraft>
              Results: LayerMap<ConformanceSyntax, Result<ConformanceDraft, Diagnostic list>>
              Active: HashSet<ConformanceSyntax>
              DefaultKeys: LayerSet<InterfaceId * TypeId list>
              Defaults: LayerMap<ConformanceId, SemanticInterfaceMethod * TypeId>
              Parents: LayerMap<ConformanceId, ConformanceId option>
              Completed: LayerMap<ConformanceId, SemanticConformance>
              Fulfilled: LayerSet<ConformanceId>
              DefaultBindings: LayerMap<ConformanceId, SemanticInterfaceMethod * FunctionId> }

    let create scope =
        { Drafts = LayerList(scope, ResizeArray<ConformanceDraft>())
          Results =
            LayerMap(
                scope,
                Dictionary<ConformanceSyntax, Result<ConformanceDraft, Diagnostic list>>(HashIdentity.Reference)
            )
          Active = HashSet<ConformanceSyntax>(HashIdentity.Reference)
          DefaultKeys = LayerSet(scope, HashSet<InterfaceId * TypeId list>())
          Defaults = LayerMap(scope, Dictionary<ConformanceId, SemanticInterfaceMethod * TypeId>())
          Parents = LayerMap(scope, Dictionary<ConformanceId, ConformanceId option>())
          Completed = LayerMap(scope, Dictionary<ConformanceId, SemanticConformance>())
          Fulfilled = LayerSet(scope, HashSet<ConformanceId>())
          DefaultBindings = LayerMap(scope, Dictionary<ConformanceId, SemanticInterfaceMethod * FunctionId>()) }

    /// The worker-private conformance-declaration state (T5.2): forked stores and a
    /// copied active set (drafts are immutable records and are shared as values).
    let fork (scope: LayerScope) (state: State) : State =
        { Drafts = scope.Forked state.Drafts
          Results = scope.Forked state.Results
          Active = HashSet(state.Active, HashIdentity.Reference)
          DefaultKeys = scope.Forked state.DefaultKeys
          Defaults = scope.Forked state.Defaults
          Parents = scope.Forked state.Parents
          Completed = scope.Forked state.Completed
          Fulfilled = scope.Forked state.Fulfilled
          DefaultBindings = scope.Forked state.DefaultBindings }

    let registerDraft state normalization (draft: ConformanceDraft) =
        state.Drafts.Add draft

        TypeNormalization.registerRule
            normalization
            TypeNormalization.DeclaredRule
            { ConformanceId = draft.ConformanceId
              Parent = None
              Parameters = draft.Parameters
              Target = draft.TargetTypeId
              InterfaceId = draft.Interface.InterfaceId
              Arguments = draft.InterfaceArguments
              Prerequisites = draft.Constraints
              AssociatedTypes = None }

    let beginCompletion state tree (syntax: ConformanceSyntax) =
        match state.Results.TryGetValue syntax with
        | true, result -> Some result
        | _ when state.Active.Contains syntax ->
            Some(Error [ diagnostic "SEM325" tree syntax.Range "cyclic conformance completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error [ diagnostic "SEM324" tree syntax.Range "conformance completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add syntax |> ignore
            None

    let finishCompletion state syntax result =
        state.Results.Add(syntax, result)
        result

    let leaveCompletion state syntax = state.Active.Remove syntax |> ignore
    let hasDefault state key = state.DefaultKeys.Contains key

    let registerDefault state key conformanceId method' payload =
        state.Defaults.Add(conformanceId, (method', payload))
        state.DefaultKeys.Add key |> ignore

    let setParent state normalization childId parent =
        state.Parents[childId] <- parent
        TypeNormalization.setParent normalization childId parent

    let tryParent state conformanceId = state.Parents.TryGetValue conformanceId
    let drafts state = state.Drafts :> seq<ConformanceDraft>

    let completed state =
        state.Completed.Values :> seq<SemanticConformance>

    let tryCompleted state conformanceId =
        match state.Completed.TryGetValue conformanceId with
        | true, conformance -> Some conformance
        | _ -> None

    // Synthesized finite-scalar conformances publish a provisional record at
    // declaration; fulfillment replaces it.
    let publishCompleted state (conformance: SemanticConformance) =
        state.Completed[conformance.ConformanceId] <- conformance

    let isFulfilled state conformanceId = state.Fulfilled.Contains conformanceId

    // Fulfillment runs once per conformance, so its diagnostics are reported once.
    let publishFulfilled state (conformance: SemanticConformance) =
        if not (state.Fulfilled.Add conformance.ConformanceId) then
            invalidOp $"conformance {conformance.ConformanceId} was fulfilled twice"

        state.Completed[conformance.ConformanceId] <- conformance

    let defaults state =
        state.Defaults :> seq<KeyValuePair<ConformanceId, SemanticInterfaceMethod * TypeId>>

    // Admit conformance parameters before target/interface demands. Rejected names
    // consume no identity; accepted parameters enter the shared catalog in order.
    let prepareParameters (builtins: BuiltinTypes) tree catalog (syntax: ConformanceSyntax) context =
        let mutable currentContext = context
        let problems = ResizeArray<Diagnostic>()
        let parameters = ResizeArray<SemanticGenericParameter>()
        let names = HashSet<string>(StringComparer.Ordinal)

        for parameter in syntax.GenericParameters do
            match parameter with
            | ConstParameterSyntax(token, annotation) when
                (constantParameterKind builtins annotation |> Option.isSome)
                && token.Text <> "Self"
                && not (reservedTypeName token.Text)
                && not (reservedCapabilityWitnessName token.Text)
                && names.Add token.Text
                ->
                let typeId, next = SemanticContext.addType currentContext
                currentContext <- next

                parameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = (constantParameterKind builtins annotation).Value }
            | ConstParameterSyntax(token, _) ->
                problems.Add(
                    diagnostic
                        "SEM081"
                        tree
                        token.Range
                        "const generic parameters require the admitted usize const domain"
                )
            | ConstructorParameterSyntax(token, _) when
                reservedCapabilityWitnessName token.Text || not (names.Add token.Text)
                ->
                problems.Add(
                    diagnostic "SEM077" tree token.Range $"invalid or duplicate constructor parameter '{token.Text}'"
                )
            | ConstructorParameterSyntax(token, arity) ->
                let typeId, next = SemanticContext.addType currentContext
                currentContext <- next

                parameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = ConstructorKind arity }
            | TypeParameterSyntax token when reservedCapabilityWitnessName token.Text || not (names.Add token.Text) ->
                problems.Add(diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'")
            | TypeParameterSyntax token ->
                let typeId, next = SemanticContext.addType currentContext
                currentContext <- next

                parameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = ConcreteTypeKind }

        let parameters = parameters |> Seq.toList

        parameters
        |> List.iter (fun parameter -> SemanticTypeCatalog.registerParameter catalog parameter)

        let substitution =
            parameters
            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
            |> Map.ofList

        parameters, substitution, (names |> Seq.toList), currentContext, problems |> Seq.toList

    // One source conformance accumulates nonfatal admission problems and method
    // headers across dependency demands. Failed constraints still permit method
    // preparation; final publication alone checks the combined diagnostic list.
    type DeclarationDraft =
        private
            { Tree: SyntaxTree
              Syntax: ConformanceSyntax
              Parameters: SemanticGenericParameter list
              Names: string list
              Substitution: Map<string, TypeId>
              Problems: ResizeArray<Diagnostic>
              Headers: ResizeArray<FunctionHeader>
              mutable Completed: ConformanceDraft option }

    let prepareDeclaration (builtins: BuiltinTypes) tree catalog syntax context =
        let parameters, substitution, names, next, problems =
            prepareParameters builtins tree catalog syntax context

        { Tree = tree
          Syntax = syntax
          Parameters = parameters
          Names = names
          Substitution = substitution
          Problems = ResizeArray(problems)
          Headers = ResizeArray()
          Completed = None },
        next

    let substitution draft = draft.Substitution
    let parameters draft = draft.Parameters
    let addProblem draft problem = draft.Problems.Add problem

    let prepareTarget
        draft
        (builtins: BuiltinTypes)
        catalog
        (interfaces: Map<InterfaceId, SemanticInterface<AssociatedConstantDefault>>)
        targetTypeId
        (interface': InterfaceReference)
        context
        =
        let tree, syntax, problems = draft.Tree, draft.Syntax, draft.Problems

        if
            targetTypeId = builtins.Unit
            && (interfaces |> Map.tryFind interface'.InterfaceId |> Option.exists _.DefaultNoop)
        then
            problems.Add(
                diagnostic
                    "SEM315"
                    tree
                    syntax.Range
                    "Unit conformance to @default_noop is compiler-owned; declare a distinct provider type"
            )

        let targetConstructorArity =
            match SemanticTypeCatalog.tryConstructor catalog targetTypeId with
            | Some constructor -> Some constructor.HoleCount
            | _ -> None

        if not (Hkt.accepts interface'.SelfKind targetConstructorArity None) then
            problems.Add(
                diagnostic
                    "SEM285"
                    tree
                    syntax.Target.Range
                    $"conformance target kind does not match interface '{interface'.Name}'"
            )

        let conformanceId, next = SemanticContext.addConformance context


        conformanceId, next

    let completeTarget
        draft
        catalog
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        conformanceId
        targetTypeId
        interface'
        interfaceArguments
        (resolved: Result<SemanticConstraint list, Diagnostic>)
        =
        let tree, syntax, problems = draft.Tree, draft.Syntax, draft.Problems
        let parameters = draft.Parameters

        let constraints =
            match resolved with
            | Error problem ->
                problems.Add problem
                []
            | Ok values -> values

        if
            not constraints.IsEmpty
            && (not (
                    applications.ContainsKey targetTypeId
                    || (SemanticTypeCatalog.tryConstructor catalog targetTypeId |> Option.isSome)
                )
                || constraints
                   |> List.exists (fun value ->
                       not (parameters |> List.exists (fun parameter -> parameter.TypeId = value.Subject))))
        then
            problems.Add(
                diagnostic
                    "SEM113"
                    tree
                    syntax.Range
                    "conformance prerequisites require a generic head and direct type-parameter subjects"
            )

        draft.Completed <-
            Some
                { ConformanceId = conformanceId
                  Syntax = syntax
                  TargetTypeId = targetTypeId
                  Interface = interface'
                  InterfaceArguments = interfaceArguments
                  Parameters = parameters
                  Constraints = constraints }

        constraints

    let prepareMethod
        (builtins: BuiltinTypes)
        draft
        catalog
        conformanceSubstitution
        (methodSyntax: FunctionSyntax)
        context
        =
        let tree, problems, names = draft.Tree, draft.Problems, draft.Names
        let parameters = draft.Parameters
        let mutable context = context
        let methodParameters = ResizeArray<SemanticGenericParameter>()
        let methodNames = HashSet<string>(names, StringComparer.Ordinal)

        for parameter in methodSyntax.GenericParameters do
            match parameter with
            | ConstParameterSyntax(token, annotation) when
                (constantParameterKind builtins annotation |> Option.isSome)
                && token.Text <> "Self"
                && not (reservedTypeName token.Text)
                && not (reservedCapabilityWitnessName token.Text)
                && methodNames.Add token.Text
                ->
                let typeId, next = SemanticContext.addType context
                context <- next

                methodParameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = (constantParameterKind builtins annotation).Value }
            | ConstParameterSyntax(token, _) ->
                problems.Add(
                    diagnostic
                        "SEM081"
                        tree
                        token.Range
                        "const generic parameters require the admitted usize const domain"
                )
            | ConstructorParameterSyntax(token, _) when
                reservedCapabilityWitnessName token.Text || not (methodNames.Add token.Text)
                ->
                problems.Add(
                    diagnostic "SEM077" tree token.Range $"invalid or duplicate constructor parameter '{token.Text}'"
                )
            | ConstructorParameterSyntax(token, arity) ->
                let typeId, next = SemanticContext.addType context
                context <- next

                methodParameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = ConstructorKind arity }
            | TypeParameterSyntax token when
                reservedCapabilityWitnessName token.Text || not (methodNames.Add token.Text)
                ->
                problems.Add(diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'")
            | TypeParameterSyntax token ->
                let typeId, next = SemanticContext.addType context
                context <- next

                methodParameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = ConcreteTypeKind }

        let allParameters = parameters @ (methodParameters |> Seq.toList)

        allParameters
        |> List.iter (fun parameter -> SemanticTypeCatalog.registerParameter catalog parameter)

        let methodSubstitution =
            methodParameters
            |> Seq.fold (fun state parameter -> Map.add parameter.Name parameter.TypeId state) conformanceSubstitution

        allParameters, methodSubstitution, context

    let addHeader draft header = draft.Headers.Add header

    let finishDeclaration draft dependencyProblems =
        draft.Problems.AddRange dependencyProblems

        match draft.Completed with
        | Some completed when draft.Problems.Count = 0 -> Ok(completed, draft.Headers |> Seq.toList)
        | _ when draft.Problems.Count > 0 -> Error(draft.Problems |> Seq.toList)
        | _ -> invalidOp "conformance binding omitted its result and diagnostics"

    // Value-specific payload admission stays with the driver before this cache
    // check. No declaration demand occurs between allocation and publication.
    let admitDefault
        state
        normalization
        (builtins: BuiltinTypes)
        (interfaces: Map<InterfaceId, SemanticInterface<AssociatedConstantDefault>>)
        (importedConformances: SemanticConformance list)
        interfaceId
        (arguments: TypeId list)
        payloadAdmitted
        context
        =
        let key = interfaceId, arguments
        // Validate value-specific evidence before consulting the conformance cache:
        // one capture-free closure must never authorize a later closure of the same
        // callable contract whose environment owns cleanup obligations.
        if not payloadAdmitted then
            false, context
        elif hasDefault state key then
            true, context
        else
            match Map.tryFind interfaceId interfaces with
            | Some interface' when
                interface'.DefaultNoop
                && arguments.Length = 1
                && not (
                    Seq.append
                        ((drafts state)
                         |> Seq.map (fun value ->
                             value.TargetTypeId, value.Interface.InterfaceId, value.InterfaceArguments))
                        (importedConformances
                         |> Seq.map (fun value -> value.TargetTypeId, value.InterfaceId, value.InterfaceArguments))
                    |> Seq.exists (fun (target, candidateInterface, candidateArguments) ->
                        target = builtins.Unit
                        && candidateInterface = interfaceId
                        && candidateArguments = arguments)
                )
                ->
                let conformanceId, next = SemanticContext.addConformance context
                let origin = SyntheticOrigin.range

                let token text =
                    { Kind = Identifier
                      Text = text
                      Range = origin }

                let typeSyntax text =
                    { Boundary = NamedTypeSyntax
                      Name = Some(token text)
                      Arguments = []
                      Associated = None
                      FixedArray = None
                      Range = origin }

                let draft =
                    { ConformanceId = conformanceId
                      Syntax =
                        { GenericParameters = []
                          Target = typeSyntax "Unit"
                          Interface = typeSyntax interface'.Name
                          Constraints = []
                          AssociatedTypes = []
                          AssociatedConsts = []
                          AssociatedRelations = []
                          Methods = []
                          DeclarationOnly = false
                          Range = origin }
                      TargetTypeId = builtins.Unit
                      Interface =
                        { InterfaceId = interface'.InterfaceId
                          SelfTypeId = interface'.SelfTypeId
                          SelfKind = interface'.SelfKind
                          Name = interface'.Name
                          Parameters = interface'.Parameters
                          Origin = origin }
                      InterfaceArguments = arguments
                      Constraints = []
                      Parameters = [] }

                registerDraft state normalization draft

                registerDefault state key conformanceId interface'.Methods.Head arguments.Head

                true, next
            | _ -> false, context

    let registerDefaultBinding state conformanceId method' functionId =
        state.DefaultBindings.Add(conformanceId, (method', functionId))

    let tryDefaultBinding state conformanceId =
        state.DefaultBindings.TryGetValue conformanceId

    // Candidate order is imported then declared. Diagnose identical heads before
    // ambiguous parents; a forbidden imported parent is still recorded, matching
    // the existing failed-module state. Matching makes no declaration demand, so
    // diagnostics can be returned together after ordered parent publication.
    let validateParents
        state
        normalization
        catalog
        (importedConformances: SemanticConformance list)
        tree
        (derivedFromCases: IReadOnlyDictionary<ConformanceSyntax, string>)
        =
        let errors = ResizeArray<Diagnostic>()

        let candidates =
            [ yield!
                  importedConformances
                  |> List.map (fun conformance ->
                      conformance.ConformanceId,
                      conformance.Parameters,
                      conformance.TargetTypeId,
                      conformance.InterfaceArguments,
                      conformance.InterfaceId,
                      true,
                      SyntheticOrigin.range)
              yield!
                  (drafts state)
                  |> Seq.map (fun conformance ->
                      conformance.ConformanceId,
                      conformance.Parameters,
                      conformance.TargetTypeId,
                      conformance.InterfaceArguments,
                      conformance.Interface.InterfaceId,
                      false,
                      conformance.Syntax.Range) ]

        let subsumes
            (_, parameters, target, arguments, interfaceId, _, _)
            (_, _, childTarget, childArguments, childInterface, _, _)
            =
            TypeNormalization.matchPattern
                catalog
                target
                arguments
                interfaceId
                childTarget
                childArguments
                childInterface
                parameters
            |> Option.isSome

        // Each overlapping pair of derived From cases is one error naming both (FR1 S8),
        // reported at the first of the two in declaration order.
        let reportedDerivedPairs = HashSet<Set<ConformanceId>>()

        for child in candidates |> List.filter (fun (_, _, _, _, _, imported, _) -> not imported) do
            let childId, childParameters, childTarget, childArguments, childInterface, _, childRange =
                child

            let overlapping =
                candidates
                |> List.filter (fun candidate ->
                    let candidateId, parameters, target, arguments, interfaceId, _, _ = candidate

                    candidateId <> childId
                    && TypeNormalization.headsOverlap
                        catalog
                        parameters
                        target
                        arguments
                        interfaceId
                        childParameters
                        childTarget
                        childArguments
                        childInterface)

            let identical =
                overlapping
                |> List.filter (fun candidate -> subsumes candidate child && subsumes child candidate)

            let ambiguous =
                overlapping
                |> List.filter (fun candidate -> not (subsumes candidate child || subsumes child candidate))

            let parents =
                Specialization.immediateParents
                    subsumes
                    child
                    (overlapping
                     |> List.filter (fun parent -> subsumes parent child && not (subsumes child parent)))

            let derivedCase conformanceId =
                drafts state
                |> Seq.tryFind (fun draft -> draft.ConformanceId = conformanceId)
                |> Option.bind (fun draft ->
                    match derivedFromCases.TryGetValue draft.Syntax with
                    | true, name -> Some name
                    | _ -> None)

            let conflictingDerived =
                match derivedCase childId with
                | None -> []
                | Some childCase ->
                    overlapping
                    |> List.choose (fun (parentId, _, _, _, _, _, _) ->
                        derivedCase parentId
                        |> Option.map (fun parentCase -> parentId, childCase, parentCase))

            if not conflictingDerived.IsEmpty then
                for parentId, childCase, parentCase in conflictingDerived do
                    if reportedDerivedPairs.Add(set [ childId; parentId ]) then
                        errors.Add(
                            diagnostic
                                "SEM383"
                                tree
                                childRange
                                $"From derive cases '{childCase}' and '{parentCase}' have overlapping payload types"
                        )
            elif not identical.IsEmpty then
                errors.Add(
                    diagnostic "SEM293" tree childRange "specialization must be strictly more specific than its parent"
                )
            elif not ambiguous.IsEmpty || parents.Length > 1 then
                errors.Add(diagnostic "SEM294" tree childRange "specialization has ambiguous overlapping parents")
            else
                match parents with
                | [ parent ] ->
                    let parentId, _, _, _, _, imported, _ = parent

                    if imported then
                        errors.Add(
                            diagnostic
                                "SEM295"
                                tree
                                childRange
                                "only the defining module may publish a child specialization"
                        )

                    setParent state normalization childId (Some parentId)
                | [] -> setParent state normalization childId None
                | _ -> ()

        errors |> Seq.toList
