// What this file is:
// ImportedTypeCatalog semantic identity and representation admission.
// What it does:
// Allocates projected declarations in the shared semantic context and constructs imported type facts.
// Why and how:
// Stable keys identify checked contracts; all local IDs come from SemanticContext, and structural reconstruction uses the same TypeNormalization kernel as source binding.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

type internal RehydratedDeclarationId =
    | RehydratedType of TypeId
    | RehydratedAlias
    | RehydratedConstant
    | RehydratedFunction of FunctionId * BodyId
    | RehydratedInterface of InterfaceId

type ImportedDeclarationCatalog =
    private
        { Context: SemanticContext
          LocalDeclarations: Map<StableKey, RehydratedDeclarationId> }

type ImportedContractSet =
    { Contracts: DeclarationContract list
      TypeApplications: TypeApplicationContract list
      FixedArrays: FixedArrayContract list
      Conformances: ConformanceContract list
      Relations: RelationSummary list
      Generics: GenericCapsule list
      GenericAuthorities: VerifiedGenericCapsule list }

type internal ImportedWireState =
    { Catalog: SemanticTypeCatalog.Catalog
      Normalization: TypeNormalization.State
      Keys: Dictionary<TypeId, StableKey>
      mutable FixedArraysByKey: Map<StableKey, FixedArrayContract>
      FixedArrays: ResizeArray<FixedArrayContract>
      Applications: ResizeArray<TypeApplicationContract>
      SymbolicTypes: HashSet<StableKey> }

type ImportedCatalog =
    private
        { Wire: ImportedWireState
          mutable Context: SemanticContext
          mutable LocalDeclarations: Map<StableKey, RehydratedDeclarationId>
          mutable Types: Map<StableKey, TypeId>
          FieldsByKey: Dictionary<StableKey, FieldId>
          CasesByKey: Dictionary<StableKey, CaseId>
          TypeContracts: DeclarationContract list
          TypeDefinitions: SemanticTypeDefinition list
          TypeTemplates: SemanticTypeTemplate list
          TypeAliases: SemanticTypeAlias list
          TypeApplications: SemanticTypeApplication list
          TypeConstructors: SemanticTypeConstructor list
          FixedArrays: SemanticFixedArray list
          AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
          AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId> }

