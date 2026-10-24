// What this file is:
// ImportedDeclarations checked signature and nominal adaptation.
// What it does:
// Builds the ordinary BindingImports DTO and rehydrates authenticated selected generic recipes.
// Why and how:
// One catalog owns semantic IDs; bundle handles survive raw collision inspection, and exact selected-definition equality precedes the existing rehydrator demand sequence.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

type PreparedImportedDeclarations =
    private
        { Context: SemanticContext
          Imports: BindingImports
          HirTemplates: HirFunctionTemplate list
          HirApplications: HirFunctionApplication list
          CanonicalDisjointFunctionKeys: Set<StableKey> }

module ImportedDeclarations =
    let private selectDefinition capsules (definition: GenericDefinition) =
        capsules
        |> List.tryFind (fun capsule ->
            (Projection.capsuleFacts capsule).Definitions
            |> List.exists (fun value -> value.DefinitionKey = definition.DefinitionKey))
        |> Option.map (fun capsule ->
            Projection.selectDefinition capsule definition.DefinitionKey
            |> Result.mapError (sprintf "%A")
            |> Result.bind (fun selected ->
                if Projection.selectedDefinitionFacts selected = definition then
                    Ok selected
                else
                    Error
                        $"BKI229 selected generic definition differs from admitted facts: {StableKey.value definition.DefinitionKey}"))
        |> Option.defaultValue (
            Error $"BKI229 authenticated generic definition is unavailable: {StableKey.value definition.DefinitionKey}"
        )

    let private constraintInterface (catalog: ImportedCatalog) (key: StableKey) =
        RehydratedInterfaces.tryConstraintInterface catalog.LocalDeclarations key

    let prepare
        (catalog: ImportedCatalog)
        (compilation: ImportedContractSet)
        (asyncAbis: (string * string) list)
        : Result<PreparedImportedDeclarations, string> =
        let resolveType = ImportedTypeCatalog.resolveType catalog
        let genericKind = ImportedTypeCatalog.genericKind catalog
        let substituteType = ImportedTypeCatalog.substituteType catalog
        let importedTypeDefinitions = catalog.TypeDefinitions
        let importedTypeApplications = catalog.TypeApplications
        let importedTypeConstructors = catalog.TypeConstructors

        let resolveOpaqueAccess (access: OpaqueAccessContract) : OpaqueAccess option =
            let construction =
                access.Construction |> List.map (fun key -> Map.tryFind key catalog.Types)

            let fields =
                access.Fields
                |> List.map (fun (owner, field) ->
                    match Map.tryFind owner catalog.Types, catalog.FieldsByKey.TryGetValue field with
                    | Some owner, (true, field) -> Some(owner, field)
                    | _ -> None)

            let operations =
                access.Operations
                |> List.map (fun (owner, field, mode, operation) ->
                    match Map.tryFind owner catalog.Types, catalog.FieldsByKey.TryGetValue field with
                    | Some owner, (true, field) -> Some(owner, field, mode, operation)
                    | _ -> None)

            if
                construction |> List.exists Option.isNone
                || fields |> List.exists Option.isNone
                || operations |> List.exists Option.isNone
            then
                None
            else
                Some
                    { Construction = construction |> List.choose id |> Set.ofList
                      Fields = fields |> List.choose id |> Set.ofList
                      Operations = operations |> List.choose id |> Set.ofList }

        let relations =
            compilation.Relations
            |> List.map (fun value -> value.Hash, value.Descriptor)
            |> Map.ofList

        let relation hashes =
            hashes
            |> List.collect (fun hash ->
                Map.tryFind hash relations
                |> Option.map RelationDescriptor.relations
                |> Option.defaultValue [])
            |> RelationDescriptor.create
            |> Result.defaultWith (fun _ -> invalidOp "verified relation composition failed")

        let builtins = SemanticContext.builtins catalog.Context

        let flagsFacts typeId =
            importedTypeDefinitions
            |> List.tryFind (fun definition -> definition.TypeId = typeId)
            |> Option.bind (fun definition ->
                match definition.Kind, definition.FiniteScalar with
                | FlagsEnumType, Some facts -> Some facts
                | _ -> None)

        let constant typeId value : BoundExpression =
            let range = SyntheticOrigin.range

            let literal kind : BoundExpression =
                { Kind = kind
                  Type = typeId
                  Origin = range }

            match value with
            | FloatBitsConstantContract bits -> literal (BoundFloatConstant bits)
            | Int32ConstantContract value -> literal (BoundInt32Constant value)
            | Int64ConstantContract value -> literal (BoundInt64Constant value)
            | UnsignedConstantContract value ->
                match flagsFacts typeId with
                | Some facts ->
                    { Kind =
                        BoundUnary(
                            BoundIntegerConvert TruncatingIntegerConversion,
                            FiniteScalarBinding.bitsConstant builtins range facts value
                        )
                      Type = typeId
                      Origin = range }
                | None -> literal (BoundUnsignedConstant value)
            | BooleanConstantContract value -> literal (BoundBooleanConstant value)
            | TextConstantContract value -> literal (BoundStringConstant value)
            | UnitConstantContract -> literal BoundUnitConstant
            | ScalarRecipeConstantContract key ->
                let identity = resolveType key
                // The verified key must name the same scalar type. Resolution
                // may materialize the row, so read the catalog after resolveType.
                match
                    ImportedTypeCatalog.constantArguments catalog
                    |> List.tryFind (fun argument -> argument.TypeId = identity)
                with
                | Some argument when argument.Term.ValueType = typeId ->
                    Meta.expressionOfConstantTerm range argument.Term
                | _ -> invalidOp "verified associated recipe lost its exact scalar identity during import"

        let importedInterfaces =
            compilation.Contracts
            |> List.choose (fun contract ->
                match contract.Shape, Map.tryFind contract.DeclarationKey catalog.LocalDeclarations with
                | InterfaceDeclaration interface', Some(RehydratedInterface interfaceId) ->
                    let constraintFor (constraint': ConstraintContract) : SemanticConstraint option =
                        constraintInterface catalog constraint'.InterfaceKey
                        |> Option.map (fun requiredId ->
                            { Subject = resolveType constraint'.SubjectTypeKey
                              InterfaceId = requiredId
                              Arguments = constraint'.ArgumentTypeKeys |> List.map resolveType })

                    let constraints: SemanticConstraint list =
                        interface'.Constraints |> List.choose constraintFor

                    let methods =
                        interface'.Methods
                        |> List.choose (fun method' ->
                            match Map.tryFind method'.MemberKey catalog.LocalDeclarations with
                            | Some(RehydratedFunction(functionId, _)) ->
                                Some
                                    { FunctionId = functionId
                                      Name = method'.Name
                                      HasReceiver = method'.HasReceiver
                                      GenericParameters =
                                        method'.GenericParameters
                                        |> List.map (fun (name, key) ->
                                            { TypeId = resolveType key
                                              Name = name
                                              Kind = genericKind key })
                                      Constraints = method'.Constraints |> List.choose constraintFor
                                      ParameterNames = method'.Parameters |> List.map _.Name
                                      ParameterRoles = method'.Parameters |> List.map _.Role
                                      ParameterModes = method'.Parameters |> List.map _.Mode
                                      ParameterTypes = method'.Parameters |> List.map (_.TypeKey >> resolveType)
                                      TakeFailureDispositions =
                                        method'.TakeFailureDispositions
                                        |> List.choose (fun (index, values) ->
                                            let values =
                                                values
                                                |> List.map (function
                                                    | ReturnedContract -> Some Returned
                                                    | TransferredContract key -> Some(Transferred(resolveType key))
                                                    | EnvironmentDischargedContract key ->
                                                        Some(EnvironmentDischarged(resolveType key))
                                                    | DischargedContract key ->
                                                        match Map.tryFind key catalog.LocalDeclarations with
                                                        | Some(RehydratedFunction(target, _)) ->
                                                            Some(Discharged target)
                                                        | _ -> None
                                                    | CommittedContract key ->
                                                        match Map.tryFind key catalog.LocalDeclarations with
                                                        | Some(RehydratedFunction(target, _)) ->
                                                            Some(Committed target)
                                                        | _ -> None
                                                    | InvokedContract _ ->
                                                        Some(Invoked(resolveType method'.Parameters[index].TypeKey))
                                                    // The key names the parameter's own type (BB1); any other
                                                    // key is refused (member review F5).
                                                    | ReclaimedContract key when
                                                        key = method'.Parameters[index].TypeKey
                                                        ->
                                                        Some(Reclaimed(resolveType key))
                                                    | ReclaimedContract _ -> None)

                                            if values |> List.forall Option.isSome then
                                                Some(index, values |> List.choose id)
                                            else
                                                None)
                                        |> OwnershipObligations.canonicalTakeFailureDispositions
                                      ResultType = resolveType method'.ResultType
                                      FailureType = method'.FailureType |> Option.map resolveType
                                      Pure = method'.Pure
                                      NoAlloc = method'.NoAlloc
                                      NonBlocking = method'.NonBlocking
                                      Effects = Set.ofList method'.Effects.Domains
                                      Blocking = method'.Effects.Blocking
                                      NoPanic = method'.NoPanic
                                      NoTrap = method'.NoTrap
                                      Execution =
                                        match method'.Execution with
                                        | DirectContract -> Direct
                                        | SelectableContract -> Selectable
                                        | SuspendingContract -> Suspending
                                      EntersRuntimeHost = method'.EntersRuntimeHost
                                      Relations = relation method'.Relations
                                      AccessSummary = AccessSummary.create method'.Accesses
                                      RelationApplications =
                                        method'.RelationApplications
                                        |> List.map (fun application ->
                                            { Name = application.Name
                                              Target = application.Target
                                              Source = application.Source })
                                      HasDefault = method'.DefaultImplementation.IsSome
                                      Origin = SyntheticOrigin.range
                                      DefaultImplementation =
                                        method'.DefaultImplementation
                                        |> Option.map (fun key ->
                                            match Map.tryFind key catalog.LocalDeclarations with
                                            | Some(RehydratedFunction(target, _)) -> target
                                            | _ ->
                                                invalidOp "authenticated interface default implementation is missing") }
                            | _ -> None)

                    Some
                        { InterfaceId = interfaceId
                          SelfTypeId = resolveType interface'.SelfTypeKey
                          SelfKind = genericKind interface'.SelfTypeKey
                          Name = contract.Name
                          Exported = true
                          DefaultNoop = interface'.DefaultNoop
                          Parameters =
                            interface'.GenericParameters
                            |> List.map (fun (name, key) ->
                                { TypeId = resolveType key
                                  Name = name
                                  Kind = genericKind key })
                          Constraints = constraints
                          AssociatedTypes =
                            interface'.AssociatedTypes
                            |> List.map (fun (name, key, value) ->
                                name, resolveType key, value |> Option.map resolveType)
                          AssociatedConstructors =
                            interface'.AssociatedConstructors
                            |> List.map (fun (name, key, arity, value) ->
                                name,
                                { TypeId = resolveType key
                                  Name = name
                                  Kind = ConstructorKind arity },
                                value |> Option.map resolveType)
                          AssociatedConsts =
                            interface'.AssociatedConsts
                            |> List.map (fun (name, typeKey, value) ->
                                let typeId = resolveType typeKey
                                name, typeId, value |> Option.map (constant typeId))
                          AssociatedRelations =
                            interface'.AssociatedRelations
                            |> List.map (fun (name, hash) -> name, ExactRelation relations[hash])
                          Methods = methods }
                | _ -> None)

        let genericDefinitions =
            compilation.Generics
            |> List.collect _.Definitions
            |> List.distinctBy _.DefinitionKey

        // Display names in the archive are identifiers, but default templates
        // remain unspellable implementation details in ordinary source lookup.
        let defaultTemplateNames =
            importedInterfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.choose (fun method' ->
                    method'.DefaultImplementation
                    |> Option.map (fun target -> target, $"{interface'.Name}.{method'.Name}.default")))
            |> Map.ofList

        let functionGenericNames =
            compilation.Contracts
            |> List.choose (fun contract ->
                match contract.Shape with
                | FunctionDeclaration callable -> Some(contract.DeclarationKey, callable.GenericParameters)
                | _ -> None)
            |> Map.ofList

        for definition in genericDefinitions do
            if not (catalog.LocalDeclarations.ContainsKey definition.DefinitionKey) then
                let functionId, next = SemanticContext.addFunction catalog.Context
                catalog.Context <- next
                let bodyId, next = SemanticContext.addBody catalog.Context
                catalog.Context <- next

                catalog.LocalDeclarations <-
                    Map.add definition.DefinitionKey (RehydratedFunction(functionId, bodyId)) catalog.LocalDeclarations

        // Inherited defaults of another package travel as reconstructed rows (decision CP2).
        let genericApplications =
            (compilation.Generics |> List.collect _.Applications)
            @ Projection.inheritedDefaultApplications
                (compilation.Contracts
                 @ (compilation.Generics |> List.collect _.PrivateDeclarations))
                (compilation.Conformances
                 @ (compilation.Generics |> List.collect _.PrivateConformances))
            |> List.distinctBy _.ApplicationKey

        let applicationIds =
            genericApplications
            |> List.map (fun application ->
                let functionId, next = SemanticContext.addFunction catalog.Context
                catalog.Context <- next
                let bodyId, next = SemanticContext.addBody catalog.Context
                catalog.Context <- next
                application.ApplicationKey, (functionId, bodyId))
            |> Map.ofList

        let importedConformanceIds =
            compilation.Conformances
            |> List.map (fun conformance ->
                let conformanceId, next = SemanticContext.addConformance catalog.Context
                catalog.Context <- next
                conformance.ConformanceKey, conformanceId)
            |> Map.ofList

        let importedConformances: SemanticConformance list =
            compilation.Conformances
            |> List.choose (fun conformance ->
                match Map.tryFind conformance.InterfaceKey catalog.LocalDeclarations with
                | Some(RehydratedInterface interfaceId) ->
                    let conformanceId = importedConformanceIds[conformance.ConformanceKey]

                    let interface' = importedInterfaces |> List.find (_.InterfaceId >> (=) interfaceId)

                    let interfaceContract =
                        compilation.Contracts
                        |> List.pick (fun declaration ->
                            match declaration.Shape with
                            | InterfaceDeclaration shape when declaration.DeclarationKey = conformance.InterfaceKey ->
                                Some shape
                            | _ -> None)

                    let constantSubstitution =
                        [ yield interfaceContract.SelfTypeKey, conformance.TargetTypeKey
                          yield!
                              List.zip
                                  (interfaceContract.GenericParameters |> List.map snd)
                                  conformance.InterfaceArguments
                          for name, slot, _ in interfaceContract.AssociatedTypes do
                              match conformance.AssociatedItems |> List.find (fst >> (=) name) |> snd with
                              | AssociatedTypeContract key -> yield slot, key
                              | _ -> () ]
                        |> Map.ofList

                    let associatedTypes, associatedConstructors, associatedConsts, associatedRelations =
                        (([], [], [], []), conformance.AssociatedItems)
                        ||> List.fold (fun (types', constructors', consts, relations') (name, item) ->
                            match item with
                            | AssociatedTypeContract key ->
                                (name, resolveType key) :: types', constructors', consts, relations'
                            | AssociatedConstructorContract(_, key) ->
                                types', (name, resolveType key) :: constructors', consts, relations'
                            | AssociatedConstContract value ->
                                let _, typeKey, _ =
                                    interfaceContract.AssociatedConsts
                                    |> List.find (fun (item, _, _) -> item = name)

                                let typeId = substituteType constantSubstitution typeKey |> resolveType

                                types', constructors', (name, constant typeId value) :: consts, relations'
                            | AssociatedRelationContract hash ->
                                types', constructors', consts, (name, ExactRelation relations[hash]) :: relations')

                    let bindings =
                        conformance.MemberBindings
                        |> List.choose
                            (fun
                                { Slot = contract
                                  Target = bound
                                  Kind = kind } ->
                                let boundFunction =
                                    Map.tryFind bound applicationIds
                                    |> Option.map (fun (functionId, bodyId) -> RehydratedFunction(functionId, bodyId))
                                    |> Option.orElseWith (fun () -> Map.tryFind bound catalog.LocalDeclarations)

                                match Map.tryFind contract catalog.LocalDeclarations, boundFunction with
                                | Some(RehydratedFunction(contractId, _)), Some(RehydratedFunction(boundId, _)) ->
                                    Some
                                        { Slot = contractId
                                          Target = boundId
                                          Kind = kind }
                                | _ -> None)

                    let imported: SemanticConformance =
                        { ConformanceId = conformanceId
                          DeclarationKey = Some(StableKey.value conformance.ConformanceKey)
                          ParentConformanceId =
                            conformance.ParentConformanceKey
                            |> Option.bind (fun parent -> Map.tryFind parent importedConformanceIds)
                          Parameters =
                            conformance.GenericParameters
                            |> List.mapi (fun index key ->
                                { TypeId = resolveType key
                                  Name = $"T{index}"
                                  Kind =
                                    conformance.ConstructorParameters
                                    |> List.tryFind (fst >> (=) key)
                                    |> Option.map (snd >> ConstructorKind)
                                    |> Option.orElseWith (fun () ->
                                        conformance.ConstantParameters
                                        |> List.tryFind (fst >> (=) key)
                                        |> Option.map (snd >> resolveType >> ConstKind))
                                    |> Option.defaultValue ConcreteTypeKind })
                          TargetTypeId = resolveType conformance.TargetTypeKey
                          Constraints =
                            conformance.Constraints
                            |> List.map (fun value ->
                                { Subject = resolveType value.SubjectTypeKey
                                  InterfaceId =
                                    (match constraintInterface catalog value.InterfaceKey with
                                     | Some id -> id
                                     | None -> invalidOp "authenticated conformance prerequisite interface is missing")
                                  Arguments = value.ArgumentTypeKeys |> List.map resolveType })
                          InterfaceId = interfaceId
                          InterfaceArguments = conformance.InterfaceArguments |> List.map resolveType
                          AssociatedTypes =
                            interface'.AssociatedTypes
                            |> List.map (fun (name, _, _) -> associatedTypes |> List.find (fst >> (=) name))
                          AssociatedConstructors =
                            interface'.AssociatedConstructors
                            |> List.map (fun (name, _, _) -> associatedConstructors |> List.find (fst >> (=) name))
                          AssociatedConsts =
                            interface'.AssociatedConsts
                            |> List.map (fun (name, _, _) -> associatedConsts |> List.find (fst >> (=) name))
                          AssociatedRelations =
                            interface'.AssociatedRelations
                            |> List.map (fun (name, _) -> associatedRelations |> List.find (fst >> (=) name))
                          MethodBindings = bindings }

                    Some imported
                | _ -> None)

        let exactMemberOwner declarationKey =
            let declaration = StableKey.value declarationKey

            catalog.Types
            |> Map.toList
            |> List.choose (fun (key, typeId) ->
                let prefix = StableKey.value key + "/member/"

                if declaration.StartsWith(prefix, StringComparison.Ordinal) then
                    let memberName = declaration.Substring(prefix.Length)

                    if memberName <> "" && not (memberName.Contains("/", StringComparison.Ordinal)) then
                        Some(key, typeId)
                    else
                        None
                else
                    None)
            |> function
                | [ owner ] -> Some owner
                | _ -> None

        // Eq/Hash fulfillment is projected under the conformance key, so
        // exactMemberOwner cannot see it. Recover the receiver type as owner so
        // import does not treat Equals/Hash as free functions (SEM188). Skip
        // recovery when an inherent member already claimed that name; otherwise
        // Writer.Write would shadow Output.Write and demand Change (SEM122).
        let claimedOwnedSlots (functions: ImportedFunction list) =
            functions
            |> List.choose (fun imported ->
                imported.OwnerTypeId
                |> Option.map (fun owner -> (imported.HasReceiver, owner, imported.Name)))
            |> Set.ofList

        let recoverUnclaimedOwner allowUnnamedSelf claimed (imported: ImportedFunction) =
            match imported.OwnerTypeId with
            | Some _ -> imported
            | None when imported.HasReceiver && not imported.ParameterTypes.IsEmpty ->
                let selfType = imported.ParameterTypes.Head

                if Set.contains (imported.HasReceiver, selfType, imported.Name) claimed then
                    imported
                else
                    let named =
                        catalog.Types
                        |> Map.tryPick (fun _ typeId -> if typeId = selfType then Some typeId else None)

                    match named with
                    | Some owner ->
                        { imported with
                            OwnerTypeId = Some owner }
                    | None when allowUnnamedSelf ->
                        { imported with
                            OwnerTypeId = Some selfType }
                    | None -> imported
            | None -> imported

        let importedTemplates =
            genericDefinitions
            |> fun definitions ->
                let applications = genericApplications

                let rootParameters =
                    compilation.Generics
                    |> List.collect (fun capsule ->
                        capsule.Definitions
                        |> List.filter (fun definition -> definition.DefinitionKey = capsule.DefinitionKey)
                        |> List.collect _.GenericParameters)
                    |> List.distinct

                let rootTypeIds =
                    rootParameters |> List.map (fun key -> key, resolveType key) |> Map.ofList

                let genericTypeIds = Dictionary<StableKey, TypeId>()

                for KeyValue(key, typeId) in rootTypeIds do
                    genericTypeIds.Add(key, typeId)

                for domain in applications |> List.choose _.GenerativeDomain |> List.distinct do
                    if not (genericTypeIds.ContainsKey domain) then
                        let typeId, next = SemanticContext.addType catalog.Context
                        catalog.Context <- next
                        genericTypeIds.Add(domain, typeId)

                let genericType key =
                    match genericTypeIds.TryGetValue key with
                    | true, typeId -> typeId
                    | false, _ ->
                        let typeId =
                            Map.tryFind key catalog.Types
                            |> Option.defaultWith (fun () ->
                                let typeId, next = SemanticContext.addType catalog.Context
                                catalog.Context <- next
                                catalog.Types <- Map.add key typeId catalog.Types
                                typeId)

                        genericTypeIds.Add(key, typeId)
                        typeId

                let definitionTypes =
                    definitions
                    |> List.map (fun definition ->
                        definition.DefinitionKey,
                        (definition.GenericParameters
                         |> List.map genericType
                         |> List.zip definition.GenericParameters
                         |> Map.ofList))
                    |> Map.ofList

                let definitionIds =
                    definitions
                    |> List.map (fun definition ->
                        match Map.tryFind definition.DefinitionKey catalog.LocalDeclarations with
                        | Some(RehydratedFunction(functionId, bodyId)) ->
                            definition.DefinitionKey, (functionId, bodyId)
                        | _ ->
                            let functionId, next = SemanticContext.addFunction catalog.Context
                            catalog.Context <- next
                            let bodyId, next = SemanticContext.addBody catalog.Context
                            catalog.Context <- next
                            definition.DefinitionKey, (functionId, bodyId))
                    |> Map.ofList

                let resolveDefinitionType (definition: GenericDefinition) key =
                    Map.tryFind key definitionTypes[definition.DefinitionKey]
                    |> Option.orElseWith (fun () -> Map.tryFind key catalog.Types)

                let resolveAll values =
                    if values |> List.forall Option.isSome then
                        Some(values |> List.choose id)
                    else
                        None

                let sequence values =
                    values
                    |> List.fold
                        (fun state value ->
                            state
                            |> Result.bind (fun accumulated -> value |> Result.map (fun item -> item :: accumulated)))
                        (Ok [])
                    |> Result.map List.rev

                let resolveFunction key =
                    Map.tryFind key definitionIds
                    |> Option.map fst
                    |> Option.orElseWith (fun () -> Map.tryFind key applicationIds |> Option.map fst)
                    |> Option.orElseWith (fun () ->
                        match Map.tryFind key catalog.LocalDeclarations with
                        | Some(RehydratedFunction(functionId, _)) -> Some functionId
                        | _ -> None)

                let resolveTakeFailureDispositions (definition: GenericDefinition) (parameterTypes: TypeId list) =
                    definition.TakeFailureDispositions
                    |> List.map (fun (index, dispositions) ->
                        dispositions
                        |> List.map (function
                            | ReturnedContract -> Ok Returned
                            | TransferredContract key ->
                                resolveDefinitionType definition key
                                |> Option.map (Transferred >> Ok)
                                |> Option.defaultValue (
                                    Error "BKI229 generic take-failure type identity is unavailable"
                                )
                            | EnvironmentDischargedContract key ->
                                resolveDefinitionType definition key
                                |> Option.map (EnvironmentDischarged >> Ok)
                                |> Option.defaultValue (
                                    Error "BKI229 generic callable cleanup type identity is unavailable"
                                )
                            | DischargedContract key ->
                                resolveFunction key
                                |> Option.map (Discharged >> Ok)
                                |> Option.defaultValue (
                                    Error "BKI229 generic take-failure discharge identity is unavailable"
                                )
                            | CommittedContract key ->
                                resolveFunction key
                                |> Option.map (Committed >> Ok)
                                |> Option.defaultValue (
                                    Error "BKI229 generic take-failure commit identity is unavailable"
                                )
                            | InvokedContract _ ->
                                parameterTypes
                                |> List.tryItem index
                                |> Option.map (Invoked >> Ok)
                                |> Option.defaultValue (
                                    Error "BKI229 generic take-failure parameter index is unavailable"
                                )
                            | ReclaimedContract key ->
                                // The key names the parameter's own type (BB1, member review F5).
                                match List.tryItem index parameterTypes, List.tryItem index definition.Parameters with
                                | Some parameterType, Some parameter when parameter.TypeKey = key ->
                                    Ok(Reclaimed parameterType)
                                | Some _, Some _ ->
                                    Error "BKI229 generic take-failure reclaimed type is not the parameter's"
                                | _ -> Error "BKI229 generic take-failure parameter index is unavailable")
                        |> sequence
                        |> Result.map (fun dispositions -> index, dispositions))
                    |> sequence
                    |> Result.map OwnershipObligations.canonicalTakeFailureDispositions

                definitions
                |> List.map (fun (definition: GenericDefinition) ->
                    let functionId, bodyId = definitionIds[definition.DefinitionKey]

                    let parameterTypes =
                        definition.Parameters
                        |> List.map (fun parameter -> resolveDefinitionType definition parameter.TypeKey)
                        |> resolveAll

                    let resultType = resolveDefinitionType definition definition.ResultType

                    let failureType =
                        match definition.FailureType with
                        | None -> Some None
                        | Some key -> resolveDefinitionType definition key |> Option.map Some

                    let constraints: SemanticConstraint list option =
                        definition.Constraints
                        |> List.map (fun constraint' ->
                            match
                                resolveDefinitionType definition constraint'.SubjectTypeKey,
                                constraintInterface catalog constraint'.InterfaceKey,
                                constraint'.ArgumentTypeKeys
                                |> List.map (resolveDefinitionType definition)
                                |> resolveAll
                            with
                            | Some subject, Some interfaceId, Some arguments ->
                                Some(
                                    { Subject = subject
                                      InterfaceId = interfaceId
                                      Arguments = arguments }
                                    : SemanticConstraint
                                )
                            | _ -> None)
                        |> resolveAll

                    let takeFailureDispositions =
                        parameterTypes
                        |> Option.map (resolveTakeFailureDispositions definition)
                        |> Option.defaultValue (Error "BKI230 generic parameter type is unavailable")

                    match parameterTypes, resultType, failureType, constraints, takeFailureDispositions with
                    | None, _, _, _, _ -> Error "BKI230 generic parameter type is unavailable"
                    | _, None, _, _, _ -> Error "BKI231 generic result type is unavailable"
                    | _, _, None, _, _ -> Error "BKI232 generic failure type is unavailable"
                    | _, _, _, None, _ -> Error "BKI237 generic constraint is unavailable"
                    | _, _, _, _, Error problem -> Error problem
                    | Some parameterTypes,
                      Some resultType,
                      Some failureType,
                      Some constraints,
                      Ok takeFailureDispositions ->
                        Ok
                            { Function =
                                { FunctionId = functionId
                                  BodyId = bodyId
                                  Name =
                                    Map.tryFind functionId defaultTemplateNames
                                    |> Option.defaultValue (StableKey.name definition.DefinitionKey)
                                  DeclarationKey = StableKey.value definition.DefinitionKey
                                  LinkName = StableKey.value definition.DefinitionKey
                                  Ffi = None
                                  UnsafeCallerObligation = definition.UnsafeCallerObligation
                                  ConcurrencyPrimitive = definition.ConcurrencyPrimitive
                                  RuntimeLinkRole = definition.RuntimeLinkRole
                                  OwnerTypeId = exactMemberOwner definition.DefinitionKey |> Option.map snd
                                  IsCleanup = definition.IsCleanup
                                  HasReceiver =
                                    definition.Parameters
                                    |> List.tryHead
                                    |> Option.exists (fun parameter -> parameter.Name = "self")
                                  ParameterNames = definition.Parameters |> List.map _.Name
                                  ParameterRoles = definition.Parameters |> List.map _.Role
                                  ParameterModes = definition.Parameters |> List.map _.Mode
                                  ParameterTypes = parameterTypes
                                  TakeFailureDispositions = takeFailureDispositions
                                  TakeRetentions = definition.TakeRetentions
                                  ResultType = resultType
                                  FailureType = failureType
                                  Pure = definition.Pure
                                  NoAlloc = definition.NoAlloc
                                  NonBlocking = definition.NonBlocking
                                  Effects = Set.ofList definition.Effects.Domains
                                  Blocking = definition.Effects.Blocking
                                  MayPanic = definition.MayPanic
                                  MayTrap = definition.MayTrap
                                  ActualExecution =
                                    match definition.ActualExecution with
                                    | DirectContract -> Direct
                                    | SelectableContract -> Selectable
                                    | SuspendingContract -> Suspending
                                  Execution =
                                    match definition.Execution with
                                    | DirectContract -> Direct
                                    | SelectableContract -> Selectable
                                    | SuspendingContract -> Suspending
                                  EntersRuntimeHost = definition.EntersRuntimeHost
                                  AsyncAbiDigest = None
                                  Relations = relation definition.Relations
                                  LockOrder = definition.LockOrder
                                  AccessSummary = AccessSummary.create definition.Accesses
                                  OpaqueAccess = definition.OpaqueAccess |> Option.bind resolveOpaqueAccess
                                  // A capsule's relations are re-derived at each instantiation.
                                  StatedRelations = false }
                              GenericParameters =
                                let named =
                                    Map.tryFind definition.DefinitionKey functionGenericNames
                                    |> Option.defaultValue []

                                definition.GenericParameters
                                |> List.mapi (fun index key ->
                                    let encodedName =
                                        named
                                        |> List.tryPick (fun (name, namedKey) ->
                                            if namedKey = key then Some name else None)

                                    let name =
                                        encodedName
                                        |> Option.defaultValue ((StableKey.value key).Split('/') |> Array.last)

                                    { TypeId = genericType key
                                      Name = if name = "" then $"T{index}" else name
                                      Kind = genericKind key })
                              GenerativeParameter =
                                definition.GenerativeParameter
                                |> Option.bind (fun key ->
                                    definition.GenericParameters |> List.tryFind ((=) key) |> Option.map genericType)
                              Constraints = constraints
                              Pure = definition.Pure
                              NoAlloc = definition.NoAlloc
                              NonBlocking = definition.NonBlocking
                              Effects = Set.ofList definition.Effects.Domains
                              Blocking = definition.Effects.Blocking })
                |> List.fold
                    (fun state value ->
                        state
                        |> Result.bind (fun accumulated ->
                            value |> Result.map (fun template -> template :: accumulated)))
                    (Ok [])
                |> Result.map List.rev
                |> Result.bind (fun headers ->
                    let claimed =
                        claimedOwnedSlots (headers |> List.map (fun header -> header.Function))

                    let headers =
                        headers
                        |> List.map (fun header ->
                            { header with
                                Function = recoverUnclaimedOwner true claimed header.Function })

                    // A conformance member template of a built-in owner
                    // (`conform i32 to DisplayFormat` with a generic method)
                    // is owned by that built-in type, which every package has.
                    let importedGenericTypes =
                        [ yield! BuiltinTypeIdentity.all |> List.map (fst >> BuiltinTypes.id builtins)
                          yield! importedTypeDefinitions |> List.map _.TypeId
                          yield! importedTypeApplications |> List.map _.TypeId
                          yield! importedTypeConstructors |> List.map _.TypeId
                          yield!
                              headers
                              |> List.collect (fun header -> header.GenericParameters |> List.map _.TypeId) ]
                        |> Set.ofList

                    match
                        headers
                        |> List.tryFind (fun header ->
                            header.Function.OwnerTypeId
                            |> Option.exists (importedGenericTypes.Contains >> not))
                    with
                    | Some header ->
                        Error
                            $"BKI239 imported generic owner is unavailable: {header.Function.DeclarationKey} owner={header.Function.OwnerTypeId |> Option.map TypeId.value}"
                    | None ->
                        definitions
                        |> List.map (fun definition ->
                            let functionId, bodyId = definitionIds[definition.DefinitionKey]

                            let header =
                                headers |> List.find (fun header -> header.Function.FunctionId = functionId)

                            let parameters =
                                header.Function.ParameterTypes
                                |> List.mapi (fun index typeId ->
                                    let localId, next = SemanticContext.addLocal catalog.Context
                                    catalog.Context <- next

                                    { LocalId = localId
                                      Role = header.Function.ParameterRoles[index]
                                      Mode = header.Function.ParameterModes[index]
                                      Type = typeId
                                      Origin = SyntheticOrigin.range })

                            let allocateLocal () =
                                let value, next = SemanticContext.addLocal catalog.Context
                                catalog.Context <- next
                                value

                            let allocateCleanup () =
                                let value, next = SemanticContext.addCleanup catalog.Context
                                catalog.Context <- next
                                value

                            let resolveInterface key = constraintInterface catalog key

                            let takeFailureDispositions =
                                resolveTakeFailureDispositions definition header.Function.ParameterTypes

                            takeFailureDispositions
                            |> Result.bind (fun takeFailureDispositions ->
                                selectDefinition compilation.GenericAuthorities definition
                                |> Result.map (fun selected -> takeFailureDispositions, selected))
                            |> Result.bind (fun (takeFailureDispositions, selected) ->
                                Projection.rehydrateGenericBody
                                    selected
                                    (resolveDefinitionType definition)
                                    resolveFunction
                                    resolveInterface
                                    (fun key ->
                                        match catalog.FieldsByKey.TryGetValue key with
                                        | true, fieldId -> Some fieldId
                                        | _ -> None)
                                    (fun key ->
                                        match catalog.CasesByKey.TryGetValue key with
                                        | true, caseId -> Some caseId
                                        | _ -> None)
                                    allocateLocal
                                    allocateCleanup
                                    parameters
                                |> Result.mapError (fun problem -> $"{problem}")
                                |> Result.map (fun (statements, unsafeCalls) ->
                                    let body: HirBody =
                                        { BodyId = bodyId
                                          FunctionId = functionId
                                          ModuleName =
                                            StableKey.value definition.DefinitionKey |> fun key -> key.Split('/')[1]
                                          Name = header.Function.Name
                                          StableKey = FunctionKeys.declared definition.DefinitionKey
                                          OwnerTypeId = header.Function.OwnerTypeId
                                          IsCleanup = definition.IsCleanup
                                          HasReceiver = header.Function.HasReceiver
                                          UnsafeCallerObligation = definition.UnsafeCallerObligation
                                          Pure = header.Pure
                                          NoAlloc = header.NoAlloc
                                          NonBlocking = header.NonBlocking
                                          // The projected contract, as the importing binder reads it.
                                          Infallible = header.Function.FailureType.IsNone
                                          NoPanic = not header.Function.MayPanic
                                          NoTrap = not header.Function.MayTrap
                                          Effects = Set.ofList definition.Effects.Domains
                                          Blocking = definition.Effects.Blocking
                                          CompilerPrimitive = definition.CompilerPrimitive
                                          ConcurrencyPrimitive = definition.ConcurrencyPrimitive
                                          RuntimeLinkRole = definition.RuntimeLinkRole
                                          ActualExecution = header.Function.ActualExecution
                                          PublishedExecution = header.Function.Execution
                                          EntersRuntimeHost = header.Function.EntersRuntimeHost
                                          Relations = header.Function.Relations
                                          AccessSummary = header.Function.AccessSummary
                                          Parameters = parameters
                                          TakeFailureDispositions = takeFailureDispositions
                                          TakeRetentions = definition.TakeRetentions
                                          ResultType = header.Function.ResultType
                                          FailureType = header.Function.FailureType
                                          UnsafeCalls = unsafeCalls
                                          Statements = statements
                                          Origin = SyntheticOrigin.range }

                                    { Body = body
                                      Parameters =
                                        header.GenericParameters
                                        |> List.map (fun parameter ->
                                            { TypeId = parameter.TypeId
                                              Kind = parameter.Kind })
                                      GenerativeParameter = header.GenerativeParameter
                                      Constraints = header.Constraints })))
                        |> List.fold
                            (fun state value ->
                                state
                                |> Result.bind (fun accumulated ->
                                    value |> Result.map (fun template -> template :: accumulated)))
                            (Ok [])
                        |> Result.bind (fun templates ->
                            let templatePrimitives =
                                templates
                                |> List.map (fun template ->
                                    template.Body.FunctionId, template.Body.ConcurrencyPrimitive)
                                |> Map.ofList

                            let templateEffects =
                                [ yield!
                                      templates
                                      |> List.map (fun template ->
                                          template.Body.FunctionId, (template.Body.Effects, template.Body.Blocking))
                                  yield!
                                      importedInterfaces
                                      |> List.collect _.Methods
                                      |> List.map (fun method' ->
                                          method'.FunctionId, (method'.Effects, method'.Blocking)) ]
                                |> Map.ofList

                            applications
                            |> List.map (fun application ->
                                let templateFunctionId =
                                    Map.tryFind application.TemplateKey definitionIds
                                    |> Option.map fst
                                    |> Option.orElseWith (fun () ->
                                        match Map.tryFind application.TemplateKey catalog.LocalDeclarations with
                                        | Some(RehydratedFunction(functionId, _)) -> Some functionId
                                        | _ -> None)

                                match
                                    templateFunctionId,
                                    application.ArgumentKeys
                                    |> List.map (fun key ->
                                        match genericTypeIds.TryGetValue key with
                                        | true, typeId -> Some typeId
                                        | _ -> Map.tryFind key catalog.Types)
                                    |> resolveAll
                                with
                                | Some templateFunctionId, Some arguments ->
                                    let functionId, bodyId = applicationIds[application.ApplicationKey]

                                    Ok(
                                        { FunctionId = functionId
                                          BodyId = bodyId
                                          TemplateFunctionId = templateFunctionId
                                          ConcurrencyPrimitive =
                                            Map.tryFind templateFunctionId templatePrimitives
                                            |> Option.defaultValue None
                                          Effects =
                                            Map.tryFind templateFunctionId templateEffects
                                            |> Option.map fst
                                            |> Option.defaultValue Set.empty
                                          Blocking =
                                            Map.tryFind templateFunctionId templateEffects
                                            |> Option.map snd
                                            |> Option.defaultValue BlockingUnknown
                                          Arguments = arguments
                                          GenerativeDomain =
                                            application.GenerativeDomain
                                            |> Option.bind (fun key ->
                                                match genericTypeIds.TryGetValue key with
                                                | true, typeId -> Some typeId
                                                | _ -> Map.tryFind key catalog.Types)
                                          LocalIds = []
                                          InstantiationOrigin = None
                                          Concrete = application.Concrete
                                          Relations = RelationDescriptor.unspecified }
                                        : HirFunctionApplication
                                    )
                                | _ ->
                                    Error
                                        $"BKI238 generic application identity is unavailable: {application.ApplicationKey}, template={templateFunctionId}, missing arguments={application.ArgumentKeys
                                                                                                                                                                              |> List.filter (fun key -> not (genericTypeIds.ContainsKey key) && not (catalog.Types.ContainsKey key))}")
                            |> List.fold
                                (fun state value ->
                                    state
                                    |> Result.bind (fun accumulated ->
                                        value |> Result.map (fun application -> application :: accumulated)))
                                (Ok [])
                            |> Result.map (fun applications -> headers, List.rev templates, List.rev applications)))

        let importedOwner (declarationKey: StableKey) = exactMemberOwner declarationKey

        let importedConstants =
            compilation.Contracts
            |> List.choose (fun contract ->
                match contract.Shape with
                | ConstantDeclaration(typeKey, value) ->
                    Some
                        { DeclarationKey = StableKey.value contract.DeclarationKey
                          Constant =
                            { Name = contract.Name
                              OwnerTypeId = importedOwner contract.DeclarationKey |> Option.map snd
                              Exported = false
                              Imported = true
                              Value = constant (resolveType typeKey) value
                              Origin = SyntheticOrigin.range } }
                | _ -> None)

        let importedFunctions =
            compilation.Contracts
            |> List.choose (fun contract ->
                match contract.Shape, Map.tryFind contract.DeclarationKey catalog.LocalDeclarations with
                | FunctionDeclaration callable, Some(RehydratedFunction(functionId, bodyId)) when
                    contract.GenericCapsule.IsNone && contract.CodeSymbol.IsSome
                    ->
                    let relationAtoms =
                        contract.Relations
                        |> List.collect (fun hash ->
                            Map.tryFind hash relations
                            |> Option.map RelationDescriptor.relations
                            |> Option.defaultValue [])

                    RelationDescriptor.create relationAtoms
                    |> Result.toOption
                    |> Option.bind (fun relation ->
                        let dispositions =
                            callable.TakeFailureDispositions
                            |> List.map (fun (index, values) ->
                                values
                                |> List.map (function
                                    | ReturnedContract -> Some Returned
                                    | TransferredContract key -> Some(Transferred(resolveType key))
                                    | EnvironmentDischargedContract key ->
                                        Some(EnvironmentDischarged(resolveType key))
                                    | DischargedContract key ->
                                        match Map.tryFind key catalog.LocalDeclarations with
                                        | Some(RehydratedFunction(target, _)) -> Some(Discharged target)
                                        | _ -> None
                                    | CommittedContract key ->
                                        match Map.tryFind key catalog.LocalDeclarations with
                                        | Some(RehydratedFunction(target, _)) -> Some(Committed target)
                                        | _ -> None
                                    | InvokedContract _ ->
                                        Some(Invoked(resolveType callable.Parameters[index].TypeKey))
                                    | ReclaimedContract key when key = callable.Parameters[index].TypeKey ->
                                        Some(Reclaimed(resolveType key))
                                    | ReclaimedContract _ -> None)
                                |> fun resolved ->
                                    if resolved |> List.forall Option.isSome then
                                        Some(index, resolved |> List.choose id)
                                    else
                                        None)

                        if dispositions |> List.forall Option.isSome then
                            let owner = importedOwner contract.DeclarationKey

                            Some
                                { FunctionId = functionId
                                  BodyId = bodyId
                                  Name = contract.Name
                                  DeclarationKey = StableKey.value contract.DeclarationKey
                                  LinkName = contract.CodeSymbol |> Option.get
                                  Ffi = callable.Ffi
                                  UnsafeCallerObligation = callable.UnsafeCallerObligation
                                  IsCleanup = callable.IsCleanup
                                  OwnerTypeId = owner |> Option.map snd
                                  ConcurrencyPrimitive = callable.ConcurrencyPrimitive
                                  RuntimeLinkRole = callable.RuntimeLinkRole
                                  HasReceiver = callable.HasReceiver
                                  ParameterNames = callable.Parameters |> List.map _.Name
                                  ParameterRoles = callable.Parameters |> List.map _.Role
                                  ParameterModes = callable.Parameters |> List.map _.Mode
                                  ParameterTypes = callable.Parameters |> List.map (_.TypeKey >> resolveType)
                                  TakeFailureDispositions =
                                    dispositions
                                    |> List.choose id
                                    |> OwnershipObligations.canonicalTakeFailureDispositions
                                  TakeRetentions = callable.TakeRetentions
                                  ResultType = resolveType callable.ResultType
                                  FailureType = callable.FailureType |> Option.map resolveType
                                  Pure = callable.Pure
                                  NoAlloc = callable.NoAlloc
                                  NonBlocking = callable.NonBlocking
                                  Effects = Set.ofList callable.Effects.Domains
                                  Blocking = callable.Effects.Blocking
                                  MayPanic = callable.MayPanic
                                  MayTrap = callable.MayTrap
                                  ActualExecution =
                                    match callable.ActualExecution with
                                    | DirectContract -> Direct
                                    | SelectableContract -> Selectable
                                    | SuspendingContract -> Suspending
                                  Execution =
                                    match callable.Execution with
                                    | DirectContract -> Direct
                                    | SelectableContract -> Selectable
                                    | SuspendingContract -> Suspending
                                  EntersRuntimeHost = callable.EntersRuntimeHost
                                  AsyncAbiDigest =
                                    asyncAbis
                                    |> List.tryPick (fun (symbol, digest) ->
                                        if symbol = contract.CodeSymbol.Value then
                                            Some digest
                                        else
                                            None)
                                  Relations = relation
                                  LockOrder = callable.LockOrder
                                  AccessSummary = AccessSummary.create callable.Accesses
                                  OpaqueAccess = callable.OpaqueAccess |> Option.bind resolveOpaqueAccess
                                  StatedRelations = callable.StatedRelations }
                        else
                            None)
                | _ -> None)
            |> fun exact -> exact |> List.map (recoverUnclaimedOwner false (claimedOwnedSlots exact))

        // The source names the consumer's imports bind, each resolved to the identity its key
        // names (decision M10). A key that names a nested member or no rehydrated declaration names
        // nothing.
        let importedNames () : ImportedNames =
            let constantKeys =
                importedConstants
                |> List.filter (fun imported -> imported.Constant.OwnerTypeId.IsNone)
                |> List.map _.DeclarationKey
                |> Set.ofList

            let identity (key: StableKey) =
                let text = StableKey.value key

                if StableKey.isMember key then
                    None
                else
                    match Map.tryFind key catalog.Types with
                    | Some typeId -> Some(ImportedName.Type typeId)
                    | None ->
                        match Map.tryFind key catalog.LocalDeclarations with
                        | Some(RehydratedInterface interfaceId) -> Some(ImportedName.Interface interfaceId)
                        | Some(RehydratedFunction(functionId, _)) -> Some(ImportedName.Function functionId)
                        | _ ->
                            match Map.tryFind key catalog.TypeAliasesByKey with
                            | Some alias -> Some(ImportedName.Alias alias)
                            | None when constantKeys.Contains text -> Some(ImportedName.Constant text)
                            | None -> None

            let modules =
                compilation.Names.Modules
                |> Map.map (fun _ members ->
                    members
                    |> List.choose (fun (name, key) -> identity key |> Option.map (fun value -> name, value))
                    |> Map.ofList)

            // The prelude uses authenticated identities, beneath module declarations and imports.
            let prelude =
                [ OptionType; ResultType; NeverType ]
                |> List.choose (fun semantic -> Map.tryFind semantic catalog.AuthenticatedTypes)
                |> List.choose (fun typeId ->
                    importedTypeDefinitions
                    |> List.tryFind (fun definition -> definition.TypeId = typeId)
                    |> Option.map (fun definition -> definition.Name, ImportedName.Type typeId))
                |> Map.ofList

            // Every loaded module-level declaration, public or reached only through a capsule,
            // with where it is declared: none of them is a name unless an import binds it.
            let loaded =
                compilation.Contracts
                @ (compilation.Generics |> List.collect _.PrivateDeclarations)
                |> List.choose (fun contract ->
                    match (StableKey.value contract.DeclarationKey).Split('/') with
                    | [| package; module'; _; _ |] ->
                        identity contract.DeclarationKey
                        |> Option.map (fun value ->
                            contract.Name,
                            value,
                            { Package = package
                              Module = module'
                              Exported = compilation.Names.Importable.Contains contract.DeclarationKey
                              Direct = compilation.Names.DirectPackages.Contains package })
                    | _ -> None)

            { Modules = modules
              Prelude = prelude
              Unnamed =
                loaded
                |> List.map (fun (name, value, _) -> name, value)
                |> List.distinctBy fst
                |> Map.ofList
              Loaded =
                loaded
                |> List.map (fun (name, _, declaration) -> name, declaration)
                |> List.distinct
                |> List.groupBy fst
                |> List.map (fun (name, values) -> name, values |> List.map snd)
                |> Map.ofList }

        importedTemplates
        |> Result.bind (fun templates ->
            match ImportedTypeCatalog.constantFailures catalog with
            | [] -> Ok templates
            | problems ->
                problems
                |> List.map (fun problem -> $"{problem.Id} {problem.Message}")
                |> String.concat "; "
                |> Error)
        |> Result.map (fun (importedTemplates, importedHirTemplates, importedHirApplications) ->
            { Context = catalog.Context
              Imports =
                { TypeLayer =
                    Some(
                        SemanticTypeCatalog.prepareImports
                            catalog.TypeDefinitions
                            catalog.FixedArrays
                            catalog.TypeConstructors
                    )
                  Types = catalog.TypeDefinitions
                  TypeTemplates = catalog.TypeTemplates
                  TypeApplications = catalog.TypeApplications
                  TypeConstructors = catalog.TypeConstructors
                  TypeAliases = catalog.TypeAliases
                  Constants = importedConstants
                  ConstantArguments = ImportedTypeCatalog.constantArguments catalog
                  FixedArrays = catalog.FixedArrays
                  Functions = importedFunctions
                  FunctionTemplates = importedTemplates
                  ExecutionBodies = Map.empty
                  FunctionApplications =
                    importedHirApplications
                    |> List.map (fun application ->
                        { FunctionId = application.FunctionId
                          BodyId = application.BodyId
                          TemplateFunctionId = application.TemplateFunctionId
                          Arguments = application.Arguments
                          GenerativeDomain = application.GenerativeDomain
                          LocalIds = application.LocalIds
                          Concrete = application.Concrete })
                  Interfaces = importedInterfaces
                  Conformances = importedConformances
                  AuthenticatedTypes = catalog.AuthenticatedTypes
                  AuthenticatedProtocols = catalog.AuthenticatedProtocols
                  ClosureEnvironmentTemplates = Set.empty
                  DeclarationKeys = ImportedTypeCatalog.declarationKeys catalog
                  Names = importedNames () }
              HirTemplates = importedHirTemplates
              HirApplications = importedHirApplications
              CanonicalDisjointFunctionKeys = compilation.CanonicalDisjointFunctionKeys })
