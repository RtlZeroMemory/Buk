// What this file is:
// ConformanceBinding owns associated-member preparation and sealed Iterator inference.
// What it does:
// Collects supplied associated members with ordered duplicate/unknown diagnostics,
// infers authenticated Iterator roles, candidates, item, error and relation, and
// completes associated relations with canonical source-fix evidence. Prepares
// associated type/constructor/constant requests and checks their completed facts.
// Selects method candidates, aligns generic parameters and chooses exact/default
// fulfillment after the driver supplies normalization and constraint results.
// Constructs completed conformance rows and checks parent/prerequisite facts;
// the driver retains ordered associated-type and prerequisite substitution.
// Why and how:
// Inputs are source syntax and completed header/application facts. This owner
// neither binds bodies nor demands declarations. Defaults requiring substitution
// return typed requests; the driver resolves them in source order. Candidate order and distinct
// selection preserve ambiguity; no open-ended method or protocol search is added.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ConformanceBinding =
    open BindingModel

    type SuppliedMembers =
        { Types: (string * AssociatedTypeSyntax) list
          Constructors: (string * AssociatedTypeSyntax) list
          Constants: (string * AssociatedConstSyntax) list
          Relations: (string * AssociatedRelationSyntax) list }

    let suppliedMembers tree (syntax: ConformanceSyntax) (errors: ResizeArray<Diagnostic>) =
        let suppliedTypes =
            syntax.AssociatedTypes
            |> List.filter (_.ConstructorArity >> (=) 0)
            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

        let suppliedConstructors =
            syntax.AssociatedTypes
            |> List.filter (_.ConstructorArity >> (<) 0)
            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

        let suppliedConsts =
            syntax.AssociatedConsts
            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

        let suppliedRelations =
            syntax.AssociatedRelations
            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

        suppliedTypes
        |> List.groupBy fst
        |> List.filter (snd >> List.length >> (<) 1)
        |> List.iter (fun (name, items) ->
            let _, duplicate = items[1]

            errors.Add(diagnostic "SEM114" tree duplicate.Range $"duplicate associated type '{name}'"))

        suppliedConstructors
        |> List.groupBy fst
        |> List.filter (snd >> List.length >> (<) 1)
        |> List.iter (fun (name, items) ->
            let _, duplicate = items[1]

            errors.Add(diagnostic "SEM114" tree duplicate.Range $"duplicate associated constructor '{name}'"))

        suppliedConsts
        |> List.groupBy fst
        |> List.filter (snd >> List.length >> (<) 1)
        |> List.iter (fun (name, items) ->
            let _, duplicate = items[1]

            errors.Add(diagnostic "SEM115" tree duplicate.Range $"duplicate associated const '{name}'"))

        suppliedRelations
        |> List.groupBy fst
        |> List.filter (snd >> List.length >> (<) 1)
        |> List.iter (fun (name, items) ->
            let _, duplicate = items[1]

            errors.Add(diagnostic "SEM199" tree duplicate.Range $"duplicate associated relation '{name}'"))

        { Types = suppliedTypes
          Constructors = suppliedConstructors
          Constants = suppliedConsts
          Relations = suppliedRelations }

    type IteratorInference =
        { Roles: (string * string * string * string) option
          Candidates: FunctionHeader list
          Item: TypeId option
          Error: TypeId option
          Relation: AssociatedRelationValue option }

    let inferIterator
        authenticatedProtocols
        authenticatedTypes
        (interface': SemanticInterface)
        targetType
        (headers: seq<FunctionHeader>)
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        =
        let iteratorRoles =
            if Map.tryFind IteratorProtocol authenticatedProtocols = Some interface'.InterfaceId then
                let required, defaulted =
                    interface'.AssociatedTypes |> List.partition (fun (_, _, value) -> value.IsNone)

                match required, defaulted, interface'.AssociatedRelations, interface'.Methods with
                | [ (itemName, _, _) ], [ (errorName, _, _) ], [ (relationName, _) ], methods ->
                    // Iterator may grow adapter methods; sealed inference still
                    // keys off the unique receiver Next, not method count.
                    match
                        methods
                        |> List.tryFind (fun method' -> method'.Name = "Next" && method'.HasReceiver)
                    with
                    | Some next -> Some(itemName, errorName, relationName, next.Name)
                    | None -> None
                | _ -> None
            else
                None

        let iteratorCandidates =
            match iteratorRoles with
            | Some(_, _, _, nextName) ->
                headers
                |> Seq.filter (fun header ->
                    header.ConformanceId.IsNone
                    && header.OwnerTypeId = Some targetType
                    && header.Name = nextName
                    && header.HasReceiver
                    && header.GenericParameters.IsEmpty
                    && header.Constraints.IsEmpty
                    && header.ParameterRoles = [ Ordinary ]
                    && header.ParameterModes = [ Change ])
                |> Seq.toList
            | None -> []

        let unique values =
            match List.distinct values with
            | [ value ] -> Some value
            | _ -> None

        let inferredIteratorItems =
            iteratorCandidates
            |> List.choose (fun candidate ->
                match applicationsById.TryGetValue candidate.ResultType with
                | true,
                  { Template = DeclaredTemplate option
                    Arguments = [ itemType ] } when Map.tryFind OptionType authenticatedTypes = Some option ->
                    Some(candidate, itemType)
                | _ -> None)

        let inferredIteratorItem = inferredIteratorItems |> List.map snd |> unique

        let inferredIteratorError =
            iteratorCandidates
            |> List.choose (fun candidate ->
                candidate.FailureType
                |> Option.orElseWith (fun () -> Map.tryFind NeverType authenticatedTypes))
            |> unique

        let inferredIteratorRelation =
            let target =
                { Root = ResultRoot
                  Path = OptionSemanticRoles.payloadPath }

            let source = { Root = ReceiverRoot; Path = [] }

            inferredIteratorItems
            |> List.map (fun (candidate, _) ->
                if RelationDescriptor.relations candidate.Relations |> List.isEmpty then
                    ForwardedRelation
                else
                    match RelationDescriptor.unapply target source candidate.Relations with
                    | Ok descriptor when RelationDescriptor.isAssociatedPreset descriptor -> ExactRelation descriptor
                    | _ -> ForwardedRelation)
            |> unique

        { Roles = iteratorRoles
          Candidates = iteratorCandidates
          Item = inferredIteratorItem
          Error = inferredIteratorError
          Relation = inferredIteratorRelation }

    let completeRelations
        tree
        (interface': SemanticInterface)
        (supplied: SuppliedMembers)
        (iterator: IteratorInference)
        (associatedRelations: ResizeArray<string * AssociatedRelationValue>)
        (canonicalFixCandidates: LayerList<CanonicalFixCandidate>)
        (errors: ResizeArray<Diagnostic>)
        =
        for name, defaultDescriptor in interface'.AssociatedRelations do
            match supplied.Relations |> List.tryFind (fst >> (=) name) with
            | Some(_, item) ->
                match SignatureBinding.bindRelationDescriptor item.Descriptor with
                | Ok descriptor ->
                    associatedRelations.Add(name, descriptor)

                    if
                        (iterator.Roles
                         |> Option.exists (fun (_, _, relationName, _) -> name = relationName))
                        && iterator.Relation = Some descriptor
                    then
                        canonicalFixCandidates.Add(
                            { Id = "CAN008"
                              Range = item.Range
                              Applicability = MachineApplicable
                              Replacement = ""
                              Message = "Iterator ItemRelation is uniquely inferred from Next"
                              Facts = [ "proof", "sealed-iterator-inference"; "associated-item", name ] }
                        )
                | Error message -> errors.Add(diagnostic "SEM198" tree item.Range message)
            | None when
                iterator.Roles
                |> Option.exists (fun (_, _, relationName, _) -> name = relationName)
                ->
                match iterator.Relation with
                | Some relation -> associatedRelations.Add(name, relation)
                | None -> associatedRelations.Add(name, defaultDescriptor)
            | None -> associatedRelations.Add(name, defaultDescriptor)

    let validateSuppliedMembers
        tree
        (interface': SemanticInterface)
        (supplied: SuppliedMembers)
        (errors: ResizeArray<Diagnostic>)
        =
        let knownAssociatedTypes =
            interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name) |> Set.ofList

        let knownAssociatedConstructors =
            interface'.AssociatedConstructors
            |> List.map (fun (name, _, _) -> name)
            |> Set.ofList

        let knownAssociatedConsts =
            interface'.AssociatedConsts |> List.map (fun (name, _, _) -> name) |> Set.ofList

        let knownAssociatedRelations =
            interface'.AssociatedRelations |> List.map fst |> Set.ofList

        supplied.Types
        |> List.filter (fst >> knownAssociatedTypes.Contains >> not)
        |> List.iter (fun (name, item) ->
            errors.Add(diagnostic "SEM098" tree item.Range $"unknown associated type '{name}'"))

        supplied.Constructors
        |> List.filter (fst >> knownAssociatedConstructors.Contains >> not)
        |> List.iter (fun (name, item) ->
            errors.Add(diagnostic "SEM098" tree item.Range $"unknown associated constructor '{name}'"))

        supplied.Constants
        |> List.filter (fst >> knownAssociatedConsts.Contains >> not)
        |> List.iter (fun (name, item) ->
            errors.Add(diagnostic "SEM107" tree item.Range $"unknown associated const '{name}'"))

        supplied.Relations
        |> List.filter (fst >> knownAssociatedRelations.Contains >> not)
        |> List.iter (fun (name, item) ->
            errors.Add(diagnostic "SEM200" tree item.Range $"unknown associated relation '{name}'"))

    type AssociatedTypeSelection =
        | SuppliedType of AssociatedTypeSyntax
        | DefaultType of TypeId
        | SelectedType of TypeId option

    let selectAssociatedType
        tree
        range
        name
        (supplied: (string * AssociatedTypeSyntax) list)
        (roles, inferredItem, inferredError)
        defaultType
        (neverType: TypeId option)
        =
        let defaultSelection () =
            match defaultType with
            | Some typeId -> Ok(DefaultType typeId)
            | None -> Error(diagnostic "SEM096" tree range $"conformance must define associated type '{name}'")

        match supplied |> List.tryFind (fst >> (=) name) with
        | Some(_, item) -> Ok(SuppliedType item)
        | None when roles |> Option.exists (fun (itemName, _, _, _) -> name = itemName) ->
            match inferredItem with
            | Some typeId -> Ok(SelectedType(Some typeId))
            | None -> defaultSelection ()
        | None when roles |> Option.exists (fun (_, errorName, _, _) -> name = errorName) ->
            match inferredError, defaultType with
            | Some typeId, _ -> Ok(SelectedType(Some typeId))
            | None, Some typeId -> Ok(DefaultType typeId)
            | None, None -> neverType |> SelectedType |> Ok
        | None -> defaultSelection ()

    let associatedTypeFix name range (roles, inferredItem, inferredError) typeId =
        let inferred =
            match roles with
            | Some(itemName, _, _, _) when name = itemName -> inferredItem
            | Some(_, errorName, _, _) when name = errorName -> inferredError
            | _ -> None

        if inferred = Some typeId then
            Some
                { Id = "CAN008"
                  Range = range
                  Applicability = MachineApplicable
                  Replacement = ""
                  Message = $"Iterator {name} is uniquely inferred from Next"
                  Facts = [ "proof", "sealed-iterator-inference"; "associated-item", name ] }
        else
            None

    type ConstructorSelection =
        | SuppliedConstructor of TypeSyntax option
        | DefaultConstructor of TypeId option

    let constructorArity (parameter: SemanticGenericParameter) =
        match parameter.Kind with
        | ConstructorKind arity -> arity
        | _ -> 0

    let selectConstructor tree name expectedArity (supplied: SuppliedMembers) defaultConstructor =
        match supplied.Constructors |> List.tryFind (fst >> (=) name) with
        | Some(_, item) when item.ConstructorArity <> expectedArity ->
            Error(
                diagnostic
                    "SEM286"
                    tree
                    item.Range
                    $"associated constructor '{name}' expects {expectedArity} holes, found {item.ConstructorArity}"
            )
        | Some(_, item) -> Ok(SuppliedConstructor item.Value)
        | None -> Ok(DefaultConstructor defaultConstructor)

    let completeConstructor tree range name expectedArity catalog selected =
        match selected with
        | None -> Error(diagnostic "SEM286" tree range $"conformance must define associated constructor '{name}'")
        | Some constructorId ->
            let actualArity =
                match SemanticTypeCatalog.tryConstructor catalog constructorId with
                | Some constructor -> Some constructor.HoleCount
                | _ ->
                    match SemanticTypeCatalog.tryParameter catalog constructorId with
                    | Some { Kind = ConstructorKind arity } -> Some arity
                    | _ -> None

            if actualArity = Some expectedArity then
                Ok constructorId
            else
                Error(diagnostic "SEM286" tree range $"associated constructor '{name}' expects arity {expectedArity}")

    type ConstantSelection =
        | SuppliedConstant of AssociatedConstSyntax * ExpressionSyntax
        | DefaultConstant of BoundExpression

    let selectConstant tree range name typeId (supplied: SuppliedMembers) (defaultValue: BoundExpression option) =
        match supplied.Constants |> List.tryFind (fst >> (=) name) with
        | Some(_, item) ->
            match item.Value with
            | Some value -> Ok(SuppliedConstant(item, value))
            | None -> Error(diagnostic "SEM097" tree item.Range $"associated const '{name}' requires a value")
        | None ->
            match defaultValue with
            | Some value -> Ok(DefaultConstant { value with Type = typeId })
            | None -> Error(diagnostic "SEM097" tree range $"conformance must define associated const '{name}'")

    type AssociatedConstantSource =
        | ImportedConstant of BoundExpression
        | DeclaredConstant of
            ConformanceDraft *
            SemanticInterface<AssociatedConstantDefault> *
            TypeId *
            AssociatedConstantDefault option

    type AssociatedConstantCandidate =
        { Id: ConformanceId
          Interface: InterfaceId
          Parent: ConformanceId option
          Target: TypeId
          Parameters: SemanticGenericParameter list
          Arguments: TypeId list
          Source: AssociatedConstantSource }

    // Prepare finite candidates without evaluating initializers. The driver
    // retains exact head bindings and verifies the instantiated prerequisites.
    let associatedConstantCandidates
        name
        (imports: SemanticConformance list)
        (declarations: ConformanceDeclarations.State)
        (interfaces: Map<InterfaceId, SemanticInterface<AssociatedConstantDefault>>)
        =
        let imported =
            imports
            |> List.choose (fun conformance ->
                conformance.AssociatedConsts
                |> List.tryFind (fst >> (=) name)
                |> Option.map (fun (_, value) ->
                    { Id = conformance.ConformanceId
                      Interface = conformance.InterfaceId
                      Parent = conformance.ParentConformanceId
                      Target = conformance.TargetTypeId
                      Parameters = conformance.Parameters
                      Arguments = conformance.InterfaceArguments
                      Source = ImportedConstant value }))

        let declared =
            ConformanceDeclarations.drafts declarations
            |> Seq.choose (fun conformance ->
                let interface' = interfaces[conformance.Interface.InterfaceId]

                interface'.AssociatedConsts
                |> List.tryFind (fun (candidate, _, _) -> candidate = name)
                |> Option.map (fun (_, valueType, pending) ->
                    let parent =
                        match ConformanceDeclarations.tryParent declarations conformance.ConformanceId with
                        | true, parent -> parent
                        | _ -> None

                    { Id = conformance.ConformanceId
                      Interface = interface'.InterfaceId
                      Parent = parent
                      Target = conformance.TargetTypeId
                      Parameters = conformance.Parameters
                      Arguments = conformance.InterfaceArguments
                      Source = DeclaredConstant(conformance, interface', valueType, pending) }))
            |> Seq.toList

        imported @ declared

    // Parent ordering only disambiguates implementations of one interface. A
    // shared member spelling across interfaces remains ambiguous even if values agree.
    let selectAssociatedConstant tree name range (candidates: AssociatedConstantCandidate list) =
        match candidates with
        | [] -> Ok None
        | _ ->
            let byId =
                candidates |> List.map (fun candidate -> candidate.Id, candidate) |> Map.ofList

            let selected =
                if candidates |> List.map _.Interface |> List.distinct |> List.length <> 1 then
                    None
                else
                    Specialization.selectMostSpecific
                        (fun id -> byId |> Map.tryFind id |> Option.bind _.Parent)
                        (byId |> Map.keys |> Seq.toList)
                    |> Option.map (fun id -> byId[id])

            match selected with
            | Some value -> Ok(Some value)
            | None -> Error(diagnostic "SEM326" tree range $"ambiguous associated constant '{name}'")

    let selectDeclaredConstant tree name range valueType (conformance: ConformanceDraft) defaultValue =
        let problems = ResizeArray<Diagnostic>()
        let supplied = suppliedMembers tree conformance.Syntax problems

        if problems.Count > 0 then
            Error problems[0]
        else
            selectConstant tree range name valueType supplied defaultValue

    let constantAnnotation tree range name requiredType declaredType =
        if declaredType = requiredType then
            Ok()
        else
            Error(diagnostic "SEM327" tree range $"associated const '{name}' annotation differs from its required type")

    // This scan follows only associated-projection containment edges. The general
    // TypeDefinitions.children walk also expands other carriers and is not equivalent.
    let unresolvedChildren (definition: SemanticTypeDefinition option) =
        match definition with
        | Some definition ->
            match definition.Kind with
            | TupleType elements -> elements
            | CallableType contract ->
                contract.ParameterTypes
                @ [ contract.ResultType ]
                @ (contract.FailureType |> Option.toList)
            | OpaqueType representation when not definition.InlineOpaque -> [ representation ]
            | _ -> TypeDefinitions.storedFields definition |> List.map _.Type
        | None -> []

    let methodCandidates (headers: ResizeArray<FunctionHeader>) (imports: seq<FunctionHeader>) =
        let localRows =
            Dictionary<ConformanceId option * string, ResizeArray<FunctionHeader>>()

        let importedRows =
            Dictionary<ConformanceId option * string, ResizeArray<FunctionHeader>>()

        let mutable indexed = 0

        let add (rows: Dictionary<_, ResizeArray<FunctionHeader>>) (header: FunctionHeader) =
            let key = header.ConformanceId, header.Name

            match rows.TryGetValue key with
            | true, group -> group.Add header
            | false, _ -> rows.Add(key, ResizeArray([ header ]))

        for header in imports do
            add importedRows header

        let lookup key =
            [ for rows in [ localRows; importedRows ] do
                  match rows.TryGetValue key with
                  | true, group -> yield! group
                  | false, _ -> () ]

        fun conformanceId name ->
            // Declaration demands append finite-scalar, interface-default and
            // conformance headers during fulfillment. Observe them at the next
            // lookup, preserving the original materialized candidate snapshot.
            // Local declarations always precede imports, including new appends.
            while indexed < headers.Count do
                add localRows headers[indexed]
                indexed <- indexed + 1

            let explicit = lookup (Some conformanceId, name)
            if explicit.IsEmpty then lookup (None, name) else explicit

    let methodArguments
        (conformance: ConformanceDraft)
        (candidate: FunctionHeader)
        (method: SemanticInterfaceMethod)
        ownerArguments
        =
        let ownerArguments =
            if candidate.ConformanceId = Some conformance.ConformanceId then
                conformance.Parameters
                |> List.fold (fun state parameter -> Map.add parameter.TypeId parameter.TypeId state) ownerArguments
            else
                ownerArguments

        let methodParameters =
            candidate.GenericParameters
            |> List.filter (fun parameter -> not (Map.containsKey parameter.TypeId ownerArguments))

        if methodParameters.Length <> method.GenericParameters.Length then
            None
        elif
            not (
                List.forall2
                    (fun (source: SemanticGenericParameter) (target: SemanticGenericParameter) ->
                        source.Kind = target.Kind)
                    methodParameters
                    method.GenericParameters
            )
        then
            None
        else
            List.zip methodParameters method.GenericParameters
            |> List.fold (fun state (source, target) -> Map.add source.TypeId target.TypeId state) ownerArguments
            |> Some

    type MethodSelection =
        | SelectedMethod of FunctionId * ConformanceFulfillment
        | ApplyMethod of FunctionHeader * TypeId list
        | ApplyDefault of FunctionId

    // Keep candidate presence separate from compatibility: a misspelled contract
    // must not silently change dispatch to the interface default. The driver has
    // already restricted this set to accessible declarations owned by the target.
    let selectMethod
        tree
        range
        (method: SemanticInterfaceMethod)
        (defaultBinding: bool * (SemanticInterfaceMethod * FunctionId))
        hasCandidates
        (exact: (FunctionHeader * TypeId list) list)
        =
        match defaultBinding with
        | true, (defaultMethod, functionId) when defaultMethod.FunctionId = method.FunctionId ->
            Ok(SelectedMethod(functionId, DefaultFulfillment))
        | _ ->
            match exact with
            // A call through a bound binds a method-generic slot's default body
            // directly, so a member overriding that default would be bypassed.
            // Until one dispatch route exists, such an override is rejected.
            | [ candidate, _ ] when not method.GenericParameters.IsEmpty && method.DefaultImplementation.IsSome ->
                Error(
                    diagnostic
                        "SEM380"
                        tree
                        candidate.Syntax.Range
                        $"overriding the default body of generic interface method '{method.Name}' is not yet supported (IFACE-GENERIC-DEFAULT-001)"
                )
            | [ candidate, arguments ] when candidate.ConformanceId.IsSome || arguments.IsEmpty ->
                Ok(
                    SelectedMethod(
                        candidate.FunctionId,
                        if candidate.ConformanceId.IsSome then
                            ExplicitFulfillment
                        else
                            InherentFulfillment
                    )
                )
            | [ candidate, arguments ] -> Ok(ApplyMethod(candidate, arguments))
            | [] when hasCandidates ->
                Error(diagnostic "SEM100" tree range $"accessible member contract does not satisfy '{method.Name}'")
            | [] when method.DefaultImplementation.IsSome -> Ok(ApplyDefault method.DefaultImplementation.Value)
            | [] -> Error(diagnostic "SEM100" tree range $"no exact inherent member satisfies '{method.Name}'")
            | _ -> Error(diagnostic "SEM101" tree range $"multiple exact members satisfy '{method.Name}'")

    let validateMethods
        tree
        (interface': SemanticInterface)
        (syntax: ConformanceSyntax)
        (errors: ResizeArray<Diagnostic>)
        =
        let knownMethods = interface'.Methods |> List.map _.Name |> Set.ofList

        syntax.Methods
        |> List.choose _.Name
        |> List.filter (_.Text >> knownMethods.Contains >> not)
        |> List.iter (fun name ->
            errors.Add(diagnostic "SEM102" tree name.Range $"unknown conformance function '{name.Text}'"))

    let finish
        declarations
        (draft: ConformanceDraft)
        (interface': SemanticInterface)
        (types: seq<string * TypeId>)
        (constructors: seq<string * TypeId>)
        (constants: seq<string * BoundExpression>)
        (relations: seq<string * AssociatedRelationValue>)
        (methods: seq<ConformanceMemberBinding<FunctionId>>)
        =
        { ConformanceId = draft.ConformanceId
          DeclarationKey = None
          ParentConformanceId =
            match ConformanceDeclarations.tryParent declarations draft.ConformanceId with
            | true, parent -> parent
            | _ -> None
          Parameters = draft.Parameters
          Constraints = draft.Constraints
          TargetTypeId = draft.TargetTypeId
          InterfaceId = interface'.InterfaceId
          InterfaceArguments = draft.InterfaceArguments
          AssociatedTypes = types |> Seq.toList
          AssociatedConstructors = constructors |> Seq.toList
          AssociatedConsts = constants |> Seq.toList
          AssociatedRelations = relations |> Seq.toList
          MethodBindings = methods |> Seq.toList }

    // The source conformance declaration, or None for a synthesized default-noop conformance.
    let origin declarations conformanceId =
        if
            ConformanceDeclarations.defaults declarations
            |> Seq.exists (fun entry -> entry.Key = conformanceId)
        then
            None
        else
            ConformanceDeclarations.drafts declarations
            |> Seq.tryFind (fun draft -> draft.ConformanceId = conformanceId)
            |> Option.map _.Syntax.Range

    let matchParent catalog (parent: SemanticConformance) (child: SemanticConformance) =
        TypeNormalization.matchPattern
            catalog
            parent.TargetTypeId
            parent.InterfaceArguments
            parent.InterfaceId
            child.TargetTypeId
            child.InterfaceArguments
            child.InterfaceId
            parent.Parameters

    // Called only after the driver has compared normalized associated types and
    // constructors, in that order. These remaining facts require no substitution.
    let sameParentFacts (parent: SemanticConformance) (child: SemanticConformance) =
        (parent.AssociatedRelations |> Map.ofList) = (child.AssociatedRelations |> Map.ofList)
        && (parent.AssociatedConsts |> List.map fst |> Set.ofList) = (child.AssociatedConsts
                                                                      |> List.map fst
                                                                      |> Set.ofList)
        && (parent.MethodBindings |> List.map _.Slot |> Set.ofList) = (child.MethodBindings
                                                                       |> List.map _.Slot
                                                                       |> Set.ofList)

    let prerequisiteSubstitution (interface': SemanticInterface) (conformance: SemanticConformance) =
        if
            interface'.Parameters.Length = conformance.InterfaceArguments.Length
            && interface'.AssociatedTypes.Length = conformance.AssociatedTypes.Length
            && interface'.AssociatedConstructors.Length = conformance.AssociatedConstructors.Length
        then
            ((List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
             @ (List.zip
                 (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                 (conformance.AssociatedTypes |> List.map snd))
             @ (List.zip
                 (interface'.AssociatedConstructors
                  |> List.map (fun (_, parameter, _) -> parameter.TypeId))
                 (conformance.AssociatedConstructors |> List.map snd)))
            |> Map.ofList
            |> Map.add interface'.SelfTypeId conformance.TargetTypeId
            |> Some
        else
            None

    // Default recipes bind Self, interface parameters and associated slots before
    // method generics. Conformance.Parameters alone is the explicit-method prefix
    // and does not instantiate those owner slots.
    let defaultRecipeArguments
        (interface': SemanticInterface)
        (conformance: SemanticConformance)
        (substitute: TypeId -> TypeId)
        (templateParameterIds: TypeId list)
        (methodGenericCount: int)
        (methodArguments: TypeId list)
        =
        let ownerCount = templateParameterIds.Length - methodGenericCount

        if ownerCount < 0 || methodArguments.Length <> methodGenericCount then
            None
        else
            prerequisiteSubstitution interface' conformance
            |> Option.map (fun ownerSubst ->
                let ownerPrefix =
                    templateParameterIds
                    |> List.take ownerCount
                    |> List.map (fun typeId ->
                        Map.tryFind typeId ownerSubst |> Option.defaultValue typeId |> substitute)

                ownerPrefix @ methodArguments)

    // The compiler-owned zero-state witness of an already-admitted default-Noop conformance,
    // built from IDs the module allocated after merging ordinary bodies. It returns Unit and
    // introduces no allocator, execution or hidden ownership machinery. Its Take parameter is
    // disposed of on return (CE5): a `must_drop` callable payload through its environment
    // cleanup (`callableDisposal`, a `use` of the parameter, which lowers to a retiring
    // MirCallableDischarge); an unmarked callable payload is a storage owner that the exit's
    // storage reclaim releases (CE1); any other admitted payload carries nothing to dispose of.
    let defaultNoopImplementation
        unitType
        conformanceId
        (method': SemanticInterfaceMethod)
        payload
        functionId
        bodyId
        parameterLocal
        resultLocal
        (callableDisposal: (CleanupId * LocalId) option)
        : BoundFunction =
        let origin = SyntheticOrigin.range

        let parameter =
            { LocalId = parameterLocal
              Name = method'.ParameterNames.Head
              Role = Ordinary
              Mode = Take
              Type = payload
              Origin = origin }

        let result =
            { Kind = BoundUnitConstant
              Type = unitType
              Origin = origin }

        let disposal =
            callableDisposal
            |> Option.map (fun (cleanupId, heldLocal) ->
                BoundUse(
                    cleanupId,
                    heldLocal,
                    CallableEnvironmentCleanupTarget payload,
                    { Kind =
                        BoundTransfer(
                            true,
                            None,
                            { Kind = BoundLocal parameterLocal
                              Type = payload
                              Origin = origin }
                        )
                      Type = payload
                      Origin = origin },
                    origin
                ))
            |> Option.toList

        { FunctionId = functionId
          BodyId = bodyId
          Name = method'.Name
          Exported = false
          CExported = false
          UnsafeCallerObligation = false
          ConcurrencyPrimitive = None
          RuntimeLinkRole = None
          CompilerPrimitive = None
          OwnerTypeId = Some unitType
          ConformanceId = Some conformanceId
          IsCleanup = false
          HasReceiver = false
          Pure = false
          NoAlloc = true
          NonBlocking = false
          Infallible = false
          NoPanic = false
          NoTrap = false
          Effects = Set.empty
          Blocking = BlockingUnknown
          ActualExecution = Direct
          PublishedExecution = Direct
          EntersRuntimeHost = false
          Relations = RelationDescriptor.independent
          AccessSummary = AccessSummary.independent
          Parameters = [ parameter ]
          TakeFailureDispositions = []
          TakeRetentions = []
          ResultType = unitType
          FailureType = None
          Body =
            { ResultType = unitType
              FailureType = None
              Parameters = [ parameter ]
              Statements = disposal @ [ BoundReturn(resultLocal, result, origin) ] }
          Origin = origin }
