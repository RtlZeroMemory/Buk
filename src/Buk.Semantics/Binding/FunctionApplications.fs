// What this file is:
// FunctionApplications owns admitted function and interface application indexes.
// What it does:
// Prepares generic application facts and applied headers, matches owner arguments,
// and keeps growing draft collections with their corresponding identity indexes.
// Why and how:
// The driver proves constraints and resolves the applied signature before source
// publication. Imported drafts precede their applied-header demand. Interface
// requests allocate function then body through SemanticContext only on a miss.
// Consumers drain the growing collection by count/index before freezing results.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

module internal FunctionApplications =
    open BindingModel

    type State =
        private
            { Drafts: ResizeArray<FunctionApplicationDraft>
              Interfaces: ResizeArray<SemanticFunctionApplication>
              Headers: Dictionary<FunctionId * TypeId list, FunctionHeader>
              InterfaceIds: Dictionary<FunctionId * TypeId list, FunctionId> }

    let create () =
        { Drafts = ResizeArray<FunctionApplicationDraft>()
          Interfaces = ResizeArray<SemanticFunctionApplication>()
          Headers = Dictionary<FunctionId * TypeId list, FunctionHeader>()
          InterfaceIds = Dictionary<FunctionId * TypeId list, FunctionId>() }

    let tryHeader state key = state.Headers.TryGetValue key
    let addDraft state draft = state.Drafts.Add draft
    let addHeader state key header = state.Headers.Add(key, header)

    let addInterface state (application: SemanticFunctionApplication) =
        state.Interfaces.Add application
        state.InterfaceIds.Add((application.TemplateFunctionId, application.Arguments), application.FunctionId)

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

    let kindMismatch catalog (parameters: SemanticGenericParameter list) (arguments: TypeId list) =
        List.zip parameters arguments
        |> List.tryFind (fun (parameter, argument) ->
            let constructorArity =
                match SemanticTypeCatalog.tryConstructor catalog argument with
                | Some constructor -> Some constructor.HoleCount
                | _ -> None

            not (Hkt.accepts parameter.Kind constructorArity None))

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
    let prepareInterfaceApplication tree catalog (method': SemanticInterfaceMethod) (arguments: TypeId list) =
        let mismatch = kindMismatch catalog method'.GenericParameters arguments

        if method'.GenericParameters.Length <> arguments.Length then
            Error(
                diagnostic
                    "SEM076"
                    tree
                    (TextRange.create 0 0)
                    $"interface method '{method'.Name}' expects {method'.GenericParameters.Length} generic arguments, found {arguments.Length}"
            )
        elif mismatch.IsSome then
            Error(
                diagnostic
                    "SEM282"
                    tree
                    (TextRange.create 0 0)
                    $"generic argument kind does not match interface method '{method'.Name}'"
            )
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
