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

// The interface a projected constraint row names: a compiler-reserved builtin bound (the Allocator
// protocol or a structural predicate, decision GC4) or a rehydrated interface. The one key
// resolver both importers use.
[<RequireQualifiedAccess>]
module internal RehydratedInterfaces =
    let tryConstraintInterface (localDeclarations: Map<StableKey, RehydratedDeclarationId>) (key: StableKey) =
        match BuiltinBoundIdentity.tryInterface (StableKey.value key) with
        | Some builtin -> Some builtin
        | None ->
            match Map.tryFind key localDeclarations with
            | Some(RehydratedInterface interfaceId) -> Some interfaceId
            | _ -> None

type ImportedDeclarationCatalog =
    private
        { Context: SemanticContext
          LocalDeclarations: Map<StableKey, RehydratedDeclarationId> }

/// The member names a package's source writes after a dot (decision MR6): `Names` where the
/// owner is unknown before binding (`value.M`, `Type.M`, `I.M`), and `BuiltinStatic` for a static
/// call on a builtin type (`i32.M`), as (builtin head, member name).
type MemberDemand =
    { Names: Set<string>
      BuiltinStatic: Set<BuiltinTypeIdentity * string> }

// The dependency declarations a consumer's imports name (decision M10), as the one import owner
// (DependencyImports) resolved them: per importing member module name, each imported name with the
// declaration key it resolved to; the direct dependency packages; and the declarations their
// modules export, which are the only ones an import can name.
type ImportedNameSelection =
    { Modules: Map<string, (string * StableKey) list>
      DirectPackages: Set<string>
      Importable: Set<StableKey>
      // The member demand that admits dependency conformances through their index (MR5, MR6).
      MemberDemand: MemberDemand }

[<RequireQualifiedAccess>]
module ImportedNameSelection =
    let empty =
        { Modules = Map.empty
          DirectPackages = Set.empty
          Importable = Set.empty
          MemberDemand =
            { Names = Set.empty
              BuiltinStatic = Set.empty } }

type ImportedContractSet =
    { Contracts: DeclarationContract list
      TypeApplications: TypeApplicationContract list
      FixedArrays: FixedArrayContract list
      Conformances: ConformanceContract list
      Relations: RelationSummary list
      Generics: GenericCapsule list
      GenericAuthorities: VerifiedGenericCapsule list
      CanonicalDisjointFunctionKeys: Set<StableKey>
      Names: ImportedNameSelection }

type internal ImportedWireState =
    { Catalog: SemanticTypeCatalog.Catalog
      Normalization: TypeNormalization.State
      ConstantNormalization: TypeNormalization.State
      Keys: Dictionary<TypeId, StableKey>
      InterfaceKeys: Map<InterfaceId, StableKey>
      mutable FixedArraysByKey: Map<StableKey, FixedArrayContract>
      FixedArrays: ResizeArray<FixedArrayContract>
      Applications: ResizeArray<TypeApplicationContract>
      SymbolicTypes: HashSet<StableKey>
      RelationSummaries: Map<ContentHash, RelationDescriptor>
      ConstantFailures: ResizeArray<Diagnostic>
      ConstantBudget: ConstantEvaluationBudget }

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
          TypeAliasesByKey: Map<StableKey, SemanticTypeAlias>
          TypeApplications: SemanticTypeApplication list
          TypeConstructors: SemanticTypeConstructor list
          FixedArrays: SemanticFixedArray list
          AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
          AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId> }

