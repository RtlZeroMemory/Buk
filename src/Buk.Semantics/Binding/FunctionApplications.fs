// What this file is:
// FunctionApplications owns admitted function and interface application indexes.
// What it does:
// Admits generic argument facts, prepares applied headers, matches owner arguments,
// selects constraint diagnostics and keeps application drafts with their identity indexes.
// Collects ordered distinct template locals for specialization identity allocation, and
// keeps the demand chain of applications for the unbounded-instantiation rule (GR1).
// Why and how:
// The driver proves constraints and resolves the applied signature before source
// publication. Imported drafts precede their applied-header demand. Interface
// requests allocate function then body through SemanticContext only on a miss.
// Consumers drain the growing collection by count/index before freezing results.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal FunctionApplications =
    open BindingModel

    // A generic use site in a template body: an ordinary call's nested application, or
    // an interface call's slot on a subject written in the template's parameters.
    type GrowthSite =
        { Caller: FunctionId
          Target: FunctionId
          Subject: TypeId option }

    type State =
        private
            { Drafts: LayerList<FunctionApplicationDraft>
              Interfaces: LayerList<SemanticFunctionApplication>
              Headers: LayerMap<FunctionId * TypeId list, FunctionHeader>
              InterfaceIds: LayerMap<FunctionId * TypeId list, FunctionId>
              ExecutionCalls: LayerMap<FunctionId * ExecutionCall, FunctionId>
              Growth: InstantiationGrowth.Ledger<FunctionId, GrowthSite> }

    let create scope =
        { Drafts = LayerList(scope, ResizeArray<FunctionApplicationDraft>())
          Interfaces = LayerList(scope, ResizeArray<SemanticFunctionApplication>())
          Headers = LayerMap(scope, Dictionary<FunctionId * TypeId list, FunctionHeader>())
          InterfaceIds = LayerMap(scope, Dictionary<FunctionId * TypeId list, FunctionId>())
          ExecutionCalls = LayerMap(scope, Dictionary<FunctionId * ExecutionCall, FunctionId>())
          Growth = InstantiationGrowth.createIn scope }

    /// The worker-private application state (T5.2): forked stores, with each draft
    /// cloned so its mutable local-identity assignment is private scratch (the canonical
    /// assignment runs after the merge, in draft order).
    let fork (scope: LayerScope) (state: State) : State =
        let drafts = scope.Forked state.Drafts

        for index in 0 .. drafts.Count - 1 do
            let draft = drafts[index]
            drafts[index] <- { draft with LocalIds = draft.LocalIds }

        { Drafts = drafts
          Interfaces = scope.Forked state.Interfaces
          Headers = scope.Forked state.Headers
          InterfaceIds = scope.Forked state.InterfaceIds
          ExecutionCalls = scope.Forked state.ExecutionCalls
          Growth = InstantiationGrowth.fork scope state.Growth }

    let growth state = state.Growth

    // Declaration completion records the implementation it already selected.
    // Execution consumes these edges without performing another dispatch search.
    let recordExecutionCall state caller site target =
        state.ExecutionCalls[(caller, site)] <- target

    let executionCalls state =
        state.ExecutionCalls |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

    let tryHeader state key = state.Headers.TryGetValue key
    let addDraft state draft = state.Drafts.Add draft
    let addHeader state key header = state.Headers.Add(key, header)

    let addInterface state (application: SemanticFunctionApplication) =
        state.Interfaces.Add application
        state.InterfaceIds.Add((application.TemplateFunctionId, application.Arguments), application.FunctionId)

    let hasInterface state template arguments =
        state.InterfaceIds.ContainsKey((template, arguments))

    let requestInterface state template arguments context =
        match state.InterfaceIds.TryGetValue((template, arguments)) with
        | true, functionId -> functionId, context
        | _ ->
            let functionId, next = SemanticContext.addFunction context
            let bodyId, next = SemanticContext.addBody next

            addInterface
                state
                { FunctionId = functionId
                  BodyId = bodyId
                  TemplateFunctionId = template
                  Arguments = arguments
                  GenerativeDomain = None
                  LocalIds = []
                  Concrete = false }

            functionId, next

    let publishSource state (template: FunctionHeader) arguments functionId bodyId application =
        state.Drafts.Add
            { FunctionId = functionId
              BodyId = bodyId
              Template = template
              Arguments = arguments
              GenerativeDomain =
                template.GenerativeParameter
                |> Option.bind (fun parameter ->
                    template.GenericParameters
                    |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
                    |> Option.map (fun index -> arguments[index]))
              LocalIds = [] }

        state.Headers.Add((template.FunctionId, arguments), application)

    let drafts state =
        state.Drafts :> seq<FunctionApplicationDraft>

    let interfaces state =
        state.Interfaces :> seq<SemanticFunctionApplication>

    let headers state =
        state.Headers.Values :> seq<FunctionHeader>

    let count state = state.Drafts.Count
    let item state index = state.Drafts[index]

    let localIds (template: BoundFunction) =
        (template.Parameters |> List.map _.LocalId)
        @ (template.Body.Statements |> List.collect BoundFlow.applicationStatementLocals)
        |> List.distinct

    let kindMismatch catalog (parameters: SemanticGenericParameter list) (arguments: TypeId list) =
        if parameters.Length <> arguments.Length then
            None
        else
            List.zip parameters arguments
            |> List.tryFind (fun (parameter, argument) ->
                let constructorArity =
                    match SemanticTypeCatalog.tryConstructor catalog argument with
                    | Some constructor -> Some constructor.HoleCount
                    | _ -> None

                let constantType =
                    SemanticTypeCatalog.tryConstantArgument catalog argument
                    |> Option.map (fun argument -> argument.Term.ValueType)
                    |> Option.orElseWith (fun () ->
                        match SemanticTypeCatalog.tryParameter catalog argument with
                        | Some { Kind = ConstKind valueType } -> Some valueType
                        | _ -> None)

                not (Hkt.accepts parameter.Kind constructorArity constantType))

    // Owner inference only matches existing application facts. Repeated generic
    // occurrences must agree; the visited set bounds recursive expected shapes.
    let inferOwnerArguments
        builtins
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (candidate: FunctionHeader)
        actualOwner
        =
        let genericIds = candidate.GenericParameters |> List.map _.TypeId |> Set.ofList

        let rec infer visiting expected actual =
            if genericIds.Contains expected then
                Some [ expected, actual ]
            elif Set.contains expected visiting then
                Some []
            else
                match applications.TryGetValue expected, applications.TryGetValue actual with
                | (true, expectedApplication), (true, actualApplication) when
                    (SemanticTypeCatalog.templateId builtins expectedApplication.Template) = SemanticTypeCatalog.templateId
                        builtins
                        actualApplication.Template
                    && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                    ->
                    List.zip expectedApplication.Arguments actualApplication.Arguments
                    |> List.fold
                        (fun state (nestedExpected, nestedActual) ->
                            state
                            |> Option.bind (fun inferred ->
                                infer (Set.add expected visiting) nestedExpected nestedActual
                                |> Option.map ((@) inferred)))
                        (Some [])
                | _ when expected = actual -> Some []
                | _ -> None

        candidate.OwnerTypeId
        |> Option.bind (fun expectedOwner -> infer Set.empty expectedOwner actualOwner)
        |> Option.bind (fun inferred ->
            let grouped = inferred |> List.groupBy fst

            if
                grouped
                |> List.exists (snd >> List.map snd >> List.distinct >> List.length >> (<>) 1)
            then
                None
            else
                Some(candidate, grouped |> List.map (fun (key, values) -> key, snd values.Head) |> Map.ofList))

    // Preserve the existing pair traversal before the arity diagnostic; this
    // preparation does not introduce a new malformed-argument admission path.
    // `anchor` is the source use that requested the application; a request derived from an
    // instantiated template body has none and is reported at package level.
    let prepareInterfaceApplication
        tree
        catalog
        (anchor: TextRange option)
        (method': SemanticInterfaceMethod)
        (arguments: TypeId list)
        =
        let mismatch = kindMismatch catalog method'.GenericParameters arguments

        let problem id message =
            match anchor with
            | Some range -> diagnostic id tree range message
            | None -> packageDiagnostic id message

        if method'.GenericParameters.Length <> arguments.Length then
            Error(
                problem
                    "SEM076"
                    $"interface method '{method'.Name}' expects {method'.GenericParameters.Length} generic arguments, found {arguments.Length}"
            )
        elif mismatch.IsSome then
            Error(problem "SEM282" $"generic argument kind does not match interface method '{method'.Name}'")
        else
            let substitution =
                List.zip method'.GenericParameters arguments
                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                |> Map.ofList

            Ok substitution


    let appliedSubstitution (template: FunctionHeader) arguments =
        List.zip (template.GenericParameters |> List.map _.TypeId) arguments
        |> Map.ofList

    // The driver normalizes owner, constraints, parameters, result and failure in
    // order before handing back these facts. Other template metadata is retained.
    let finishAppliedHeader
        (template: FunctionHeader)
        functionId
        bodyId
        ownerType
        constraints
        parameterTypes
        resultType
        failureType
        =
        { template with
            FunctionId = functionId
            BodyId = bodyId
            GenericParameters = []
            GenerativeParameter = None
            OwnerTypeId = ownerType
            Constraints = constraints
            ParameterTypes = parameterTypes
            ResultType = resultType
            FailureType = failureType }

    let allowsAllocatorArgument (template: FunctionHeader) (parameter: SemanticGenericParameter) =
        (template.Constraints
         |> List.exists (fun constraint' ->
             constraint'.Subject = parameter.TypeId
             && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
             && constraint'.Arguments.IsEmpty))
        && (List.zip template.ParameterTypes template.ParameterRoles
            |> List.exists (fun (typeId, role) -> typeId = parameter.TypeId && role = StorageDestination))

    // Actual call values carry payload ownership evidence that a callable TypeId
    // alone cannot express. Only the original parameter slot selects a payload.
    let defaultNoopPayloadEvidence
        (template: FunctionHeader)
        (evidence: BoundExpression list option)
        (constraint': SemanticConstraint)
        =
        match constraint'.Arguments, evidence with
        | [ payloadTemplate ], Some values ->
            values
            |> List.choose (fun value ->
                match value.Kind with
                | BoundPass(index, _, _, _, payload) when
                    index < template.ParameterTypes.Length
                    && template.ParameterTypes[index] = payloadTemplate
                    ->
                    Some payload
                | _ -> None)
        | _ -> []

    // Kind classification and allocator completion are performed before this
    // diagnostic selection. Do not move the allocator demands behind kind failure:
    // their existing order also owns malformed-arity behavior and dependency errors.
    let kindProblem tree catalog (template: FunctionHeader) mismatch =
        mismatch
        |> Option.map (fun ((parameter: SemanticGenericParameter), argument) ->
            let actual =
                match SemanticTypeCatalog.tryConstructor catalog argument with
                | Some constructor -> $"constructor arity {constructor.HoleCount}"
                | _ -> "concrete type"

            diagnostic
                "SEM282"
                tree
                template.Syntax.Range
                $"generic parameter '{parameter.Name}' expects {parameter.Kind}, found {actual}")

    // Called only after kind admission and the live allocator scan. Capability
    // rejection precedes substitution and allocates no identities.
    let prepareSourceArguments tree (template: FunctionHeader) arguments hasAllocator allocatorArgumentsAdmitted =
        if hasAllocator && not allocatorArgumentsAdmitted then
            Error(
                diagnostic "SEM148" tree template.Syntax.Range "Allocator cannot be used as a generic function argument"
            )
        else
            Ok(appliedSubstitution template arguments)

    // Read the current interface map only for Unit, after the driver's ordered
    // substitution demand. Default witness construction stays in that driver.
    let isDefaultNoopSubject interfaces (builtins: BuiltinTypes) subject interfaceId =
        subject = builtins.Unit
        && (InterfaceBinding.definitions interfaces
            |> Map.tryFind interfaceId
            |> Option.exists _.DefaultNoop)

    let missingDefaultNoopProblem tree (template: FunctionHeader) =
        diagnostic
            "SEM144"
            tree
            template.Syntax.Range
            "missing lexical using argument: @default_noop is unavailable for an ownership-bearing payload"

    // `useRange` is the call that requested the application; a declaration-level request
    // reports at the template.
    let constraintProblem
        tree
        (template: FunctionHeader)
        (useRange: TextRange option)
        interfaces
        interfaceId
        defaultNoopMissing
        (requirement: string)
        =
        if defaultNoopMissing then
            missingDefaultNoopProblem tree template
        else
            let constraint' =
                match BuiltinPredicateIdentity.tryInterface interfaceId with
                | Some predicate ->
                    $"the structural bound '{BuiltinPredicateIdentity.name predicate}' of '{template.Name}'"
                | None ->
                    InterfaceBinding.tryName interfaces interfaceId
                    |> Option.map (fun name -> $"interface constraint '{name}'")
                    |> Option.defaultValue "an interface constraint"

            let problem =
                diagnostic
                    "SEM095"
                    tree
                    (useRange |> Option.defaultValue template.Syntax.Range)
                    (if template.IsCleanup then
                         $"implicit cleanup '{template.Name}' cannot be instantiated: type argument does not satisfy {constraint'}"
                     else
                         $"type argument does not satisfy {constraint'}: '{template.Name}' requires {requirement}")

            { problem with
                Related =
                    if
                        template.IsCleanup
                        && useRange.IsSome
                        && not (SyntheticOrigin.isSynthetic template.Syntax.Range)
                    then
                        [ { Span = template.Syntax.Range
                            Label = "the exact cleanup and its requirement are declared here" } ]
                    else
                        [] }

    // A type argument with a cleanup obligation for a parameter without the MustDrop
    // permission (decision BF-G3), reported at the call like an unsatisfied bound.
    let unpermittedObligationProblem
        tree
        (template: FunctionHeader)
        (useRange: TextRange option)
        (parameter: SemanticGenericParameter)
        (argumentName: string)
        =
        let problem =
            diagnostic
                "SEM095"
                tree
                (useRange |> Option.defaultValue template.Syntax.Range)
                $"type argument '{argumentName}' for '{parameter.Name}' of '{template.Name}' carries a cleanup obligation; the parameter needs 'requires {parameter.Name}: MustDrop'"

        { problem with
            Related =
                if useRange.IsSome && not (SyntheticOrigin.isSynthetic template.Syntax.Range) then
                    [ { Span = template.Syntax.Range
                        Label = "the generic permission is declared here" } ]
                else
                    []
            Notes =
                [ "MustDrop permits obligation-bearing type arguments; it does not prove an exact @cleanup. The generic body must transfer or explicitly discharge each obligation on every exit." ] }

    // A type argument whose conformance to `interfaceName` binds a parameter without the
    // MustDrop permission to a type with a cleanup obligation (decision BF-G3): the
    // conformance's methods may discard it, so the call that chooses the types is rejected.
    // The conformance is named by its conforming type, since an imported conformance keeps
    // no source names for its parameters.
    let unpermittedConformanceObligationProblem
        tree
        (template: FunctionHeader)
        (useRange: TextRange option)
        (interfaceName: string)
        (conformingName: string)
        (argumentName: string)
        =
        diagnostic
            "SEM095"
            tree
            (useRange |> Option.defaultValue template.Syntax.Range)
            $"'{conformingName}' conforms to '{interfaceName}' (required by '{template.Name}') by a generic conformance whose parameter bound to '{argumentName}' lacks the MustDrop permission, but '{argumentName}' carries a cleanup obligation that the conformance's methods may discard"

    // Nominal evidence is computed before the allocator demand in the driver.
    // Explicit lexical evidence is scanned only when both prior routes fail.
    let constraintSatisfied availableConstraints subject interfaceId arguments allocatorSatisfied nominallySatisfied =
        allocatorSatisfied
        || nominallySatisfied
        || (availableConstraints
            |> Seq.exists (fun (available: SemanticConstraint) ->
                available.Subject = subject
                && available.InterfaceId = interfaceId
                && available.Arguments = arguments))

    // The driver has already allocated and normalized this candidate and checked
    // its live scoped result. Rejection does not publish; success uses the single
    // source-application store and preserves draft-before-header insertion.
    let finishSourceApplication
        tree
        state
        (template: FunctionHeader)
        arguments
        functionId
        bodyId
        application
        scopedResultEscapes
        =
        if scopedResultEscapes then
            Error(
                diagnostic "SEM299" tree template.Syntax.Range "scoped callable cannot escape through a function result"
            )
        else
            publishSource state template arguments functionId bodyId application
            Ok application