module ImportedTypeCatalog =
    let closeStableKeys (roots: seq<StableKey>) (children: StableKey -> seq<StableKey>) =
        let closed = HashSet<StableKey>(roots)
        let pending = Queue<StableKey>(closed)
        let mutable work = 0
        let mutable exceeded = false

        while pending.Count > 0 && not exceeded do
            work <- work + 1

            if work > 1048576 then
                exceeded <- true
            else
                for child in children (pending.Dequeue()) do
                    work <- work + 1

                    if work > 1048576 then
                        exceeded <- true
                    elif closed.Add child then
                        pending.Enqueue child

        closed, exceeded


    let rehydrate initialContext (declarations: DeclarationContract list) =
        let mutable context = initialContext

        let locals =
            declarations
            |> List.collect (fun declaration ->
                let local, next =
                    match declaration.Shape with
                    | FunctionDeclaration _ ->
                        let value, next = SemanticContext.addFunction context
                        let body, next = SemanticContext.addBody next
                        RehydratedFunction(value, body), next
                    | InterfaceDeclaration _ ->
                        let value, next = SemanticContext.addInterface context
                        RehydratedInterface value, next
                    | TypeDeclaration _ ->
                        let value, next = SemanticContext.addType context
                        RehydratedType value, next
                    | TypeAliasDeclaration _ -> RehydratedAlias, context
                    | ConstantDeclaration _ -> RehydratedConstant, context

                context <- next

                let nested =
                    match declaration.Shape with
                    | InterfaceDeclaration interface' ->
                        interface'.Methods
                        |> List.map (fun method' ->
                            let functionId, next = SemanticContext.addFunction context
                            let bodyId, next = SemanticContext.addBody next
                            context <- next
                            method'.MemberKey, RehydratedFunction(functionId, bodyId))
                    | _ -> []

                (declaration.DeclarationKey, local) :: nested)
            |> Map.ofList

        { Context = context
          LocalDeclarations = locals }

    let context (catalog: ImportedDeclarationCatalog) = catalog.Context
    let withContext context (catalog: ImportedDeclarationCatalog) = { catalog with Context = context }

    let contains key (catalog: ImportedDeclarationCatalog) =
        catalog.LocalDeclarations.ContainsKey key

    let internal substituteWireType
        (wire: ImportedWireState)
        (initialContext: SemanticContext)
        (initialTypes: Map<StableKey, TypeId>)
        substitution
        root
        =
        let mutable context = initialContext
        let mutable types = initialTypes

        let ensureType key =
            if not (types.ContainsKey key) then
                let typeId, next = SemanticContext.addType context
                context <- next
                types <- Map.add key typeId types

        let resolveType key =
            Map.tryFind key types
            |> Option.defaultWith (fun () ->
                invalidOp $"verified projection type is unavailable: {StableKey.value key}")

        let wireCatalog = wire.Catalog
        let wireNormalization = wire.Normalization
        let wireKeys = wire.Keys
        let expandedFixedArrays = wire.FixedArrays
        let expandedTypeApplications = wire.Applications
        let symbolicTypes = wire.SymbolicTypes

        let semanticType key =
            let typeId = resolveType key
            wireKeys[typeId] <- key
            typeId

        let substitution =
            substitution
            |> Map.toList
            |> List.map (fun (key, value) -> semanticType key, semanticType value)
            |> Map.ofList

        let cursor = TypeNormalization.beginSubstitution Set.empty (semanticType root)

        let mutable step =
            TypeNormalization.advanceSubstitution wireNormalization cursor substitution None

        let mutable result = None

        while result.IsNone do
            match step with
            | TypeNormalization.SubstitutionFinished typeId -> result <- Some wireKeys[typeId]
            | TypeNormalization.SubstitutionDemand(original, shape, values) ->
                let replacement =
                    match shape with
                    | TypeNormalization.FixedArrayShape array ->
                        match SemanticTypeCatalog.tryFixedArrayByShape wireCatalog values.Head array.Length with
                        | Some existing -> existing
                        | None when values.Head = array.ElementTypeId -> original
                        | None ->
                            let element = wireKeys[values.Head]
                            let key = Projection.fixedArrayKey element array.Length
                            ensureType key
                            let typeId = resolveType key
                            wireKeys[typeId] <- key

                            SemanticTypeCatalog.registerFixedArray
                                wireCatalog
                                { TypeId = typeId
                                  ElementTypeId = values.Head
                                  Length = array.Length }

                            let generated =
                                { TypeKey = key
                                  ElementTypeKey = element
                                  Length = array.Length }

                            wire.FixedArraysByKey <- Map.add key generated wire.FixedArraysByKey
                            expandedFixedArrays.Add generated

                            if symbolicTypes.Contains element then
                                symbolicTypes.Add key |> ignore

                            typeId
                    | TypeNormalization.ApplicationShape application ->
                        match SemanticTypeCatalog.tryApplication wireCatalog application.TemplateTypeId values with
                        | Some existing -> existing
                        | None when values = application.Arguments -> original
                        | None ->
                            let template = wireKeys[application.TemplateTypeId]
                            let arguments = values |> List.map (fun typeId -> wireKeys[typeId])
                            let key = Projection.typeApplicationKey template arguments
                            ensureType key
                            let typeId = resolveType key
                            wireKeys[typeId] <- key

                            SemanticTypeCatalog.registerApplication
                                wireCatalog
                                { TypeId = typeId
                                  TemplateTypeId = application.TemplateTypeId
                                  Arguments = values }

                            expandedTypeApplications.Add
                                { TypeKey = key
                                  TemplateKey = template
                                  ArgumentKeys = arguments
                                  HoleIndexes = [] }

                            if arguments |> List.exists symbolicTypes.Contains then
                                symbolicTypes.Add key |> ignore

                            typeId
                    | _ -> invalidOp "wire substitution catalog contains a non-wire shape"

                step <- TypeNormalization.advanceSubstitution wireNormalization cursor substitution (Some replacement)

        result.Value, context, types

    let prepare
        (catalogs: ImportedDeclarationCatalog list)
        (compilation: ImportedContractSet)
        (authenticatedTypeKeys: Set<StableKey>)
        : ImportedCatalog =
        let mutable context =
            catalogs
            |> List.tryLast
            |> Option.map _.Context
            |> Option.defaultWith SemanticContext.create

        let builtins = SemanticContext.builtins context

        let mutable localDeclarations =
            catalogs |> List.collect (_.LocalDeclarations >> Map.toList) |> Map.ofList

        for contract in compilation.Contracts do
            if not (localDeclarations.ContainsKey contract.DeclarationKey) then
                let local, next =
                    match contract.Shape with
                    | FunctionDeclaration _ ->
                        let functionId, next = SemanticContext.addFunction context
                        let bodyId, next = SemanticContext.addBody next
                        RehydratedFunction(functionId, bodyId), next
                    | InterfaceDeclaration _ ->
                        let interfaceId, next = SemanticContext.addInterface context
                        RehydratedInterface interfaceId, next
                    | TypeDeclaration _ ->
                        let typeId, next = SemanticContext.addType context
                        RehydratedType typeId, next
                    | TypeAliasDeclaration _ -> RehydratedAlias, context
                    | ConstantDeclaration _ -> RehydratedConstant, context

                context <- next
                localDeclarations <- Map.add contract.DeclarationKey local localDeclarations

                match contract.Shape with
                | InterfaceDeclaration interface' ->
                    for method' in interface'.Methods do
                        if not (localDeclarations.ContainsKey method'.MemberKey) then
                            let functionId, next = SemanticContext.addFunction context
                            let bodyId, next = SemanticContext.addBody next
                            context <- next

                            localDeclarations <-
                                Map.add method'.MemberKey (RehydratedFunction(functionId, bodyId)) localDeclarations
                | _ -> ()

        let builtinTypes =
            BuiltinTypeIdentity.all
            |> List.map (fun (identity, _) -> BuiltinTypeIdentity.stableKey identity, BuiltinTypes.id builtins identity)
            |> List.choose (fun (key, typeId) ->
                StableKey.create key |> Result.toOption |> Option.map (fun key -> key, typeId))
            |> Map.ofList

        let mutable types =
            localDeclarations
            |> Map.toList
            |> List.choose (function
                | key, RehydratedType typeId -> Some(key, typeId)
                | _ -> None)
            |> Map.ofList
            |> Map.fold (fun state key typeId -> Map.add key typeId state) builtinTypes

        let ensureType key =
            if not (types.ContainsKey key) then
                let typeId, next = SemanticContext.addType context
                context <- next
                types <- Map.add key typeId types

        let projectedTypeApplications =
            compilation.TypeApplications
            @ (compilation.Generics |> List.collect _.PrivateTypeApplications)
            |> List.distinctBy _.TypeKey

        projectedTypeApplications
        |> List.iter (fun application ->
            ensureType application.TypeKey
            ensureType application.TemplateKey
            application.ArgumentKeys |> List.iter ensureType)

        let constructorApplications =
            projectedTypeApplications
            |> List.filter (fun application -> not application.HoleIndexes.IsEmpty)

        let typeApplications =
            projectedTypeApplications |> List.filter _.HoleIndexes.IsEmpty

        compilation.FixedArrays
        |> List.iter (fun array ->
            ensureType array.TypeKey
            ensureType array.ElementTypeKey)

        compilation.Contracts
        |> List.iter (fun contract ->
            match contract.Shape with
            | ConstantDeclaration(typeKey, _) -> ensureType typeKey
            | TypeDeclaration type' -> type'.GenericParameters |> List.iter (snd >> ensureType)
            | TypeAliasDeclaration alias ->
                alias.GenericParameters |> List.iter (snd >> ensureType)
                ensureType alias.TargetTypeKey
            | FunctionDeclaration function' -> function'.GenericParameters |> List.iter (snd >> ensureType)
            | InterfaceDeclaration interface' ->
                ensureType interface'.SelfTypeKey
                interface'.GenericParameters |> List.iter (snd >> ensureType)
                interface'.AssociatedTypes |> List.iter (fun (_, key, _) -> ensureType key)

                interface'.Methods
                |> List.iter (fun method' -> method'.GenericParameters |> List.iter (snd >> ensureType)))

        compilation.Generics
        |> List.collect _.Definitions
        |> List.iter (fun definition -> definition.GenericParameters |> List.iter ensureType)

        compilation.Conformances
        |> List.iter (fun conformance -> conformance.GenericParameters |> List.iter ensureType)

        let resolveType key =
            Map.tryFind key types
            |> Option.defaultWith (fun () ->
                invalidOp $"verified projection type is unavailable: {StableKey.value key}")

        let fieldsByKey = Dictionary<StableKey, FieldId>()
        let casesByKey = Dictionary<StableKey, CaseId>()

        let nestedKey prefix category name =
            StableKey.create $"{StableKey.value prefix}/{category}/{name}"
            |> Result.defaultWith (fun _ -> invalidOp "verified declaration produced an invalid nested key")

        let typeContracts = compilation.Contracts |> List.distinctBy _.DeclarationKey

        let importedAuthenticatedTypes =
            typeContracts
            |> List.choose (fun contract ->
                if authenticatedTypeKeys.Contains contract.DeclarationKey then
                    AuthenticatedTypeIdentity.tryStableKey (StableKey.value contract.DeclarationKey)
                    |> Option.bind (fun identity ->
                        Map.tryFind contract.DeclarationKey types
                        |> Option.map (fun typeId -> identity, typeId))
                else
                    None)
            |> Map.ofList

        let importedAuthenticatedProtocols =
            typeContracts
            |> List.choose (fun contract ->
                if authenticatedTypeKeys.Contains contract.DeclarationKey then
                    AuthenticatedProtocolIdentity.tryStableKey (StableKey.value contract.DeclarationKey)
                    |> Option.bind (fun identity ->
                        Map.tryFind contract.DeclarationKey localDeclarations
                        |> Option.bind (function
                            | RehydratedInterface interfaceId -> Some(identity, interfaceId)
                            | _ -> None))
                else
                    None)
            |> Map.ofList

        let genericKind key =
            typeContracts
            |> List.tryPick (fun contract ->
                contract.ConstructorParameters
                |> List.tryFind (fst >> (=) key)
                |> Option.map (snd >> ConstructorKind))
            |> Option.defaultValue ConcreteTypeKind

        let importedTypeDefinitions =
            typeContracts
            |> List.choose (fun contract ->
                match contract.Shape, Map.tryFind contract.DeclarationKey types with
                | TypeDeclaration shape, Some typeId ->
                    let field owner (value: FieldContract) : SemanticField option =
                        Map.tryFind value.TypeKey types
                        |> Option.map (fun fieldType ->
                            let fieldId, next = SemanticContext.addField context
                            context <- next
                            fieldsByKey[nestedKey owner "field" value.Name] <- fieldId

                            { FieldId = fieldId
                              Name = value.Name
                              Type = fieldType
                              Origin = TextRange.create 0 0 })

                    let fields =
                        let visible = shape.Fields |> List.map (field contract.DeclarationKey)

                        match shape.Kind, visible with
                        | OpaqueContract representation, [] ->
                            let fieldId, next = SemanticContext.addField context
                            context <- next
                            fieldsByKey[nestedKey contract.DeclarationKey "field" "Value"] <- fieldId

                            [ Some
                                  { FieldId = fieldId
                                    Name = "Value"
                                    Type = resolveType representation
                                    Origin = TextRange.create 0 0 } ]
                        | _ -> visible

                    let cases =
                        shape.Cases
                        |> List.map (fun case' ->
                            let caseId, next = SemanticContext.addCase context
                            context <- next
                            let caseKey = nestedKey contract.DeclarationKey "case" case'.Name
                            casesByKey[caseKey] <- caseId
                            let fields = case'.Fields |> List.map (field caseKey)

                            if fields |> List.exists Option.isNone then
                                None
                            else
                                Some
                                    { CaseId = caseId
                                      Name = case'.Name
                                      Fields = fields |> List.choose id
                                      Origin = TextRange.create 0 0 })

                    if fields |> List.exists Option.isNone || cases |> List.exists Option.isNone then
                        None
                    else
                        Some
                            { TypeId = typeId
                              Name =
                                match shape.Kind with
                                | CFunctionPointerContract _ -> "<extern-function>"
                                | CallableTypeContract _ -> "<callable>"
                                | _ -> contract.Name
                              Exported = true
                              Representation = shape.Representation
                              Kind =
                                match shape.Kind with
                                | StructContract -> StructType
                                | ViewStructContract -> ViewStructType
                                | EnumContract -> EnumType
                                | FlagsEnumContract -> FlagsEnumType
                                | UnionContract -> UnionType
                                | TupleContract elements -> TupleType(elements |> List.map resolveType)
                                | OpaqueContract target -> OpaqueType(resolveType target)
                                | CFunctionPointerContract(convention, parameters, result) ->
                                    CFunctionPointerType(
                                        convention,
                                        parameters |> List.map resolveType,
                                        resolveType result
                                    )
                                | CallableTypeContract(unsafe',
                                                       scoped,
                                                       escaping,
                                                       noAlloc,
                                                       nonblocking,
                                                       noPanic,
                                                       noTrap,
                                                       invocation,
                                                       modes,
                                                       parameters,
                                                       result,
                                                       failure,
                                                       execution,
                                                       effects) ->
                                    CallableType
                                        { UnsafeCallerObligation = unsafe'
                                          Scoped = scoped
                                          Escaping = escaping
                                          NoAlloc = noAlloc
                                          NonBlocking = nonblocking
                                          Effects = Set.ofList effects.Domains
                                          Blocking = effects.Blocking
                                          NoPanic = noPanic
                                          NoTrap = noTrap
                                          Invocation = invocation
                                          ParameterModes = modes
                                          ParameterTypes = parameters |> List.map resolveType
                                          ResultType = resolveType result
                                          FailureType = failure |> Option.map resolveType
                                          Execution =
                                            match execution with
                                            | DirectContract -> Direct
                                            | SelectableContract -> Selectable
                                            | SuspendingContract -> Suspending
                                          EntersRuntimeHost = false }
                              MoveOnlyRoot = shape.MoveOnlyRoot
                              MustDropRoot = shape.MustDropRoot
                              NoSendRoot = shape.NoSendRoot
                              NoSuspendRoot = shape.NoSuspendRoot
                              Fields = fields |> List.choose id
                              Cases = cases |> List.choose id
                              Origin = TextRange.create 0 0 }
                | _ -> None)

        let expandedTypeApplications =
            ResizeArray<TypeApplicationContract>(typeApplications)

        let mutable fixedArraysByKey =
            compilation.FixedArrays
            |> List.map (fun array -> array.TypeKey, array)
            |> Map.ofList

        let expandedFixedArrays = ResizeArray<FixedArrayContract>(compilation.FixedArrays)

        let genericParameterKeys =
            typeContracts
            |> List.collect (fun contract ->
                match contract.Shape with
                | ConstantDeclaration _ -> []
                | TypeDeclaration type' ->
                    if type'.GenericParameters.IsEmpty then
                        []
                    else
                        contract.DeclarationKey :: (type'.GenericParameters |> List.map snd)
                | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
                | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
                | InterfaceDeclaration interface' ->
                    interface'.SelfTypeKey
                    :: ((interface'.GenericParameters |> List.map snd)
                        @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                        @ (interface'.Methods
                           |> List.collect (fun method' -> method'.GenericParameters |> List.map snd))))
            |> Set.ofList

        let symbolicDependents = Dictionary<StableKey, ResizeArray<StableKey>>()

        let addSymbolicDependent source dependent =
            match symbolicDependents.TryGetValue source with
            | true, values -> values.Add dependent
            | false, _ -> symbolicDependents[source] <- ResizeArray([ dependent ])

        for application in typeApplications do
            application.ArgumentKeys
            |> List.distinct
            |> List.iter (fun argument -> addSymbolicDependent argument application.TypeKey)

        for array in compilation.FixedArrays do
            addSymbolicDependent array.ElementTypeKey array.TypeKey

        let symbolicTypes, symbolicExceeded =
            closeStableKeys genericParameterKeys (fun key ->
                match symbolicDependents.TryGetValue key with
                | true, values -> values :> seq<_>
                | false, _ -> Seq.empty)

        let symbolicApplicationTypes =
            typeApplications
            |> List.choose (fun application ->
                if symbolicTypes.Contains application.TypeKey then
                    Some(resolveType application.TypeKey)
                else
                    None)
            |> Set.ofList

        let callableTypeKeys =
            typeContracts
            |> List.collect (fun contract ->
                match contract.Shape with
                | FunctionDeclaration function' ->
                    function'.ResultType :: (function'.FailureType |> Option.toList)
                    @ (function'.Parameters |> List.map _.TypeKey)
                | _ -> [])
            |> HashSet<StableKey>

        let applicationsByType =
            typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let arraysByType =
            compilation.FixedArrays
            |> List.map (fun value -> value.TypeKey, value)
            |> Map.ofList

        let callableTypeClosure, callableExceeded =
            closeStableKeys callableTypeKeys (fun key ->
                [ match Map.tryFind key applicationsByType with
                  | Some application ->
                      yield application.TemplateKey
                      yield! application.ArgumentKeys
                  | None -> ()
                  match Map.tryFind key arraysByType with
                  | Some array -> yield array.ElementTypeKey
                  | None -> () ])

        callableTypeClosure |> Seq.iter (callableTypeKeys.Add >> ignore)

        if symbolicExceeded || callableExceeded then
            typeApplications |> List.iter (_.TypeKey >> symbolicTypes.Add >> ignore)

        // Wire keys reserve IDs independently of shape rows. Adapt to IDs
        // before the shared walk, then encode each requested shape before
        // allocation so a previously reserved canonical key remains stable.
        let wireCatalog = SemanticTypeCatalog.create [] [] []
        let wireNormalization = TypeNormalization.create wireCatalog

        TypeNormalization.beginReconstruction wireNormalization Set.empty [] []
        |> ignore

        let wireKeys = Dictionary<TypeId, StableKey>()

        for KeyValue(key, typeId) in types do
            wireKeys[typeId] <- key

        for application in typeApplications do
            SemanticTypeCatalog.registerApplication
                wireCatalog
                { TypeId = resolveType application.TypeKey
                  TemplateTypeId = resolveType application.TemplateKey
                  Arguments = application.ArgumentKeys |> List.map resolveType }

        for array in compilation.FixedArrays do
            SemanticTypeCatalog.registerFixedArray
                wireCatalog
                { TypeId = resolveType array.TypeKey
                  ElementTypeId = resolveType array.ElementTypeKey
                  Length = array.Length }

        let wire =
            { Catalog = wireCatalog
              Normalization = wireNormalization
              Keys = wireKeys
              FixedArraysByKey = fixedArraysByKey
              FixedArrays = expandedFixedArrays
              Applications = expandedTypeApplications
              SymbolicTypes = symbolicTypes }

        let substituteType substitution root =
            let result, nextContext, nextTypes =
                substituteWireType wire context types substitution root

            context <- nextContext
            types <- nextTypes
            fixedArraysByKey <- wire.FixedArraysByKey
            result

        let importedApplicationDefinitions =
            expandedTypeApplications
            |> Seq.toList
            |> List.choose (fun application ->
                let kind =
                    match application.ArgumentKeys with
                    | [ argument ] ->
                        match BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) with
                        | Some BuiltinTypeIdentity.Box -> Some(BoxType(resolveType argument))
                        | Some BuiltinTypeIdentity.View -> Some(ViewType(resolveType argument))
                        | Some BuiltinTypeIdentity.MutView -> Some(MutViewType(resolveType argument))
                        | Some BuiltinTypeIdentity.Span -> Some(SpanType(resolveType argument))
                        | Some BuiltinTypeIdentity.MutableSpan -> Some(MutableSpanType(resolveType argument))
                        | Some BuiltinTypeIdentity.List -> Some(ListType(resolveType argument))
                        | Some BuiltinTypeIdentity.SmallListIterator ->
                            Some(SmallListIteratorType(resolveType argument))
                        | Some BuiltinTypeIdentity.OwnedArray -> Some(OwnedArrayType(resolveType argument))
                        | _ -> None
                    | [ element; storage ] when
                        BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) = Some
                            BuiltinTypeIdentity.SmallList
                        ->
                        fixedArraysByKey
                        |> Map.tryFind storage
                        |> Option.map (fun array ->
                            SmallListType(resolveType element, resolveType storage, array.Length))
                    | _ -> None

                match kind with
                | Some kind ->
                    Some
                        { TypeId = resolveType application.TypeKey
                          Name = StableKey.value application.TypeKey
                          Exported = true
                          Kind = kind
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = []
                          Origin = TextRange.create 0 0 }
                | None ->
                    typeContracts
                    |> List.tryFind (fun contract -> contract.DeclarationKey = application.TemplateKey)
                    |> Option.bind (fun contract ->
                        match contract.Shape with
                        | TypeDeclaration shape when shape.GenericParameters.Length = application.ArgumentKeys.Length ->
                            let substitution =
                                List.zip (shape.GenericParameters |> List.map snd) application.ArgumentKeys
                                |> Map.ofList

                            let typeId = substituteType substitution >> resolveType

                            let field owner (value: FieldContract) =
                                let fieldId, next = SemanticContext.addField context
                                context <- next
                                fieldsByKey[nestedKey owner "field" value.Name] <- fieldId

                                { FieldId = fieldId
                                  Name = value.Name
                                  Type = typeId value.TypeKey
                                  Origin = TextRange.create 0 0 }

                            let cases =
                                shape.Cases
                                |> List.map (fun case' ->
                                    let caseId, next = SemanticContext.addCase context
                                    context <- next
                                    let caseKey = nestedKey application.TypeKey "case" case'.Name
                                    casesByKey[caseKey] <- caseId

                                    { CaseId = caseId
                                      Name = case'.Name
                                      Fields = case'.Fields |> List.map (field caseKey)
                                      Origin = TextRange.create 0 0 })

                            let fields =
                                match shape.Kind, shape.Fields with
                                | OpaqueContract representation, [] ->
                                    let fieldId, next = SemanticContext.addField context
                                    context <- next
                                    fieldsByKey[nestedKey application.TypeKey "field" "Value"] <- fieldId

                                    [ { FieldId = fieldId
                                        Name = "Value"
                                        Type = typeId representation
                                        Origin = TextRange.create 0 0 } ]
                                | _ -> shape.Fields |> List.map (field application.TypeKey)

                            Some
                                { TypeId = resolveType application.TypeKey
                                  Name = StableKey.value application.TypeKey
                                  Exported = true
                                  Representation = shape.Representation
                                  Kind =
                                    match shape.Kind with
                                    | StructContract -> StructType
                                    | ViewStructContract -> ViewStructType
                                    | EnumContract -> EnumType
                                    | FlagsEnumContract -> FlagsEnumType
                                    | UnionContract -> UnionType
                                    | TupleContract elements -> TupleType(elements |> List.map typeId)
                                    | OpaqueContract _ -> OpaqueType fields.Head.Type
                                    | CFunctionPointerContract(convention, parameters, result) ->
                                        CFunctionPointerType(convention, parameters |> List.map typeId, typeId result)
                                    | CallableTypeContract(unsafe',
                                                           scoped,
                                                           escaping,
                                                           noAlloc,
                                                           nonblocking,
                                                           noPanic,
                                                           noTrap,
                                                           invocation,
                                                           modes,
                                                           parameters,
                                                           result,
                                                           failure,
                                                           execution,
                                                           effects) ->
                                        CallableType
                                            { UnsafeCallerObligation = unsafe'
                                              Scoped = scoped
                                              Escaping = escaping
                                              NoAlloc = noAlloc
                                              NonBlocking = nonblocking
                                              Effects = Set.ofList effects.Domains
                                              Blocking = effects.Blocking
                                              NoPanic = noPanic
                                              NoTrap = noTrap
                                              Invocation = invocation
                                              ParameterModes = modes
                                              ParameterTypes = parameters |> List.map typeId
                                              ResultType = typeId result
                                              FailureType = failure |> Option.map typeId
                                              Execution =
                                                match execution with
                                                | DirectContract -> Direct
                                                | SelectableContract -> Selectable
                                                | SuspendingContract -> Suspending
                                              EntersRuntimeHost = false }
                                  MoveOnlyRoot = shape.MoveOnlyRoot
                                  MustDropRoot = shape.MustDropRoot
                                  NoSendRoot = shape.NoSendRoot
                                  NoSuspendRoot = shape.NoSuspendRoot
                                  Fields = fields
                                  Cases = cases
                                  Origin = TextRange.create 0 0 }
                        | _ -> None))
            |> List.filter (fun definition ->
                not (symbolicApplicationTypes.Contains definition.TypeId)
                || (types
                    |> Map.exists (fun key typeId -> typeId = definition.TypeId && callableTypeKeys.Contains key)))

        let importedTypeDefinitions =
            importedTypeDefinitions @ importedApplicationDefinitions

        let importedTypeDefinitionsById =
            importedTypeDefinitions
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let importedTypeTemplates: SemanticTypeTemplate list =
            typeContracts
            |> List.choose (fun contract ->
                match contract.Shape with
                | TypeDeclaration shape when not shape.GenericParameters.IsEmpty ->
                    let typeId = resolveType contract.DeclarationKey

                    Map.tryFind typeId importedTypeDefinitionsById
                    |> Option.map (fun definition ->
                        { Definition = definition
                          Parameters =
                            shape.GenericParameters
                            |> List.map (fun (name, key) ->
                                { TypeId = resolveType key
                                  Name = name
                                  Kind = genericKind key }) })
                | _ -> None)

        let importedTypeAliases =
            typeContracts
            |> List.choose (fun contract ->
                match contract.Shape with
                | TypeAliasDeclaration shape ->
                    Some
                        { Name = contract.Name
                          Exported = false
                          Imported = true
                          Parameters =
                            shape.GenericParameters
                            |> List.map (fun (name, key) ->
                                { TypeId = resolveType key
                                  Name = name
                                  Kind = genericKind key })
                          TargetTypeId = resolveType shape.TargetTypeKey }
                | _ -> None)

        let importedApplicationsByKey =
            expandedTypeApplications
            |> Seq.map (fun application -> application.TypeKey, application)
            |> Map.ofSeq

        let importedFixedArraysByKey =
            expandedFixedArrays |> Seq.map (fun array -> array.TypeKey, array) |> Map.ofSeq

        let importedTypeDependencies key =
            match Map.tryFind key importedApplicationsByKey, Map.tryFind key importedFixedArraysByKey with
            | Some application, _ -> application.ArgumentKeys
            | None, Some array -> [ array.ElementTypeKey ]
            | _ -> []

        let importedTypeKeys =
            Set.union
                (importedApplicationsByKey |> Map.keys |> Set.ofSeq)
                (importedFixedArraysByKey |> Map.keys |> Set.ofSeq)

        let concretePending = Dictionary<StableKey, int>()
        let concreteDependents = Dictionary<StableKey, ResizeArray<StableKey>>()

        for key in importedTypeKeys do
            let dependencies =
                importedTypeDependencies key
                |> List.filter importedTypeKeys.Contains
                |> List.distinct

            concretePending[key] <- dependencies.Length

            for dependency in dependencies do
                match concreteDependents.TryGetValue dependency with
                | true, values -> values.Add key
                | false, _ -> concreteDependents[dependency] <- ResizeArray([ key ])

        let concrete = Dictionary<StableKey, bool>()

        let concreteWork =
            Queue<StableKey>(
                concretePending
                |> Seq.choose (fun entry -> if entry.Value = 0 then Some entry.Key else None)
            )

        while concreteWork.Count > 0 do
            let key = concreteWork.Dequeue()

            concrete[key] <-
                not (symbolicTypes.Contains key)
                && (importedTypeDependencies key
                    |> List.forall (fun dependency ->
                        match concrete.TryGetValue dependency with
                        | true, value -> value
                        | false, _ -> not (symbolicTypes.Contains dependency)))

            match concreteDependents.TryGetValue key with
            | true, dependents ->
                for dependent in dependents do
                    concretePending[dependent] <- concretePending[dependent] - 1

                    if concretePending[dependent] = 0 then
                        concreteWork.Enqueue dependent
            | false, _ -> ()

        let importedTypeConcrete key =
            match concrete.TryGetValue key with
            | true, value -> value
            | false, _ -> not (symbolicTypes.Contains key) && not (importedTypeKeys.Contains key)

        let importedTypeApplications: SemanticTypeApplication list =
            expandedTypeApplications
            |> Seq.toList
            |> List.map (fun application ->
                let fieldIds, caseIds =
                    typeContracts
                    |> List.tryFind (fun contract -> contract.DeclarationKey = application.TemplateKey)
                    |> Option.map (fun contract ->
                        match contract.Shape with
                        | TypeDeclaration shape ->
                            let fields owner =
                                shape.Fields
                                |> List.choose (fun field ->
                                    match
                                        fieldsByKey.TryGetValue(nestedKey contract.DeclarationKey owner field.Name),
                                        fieldsByKey.TryGetValue(nestedKey application.TypeKey owner field.Name)
                                    with
                                    | (true, templateField), (true, applicationField) ->
                                        Some(templateField, applicationField)
                                    | _ -> None)

                            let directFields =
                                match shape.Kind with
                                | OpaqueContract _ ->
                                    match
                                        fieldsByKey.TryGetValue(nestedKey contract.DeclarationKey "field" "Value"),
                                        fieldsByKey.TryGetValue(nestedKey application.TypeKey "field" "Value")
                                    with
                                    | (true, templateField), (true, applicationField) ->
                                        [ templateField, applicationField ]
                                    | _ -> []
                                | _ -> fields "field"

                            let caseFields =
                                shape.Cases
                                |> List.collect (fun case' ->
                                    case'.Fields
                                    |> List.choose (fun field ->
                                        let templateCase = nestedKey contract.DeclarationKey "case" case'.Name

                                        let applicationCase = nestedKey application.TypeKey "case" case'.Name

                                        match
                                            fieldsByKey.TryGetValue(nestedKey templateCase "field" field.Name),
                                            fieldsByKey.TryGetValue(nestedKey applicationCase "field" field.Name)
                                        with
                                        | (true, templateField), (true, applicationField) ->
                                            Some(templateField, applicationField)
                                        | _ -> None))

                            let cases =
                                shape.Cases
                                |> List.choose (fun case' ->
                                    match
                                        casesByKey.TryGetValue(nestedKey contract.DeclarationKey "case" case'.Name),
                                        casesByKey.TryGetValue(nestedKey application.TypeKey "case" case'.Name)
                                    with
                                    | (true, templateCase), (true, applicationCase) ->
                                        Some(templateCase, applicationCase)
                                    | _ -> None)

                            directFields @ caseFields, cases
                        | _ -> [], [])
                    |> Option.defaultValue ([], [])

                { TypeId = resolveType application.TypeKey
                  TemplateTypeId = resolveType application.TemplateKey
                  Arguments = application.ArgumentKeys |> List.map resolveType
                  FieldIds = fieldIds
                  CaseIds = caseIds
                  Concrete = importedTypeConcrete application.TypeKey })

        let importedTypeConstructors =
            constructorApplications
            |> List.map (fun application ->
                let supplied =
                    Collections.Generic.Queue<TypeId>(application.ArgumentKeys |> List.map resolveType)

                let holes = application.HoleIndexes |> Set.ofList
                let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                { TypeId = resolveType application.TypeKey
                  TemplateTypeId = resolveType application.TemplateKey
                  HoleCount = application.HoleIndexes.Length
                  Arguments =
                    [ 0 .. length - 1 ]
                    |> List.map (fun index ->
                        if holes.Contains index then
                            None
                        else
                            Some(supplied.Dequeue())) })
            |> List.distinctBy _.TypeId

        let importedFixedArrays: SemanticFixedArray list =
            expandedFixedArrays
            |> Seq.toList
            |> List.map (fun array ->
                { TypeId = resolveType array.TypeKey
                  ElementTypeId = resolveType array.ElementTypeKey
                  Length = array.Length })

        { Wire = wire
          Context = context
          LocalDeclarations = localDeclarations
          Types = types
          FieldsByKey = fieldsByKey
          CasesByKey = casesByKey
          TypeContracts = typeContracts
          TypeDefinitions = importedTypeDefinitions
          TypeTemplates = importedTypeTemplates
          TypeAliases = importedTypeAliases
          TypeApplications = importedTypeApplications
          TypeConstructors = importedTypeConstructors
          FixedArrays = importedFixedArrays
          AuthenticatedTypes = importedAuthenticatedTypes
          AuthenticatedProtocols = importedAuthenticatedProtocols }

    let currentContext (catalog: ImportedCatalog) = catalog.Context
    let tryType key (catalog: ImportedCatalog) = Map.tryFind key catalog.Types

    let internal resolveType (catalog: ImportedCatalog) key =
        Map.tryFind key catalog.Types
        |> Option.defaultWith (fun () -> invalidOp $"verified projection type is unavailable: {StableKey.value key}")

    let internal genericKind (catalog: ImportedCatalog) key =
        catalog.TypeContracts
        |> List.tryPick (fun contract ->
            contract.ConstructorParameters
            |> List.tryFind (fst >> (=) key)
            |> Option.map (snd >> ConstructorKind))
        |> Option.defaultValue ConcreteTypeKind

    let internal substituteType (catalog: ImportedCatalog) substitution root =
        let result, context, types =
            substituteWireType catalog.Wire catalog.Context catalog.Types substitution root

        catalog.Context <- context
        catalog.Types <- types
        result

    let typeIndex (catalog: ImportedCatalog) = catalog.Types