module ImportedTypeCatalog =
    let private semanticExtent resolve =
        function
        | KnownExtentContract value -> KnownExtent value
        | DependentExtentContract key -> DependentExtent(resolve key)

    let private projectedExtent key =
        function
        | KnownExtent value -> KnownExtentContract value
        | DependentExtent id -> DependentExtentContract(key id)

    // Only admitted scalar wire terms arrive here; these conversions preserve
    // exact semantic IDs and never evaluate or create runtime type definitions.
    let rec private semanticTerm resolve resolveInterface (term: ScalarConstantTermContract) : ScalarConstantTerm =
        { ValueType = resolve term.ValueTypeKey
          Expression =
            match term.Kind with
            | ScalarValueContract value ->
                ScalarValue(
                    match value with
                    | Int32ConstantContract number -> ScalarInt32 number
                    | FloatBitsConstantContract bits -> ScalarFloatBits bits
                    | Int64ConstantContract number -> ScalarInt64 number
                    | UnsignedConstantContract number -> ScalarUnsigned number
                    | BooleanConstantContract value -> ScalarBoolean value
                    | TextConstantContract _
                    | UnitConstantContract
                    | ScalarRecipeConstantContract _ -> invalidOp "verified scalar recipe contains a nonliteral value"
                )
            | ScalarParameterContract key -> ScalarParameter(resolve key)
            | ScalarAssociatedConstantContract selection ->
                ScalarAssociatedConstant
                    { Subject = resolve selection.SubjectTypeKey
                      Interface = resolveInterface selection.InterfaceKey
                      Arguments = List.map resolve selection.ArgumentKeys
                      Name = selection.Name }
            | ScalarUnaryContract(operation, nested) ->
                ScalarUnary(operation, semanticTerm resolve resolveInterface nested)
            | ScalarBinaryContract(left, operation, right) ->
                ScalarBinary(
                    semanticTerm resolve resolveInterface left,
                    operation,
                    semanticTerm resolve resolveInterface right
                ) }

    let rec private projectedTerm key interfaceKey (term: ScalarConstantTerm) : ScalarConstantTermContract =
        { ValueTypeKey = key term.ValueType
          Kind =
            match term.Expression with
            | ScalarValue value ->
                ScalarValueContract(
                    match value with
                    | ScalarInt32 number -> Int32ConstantContract number
                    | ScalarFloatBits number -> FloatBitsConstantContract number
                    | ScalarInt64 number -> Int64ConstantContract number
                    | ScalarUnsigned number -> UnsignedConstantContract number
                    | ScalarBoolean value -> BooleanConstantContract value
                )
            | ScalarParameter id -> ScalarParameterContract(key id)
            | ScalarAssociatedConstant selection ->
                ScalarAssociatedConstantContract
                    { SubjectTypeKey = key selection.Subject
                      InterfaceKey = interfaceKey selection.Interface
                      ArgumentKeys = List.map key selection.Arguments
                      Name = selection.Name }
            | ScalarUnary(operation, nested) -> ScalarUnaryContract(operation, projectedTerm key interfaceKey nested)
            | ScalarBinary(left, operation, right) ->
                ScalarBinaryContract(
                    projectedTerm key interfaceKey left,
                    operation,
                    projectedTerm key interfaceKey right
                ) }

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

    /// The exact positive and negative membership domain, without consumer-local IDs.
    let stableMembership (catalog: ImportedDeclarationCatalog) =
        catalog.LocalDeclarations |> Map.keys |> Set.ofSeq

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

        let rec normalizedKey typeId =
            match wireKeys.TryGetValue typeId with
            | true, key -> key
            | _ ->
                let key =
                    match
                        SemanticTypeCatalog.tryConstantArgument wireCatalog typeId,
                        SemanticTypeCatalog.tryFixedArray wireCatalog typeId,
                        SemanticTypeCatalog.tryApplicationById wireCatalog typeId
                    with
                    | Some argument, _, _ ->
                        let key =
                            Projection.scalarConstantKey (
                                projectedTerm normalizedKey (fun id -> wire.InterfaceKeys[id]) argument.Term
                            )

                        match argument.Term.Expression with
                        | ScalarValue _ -> ()
                        | _ -> symbolicTypes.Add key |> ignore

                        key
                    | _, Some array, _ ->
                        let element = normalizedKey array.ElementTypeId
                        let extent = projectedExtent normalizedKey array.Length
                        let key = Projection.fixedArrayKey element extent

                        let row =
                            { TypeKey = key
                              ElementTypeKey = element
                              Length = extent }

                        expandedFixedArrays.Add row
                        wire.FixedArraysByKey <- Map.add key row wire.FixedArraysByKey

                        if
                            symbolicTypes.Contains element
                            || (match extent with
                                | DependentExtentContract id -> symbolicTypes.Contains id
                                | _ -> false)
                        then
                            symbolicTypes.Add key |> ignore

                        key
                    | _, _, Some application ->
                        let template = normalizedKey application.TemplateTypeId
                        let arguments = List.map normalizedKey application.Arguments
                        let key = Projection.typeApplicationKey template arguments

                        expandedTypeApplications.Add
                            { TypeKey = key
                              TemplateKey = template
                              ArgumentKeys = arguments
                              HoleIndexes = [] }

                        if arguments |> List.exists symbolicTypes.Contains then
                            symbolicTypes.Add key |> ignore

                        key
                    | _ ->
                        match
                            SemanticTypeCatalog.tryTuple wireCatalog typeId,
                            SemanticTypeCatalog.tryCallable wireCatalog typeId,
                            SemanticTypeCatalog.tryConstructor wireCatalog typeId
                        with
                        | _ when SemanticTypeCatalog.tryFailureSet wireCatalog typeId |> Option.isSome ->
                            StableIdentity.failureSetKey (
                                (SemanticTypeCatalog.tryFailureSet wireCatalog typeId).Value
                                |> List.map normalizedKey
                            )
                        | _, _, Some constructor ->
                            let arguments = List.map (Option.map normalizedKey) constructor.Arguments

                            let key =
                                ProjectionIdentity.typeConstructorKey
                                    (normalizedKey constructor.TemplateTypeId)
                                    arguments

                            if arguments |> List.exists (Option.exists symbolicTypes.Contains) then
                                symbolicTypes.Add key |> ignore

                            key
                        | Some elements, _, _ ->
                            let elements = List.map normalizedKey elements
                            let key = ProjectionIdentity.tupleTypeKey elements

                            if elements |> List.exists symbolicTypes.Contains then
                                symbolicTypes.Add key |> ignore

                            key
                        | _, Some contract, _ ->
                            let references =
                                List.map
                                    normalizedKey
                                    (contract.ParameterTypes
                                     @ [ contract.ResultType ]
                                     @ Option.toList contract.FailureType)

                            let identity =
                                ProjectionIndexVerify.callableTypeIdentity
                                    contract.UnsafeCallerObligation
                                    contract.Scoped
                                    contract.Escaping
                                    contract.MustDrop
                                    contract.NoAlloc
                                    contract.NonBlocking
                                    contract.NoPanic
                                    contract.NoTrap
                                    contract.Invocation
                                    contract.ParameterModes
                                    references
                                    (string contract.Execution)
                                    { Domains = Set.toList contract.Effects
                                      Blocking = contract.Blocking }
                                    (if RelationDescriptor.isUnspecified contract.Relations then
                                         []
                                     else
                                         [ ContentHash.value (ProjectionCodec.relationHash contract.Relations) ])
                                    (AccessSummary.accesses contract.AccessSummary)

                            let key =
                                StableKey.create $"buk.structural/type/callable/{identity}"
                                |> Result.defaultWith invalidOp

                            if references |> List.exists symbolicTypes.Contains then
                                symbolicTypes.Add key |> ignore

                            key
                        | _ -> invalidOp "normalized associated selection has no structural identity"

                wireKeys[typeId] <- key
                types <- Map.add key typeId types
                key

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
                    | TypeNormalization.FailureSetShape ->
                        let typeId, next =
                            SemanticTypeCatalog.requestFailureSet
                                wireCatalog
                                context
                                (TypeNormalization.neverType wireNormalization)
                                values

                        context <- next
                        normalizedKey typeId |> ignore
                        typeId
                    | TypeNormalization.ConstantShape argument ->
                        let outcome =
                            TypeNormalization.normalizeConstantWithBudget
                                wire.ConstantNormalization
                                context
                                wire.ConstantBudget
                                substitution
                                argument.Term

                        context <- outcome.Context
                        // normalizeScalarIn turns every nested normalization failure
                        // into Error before returning; no failed recipe is registered.
                        match outcome.Value with
                        | Error problem ->
                            wire.ConstantFailures.Add problem
                            original
                        | Ok normalized ->
                            let key =
                                Projection.scalarConstantKey (
                                    projectedTerm normalizedKey (fun id -> wire.InterfaceKeys[id]) normalized
                                )

                            ensureType key
                            let typeId = resolveType key
                            wireKeys[typeId] <- key

                            SemanticTypeCatalog.registerConstantArgument
                                wireCatalog
                                { TypeId = typeId; Term = normalized }

                            match normalized.Expression with
                            | ScalarValue _ -> ()
                            | _ -> symbolicTypes.Add key |> ignore

                            typeId
                    | TypeNormalization.FixedArrayShape array ->
                        let length =
                            match array.Length with
                            | KnownExtent _ -> array.Length
                            | DependentExtent _ ->
                                match
                                    SemanticTypeCatalog.constantExtent
                                        wireCatalog
                                        (SemanticContext.builtins context)
                                        values.Tail.Head
                                with
                                | Some extent -> extent
                                | None ->
                                    wire.ConstantFailures.Add
                                        { Id = "SEM282"
                                          Category = Semantic
                                          Stage = "const-evaluation"
                                          FileId = None
                                          Range = None
                                          Message = "imported array extent is not an exact usize constant"
                                          Related = []
                                          Notes = [] }

                                    array.Length

                        match SemanticTypeCatalog.tryFixedArrayByShape wireCatalog values.Head length with
                        | Some existing -> existing
                        | None when values.Head = array.ElementTypeId && length = array.Length -> original
                        | None ->
                            let element = wireKeys[values.Head]

                            let key =
                                Projection.fixedArrayKey element (projectedExtent (fun id -> wireKeys[id]) length)

                            ensureType key
                            let typeId = resolveType key
                            wireKeys[typeId] <- key

                            SemanticTypeCatalog.registerFixedArray
                                wireCatalog
                                { TypeId = typeId
                                  ElementTypeId = values.Head
                                  Length = length }

                            let generated =
                                { TypeKey = key
                                  ElementTypeKey = element
                                  Length = projectedExtent (fun id -> wireKeys[id]) length }

                            wire.FixedArraysByKey <- Map.add key generated wire.FixedArraysByKey
                            expandedFixedArrays.Add generated

                            if
                                symbolicTypes.Contains element
                                || (match generated.Length with
                                    | DependentExtentContract extent -> symbolicTypes.Contains extent
                                    | KnownExtentContract _ -> false)
                            then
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
                    | TypeNormalization.CallableShape contract ->
                        let parameters, results = List.splitAt contract.ParameterTypes.Length values

                        let contract =
                            { contract with
                                ParameterTypes = parameters
                                ResultType = results.Head
                                FailureType =
                                    if contract.FailureType.IsSome then
                                        Some results.Tail.Head
                                    else
                                        None }

                        let typeId, nextContext =
                            SemanticTypeCatalog.requestCallable wireCatalog context contract

                        context <- nextContext
                        normalizedKey typeId |> ignore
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

        let relationSummaries =
            compilation.Relations
            |> List.map (fun summary -> summary.Hash, summary.Descriptor)
            |> Map.ofList

        let resolveRelations (hashes: ContentHash list) =
            if hashes.IsEmpty then
                RelationDescriptor.unspecified
            else
                hashes
                |> List.collect (fun hash ->
                    relationSummaries
                    |> Map.tryFind hash
                    |> Option.map RelationDescriptor.relations
                    |> Option.defaultWith (fun () -> invalidOp "verified callable relation is unavailable"))
                |> RelationDescriptor.create
                |> Result.defaultWith (fun _ -> invalidOp "verified callable relation composition failed")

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
            ensureType array.ElementTypeKey

            match array.Length with
            | KnownExtentContract _ -> ()
            | DependentExtentContract key -> ensureType key)

        compilation.Contracts
        |> List.iter (fun contract ->
            match contract.Shape with
            | ConstantDeclaration(typeKey, _) -> ensureType typeKey
            | TypeDeclaration type' ->
                type'.GenericParameters |> List.iter (snd >> ensureType)
                type'.IntegerRepresentation |> Option.iter ensureType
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

        let finiteScalarOf (shape: TypeDeclarationContract) (cases: SemanticCase list) =
            match shape.IntegerRepresentation with
            | None -> None
            | Some key ->
                let typeId = resolveType key

                match TypeDefinitions.integerWidth builtins typeId with
                | None -> None
                | Some width ->
                    let kind =
                        match shape.Kind with
                        | FlagsEnumContract ->
                            cases
                            |> List.choose (fun case ->
                                match case.FlagsRole, case.DiscriminantBits with
                                | FlagsAtom, Some bits -> Some bits
                                | _ -> None)
                            |> List.fold (|||) 0UL
                            |> FlagsDomain
                        | _ -> RepresentedEnum

                    Some
                        { IntegerType = typeId
                          Signed = not (TypeDefinitions.isUnsignedInteger builtins typeId)
                          Width = width
                          Kind = kind }

        compilation.Contracts
        |> List.iter (fun contract ->
            contract.ConstantParameters
            |> List.iter (fun (parameter, valueType) ->
                ensureType parameter
                ensureType valueType))

        compilation.Conformances
        |> List.iter (fun contract ->
            contract.ConstantParameters
            |> List.iter (fun (parameter, valueType) ->
                ensureType parameter
                ensureType valueType))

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
            |> Option.orElseWith (fun () ->
                typeContracts
                |> List.tryPick (fun contract ->
                    contract.ConstantParameters
                    |> List.tryFind (fst >> (=) key)
                    |> Option.map (snd >> resolveType >> ConstKind)))
            |> Option.defaultValue ConcreteTypeKind

        let importedTypeDefinitions =
            typeContracts
            |> List.choose (fun contract ->
                match contract.Shape, Map.tryFind contract.DeclarationKey types with
                | TypeDeclaration { Kind = ScalarConstantArgumentContract _ }, _ -> None
                | TypeDeclaration shape, Some typeId ->
                    let field owner name (value: FieldContract) : SemanticField option =
                        Map.tryFind value.TypeKey types
                        |> Option.map (fun fieldType ->
                            let fieldId, next = SemanticContext.addField context
                            context <- next
                            fieldsByKey[nestedKey owner "field" name] <- fieldId

                            { FieldId = fieldId
                              Name = name
                              Type = fieldType
                              Origin = SyntheticOrigin.range })

                    let fields =
                        let visible =
                            shape.Fields
                            |> List.mapi (fun index value ->
                                let name =
                                    if shape.Kind = OpaqueInlineContract then
                                        $"Item{index + 1}"
                                    else
                                        value.Name

                                field contract.DeclarationKey name value)

                        match shape.Kind, visible with
                        | OpaqueContract representation, [] ->
                            let fieldId, next = SemanticContext.addField context
                            context <- next
                            fieldsByKey[nestedKey contract.DeclarationKey "field" "Value"] <- fieldId

                            [ Some
                                  { FieldId = fieldId
                                    Name = "Value"
                                    Type = resolveType representation
                                    Origin = SyntheticOrigin.range } ]
                        | _ -> visible

                    let cases =
                        shape.Cases
                        |> List.map (fun case' ->
                            let caseId, next = SemanticContext.addCase context
                            context <- next
                            let caseKey = nestedKey contract.DeclarationKey "case" case'.Name
                            casesByKey[caseKey] <- caseId

                            let fields =
                                case'.Fields |> List.map (fun field' -> field caseKey field'.Name field')

                            if fields |> List.exists Option.isNone then
                                None
                            else
                                Some
                                    { CaseId = caseId
                                      Name = case'.Name
                                      Fields = fields |> List.choose id
                                      DiscriminantBits = case'.DiscriminantBits
                                      FlagsRole = case'.FlagsRole
                                      Origin = SyntheticOrigin.range })

                    if fields |> List.exists Option.isNone || cases |> List.exists Option.isNone then
                        None
                    else
                        let importedFields = fields |> List.choose id
                        let importedCases = cases |> List.choose id
                        let finiteScalar = finiteScalarOf shape importedCases

                        let kind =
                            match shape.Kind with
                            | ScalarConstantArgumentContract _ ->
                                invalidOp "scalar argument has no runtime type definition"
                            | StructContract -> StructType
                            | ViewStructContract -> ViewStructType
                            | EnumContract -> EnumType
                            | FlagsEnumContract -> FlagsEnumType
                            | UnionContract -> UnionType
                            | FailureSetContract members -> FailureSetType(List.map resolveType members)
                            | TupleContract elements -> TupleType(elements |> List.map resolveType)
                            | OpaqueContract target -> OpaqueType(resolveType target)
                            | OpaqueInlineContract -> OpaqueType builtins.Unit
                            | CFunctionPointerContract(convention, parameters, result) ->
                                CFunctionPointerType(
                                    convention,
                                    parameters |> List.map resolveType,
                                    resolveType result
                                )
                            | CallableTypeContract { UnsafeCallerObligation = unsafe'
                                                     Scoped = scoped
                                                     Escaping = escaping
                                                     MustDrop = mustDrop
                                                     NoAlloc = noAlloc
                                                     NonBlocking = nonblocking
                                                     NoPanic = noPanic
                                                     NoTrap = noTrap
                                                     Invocation = invocation
                                                     ParameterModes = modes
                                                     ParameterKeys = parameters
                                                     ResultKey = result
                                                     FailureKey = failure
                                                     Execution = execution
                                                     Effects = effects
                                                     Relations = relations
                                                     Accesses = accesses } ->
                                CallableType
                                    { UnsafeCallerObligation = unsafe'
                                      Scoped = scoped
                                      Escaping = escaping
                                      MustDrop = mustDrop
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
                                      EntersRuntimeHost = false
                                      Relations = resolveRelations relations
                                      AccessSummary = AccessSummary.create accesses }

                        if
                            FiniteScalarAdmission.invalid
                                (IntegerConversion.admitted builtins)
                                (match kind with
                                 | EnumType -> true
                                 | _ -> false)
                                (match kind with
                                 | FlagsEnumType -> true
                                 | _ -> false)
                                finiteScalar
                                (importedCases
                                 |> List.map (fun case ->
                                     { DiscriminantBits = case.DiscriminantBits
                                       FlagsRole = case.FlagsRole
                                       HasFields = not case.Fields.IsEmpty }))
                        then
                            invalidOp "BKI241 verified finite-scalar facts are invalid"

                        Some
                            { TypeId = typeId
                              Name =
                                match shape.Kind with
                                | CFunctionPointerContract _ -> "<extern-function>"
                                | CallableTypeContract _ -> "<callable>"
                                | _ -> contract.Name
                              Exported = true
                              Sealed = shape.Sealed
                              InlineOpaque = shape.InlineOpaque
                              ModuleOwned = false
                              Representation = shape.Representation
                              Kind = kind
                              MoveOnlyRoot = ProjectedCallableRoots.moveOnly shape
                              MustDropRoot = ProjectedCallableRoots.mustDrop shape
                              NoSendRoot = shape.NoSendRoot
                              NoSuspendRoot = shape.NoSuspendRoot
                              Fields = importedFields
                              Cases = importedCases
                              FiniteScalar = finiteScalar
                              Origin = SyntheticOrigin.range }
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
            |> Set.union (compilation.Conformances |> List.collect _.GenericParameters |> Set.ofList)

        let symbolicDependents = Dictionary<StableKey, ResizeArray<StableKey>>()

        let addSymbolicDependent source dependent =
            match symbolicDependents.TryGetValue source with
            | true, values -> values.Add dependent
            | false, _ -> symbolicDependents[source] <- ResizeArray([ dependent ])

        for application in projectedTypeApplications do
            application.ArgumentKeys
            |> List.indexed
            |> List.choose (fun (index, key) ->
                if List.contains index application.HoleIndexes then
                    None
                else
                    Some key)
            |> List.distinct
            |> List.iter (fun argument -> addSymbolicDependent argument application.TypeKey)

        for array in compilation.FixedArrays do
            addSymbolicDependent array.ElementTypeKey array.TypeKey

            match array.Length with
            | KnownExtentContract _ -> ()
            | DependentExtentContract key -> addSymbolicDependent key array.TypeKey

        for contract in typeContracts do
            match contract.Shape with
            | TypeDeclaration { Kind = TupleContract elements } ->
                elements
                |> List.iter (fun key -> addSymbolicDependent key contract.DeclarationKey)
            | TypeDeclaration { Kind = CallableTypeContract { ParameterKeys = parameters
                                                              ResultKey = result
                                                              FailureKey = failure } } ->
                (result :: (parameters @ Option.toList failure))
                |> List.iter (fun key -> addSymbolicDependent key contract.DeclarationKey)
            | TypeDeclaration { Kind = ScalarConstantArgumentContract term } ->
                let pending = Stack<ScalarConstantTermContract>()
                pending.Push term

                while pending.Count > 0 do
                    match pending.Pop().Kind with
                    | ScalarValueContract _ -> ()
                    | ScalarParameterContract key -> addSymbolicDependent key contract.DeclarationKey
                    | ScalarAssociatedConstantContract selection ->
                        for key in selection.SubjectTypeKey :: selection.ArgumentKeys do
                            addSymbolicDependent key contract.DeclarationKey
                    | ScalarUnaryContract(_, nested) -> pending.Push nested
                    | ScalarBinaryContract(left, _, right) ->
                        pending.Push left
                        pending.Push right
            | _ -> ()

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
        let resolveInterface key =
            match RehydratedInterfaces.tryConstraintInterface localDeclarations key with
            | Some interfaceId -> interfaceId
            | None -> invalidOp "verified associated selection has no interface identity"

        let interfaceKeys =
            localDeclarations
            |> Map.toList
            |> List.choose (fun (key, value) ->
                match value with
                | RehydratedInterface id -> Some(id, key)
                | _ -> None)
            |> Map.ofList

        let wireConstructors =
            typeApplications
            |> List.choose (fun application ->
                if application.HoleIndexes.IsEmpty then
                    None
                else
                    Some
                        { TypeId = resolveType application.TypeKey
                          TemplateTypeId = resolveType application.TemplateKey
                          HoleCount = application.HoleIndexes.Length
                          Arguments =
                            application.ArgumentKeys
                            |> List.mapi (fun index key ->
                                if List.contains index application.HoleIndexes then
                                    None
                                else
                                    Some(resolveType key)) })

        let wireCatalog =
            SemanticTypeCatalog.create importedTypeDefinitions [] wireConstructors

        for KeyValue(key, typeId) in types do
            SemanticTypeCatalog.registerStableTypeKey wireCatalog typeId key

        for KeyValue(interfaceId, key) in interfaceKeys do
            SemanticTypeCatalog.registerStableInterfaceKey wireCatalog interfaceId key

        let wireNormalization = TypeNormalization.create wireCatalog
        // Scalar selection needs data-only structural substitution; represented
        // layout reconstruction has separate readiness and shares this catalog.
        let constantNormalization = TypeNormalization.create wireCatalog

        let never =
            StableKey.create (AuthenticatedTypeIdentity.stableKey NeverType)
            |> Result.toOption
            |> Option.filter authenticatedTypeKeys.Contains
            |> Option.bind (fun key -> Map.tryFind key types)

        never |> Option.iter (TypeNormalization.registerNeverType wireNormalization)
        never |> Option.iter (TypeNormalization.registerNeverType constantNormalization)

        TypeNormalization.beginReconstruction wireNormalization Set.empty [] []
        |> ignore

        let wireKeys = Dictionary<TypeId, StableKey>()

        for KeyValue(key, typeId) in types do
            wireKeys[typeId] <- key

        for application in typeApplications |> List.filter (fun value -> value.HoleIndexes.IsEmpty) do
            SemanticTypeCatalog.registerApplication
                wireCatalog
                { TypeId = resolveType application.TypeKey
                  TemplateTypeId = resolveType application.TemplateKey
                  Arguments = application.ArgumentKeys |> List.map resolveType }

        for contract in typeContracts do
            for parameter, valueType in contract.ConstantParameters do
                SemanticTypeCatalog.registerParameter
                    wireCatalog
                    { TypeId = resolveType parameter
                      Name = StableKey.value parameter
                      Kind = ConstKind(resolveType valueType) }

            match contract.Shape with
            | TypeDeclaration { Kind = ScalarConstantArgumentContract term } ->
                SemanticTypeCatalog.registerConstantArgument
                    wireCatalog
                    { TypeId = resolveType contract.DeclarationKey
                      Term = semanticTerm resolveType resolveInterface term }
            | _ -> ()

        for conformance in compilation.Conformances do
            for parameter, valueType in conformance.ConstantParameters do
                SemanticTypeCatalog.registerParameter
                    wireCatalog
                    { TypeId = resolveType parameter
                      Name = StableKey.value parameter
                      Kind = ConstKind(resolveType valueType) }

        for array in compilation.FixedArrays do
            SemanticTypeCatalog.registerFixedArray
                wireCatalog
                { TypeId = resolveType array.TypeKey
                  ElementTypeId = resolveType array.ElementTypeKey
                  Length = semanticExtent resolveType array.Length }

        let parameterFor
            (constructors: (StableKey * int) list)
            (constants: (StableKey * StableKey) list)
            key
            : SemanticGenericParameter =
            { TypeId = resolveType key
              Name = StableKey.value key
              Kind =
                match List.tryFind (fst >> (=) key) constants, List.tryFind (fst >> (=) key) constructors with
                | Some(_, valueType), _ -> ConstKind(resolveType valueType)
                | _, Some(_, arity) -> ConstructorKind arity
                | _ -> ConcreteTypeKind }

        let constraintFor (value: ConstraintContract) : SemanticConstraint =
            { Subject = resolveType value.SubjectTypeKey
              InterfaceId = resolveInterface value.InterfaceKey
              Arguments = List.map resolveType value.ArgumentTypeKeys }

        for contract in typeContracts do
            let parameters =
                match contract.Shape with
                | TypeDeclaration value -> value.GenericParameters
                | TypeAliasDeclaration value -> value.GenericParameters
                | InterfaceDeclaration value -> value.GenericParameters
                | FunctionDeclaration value -> value.GenericParameters
                | ConstantDeclaration _ -> []
                |> List.map (fun (name, key) ->
                    let parameter =
                        parameterFor contract.ConstructorParameters contract.ConstantParameters key

                    { parameter with Name = name })

            parameters |> List.iter (SemanticTypeCatalog.registerParameter wireCatalog)

            match contract.Shape with
            | TypeDeclaration _ when not parameters.IsEmpty ->
                SemanticTypeCatalog.registerDeclaredTemplate wireCatalog (resolveType contract.DeclarationKey)

                SemanticTypeCatalog.registerTemplateParameters
                    wireCatalog
                    (resolveType contract.DeclarationKey)
                    (parameters |> List.map _.TypeId)
            | InterfaceDeclaration value ->
                let interfaceId = resolveInterface contract.DeclarationKey

                SemanticTypeCatalog.registerParameter
                    wireCatalog
                    { TypeId = resolveType value.SelfTypeKey
                      Name = "Self"
                      Kind = ConcreteTypeKind }

                TypeNormalization.registerInterfaceHead
                    constantNormalization
                    interfaceId
                    (resolveType value.SelfTypeKey)
                    parameters
                    (List.map constraintFor value.Constraints)

                for name, valueType, _ in value.AssociatedConsts do
                    SemanticTypeCatalog.registerAssociatedConstantSignature
                        wireCatalog
                        interfaceId
                        name
                        parameters.Length
                        (resolveType valueType)

                let defaults =
                    value.AssociatedConsts
                    |> List.choose (fun (name, valueType, value) ->
                        value
                        |> Option.bind (function
                            | UnitConstantContract -> None
                            | ScalarRecipeConstantContract key ->
                                let argument =
                                    SemanticTypeCatalog.tryConstantArgument wireCatalog (resolveType key)
                                    |> Option.defaultWith (fun () ->
                                        invalidOp "verified associated default recipe is unavailable")

                                Some(name, argument.Term)
                            | value ->
                                Some(
                                    name,
                                    semanticTerm
                                        resolveType
                                        resolveInterface
                                        { ValueTypeKey = valueType
                                          Kind = ScalarValueContract value }
                                )))

                TypeNormalization.registerAssociatedConstantDefaults constantNormalization interfaceId defaults
            | _ -> ()

        let conformanceIds = Dictionary<StableKey, ConformanceId>()

        for conformance in compilation.Conformances do
            let id, next = SemanticContext.addConformance context
            context <- next
            conformanceIds[conformance.ConformanceKey] <- id

        for conformance in compilation.Conformances do
            let parameters =
                conformance.GenericParameters
                |> List.map (parameterFor conformance.ConstructorParameters conformance.ConstantParameters)

            parameters |> List.iter (SemanticTypeCatalog.registerParameter wireCatalog)

            TypeNormalization.registerRule
                constantNormalization
                TypeNormalization.ImportedRule
                { ConformanceId = conformanceIds[conformance.ConformanceKey]
                  Parent = conformance.ParentConformanceKey |> Option.map (fun key -> conformanceIds[key])
                  Parameters = parameters
                  Target = resolveType conformance.TargetTypeKey
                  InterfaceId = resolveInterface conformance.InterfaceKey
                  Arguments = List.map resolveType conformance.InterfaceArguments
                  Prerequisites = List.map constraintFor conformance.Constraints
                  AssociatedTypes =
                    Some(
                        conformance.AssociatedItems
                        |> List.choose (fun (name, value) ->
                            match value with
                            | AssociatedTypeContract key -> Some(name, resolveType key)
                            | _ -> None)
                    ) }

            let values =
                conformance.AssociatedItems
                |> List.choose (fun (name, value) ->
                    match value with
                    | AssociatedConstContract UnitConstantContract -> None
                    | AssociatedConstContract(ScalarRecipeConstantContract key) ->
                        let argument =
                            SemanticTypeCatalog.tryConstantArgument wireCatalog (resolveType key)
                            |> Option.defaultWith (fun () -> invalidOp "verified associated recipe is unavailable")

                        Some(name, argument.Term)
                    | AssociatedConstContract value ->
                        let valueType =
                            ProjectionIdentity.scalarSelectionValueType
                                typeContracts
                                { SubjectTypeKey = conformance.TargetTypeKey
                                  InterfaceKey = conformance.InterfaceKey
                                  ArgumentKeys = conformance.InterfaceArguments
                                  Name = name }
                            |> Option.defaultWith (fun () ->
                                invalidOp "verified associated member signature is unavailable")

                        Some(
                            name,
                            semanticTerm
                                resolveType
                                resolveInterface
                                { ValueTypeKey = valueType
                                  Kind = ScalarValueContract value }
                        )
                    | _ -> None)

            TypeNormalization.completeAssociatedConstants
                constantNormalization
                conformanceIds[conformance.ConformanceKey]
                values

        TypeNormalization.enableAssociatedSelection constantNormalization

        let wire =
            { Catalog = wireCatalog
              Normalization = wireNormalization
              ConstantNormalization = constantNormalization
              Keys = wireKeys
              InterfaceKeys = interfaceKeys
              FixedArraysByKey = fixedArraysByKey
              FixedArrays = expandedFixedArrays
              Applications = expandedTypeApplications
              SymbolicTypes = symbolicTypes
              RelationSummaries =
                compilation.Relations
                |> List.map (fun summary -> summary.Hash, summary.Descriptor)
                |> Map.ofList
              ConstantFailures = ResizeArray()
              ConstantBudget = Meta.constantBudget () }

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
                            SmallListType(
                                resolveType element,
                                resolveType storage,
                                semanticExtent resolveType array.Length
                            ))
                    | _ -> None

                match kind with
                | Some kind ->
                    Some
                        { TypeId = resolveType application.TypeKey
                          Name = StableKey.value application.TypeKey
                          Exported = true
                          Sealed = false
                          InlineOpaque = false
                          ModuleOwned = false
                          Kind = kind
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = []
                          FiniteScalar = None
                          Origin = SyntheticOrigin.range }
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

                            let field owner name (value: FieldContract) =
                                let fieldId, next = SemanticContext.addField context
                                context <- next
                                fieldsByKey[nestedKey owner "field" name] <- fieldId

                                { FieldId = fieldId
                                  Name = name
                                  Type = typeId value.TypeKey
                                  Origin = SyntheticOrigin.range }

                            let cases =
                                shape.Cases
                                |> List.map (fun case' ->
                                    let caseId, next = SemanticContext.addCase context
                                    context <- next
                                    let caseKey = nestedKey application.TypeKey "case" case'.Name
                                    casesByKey[caseKey] <- caseId

                                    { CaseId = caseId
                                      Name = case'.Name
                                      Fields =
                                        case'.Fields |> List.map (fun field' -> field caseKey field'.Name field')
                                      DiscriminantBits = case'.DiscriminantBits
                                      FlagsRole = case'.FlagsRole
                                      Origin = SyntheticOrigin.range })

                            let fields =
                                match shape.Kind, shape.Fields with
                                | OpaqueContract representation, [] ->
                                    let fieldId, next = SemanticContext.addField context
                                    context <- next
                                    fieldsByKey[nestedKey application.TypeKey "field" "Value"] <- fieldId

                                    [ { FieldId = fieldId
                                        Name = "Value"
                                        Type = typeId representation
                                        Origin = SyntheticOrigin.range } ]
                                | _ ->
                                    shape.Fields
                                    |> List.mapi (fun index field' ->
                                        let name =
                                            if shape.Kind = OpaqueInlineContract then
                                                $"Item{index + 1}"
                                            else
                                                field'.Name

                                        field application.TypeKey name field')

                            Some
                                { TypeId = resolveType application.TypeKey
                                  Name = StableKey.value application.TypeKey
                                  Exported = true
                                  Sealed = shape.Sealed
                                  InlineOpaque = shape.InlineOpaque
                                  ModuleOwned = false
                                  Representation = shape.Representation
                                  Kind =
                                    match shape.Kind with
                                    | ScalarConstantArgumentContract _ ->
                                        invalidOp "scalar argument has no runtime type definition"
                                    | StructContract -> StructType
                                    | ViewStructContract -> ViewStructType
                                    | EnumContract -> EnumType
                                    | FlagsEnumContract -> FlagsEnumType
                                    | UnionContract -> UnionType
                                    | FailureSetContract members -> FailureSetType(List.map typeId members)
                                    | TupleContract elements -> TupleType(elements |> List.map typeId)
                                    | OpaqueContract _ -> OpaqueType fields.Head.Type
                                    | OpaqueInlineContract -> OpaqueType builtins.Unit
                                    | CFunctionPointerContract(convention, parameters, result) ->
                                        CFunctionPointerType(convention, parameters |> List.map typeId, typeId result)
                                    | CallableTypeContract { UnsafeCallerObligation = unsafe'
                                                             Scoped = scoped
                                                             Escaping = escaping
                                                             MustDrop = mustDrop
                                                             NoAlloc = noAlloc
                                                             NonBlocking = nonblocking
                                                             NoPanic = noPanic
                                                             NoTrap = noTrap
                                                             Invocation = invocation
                                                             ParameterModes = modes
                                                             ParameterKeys = parameters
                                                             ResultKey = result
                                                             FailureKey = failure
                                                             Execution = execution
                                                             Effects = effects
                                                             Relations = relations
                                                             Accesses = accesses } ->
                                        CallableType
                                            { UnsafeCallerObligation = unsafe'
                                              Scoped = scoped
                                              Escaping = escaping
                                              MustDrop = mustDrop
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
                                              EntersRuntimeHost = false
                                              Relations = resolveRelations relations
                                              AccessSummary = AccessSummary.create accesses }
                                  MoveOnlyRoot = ProjectedCallableRoots.moveOnly shape
                                  MustDropRoot = ProjectedCallableRoots.mustDrop shape
                                  NoSendRoot = shape.NoSendRoot
                                  NoSuspendRoot = shape.NoSuspendRoot
                                  Fields = fields
                                  Cases = cases
                                  FiniteScalar = finiteScalarOf shape cases
                                  Origin = SyntheticOrigin.range }
                        | _ -> None))
            |> List.filter (fun definition ->
                not (symbolicApplicationTypes.Contains definition.TypeId)
                || (types
                    |> Map.exists (fun key typeId -> typeId = definition.TypeId && callableTypeKeys.Contains key)))

        let importedTypeDefinitions =
            importedTypeDefinitions
            @ importedApplicationDefinitions
            @ (SemanticTypeCatalog.callableDefinitions wireCatalog |> Seq.toList)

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
                                  Kind = genericKind key })
                          Constraints = shape.Constraints |> List.map constraintFor })
                | _ -> None)

        let importedTypeAliasesByKey =
            typeContracts
            |> List.choose (fun contract ->
                match contract.Shape with
                | TypeAliasDeclaration shape ->
                    Some(
                        contract.DeclarationKey,
                        { Name = contract.Name
                          Exported = false
                          Imported = true
                          Parameters =
                            shape.GenericParameters
                            |> List.map (fun (name, key) ->
                                { TypeId = resolveType key
                                  Name = name
                                  Kind = genericKind key })
                          TargetTypeId = resolveType shape.TargetTypeKey
                          Origin = SyntheticOrigin.range }
                    )
                | _ -> None)

        let importedTypeAliases = importedTypeAliasesByKey |> List.map snd

        let importedApplicationsByKey =
            expandedTypeApplications
            |> Seq.map (fun application -> application.TypeKey, application)
            |> Map.ofSeq

        let importedFixedArraysByKey =
            expandedFixedArrays |> Seq.map (fun array -> array.TypeKey, array) |> Map.ofSeq

        let importedTypeDependencies key =
            match Map.tryFind key importedApplicationsByKey, Map.tryFind key importedFixedArraysByKey with
            | Some application, _ -> application.ArgumentKeys
            | None, Some array ->
                array.ElementTypeKey
                :: (match array.Length with
                    | DependentExtentContract extent -> [ extent ]
                    | KnownExtentContract _ -> [])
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
                                |> List.indexed
                                |> List.choose (fun (index, field) ->
                                    let name =
                                        if shape.Kind = OpaqueInlineContract then
                                            $"Item{index + 1}"
                                        else
                                            field.Name

                                    match
                                        fieldsByKey.TryGetValue(nestedKey contract.DeclarationKey owner name),
                                        fieldsByKey.TryGetValue(nestedKey application.TypeKey owner name)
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
                                | OpaqueInlineContract -> fields "field"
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
                  Length = semanticExtent resolveType array.Length })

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
          TypeAliasesByKey = Map.ofList importedTypeAliasesByKey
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
        |> Option.orElseWith (fun () ->
            catalog.TypeContracts
            |> List.tryPick (fun contract ->
                contract.ConstantParameters
                |> List.tryFind (fst >> (=) key)
                |> Option.map (fun (_, valueType) -> ConstKind(resolveType catalog valueType))))
        |> Option.defaultValue ConcreteTypeKind

    let internal substituteType (catalog: ImportedCatalog) substitution root =
        let result, context, types =
            substituteWireType catalog.Wire catalog.Context catalog.Types substitution root

        catalog.Context <- context
        catalog.Types <- types
        result

    let typeIndex (catalog: ImportedCatalog) = catalog.Types

    /// The projected key of every imported nominal type and interface, by semantic identity.
    let declarationKeys (catalog: ImportedCatalog) : ImportedDeclarationKeys =
        { Types =
            catalog.Types
            |> Map.toSeq
            |> Seq.map (fun (key, typeId) -> typeId, StableKey.value key)
            |> Map.ofSeq
          Interfaces = catalog.Wire.InterfaceKeys |> Map.map (fun _ key -> StableKey.value key)
          TypePackages =
            catalog.Types
            |> Map.toSeq
            |> Seq.choose (fun (key, typeId) -> StableKey.package key |> Option.map (fun package -> typeId, package))
            |> Map.ofSeq }

    let constantArguments (catalog: ImportedCatalog) =
        SemanticTypeCatalog.constantArguments catalog.Wire.Catalog |> Seq.toList

    let constantFailures (catalog: ImportedCatalog) =
        catalog.Wire.ConstantFailures |> Seq.toList
