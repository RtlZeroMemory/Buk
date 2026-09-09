// What this file is:
// MemberBinding selects members from admitted signature and conformance facts.
// What it does:
// Resolves direct failure conversions, cleanup candidates and selected generic
// owner members; builds the lazy caller's completed owned-header index and checks
// opaque/erased packing around driver-owned declaration and resource demands.
// Why and how:
// Selection reads the existing owner stores without completing declarations.
// Explicit conformance methods suppress inherent fallback before contract checks;
// local then imported candidates retain their order and share one identity deduplication.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal MemberBinding =
    open BindingModel

    let resolveFailureConversion
        (interfaces: InterfaceBinding.State)
        (conformances: ConformanceDeclarations.State)
        (headers: seq<FunctionHeader>)
        (importedConformances: SemanticConformance list)
        (importedFunctions: ImportedFunction list)
        authenticatedProtocols
        tree
        source
        target
        range
        =
        if source = target then
            Ok BoundFailureIdentity
        else
            let fromInterfaceId = Map.tryFind FromProtocol authenticatedProtocols

            let fromMethodId =
                fromInterfaceId
                |> Option.bind (fun interfaceId ->
                    Map.tryFind interfaceId (InterfaceBinding.definitions interfaces)
                    |> Option.bind (fun interface' ->
                        match interface'.Methods with
                        | [ method' ] -> Some method'.FunctionId
                        | _ -> None))

            let fromMethodName =
                fromInterfaceId
                |> Option.bind (fun interfaceId ->
                    Map.tryFind interfaceId (InterfaceBinding.definitions interfaces)
                    |> Option.bind (fun interface' ->
                        match interface'.Methods with
                        | [ method' ] -> Some method'.Name
                        | _ -> None))

            let localCandidates =
                (ConformanceDeclarations.drafts conformances)
                |> Seq.filter (fun conformance ->
                    conformance.TargetTypeId = target
                    && fromInterfaceId = Some conformance.Interface.InterfaceId
                    && conformance.InterfaceArguments = [ source ])
                |> Seq.collect (fun conformance ->
                    let explicit =
                        headers
                        |> Seq.filter (fun candidate ->
                            candidate.ConformanceId = Some conformance.ConformanceId
                            && fromMethodName = Some candidate.Name)
                        |> Seq.toList

                    (if explicit.IsEmpty then
                         headers
                         |> Seq.filter (fun candidate ->
                             candidate.ConformanceId.IsNone
                             && candidate.OwnerTypeId = Some target
                             && fromMethodName = Some candidate.Name)
                     else
                         explicit)
                    |> Seq.filter (fun candidate ->
                        candidate.GenericParameters.IsEmpty
                        && candidate.Constraints.IsEmpty
                        && candidate.ParameterModes = [ Look ]
                        && candidate.ParameterTypes = [ source ]
                        && candidate.ResultType = target
                        && candidate.FailureType.IsNone))
                |> Seq.map _.FunctionId

            let importedCandidates =
                importedConformances
                |> Seq.filter (fun (conformance: SemanticConformance) ->
                    conformance.TargetTypeId = target
                    && conformance.InterfaceArguments = [ source ]
                    && fromInterfaceId = Some conformance.InterfaceId)
                |> Seq.collect (fun conformance ->
                    conformance.MethodBindings
                    |> Seq.choose (fun (methodId, implementationId) ->
                        if fromMethodId = Some methodId then
                            Some implementationId
                        else
                            None))
                |> Seq.filter (fun functionId ->
                    importedFunctions
                    |> List.exists (fun candidate ->
                        candidate.FunctionId = functionId
                        && candidate.ParameterModes = [ Look ]
                        && candidate.ParameterTypes = [ source ]
                        && candidate.ResultType = target
                        && candidate.FailureType.IsNone))

            let candidates =
                Seq.append localCandidates importedCandidates |> Seq.distinct |> Seq.toList

            match candidates with
            | [ candidate ] -> Ok(BoundFailureFrom candidate)
            | [] -> Error(diagnostic "SEM137" tree range "failure type requires one visible direct From conversion")
            | _ -> Error(diagnostic "SEM139" tree range "failure type has multiple visible direct From conversions")

    // Cleanup matching uses pairs in its cycle guard, unlike ordinary owner
    // inference. Candidate order and identity deduplication precede matching.
    let cleanupCandidates
        builtins
        (applications: System.Collections.Generic.IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        actualOwner
        (available: seq<FunctionHeader>)
        =
        available
        |> Seq.filter (fun candidate -> candidate.IsCleanup && candidate.Syntax.Receiver.IsSome)
        |> Seq.distinctBy _.FunctionId
        |> Seq.choose (fun candidate ->
            let genericIds = candidate.GenericParameters |> List.map _.TypeId |> Set.ofList

            let rec infer visiting expected actual =
                if genericIds.Contains expected then
                    Some(Map.ofList [ expected, actual ])
                elif expected = actual then
                    Some Map.empty
                elif Set.contains (expected, actual) visiting then
                    Some Map.empty
                else
                    match applications.TryGetValue expected, applications.TryGetValue actual with
                    | (true, expectedApplication), (true, actualApplication) when
                        (SemanticTypeCatalog.templateId builtins) expectedApplication.Template = (SemanticTypeCatalog.templateId
                            builtins)
                            actualApplication.Template
                        && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                        ->
                        List.zip expectedApplication.Arguments actualApplication.Arguments
                        |> List.fold
                            (fun state (nestedExpected, nestedActual) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    infer (Set.add (expected, actual) visiting) nestedExpected nestedActual
                                    |> Option.bind (fun nested ->
                                        nested
                                        |> Map.fold
                                            (fun current key value ->
                                                current
                                                |> Option.bind (fun bindings ->
                                                    match Map.tryFind key bindings with
                                                    | None -> Some(Map.add key value bindings)
                                                    | Some existing when existing = value -> Some bindings
                                                    | Some _ -> None))
                                            (Some accumulated))))
                            (Some Map.empty)
                    | _ -> None

            candidate.OwnerTypeId
            |> Option.bind (fun expectedOwner -> infer Set.empty expectedOwner actualOwner)
            |> Option.bind (fun inferred ->
                if
                    candidate.GenericParameters
                    |> List.forall (fun parameter -> Map.containsKey parameter.TypeId inferred)
                then
                    Some(
                        candidate,
                        candidate.GenericParameters
                        |> List.map (fun parameter -> inferred[parameter.TypeId])
                    )
                else
                    None))
        |> Seq.toList

    let ownedCandidates builtins applications hasReceiver actualOwner name (available: seq<FunctionHeader>) =
        available
        |> Seq.filter (fun candidate ->
            candidate.Name = name
            && candidate.Syntax.Receiver.IsSome = hasReceiver
            && not candidate.GenericParameters.IsEmpty)
        |> Seq.choose (fun candidate ->
            FunctionApplications.inferOwnerArguments builtins applications candidate actualOwner)
        |> Seq.toList

    let ownedGenericCandidates builtins applications actualOwner name methodArguments (available: seq<FunctionHeader>) =
        available
        |> Seq.filter (fun candidate ->
            candidate.Name = name
            && candidate.Syntax.Receiver.IsSome
            && not candidate.GenericParameters.IsEmpty)
        |> Seq.choose (fun candidate ->
            FunctionApplications.inferOwnerArguments builtins applications candidate actualOwner
            |> Option.bind (fun (_, inferred) ->
                let unresolved =
                    candidate.GenericParameters
                    |> List.filter (fun parameter -> not (Map.containsKey parameter.TypeId inferred))

                if unresolved.Length <> List.length methodArguments then
                    None
                else
                    let supplied =
                        List.zip unresolved methodArguments
                        |> List.fold
                            (fun values (parameter, argument) -> Map.add parameter.TypeId argument values)
                            inferred

                    Some(
                        candidate,
                        candidate.GenericParameters
                        |> List.map (fun parameter -> supplied[parameter.TypeId])
                    )))
        |> Seq.toList

    // First occurrence wins in the caller's declared/generated/imported order.
    // The caller keeps this index lazy so it observes the same completed headers.
    let ownedHeaderIndex (available: seq<FunctionHeader>) =
        available
        |> Seq.choose (fun candidate ->
            candidate.OwnerTypeId
            |> Option.map (fun owner -> (candidate.Syntax.Receiver.IsSome, owner, candidate.Name), candidate))
        |> Seq.distinctBy fst
        |> Map.ofSeq

    let partialOwnedFunction tree actualOwner (name: Token) (available: seq<FunctionHeader>) =
        available
        |> Seq.filter (fun candidate ->
            candidate.Name = name.Text
            && candidate.OwnerTypeId = Some actualOwner
            && not candidate.HasReceiver
            && not candidate.GenericParameters.IsEmpty)
        |> Seq.toList
        |> function
            | [ candidate ] -> Ok candidate
            | [] -> Error(diagnostic "SEM039" tree name.Range $"type has no function '{name.Text}'")
            | _ -> Error(diagnostic "SEM106" tree name.Range $"generic owner method '{name.Text}' is ambiguous")

    // Opaque selection checks the already selected implementer before scanning
    // local then imported nominal evidence. Declaration and MustDrop demands
    // remain between this preparation and completion in the body driver.
    let prepareOpaqueReturn
        tree
        (conformances: ConformanceDeclarations.State)
        (imported: SemanticConformance list)
        (draft: OpaqueInterfaceDraft)
        (value: BoundExpression)
        =
        match draft.ImplementerTypeId with
        | Some implementer when implementer <> value.Type ->
            Error(diagnostic "SEM185" tree value.Origin "opaque return paths select different concrete implementers")
        | _ ->
            let conforms =
                ConformanceDeclarations.drafts conformances
                |> Seq.exists (fun conformance ->
                    conformance.TargetTypeId = value.Type
                    && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                    && conformance.InterfaceArguments = draft.InterfaceArguments)
                || (imported
                    |> List.exists (fun conformance ->
                        conformance.TargetTypeId = value.Type
                        && conformance.InterfaceId = draft.Interface.InterfaceId
                        && conformance.InterfaceArguments = draft.InterfaceArguments))

            if not conforms then
                Error(
                    diagnostic
                        "SEM184"
                        tree
                        value.Origin
                        "opaque return implementer lacks the required nominal conformance"
                )
            else
                Ok()

    let completeOpaqueReturn
        tree
        boundaries
        opaqueType
        (value: BoundExpression)
        isMustDrop
        (definition: SemanticTypeDefinition option)
        =
        if
            isMustDrop
            || (definition
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | BoxType _
                    | ListType _ -> true
                    | _ -> false))
        then
            Error(diagnostic "SEM189" tree value.Origin "opaque return cannot erase a resource ownership obligation")
        else
            DeclarationContracts.selectOpaqueImplementer boundaries opaqueType value.Type

            Ok
                { Kind = BoundOpaquePack(value.Type, value)
                  Type = opaqueType
                  Origin = value.Origin }

    // The current erased subset intentionally checks local nominal evidence only.
    let erasedArgument
        tree
        (conformances: ConformanceDeclarations.State)
        (draft: ErasedInterfaceDraft)
        erasedType
        (value: BoundExpression)
        =
        let conforms =
            ConformanceDeclarations.drafts conformances
            |> Seq.exists (fun conformance ->
                conformance.TargetTypeId = value.Type
                && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                && conformance.InterfaceArguments = draft.InterfaceArguments)

        if not conforms then
            Error(diagnostic "SEM195" tree value.Origin "erased argument lacks the required nominal conformance")
        else
            Ok
                { Kind = BoundErasedPack(value.Type, draft.Interface.InterfaceId, value)
                  Type = erasedType
                  Origin = value.Origin }

    // Ord authenticates Eq first and then its exact prerequisite. Keep this
    // short-circuit order and read the existing interface completion store.
    let validInterfaceProtocol
        boolType
        authenticatedTypes
        authenticatedProtocols
        (interfaces: InterfaceBinding.State)
        protocol
        =
        let rec validComparisonProtocol identity =
            Map.tryFind identity authenticatedProtocols
            |> Option.bind (fun interfaceId -> Map.tryFind interfaceId (InterfaceBinding.definitions interfaces))
            |> Option.exists (fun interface' ->
                let resultType =
                    if identity = EqProtocol then
                        Some boolType
                    else
                        Map.tryFind OrderingType authenticatedTypes

                let prerequisites =
                    if identity = EqProtocol then
                        interface'.Constraints.IsEmpty
                    else
                        validComparisonProtocol EqProtocol
                        && (match interface'.Constraints with
                            | [ constraint' ] ->
                                constraint'.Subject = interface'.SelfTypeId
                                && Some constraint'.InterfaceId = Map.tryFind EqProtocol authenticatedProtocols
                                && constraint'.Arguments.IsEmpty
                            | _ -> false)

                interface'.Parameters.IsEmpty
                && interface'.AssociatedTypes.IsEmpty
                && interface'.AssociatedConstructors.IsEmpty
                && interface'.AssociatedConsts.IsEmpty
                && interface'.AssociatedRelations.IsEmpty
                && prerequisites
                && (match interface'.Methods with
                    | [ method' ] ->
                        method'.Name = (if identity = EqProtocol then "Equals" else "Compare")
                        && method'.HasReceiver
                        && method'.GenericParameters.IsEmpty
                        && method'.ParameterRoles = [ Ordinary; Ordinary ]
                        && method'.ParameterModes = [ Look; Look ]
                        && method'.ParameterTypes = [ interface'.SelfTypeId; interface'.SelfTypeId ]
                        && Some method'.ResultType = resultType
                        && method'.FailureType.IsNone
                        && method'.Pure
                        && method'.NoAlloc
                        && method'.Execution = Direct
                    | _ -> false))

        match protocol with
        | Some(EqProtocol | OrdProtocol as identity) -> validComparisonProtocol identity
        | _ -> true

    let interfaceMethod
        validProtocol
        (protocol: AuthenticatedProtocolIdentity option)
        selectedInterface
        name
        (interface': SemanticInterface<AssociatedConstantDefault>)
        =
        interface'.Methods
        |> List.tryFind (fun method' ->
            method'.Name = name
            && validProtocol
            && (protocol.IsNone || selectedInterface = Some interface'.InterfaceId))

    let interfaceSubstitution subjectType (interface': SemanticInterface<AssociatedConstantDefault>) arguments =
        List.zip interface'.Parameters arguments
        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
        |> Map.ofList
        |> Map.add interface'.SelfTypeId subjectType

    let methodSubstitution (method': SemanticInterfaceMethod) supplied interfaceSubstitution =
        List.zip method'.GenericParameters supplied
        |> List.fold (fun state (parameter, argument) -> Map.add parameter.TypeId argument state) interfaceSubstitution

    // Enumerate lazily: each selected implementation is requested before the
    // next conformance is examined, preserving live header visibility.
    let interfaceImplementationRequests
        (conformances: ConformanceDeclarations.State)
        (headers: seq<FunctionHeader>)
        interfaceId
        methodName
        supplied
        =
        seq {
            for conformance in ConformanceDeclarations.drafts conformances do
                if conformance.Interface.InterfaceId = interfaceId then
                    match
                        headers
                        |> Seq.tryFind (fun candidate ->
                            candidate.ConformanceId = Some conformance.ConformanceId
                            && candidate.Name = methodName)
                    with
                    | None -> ()
                    | Some candidate ->
                        let arguments = (conformance.Parameters |> List.map _.TypeId) @ supplied

                        if candidate.GenericParameters.Length = arguments.Length then
                            yield candidate, arguments
        }

    // The selected dispatch contract is the existing body-call tuple. Naming it
    // keeps selection diagnostics concrete without changing downstream consumers.
    type SelectedInterfaceMethod =
        InterfaceId *
        TypeId list *
        FunctionId *
        bool *
        string list *
        ParameterRole list *
        PassingMode list *
        TypeId list *
        TypeId *
        TypeId option

    // Evaluation happens in the driver (constraints, opaque, erased, concrete).
    // Selection intentionally uses this different, established precedence.
    let selectInterfaceMethod
        tree
        (name: Token)
        (selectedInterface: InterfaceId option)
        validProtocol
        (erasedMatches: SelectedInterfaceMethod list)
        opaqueMatches
        constraintMatches
        concreteMatches
        =
        let matches =
            erasedMatches @ opaqueMatches @ constraintMatches @ concreteMatches
            |> List.distinct

        match matches with
        | [ result ] -> Ok result
        | [] when selectedInterface.IsSome && not validProtocol ->
            Error(diagnostic "SEM013" tree name.Range "canonical comparison protocol contract is invalid")
        | [] -> Error(diagnostic "SEM105" tree name.Range $"type has no constrained interface method '{name.Text}'")
        | _ -> Error(diagnostic "SEM106" tree name.Range $"constrained interface method '{name.Text}' is ambiguous")

    // Each item is admitted before the driver resolves its type tokens. A
    // placeholder advances the source position even after a labeled argument;
    // positional indexing happens only after successful type resolution.
    type PartialArgumentStep =
        | PartialPlaceholder
        | PartialNamed of index: int * tokens: Token list
        | PartialPositional of tokens: Token list

    let preparePartialArgument
        tree
        (name: Token)
        (sourceParameters: (int * SemanticGenericParameter) list)
        nextPosition
        labeled
        (assigned: Map<int, TypeId>)
        (item: BracketItemSyntax)
        =
        match item.Tokens with
        | [ placeholder ] when placeholder.Kind = Identifier && placeholder.Text = "_" ->
            if nextPosition >= sourceParameters.Length then
                Error(
                    diagnostic
                        "SEM076"
                        tree
                        item.Range
                        $"function '{name.Text}' expects {sourceParameters.Length} generic arguments"
                )
            else
                Ok PartialPlaceholder
        | label :: colon :: value when label.Kind = Identifier && colon.Kind = Colon && not value.IsEmpty ->
            match
                sourceParameters
                |> List.tryFind (fun (_, parameter) -> parameter.Name = label.Text)
            with
            | None ->
                Error(
                    diagnostic
                        "SEM229"
                        tree
                        label.Range
                        $"unknown generic parameter '{label.Text}' on function '{name.Text}'"
                )
            | Some(index, _) when Map.containsKey index assigned ->
                Error(
                    diagnostic "SEM230" tree label.Range $"generic parameter '{label.Text}' is supplied more than once"
                )
            | Some(index, _) -> Ok(PartialNamed(index, value))
        | _ when labeled ->
            Error(diagnostic "SEM231" tree item.Range "positional generic arguments must precede labeled arguments")
        | _ when nextPosition >= sourceParameters.Length ->
            Error(
                diagnostic
                    "SEM076"
                    tree
                    item.Range
                    $"function '{name.Text}' expects {sourceParameters.Length} generic arguments"
            )
        | _ -> Ok(PartialPositional item.Tokens)

    let completePartialArguments (header: FunctionHeader) assigned =
        header,
        [ 0 .. header.GenericParameters.Length - 1 ]
        |> List.map (fun index -> Map.tryFind index assigned)

    let plainFunction tree (name: Token) (header: FunctionHeader option) =
        match header with
        | Some header when header.GenericParameters.IsEmpty -> Ok header
        | Some _ -> Error(diagnostic "SEM083" tree name.Range $"generic function '{name.Text}' requires type arguments")
        | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")

    let genericFunction tree (name: Token) (header: FunctionHeader option) =
        match header with
        | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
        | Some header when header.GenericParameters.IsEmpty ->
            Error(diagnostic "SEM075" tree name.Range $"function '{name.Text}' is not generic")
        | Some header -> Ok header

    // Full function addresses reject generative construction and require exact
    // source arity. Partial calls intentionally use only genericFunction above.
    let functionAddress tree (name: Token) argumentCount (header: FunctionHeader) =
        if header.GenerativeParameter.IsSome then
            Error(
                diagnostic
                    "SEM309"
                    tree
                    name.Range
                    $"generative function '{name.Text}' cannot be constructed as a function address"
            )
        elif
            (FunctionSignatures.sourceGenericParameters header |> List.length)
            <> argumentCount
        then
            Error(
                diagnostic
                    "SEM076"
                    tree
                    name.Range
                    $"function '{name.Text}' expects {FunctionSignatures.sourceGenericParameters header |> List.length} arguments, found {argumentCount}"
            )
        else
            Ok header

    let declaredOwnedHeader ownerId hasReceiver name (declarations: seq<FunctionDeclaration>) =
        declarations
        |> Seq.tryFind (fun declaration ->
            declaration.Owner |> Option.exists (fun header -> header.TypeId = ownerId)
            && declaration.Syntax.Receiver.IsSome = hasReceiver
            && (declaration.Syntax.Name |> Option.exists (fun token -> token.Text = name)))

    // Identity deduplication precedes filtering; earlier declarations can shadow
    // later headers even when the earlier candidate fails the selected shape.
    let availableOwnedCandidates hasReceiver name (available: seq<FunctionHeader>) =
        available
        |> Seq.distinctBy _.FunctionId
        |> Seq.filter (fun candidate ->
            candidate.Name = name
            && candidate.Syntax.Receiver.IsSome = hasReceiver
            && not candidate.GenericParameters.IsEmpty)
        |> Seq.toList

    let call range (target: FunctionHeader) failure values =
        { Kind = BoundCall(target.FunctionId, target.FailureType, failure, values)
          Type = target.ResultType
          Origin = range }

    let interfaceCall
        range
        subjectType
        interfaceId
        interfaceArguments
        functionId
        resultType
        failureType
        failure
        values
        =
        { Kind =
            BoundInterfaceCall(subjectType, interfaceId, functionId, failureType, failure, values, interfaceArguments)
          Type = resultType
          Origin = range }

    let interfaceReceiverArguments range hasReceiver modes receiverSyntax arguments =
        let receiver =
            match modes with
            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
            | _ -> receiverSyntax

        if hasReceiver then receiver :: arguments else arguments

    // First header for a receiver/owner/name wins even when it is ineligible.
    // Filter only after deduplication to preserve local/imported shadowing.
    let retainedCallbackFinishCandidates (candidates: seq<FunctionHeader>) =
        candidates
        |> Seq.choose (fun candidate ->
            candidate.OwnerTypeId
            |> Option.map (fun owner -> (candidate.Syntax.Receiver.IsSome, owner, candidate.Name), candidate))
        |> Seq.distinctBy fst
        |> Seq.choose (fun ((hasReceiver, _, _), target) ->
            if
                hasReceiver
                && target.ConcurrencyPrimitive = Some RetainedCallbackFinish
                && not target.IsCleanup
                && target.GenericParameters.Length = 2
            then
                Some target
            else
                None)
        |> Seq.toList

    // Local discharge candidates precede imported exact provider/payload matches.
    // Read the current stores lazily until final collection; do not complete or
    // specialize declarations while matching the nominal discharge method slot.
    let dischargeCandidates
        builtins
        (interfaces: InterfaceBinding.State)
        (conformances: ConformanceDeclarations.State)
        (importedConformances: SemanticConformance list)
        (importedHeaders: FunctionHeader list)
        provider
        payload
        =
        let methodFor interfaceId =
            (InterfaceBinding.drafts interfaces)
            |> Seq.tryFind (fun interface' -> interface'.InterfaceId = interfaceId)
            |> Option.bind (InterfaceBinding.nominalDischargeMethod builtins)

        let local =
            (ConformanceDeclarations.drafts conformances)
            |> Seq.choose (fun conformance ->
                methodFor conformance.Interface.InterfaceId
                |> Option.map (fun method' -> LocalDischargeMethod(conformance.ConformanceId, method'.Name)))

        let imported =
            importedConformances
            |> Seq.filter (fun conformance ->
                conformance.TargetTypeId = provider
                && conformance.InterfaceArguments = [ payload ])
            |> Seq.collect (fun conformance ->
                match methodFor conformance.InterfaceId with
                | Some method' ->
                    conformance.MethodBindings
                    |> Seq.choose (fun (slot, target) ->
                        if slot = method'.FunctionId then
                            importedHeaders
                            |> List.tryFind (fun header -> header.FunctionId = target)
                            |> Option.map ImportedDischargeMethod
                        else
                            None)
                | None -> Seq.empty)

        Seq.append local imported |> Seq.toList
