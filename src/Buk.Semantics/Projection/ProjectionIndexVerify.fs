// What this file is:
// ProjectionIndexVerify is the shared semantic-index verification owner.
// What it does:
// Checks canonical identities, declaration shape, conformance overlap and bounded graph closure.
// Why and how:
// Emission and bundle admission run these identical checks; success alone grants no bundle authority.
// An admission may retain completed public conformance comparisons. Reuse checks the exact head
// lookups (including absence) and replays their logical visits within each verification's own bound.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Concurrent
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionIndexVerify =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex

    type private ComparisonProduct<'T> = { Value: 'T; MatchCharges: int }

    type PublicConformanceComparisons =
        private
            { PublicRows: Map<StableKey, ConformanceContract>
              Applications: Map<StableKey, TypeApplicationContract>
              HeadLookups: Set<StableKey>
              Overlaps: ConcurrentDictionary<struct (StableKey * StableKey), ComparisonProduct<bool>>
              Bindings:
                  ConcurrentDictionary<
                      struct (StableKey * StableKey),
                      ComparisonProduct<Map<StableKey, StableKey> option>
                   > }

    let createPublicConformanceComparisons
        (applications: TypeApplicationContract list)
        (conformances: ConformanceContract list)
        =
        let byKey = applications |> List.map (fun row -> row.TypeKey, row) |> Map.ofList
        let seen = HashSet<StableKey>()

        let pending =
            Stack<StableKey>(
                conformances
                |> Seq.collect (fun row -> row.TargetTypeKey :: row.InterfaceArguments)
            )

        while pending.Count > 0 do
            let key = pending.Pop()

            if seen.Add key then
                match Map.tryFind key byKey with
                | Some row -> row.ArgumentKeys |> List.iter pending.Push
                | None -> ()

        { PublicRows = conformances |> List.map (fun row -> row.ConformanceKey, row) |> Map.ofList
          Applications = byKey
          HeadLookups = Set.ofSeq seen
          Overlaps = ConcurrentDictionary()
          Bindings = ConcurrentDictionary() }

    let private comparisonWithReplay
        (getWork: unit -> int)
        (replayWork: int -> unit)
        (entries: ConcurrentDictionary<struct (StableKey * StableKey), ComparisonProduct<'T>> option)
        key
        (compute: unit -> 'T)
        =
        match entries with
        | None -> compute ()
        | Some entries ->
            match entries.TryGetValue key with
            | true, product ->
                replayWork product.MatchCharges
                product.Value
            | false, _ ->
                let before = getWork ()
                let value = compute ()
                // Only a completed comparison publishes; racing callers retain their own work.
                entries.TryAdd(
                    key,
                    { Value = value
                      MatchCharges = getWork () - before }
                )
                |> ignore

                value

    let validBoundaryPlacePathsIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applications: Map<StableKey, TypeApplicationContract>)
        hasReceiver
        (parameters: ParameterContract list)
        (places: BoundaryPlace list)
        =
        let parameters = List.toArray parameters
        let mutable boundaryWork = 0

        let charge amount =
            boundaryWork <- boundaryWork + amount
            boundaryWork <= 1048576

        let parameterType place =
            match place.Root with
            | ReceiverRoot when hasReceiver && parameters.Length > 0 -> Some parameters[0].TypeKey
            | ParameterRoot index when index < 0 -> None
            | ParameterRoot index ->
                let index = index + if hasReceiver then 1 else 0

                if index >= 0 && index < parameters.Length then
                    Some parameters[index].TypeKey
                else
                    None
            | _ -> None

        let substituteBoundaryType substitutions root =
            let resolved = Dictionary<StableKey, StableKey>()
            let active = HashSet<StableKey>()
            let pending = Stack<StableKey * bool>()
            let mutable valid = true
            pending.Push(root, false)

            while pending.Count > 0 && valid do
                if not (charge 1) then
                    valid <- false
                else
                    let typeKey, expanded = pending.Pop()

                    if not (resolved.ContainsKey typeKey) then
                        match Map.tryFind typeKey substitutions with
                        | Some replacement -> resolved[typeKey] <- replacement
                        | None ->
                            match Map.tryFind typeKey applications with
                            | Some application when application.HoleIndexes.IsEmpty ->
                                let children = application.TemplateKey :: application.ArgumentKeys

                                if expanded then
                                    active.Remove typeKey |> ignore

                                    if children |> List.forall resolved.ContainsKey then
                                        resolved[typeKey] <-
                                            typeApplicationKey
                                                resolved[application.TemplateKey]
                                                (application.ArgumentKeys |> List.map (fun key -> resolved[key]))
                                    else
                                        valid <- false
                                elif active.Add typeKey then
                                    pending.Push(typeKey, true)

                                    children
                                    |> List.rev
                                    |> List.iter (fun child ->
                                        if not (resolved.ContainsKey child) then
                                            pending.Push(child, false))
                                else
                                    valid <- false
                            | _ -> resolved[typeKey] <- typeKey

            if valid && resolved.ContainsKey root then
                Some resolved[root]
            else
                None

        let definition typeKey =
            match Map.tryFind typeKey applications with
            | Some application when application.HoleIndexes.IsEmpty ->
                match Map.tryFind application.TemplateKey byKey with
                | Some { Shape = TypeDeclaration template } when
                    template.GenericParameters.Length = application.ArgumentKeys.Length
                    ->
                    Some(
                        template,
                        List.zip (template.GenericParameters |> List.map snd) application.ArgumentKeys
                        |> Map.ofList
                    )
                | _ -> None
            | _ ->
                match Map.tryFind typeKey byKey with
                | Some { Shape = TypeDeclaration type' } -> Some(type', Map.empty)
                | _ -> None

        let validPath typeKey path =
            let pending = Stack<StableKey * string list>()
            let mutable valid = false
            pending.Push(typeKey, path)

            while pending.Count > 0 && not valid && charge 1 do
                let currentType, remaining = pending.Pop()

                match remaining with
                | [] -> valid <- true
                | name :: rest ->
                    match definition currentType with
                    | Some(type', substitutions) when
                        type'.Kind = StructContract
                        || type'.Kind = ViewStructContract
                        || (match type'.Kind with
                            | TupleContract _ -> true
                            | _ -> false)
                        ->
                        if charge type'.Fields.Length then
                            type'.Fields
                            |> List.tryFind (fun field -> field.Name = name)
                            |> Option.bind (fun field -> substituteBoundaryType substitutions field.TypeKey)
                            |> Option.iter (fun fieldType -> pending.Push(fieldType, rest))
                    | Some(type', substitutions) when type'.Kind = UnionContract || type'.Kind = EnumContract ->
                        if charge type'.Cases.Length then
                            type'.Cases
                            |> List.tryFind (fun case' -> case'.Name = name)
                            |> Option.iter (fun case' ->
                                match rest with
                                | [] -> valid <- true
                                | fieldName :: fieldRest when charge case'.Fields.Length ->
                                    case'.Fields
                                    |> List.tryFind (fun field -> field.Name = fieldName)
                                    |> Option.bind (fun field -> substituteBoundaryType substitutions field.TypeKey)
                                    |> Option.iter (fun fieldType -> pending.Push(fieldType, fieldRest))

                                    match case'.Fields with
                                    | [ field ] ->
                                        substituteBoundaryType substitutions field.TypeKey
                                        |> Option.iter (fun fieldType -> pending.Push(fieldType, rest))
                                    | _ -> ()
                                | _ -> ())
                    | _ -> ()

            valid

        let validPlace place =
            parameterType place
            |> Option.exists (fun typeKey -> validPath typeKey place.Path)

        places |> List.forall validPlace

    let validBoundaryPlacePaths
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        hasReceiver
        (parameters: ParameterContract list)
        (places: BoundaryPlace list)
        =
        places.IsEmpty
        || validBoundaryPlacePathsIndexed
            (declarations
             |> List.map (fun value -> value.DeclarationKey, value)
             |> Map.ofList)
            (typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList)
            hasReceiver
            parameters
            places

    let validLockOrderPathsIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applications: Map<StableKey, TypeApplicationContract>)
        hasReceiver
        (parameters: ParameterContract list)
        (summary: LockOrderSummary)
        =
        let places =
            summary.Acquisitions
            @ (summary.Edges |> List.collect (fun edge -> [ edge.Before; edge.After ]))

        LockOrderSummary.validate hasReceiver (parameters.Length - if hasReceiver then 1 else 0) summary
        && validBoundaryPlacePathsIndexed byKey applications hasReceiver parameters places

    let executionContract execution =
        match execution with
        | Direct -> DirectContract
        | Selectable -> SelectableContract
        | Suspending -> SuspendingContract

    let effectContract domains blocking =
        { Domains =
            EffectDomain.all
            |> List.choose (fun (domain, _) -> if Set.contains domain domains then Some domain else None)
          Blocking = blocking }

    let validEffectContract nonBlocking (effects: EffectContract) =
        let canonical =
            EffectDomain.all
            |> List.choose (fun (domain, _) ->
                if List.contains domain effects.Domains then
                    Some domain
                else
                    None)

        (effects.Domains = canonical)
        && nonBlocking = (effects.Blocking = BlockingPolicy.NonBlocking)

    let callableTypeIdentity
        (unsafeCallerObligation: bool)
        (scoped: bool)
        (escaping: bool)
        (noAlloc: bool)
        (nonBlocking: bool)
        (noPanic: bool)
        (noTrap: bool)
        (invocation: PassingMode)
        (parameterModes: PassingMode list)
        referencedTypes
        execution
        effects
        (relationHashes: string list)
        (accesses: BoundaryAccess list)
        =
        StableIdentity.callableTypeIdentity
            unsafeCallerObligation
            scoped
            escaping
            noAlloc
            nonBlocking
            noPanic
            noTrap
            invocation
            parameterModes
            referencedTypes
            execution
            (StableIdentity.effectIdentity effects.Domains effects.Blocking)
            relationHashes
            accesses

    let callableExecutionIdentity =
        function
        | DirectContract -> "Direct"
        | SelectableContract -> "Selectable"
        | SuspendingContract -> "Suspending"

    // Raw wire recipes use the same selection and arithmetic owner as binding.
    // Only actual graph rows become temporary semantic facts, in a fresh context.
    let private normalizeScalarConstantCore
        (budget: ConstantEvaluationBudget)
        resolveRelation
        (declarations: DeclarationContract list)
        (applications: TypeApplicationContract list)
        (arrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        (parameterTypes: Map<StableKey, StableKey>)
        (substitutions: Map<StableKey, StableKey>)
        (constants: Map<StableKey, ScalarConstantTermContract>)
        term
        (availableEvidence:
            (ConstraintContract list *
            (Map<StableKey, DeclarationContract> *
            Map<StableKey, TypeApplicationContract> *
            Map<StableKey, FixedArrayContract>)) option)
        =
        let graphWork =
            declarations.Length
            + applications.Length
            + arrays.Length
            + conformances.Length
            + parameterTypes.Count
            + substitutions.Count
            + constants.Count

        if graphWork > budget.Remaining then
            Error(VerificationFailed "BKI159 scalar graph adaptation exceeds its work budget")
        else
            budget.Remaining <- budget.Remaining - graphWork
            let mutable context = SemanticContext.create ()
            let builtins = SemanticContext.builtins context
            let ids = Dictionary<StableKey, TypeId>()
            let keys = Dictionary<TypeId, StableKey>()
            let interfaces = Dictionary<StableKey, InterfaceId>()
            let interfaceKeys = Dictionary<InterfaceId, StableKey>()
            let rules = Dictionary<StableKey, ConformanceId>()

            for interfaceId, key in BuiltinBoundIdentity.all do
                let key = StableKey.create key |> Result.defaultWith invalidOp
                interfaces[key] <- interfaceId
                interfaceKeys[interfaceId] <- key

            let invalid () =
                Error(VerificationFailed "BKI159 invalid scalar selection or substitution contract")

            let id key =
                match ids.TryGetValue key with
                | true, value -> value
                | _ ->
                    let value =
                        match BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) with
                        | Some builtin -> BuiltinTypes.id builtins builtin
                        | None ->
                            let value, next = SemanticContext.addType context in
                            context <- next
                            value

                    ids[key] <- value
                    keys[value] <- key
                    value

            for declaration in declarations do
                match declaration.Shape with
                | InterfaceDeclaration _ ->
                    let value, next = SemanticContext.addInterface context
                    context <- next
                    interfaces[declaration.DeclarationKey] <- value
                    interfaceKeys[value] <- declaration.DeclarationKey
                | _ -> ()

            for conformance in conformances do
                let value, next = SemanticContext.addConformance context
                context <- next
                rules[conformance.ConformanceKey] <- value

            let constraintsValid constraints =
                constraints
                |> List.forall (fun (value: ConstraintContract) -> interfaces.ContainsKey value.InterfaceKey)

            let graphValid =
                (declarations
                 |> List.forall (fun declaration ->
                     match declaration.Shape with
                     | InterfaceDeclaration value -> constraintsValid value.Constraints
                     | _ -> true))
                && (conformances
                    |> List.forall (fun value ->
                        interfaces.ContainsKey value.InterfaceKey
                        && constraintsValid value.Constraints
                        && (value.ParentConformanceKey |> Option.forall rules.ContainsKey)
                        && (declarations
                            |> List.exists (fun declaration ->
                                declaration.DeclarationKey = value.InterfaceKey
                                && (match declaration.Shape with
                                    | InterfaceDeclaration shape ->
                                        shape.GenericParameters.Length = value.InterfaceArguments.Length
                                    | _ -> false)))))

            let valid =
                validScalarConstantWithSelection (scalarSelectionValueType declarations) (fun key ->
                    Map.tryFind key parameterTypes)

            let relationDescriptors =
                declarations
                |> List.collect (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration { Kind = CallableTypeContract(_,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    relations,
                                                                    _) } -> relations
                    | _ -> [])
                |> List.distinct
                |> List.map (fun hash -> hash, resolveRelation hash |> Result.map (fun summary -> summary.Descriptor))
                |> Map.ofList

            let relationFacts (hashes: ContentHash list) : Result<RelationDescriptor, BkiError> =
                if hashes.IsEmpty then
                    Ok RelationDescriptor.unspecified
                else
                    hashes
                    |> List.fold
                        (fun state hash ->
                            state
                            |> Result.bind (fun accumulated ->
                                Map.tryFind hash relationDescriptors
                                |> Option.defaultValue (
                                    Error(VerificationFailed "BKI159 missing callable relation companion")
                                )
                                |> Result.map (fun summary -> RelationDescriptor.relations summary @ accumulated)))
                        (Ok [])
                    |> Result.bind (
                        List.rev
                        >> RelationDescriptor.create
                        >> Result.mapError (fun _ -> VerificationFailed "BKI159 invalid callable relation companion")
                    )

            let rec semantic (term: ScalarConstantTermContract) : ScalarConstantTerm =
                { ValueType = id term.ValueTypeKey
                  Expression =
                    match term.Kind with
                    | ScalarValueContract(Int32ConstantContract value) -> ScalarValue(ScalarInt32 value)
                    | ScalarValueContract(FloatBitsConstantContract value) -> ScalarValue(ScalarFloatBits value)
                    | ScalarValueContract(Int64ConstantContract value) -> ScalarValue(ScalarInt64 value)
                    | ScalarValueContract(UnsignedConstantContract value) -> ScalarValue(ScalarUnsigned value)
                    | ScalarValueContract(BooleanConstantContract value) -> ScalarValue(ScalarBoolean value)
                    | ScalarValueContract _ -> invalidOp "validated scalar recipe contains a nonliteral value"
                    | ScalarParameterContract key -> ScalarParameter(id key)
                    | ScalarAssociatedConstantContract selection ->
                        ScalarAssociatedConstant
                            { Subject = id selection.SubjectTypeKey
                              Interface = interfaces[selection.InterfaceKey]
                              Arguments = List.map id selection.ArgumentKeys
                              Name = selection.Name }
                    | ScalarUnaryContract(operator, operand) -> ScalarUnary(operator, semantic operand)
                    | ScalarBinaryContract(left, operator, right) ->
                        ScalarBinary(semantic left, operator, semantic right) }

            let associatedValuesValid =
                conformances
                |> List.forall (fun conformance ->
                    conformance.AssociatedItems
                    |> List.forall (fun (name, value) ->
                        match value with
                        | AssociatedConstContract value ->
                            match
                                scalarSelectionValueType
                                    declarations
                                    { SubjectTypeKey = conformance.TargetTypeKey
                                      InterfaceKey = conformance.InterfaceKey
                                      ArgumentKeys = conformance.InterfaceArguments
                                      Name = name }
                            with
                            | None -> false
                            | Some valueType ->
                                match value with
                                | ScalarRecipeConstantContract key ->
                                    Map.tryFind key constants
                                    |> Option.exists (fun recipe -> recipe.ValueTypeKey = valueType && valid recipe)
                                | UnitConstantContract -> true
                                | _ ->
                                    valid
                                        { ValueTypeKey = valueType
                                          Kind = ScalarValueContract value }
                        | _ -> true))

            let interfaceDefaultsValid =
                declarations
                |> List.forall (fun declaration ->
                    match declaration.Shape with
                    | InterfaceDeclaration shape ->
                        shape.AssociatedConsts
                        |> List.forall (fun (_, valueType, value) ->
                            value
                            |> Option.forall (function
                                | UnitConstantContract -> true
                                | ScalarRecipeConstantContract key ->
                                    Map.tryFind key constants
                                    |> Option.exists (fun recipe -> recipe.ValueTypeKey = valueType && valid recipe)
                                | value ->
                                    valid
                                        { ValueTypeKey = valueType
                                          Kind = ScalarValueContract value }))
                    | _ -> true)

            if
                not interfaceDefaultsValid
                || not graphValid
                || not associatedValuesValid
                || not (valid term)
                || relationDescriptors |> Map.exists (fun _ value -> Result.isError value)
                || (constants |> Map.exists (fun _ value -> not (valid value)))
            then
                invalid ()
            else
                let constructors =
                    applications
                    |> List.choose (fun application ->
                        if application.HoleIndexes.IsEmpty then
                            None
                        else
                            Some
                                { TypeId = id application.TypeKey
                                  TemplateTypeId = id application.TemplateKey
                                  HoleCount = application.HoleIndexes.Length
                                  Arguments =
                                    application.ArgumentKeys
                                    |> List.mapi (fun index key ->
                                        if List.contains index application.HoleIndexes then
                                            None
                                        else
                                            Some(id key)) })

                let catalog = SemanticTypeCatalog.create [] [] constructors
                let state = TypeNormalization.create catalog

                let parameter constructors constants key =
                    { TypeId = id key
                      Name = StableKey.value key
                      Kind =
                        match Map.tryFind key constants, Map.tryFind key constructors with
                        | Some valueType, _ -> ConstKind(id valueType)
                        | _, Some arity -> ConstructorKind arity
                        | _ -> ConcreteTypeKind }

                let registerParameters constructors constants parameters =
                    let values =
                        parameters
                        |> List.map (parameter (Map.ofList constructors) (Map.ofList constants))

                    values |> List.iter (SemanticTypeCatalog.registerParameter catalog)
                    values

                let constraint' (value: ConstraintContract) : SemanticConstraint =
                    { Subject = id value.SubjectTypeKey
                      InterfaceId = interfaces[value.InterfaceKey]
                      Arguments = List.map id value.ArgumentTypeKeys }

                for declaration in declarations do
                    let parameters =
                        match declaration.Shape with
                        | TypeDeclaration value -> value.GenericParameters
                        | TypeAliasDeclaration value -> value.GenericParameters
                        | FunctionDeclaration value -> value.GenericParameters
                        | InterfaceDeclaration value -> value.GenericParameters
                        | ConstantDeclaration _ -> []

                    let parameters =
                        registerParameters
                            declaration.ConstructorParameters
                            declaration.ConstantParameters
                            (List.map snd parameters)

                    match declaration.Shape with
                    | TypeDeclaration _ when not parameters.IsEmpty ->
                        SemanticTypeCatalog.registerDeclaredTemplate catalog (id declaration.DeclarationKey)

                        SemanticTypeCatalog.registerTemplateParameters
                            catalog
                            (id declaration.DeclarationKey)
                            (parameters |> List.map _.TypeId)
                    | InterfaceDeclaration value ->
                        SemanticTypeCatalog.registerParameter
                            catalog
                            { TypeId = id value.SelfTypeKey
                              Name = "Self"
                              Kind = ConcreteTypeKind }

                        TypeNormalization.registerInterfaceHead
                            state
                            interfaces[declaration.DeclarationKey]
                            (id value.SelfTypeKey)
                            parameters
                            (List.map constraint' value.Constraints)

                        for name, valueType, _ in value.AssociatedConsts do
                            SemanticTypeCatalog.registerAssociatedConstantSignature
                                catalog
                                interfaces[declaration.DeclarationKey]
                                name
                                parameters.Length
                                (id valueType)

                        let defaults =
                            value.AssociatedConsts
                            |> List.choose (fun (name, valueType, value) ->
                                value
                                |> Option.bind (function
                                    | UnitConstantContract -> None
                                    | ScalarRecipeConstantContract key -> Some(name, semantic constants[key])
                                    | value ->
                                        Some(
                                            name,
                                            semantic
                                                { ValueTypeKey = valueType
                                                  Kind = ScalarValueContract value }
                                        )))

                        TypeNormalization.registerAssociatedConstantDefaults
                            state
                            interfaces[declaration.DeclarationKey]
                            defaults
                    | _ -> ()

                for declaration in declarations do
                    match declaration.Shape with
                    | TypeDeclaration { Kind = TupleContract elements } ->
                        SemanticTypeCatalog.registerTupleIdentity
                            catalog
                            (id declaration.DeclarationKey)
                            (List.map id elements)
                    | TypeDeclaration { Kind = CallableTypeContract(unsafe',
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
                                                                    effects,
                                                                    relationHashes,
                                                                    accesses) } ->
                        SemanticTypeCatalog.registerCallableIdentity
                            catalog
                            (id declaration.DeclarationKey)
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
                              ParameterTypes = List.map id parameters
                              ResultType = id result
                              FailureType = Option.map id failure
                              Execution =
                                match execution with
                                | DirectContract -> Direct
                                | SelectableContract -> Selectable
                                | SuspendingContract -> Suspending
                              EntersRuntimeHost = false
                              Relations =
                                relationFacts relationHashes
                                |> Result.defaultWith (fun _ -> invalidOp "verified callable relation is unavailable")
                              AccessSummary = AccessSummary.create accesses }
                    | _ -> ()

                for KeyValue(key, valueType) in parameterTypes do
                    SemanticTypeCatalog.registerParameter
                        catalog
                        { TypeId = id key
                          Name = StableKey.value key
                          Kind = ConstKind(id valueType) }

                for application in applications do
                    if application.HoleIndexes.IsEmpty then
                        SemanticTypeCatalog.registerApplication
                            catalog
                            { TypeId = id application.TypeKey
                              TemplateTypeId = id application.TemplateKey
                              Arguments = List.map id application.ArgumentKeys }

                for array in arrays do
                    SemanticTypeCatalog.registerFixedArray
                        catalog
                        { TypeId = id array.TypeKey
                          ElementTypeId = id array.ElementTypeKey
                          Length =
                            match array.Length with
                            | KnownExtentContract value -> KnownExtent value
                            | DependentExtentContract key -> DependentExtent(id key) }

                for KeyValue(key, value) in constants do
                    SemanticTypeCatalog.registerConstantArgument
                        catalog
                        { TypeId = id key
                          Term = semantic value }

                for conformance in conformances do
                    let parameters =
                        registerParameters
                            conformance.ConstructorParameters
                            conformance.ConstantParameters
                            conformance.GenericParameters

                    TypeNormalization.registerRule
                        state
                        TypeNormalization.ImportedRule
                        { ConformanceId = rules[conformance.ConformanceKey]
                          Parent = conformance.ParentConformanceKey |> Option.map (fun key -> rules[key])
                          Parameters = parameters
                          Target = id conformance.TargetTypeKey
                          InterfaceId = interfaces[conformance.InterfaceKey]
                          Arguments = List.map id conformance.InterfaceArguments
                          Prerequisites = List.map constraint' conformance.Constraints
                          AssociatedTypes =
                            Some(
                                conformance.AssociatedItems
                                |> List.choose (fun (name, value) ->
                                    match value with
                                    | AssociatedTypeContract key -> Some(name, id key)
                                    | _ -> None)
                            ) }

                    let values =
                        conformance.AssociatedItems
                        |> List.choose (fun (name, value) ->
                            match value with
                            | AssociatedConstContract value ->
                                let signature =
                                    scalarSelectionValueType
                                        declarations
                                        { SubjectTypeKey = conformance.TargetTypeKey
                                          InterfaceKey = conformance.InterfaceKey
                                          ArgumentKeys = conformance.InterfaceArguments
                                          Name = name }

                                signature
                                |> Option.bind (fun valueType ->
                                    let recipe =
                                        match value with
                                        | ScalarRecipeConstantContract key -> Map.tryFind key constants
                                        | _ ->
                                            Some
                                                { ValueTypeKey = valueType
                                                  Kind = ScalarValueContract value }

                                    recipe
                                    |> Option.filter (fun recipe ->
                                        match recipe.Kind with
                                        | ScalarValueContract UnitConstantContract -> false
                                        | _ -> true)
                                    |> Option.map (fun recipe -> name, semantic recipe))
                            | _ -> None)

                    TypeNormalization.completeAssociatedConstants state rules[conformance.ConformanceKey] values

                TypeNormalization.enableAssociatedSelection state

                let rec projected (term: ScalarConstantTerm) : ScalarConstantTermContract =
                    { ValueTypeKey = key term.ValueType
                      Kind =
                        match term.Expression with
                        | ScalarValue(ScalarInt32 value) -> ScalarValueContract(Int32ConstantContract value)
                        | ScalarValue(ScalarFloatBits value) -> ScalarValueContract(FloatBitsConstantContract value)
                        | ScalarValue(ScalarInt64 value) -> ScalarValueContract(Int64ConstantContract value)
                        | ScalarValue(ScalarUnsigned value) -> ScalarValueContract(UnsignedConstantContract value)
                        | ScalarValue(ScalarBoolean value) -> ScalarValueContract(BooleanConstantContract value)
                        | ScalarParameter value -> ScalarParameterContract(key value)
                        | ScalarAssociatedConstant selection ->
                            ScalarAssociatedConstantContract
                                { SubjectTypeKey = key selection.Subject
                                  InterfaceKey = interfaceKeys[selection.Interface]
                                  ArgumentKeys = List.map key selection.Arguments
                                  Name = selection.Name }
                        | ScalarUnary(operator, operand) -> ScalarUnaryContract(operator, projected operand)
                        | ScalarBinary(left, operator, right) ->
                            ScalarBinaryContract(projected left, operator, projected right) }

                and key value =
                    match keys.TryGetValue value with
                    | true, key -> key
                    | _ ->
                        let result =
                            match
                                SemanticTypeCatalog.tryConstantArgument catalog value,
                                SemanticTypeCatalog.tryFixedArray catalog value,
                                SemanticTypeCatalog.tryApplicationById catalog value,
                                SemanticTypeCatalog.tryConstructor catalog value
                            with
                            | Some argument, _, _, _ -> scalarConstantKey (projected argument.Term)
                            | _, Some array, _, _ ->
                                fixedArrayKey
                                    (key array.ElementTypeId)
                                    (match array.Length with
                                     | KnownExtent value -> KnownExtentContract value
                                     | DependentExtent value -> DependentExtentContract(key value))
                            | _, _, Some application, _ ->
                                typeApplicationKey (key application.TemplateTypeId) (List.map key application.Arguments)
                            | _, _, _, Some constructor ->
                                typeConstructorKey
                                    (key constructor.TemplateTypeId)
                                    (List.map (Option.map key) constructor.Arguments)
                            | _ ->
                                match
                                    SemanticTypeCatalog.tryTuple catalog value,
                                    SemanticTypeCatalog.tryCallable catalog value
                                with
                                | Some elements, _ -> tupleTypeKey (List.map key elements)
                                | _, Some contract ->
                                    let referenced =
                                        List.map
                                            key
                                            (contract.ParameterTypes
                                             @ [ contract.ResultType ]
                                             @ Option.toList contract.FailureType)

                                    let identity =
                                        callableTypeIdentity
                                            contract.UnsafeCallerObligation
                                            contract.Scoped
                                            contract.Escaping
                                            contract.NoAlloc
                                            contract.NonBlocking
                                            contract.NoPanic
                                            contract.NoTrap
                                            contract.Invocation
                                            contract.ParameterModes
                                            referenced
                                            (string contract.Execution)
                                            { Domains = Set.toList contract.Effects
                                              Blocking = contract.Blocking }
                                            (if RelationDescriptor.isUnspecified contract.Relations then
                                                 []
                                             else
                                                 [ ContentHash.value (ProjectionCodec.relationHash contract.Relations) ])
                                            (AccessSummary.accesses contract.AccessSummary)

                                    StableKey.create $"buk.structural/type/callable/{identity}"
                                    |> Result.defaultWith invalidOp
                                | _ ->
                                    invalidOp "normalization produced an identity without an admitted structural recipe"

                        keys[value] <- result
                        result

                let substitution =
                    substitutions
                    |> Map.toList
                    |> List.map (fun (source, target) -> id source, id target)
                    |> Map.ofList
                // A symbolic recipe is not evidence that its member may be used.
                // At owner boundaries, prove every reachable selection from that
                // owner's constraints and the same admitted conformance rules.
                let evidenceValid =
                    match availableEvidence with
                    | None -> true
                    | Some(available, _) when not (constraintsValid available) -> false
                    | Some(available, (declarationsByKey, applicationsByKey, arraysByKey)) ->
                        let terms = Stack<ScalarConstantTermContract>()
                        let types = Stack<StableKey>()
                        let visited = HashSet<StableKey>()
                        let requirements = ResizeArray<SemanticConstraint>()

                        terms.Push term

                        while (terms.Count > 0 || types.Count > 0) && budget.Remaining > 0 do
                            budget.Remaining <- budget.Remaining - 1

                            if terms.Count > 0 then
                                match terms.Pop().Kind with
                                | ScalarValueContract _
                                | ScalarParameterContract _ -> ()
                                | ScalarUnaryContract(_, operand) -> terms.Push operand
                                | ScalarBinaryContract(left, _, right) ->
                                    terms.Push right
                                    terms.Push left
                                | ScalarAssociatedConstantContract selection ->
                                    requirements.Add
                                        { Subject = id selection.SubjectTypeKey
                                          InterfaceId = interfaces[selection.InterfaceKey]
                                          Arguments = List.map id selection.ArgumentKeys }

                                    List.iter types.Push (selection.SubjectTypeKey :: selection.ArgumentKeys)
                            else
                                let key = types.Pop()

                                if visited.Add key then
                                    match
                                        Map.tryFind key constants,
                                        Map.tryFind key applicationsByKey,
                                        Map.tryFind key arraysByKey,
                                        Map.tryFind key declarationsByKey
                                    with
                                    | Some nested, _, _, _ -> terms.Push nested
                                    | _, Some application, _, _ -> List.iter types.Push application.ArgumentKeys
                                    | _, _, Some array, _ ->
                                        List.iter types.Push (array.ElementTypeKey :: extentDependencies array.Length)
                                    | _, _, _, Some { Shape = TypeDeclaration { Kind = TupleContract elements } } ->
                                        List.iter types.Push elements
                                    | _,
                                      _,
                                      _,
                                      Some { Shape = TypeDeclaration { Kind = CallableTypeContract(_,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   parameters,
                                                                                                   result,
                                                                                                   failure,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _) } } ->
                                        List.iter types.Push (parameters @ [ result ] @ Option.toList failure)
                                    | _ -> ()

                        if terms.Count > 0 || types.Count > 0 then
                            false
                        else
                            let proof =
                                TypeNormalization.provesPrerequisitesWithBudget
                                    state
                                    context
                                    budget
                                    (List.map constraint' available)
                                    substitution
                                    (requirements |> Seq.distinct |> Seq.toList)

                            context <- proof.Context
                            proof.Failures.IsEmpty && proof.Value

                if not evidenceValid then
                    Error(VerificationFailed "BKI159 associated selection has no owner-scoped prerequisite evidence")
                else
                    let outcome =
                        TypeNormalization.normalizeConstantWithBudget state context budget substitution (semantic term)

                    if not outcome.Failures.IsEmpty then
                        invalid ()
                    else
                        outcome.Value
                        |> Result.map projected
                        |> Result.mapError (fun error ->
                            VerificationFailed $"BKI159 scalar normalization failed: {error.Id} {error.Message}")

    // Reuse only immutable lookup inputs. Each term still creates its own semantic
    // context, normalization state and evidence traversal under the original budget.
    let normalizeScalarConstantWithEvidenceIndexed
        byKey
        applicationsByKey
        arraysByKey
        budget
        resolveRelation
        declarations
        applications
        arrays
        conformances
        parameterTypes
        substitutions
        constants
        term
        availableEvidence
        =
        normalizeScalarConstantCore
            budget
            resolveRelation
            declarations
            applications
            arrays
            conformances
            parameterTypes
            substitutions
            constants
            term
            (availableEvidence
             |> Option.map (fun evidence -> evidence, (byKey, applicationsByKey, arraysByKey)))

    let normalizeScalarConstant
        budget
        resolveRelation
        declarations
        applications
        arrays
        conformances
        parameterTypes
        substitutions
        constants
        term
        =
        normalizeScalarConstantCore
            budget
            resolveRelation
            declarations
            applications
            arrays
            conformances
            parameterTypes
            substitutions
            constants
            term
            None

    // Structural rows have no lexical owner. Check their scalar selections when
    // a declaration or executable definition reaches them, using only that
    // consumer's parameters and prerequisites. The index and budget are shared
    // across all owners in this admission pass.
    let signatureSelectionEvidenceIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applicationsByKey: Map<StableKey, TypeApplicationContract>)
        (arraysByKey: Map<StableKey, FixedArrayContract>)
        (constants: Map<StableKey, ScalarConstantTermContract>)
        (constantParameters: Map<StableKey, StableKey>)
        (budget: ConstantEvaluationBudget)
        resolveRelation
        (declarations: DeclarationContract list)
        (applications: TypeApplicationContract list)
        (arrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        =
        let knownParameters =
            (declarations
             |> List.collect (fun value ->
                 match value.Shape with
                 | TypeDeclaration shape -> List.map snd shape.GenericParameters
                 | TypeAliasDeclaration shape -> List.map snd shape.GenericParameters
                 | FunctionDeclaration shape -> List.map snd shape.GenericParameters
                 | InterfaceDeclaration shape ->
                     shape.SelfTypeKey :: (List.map snd shape.GenericParameters)
                     @ (shape.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                     @ (shape.Methods
                        |> List.collect (fun method' -> List.map snd method'.GenericParameters))
                 | ConstantDeclaration _ -> []))
            @ (conformances |> List.collect _.GenericParameters)
            |> Set.ofList

        fun (ownedParameters: Set<StableKey>) evidence roots ->
            let pending = Stack<StableKey * bool>(roots |> List.map (fun key -> key, false))
            let visited = HashSet<StableKey * bool>()
            let recipes = Dictionary<StableKey, ScalarConstantTermContract>()
            let mutable valid = true

            while pending.Count > 0 && valid do
                if budget.Remaining <= 0 then
                    valid <- false
                else
                    budget.Remaining <- budget.Remaining - 1
                    let key, inRecipe = pending.Pop()

                    if visited.Add(key, inRecipe) then
                        if inRecipe && knownParameters.Contains key && not (ownedParameters.Contains key) then
                            valid <- false
                        else
                            let push child =
                                pending.Push(
                                    child,
                                    inRecipe || constantParameters.ContainsKey child || constants.ContainsKey child
                                )

                            match
                                Map.tryFind key constants,
                                Map.tryFind key applicationsByKey,
                                Map.tryFind key arraysByKey,
                                Map.tryFind key byKey
                            with
                            | Some term, _, _, _ ->
                                recipes[key] <- term

                                scalarConstantDependencies term
                                |> List.iter (fun child -> pending.Push(child, true))
                            | _, Some application, _, _ -> List.iter push application.ArgumentKeys
                            | _, _, Some array, _ ->
                                push array.ElementTypeKey

                                extentDependencies array.Length
                                |> List.iter (fun child -> pending.Push(child, true))
                            | _, _, _, Some { Shape = TypeAliasDeclaration alias } -> push alias.TargetTypeKey
                            | _, _, _, Some { Shape = TypeDeclaration { Kind = TupleContract elements } } ->
                                List.iter push elements
                            | _,
                              _,
                              _,
                              Some { Shape = TypeDeclaration { Kind = CFunctionPointerContract(_, parameters, result) } } ->
                                List.iter push (result :: parameters)
                            | _,
                              _,
                              _,
                              Some { Shape = TypeDeclaration { Kind = CallableTypeContract(_,
                                                                                           _,
                                                                                           _,
                                                                                           _,
                                                                                           _,
                                                                                           _,
                                                                                           _,
                                                                                           _,
                                                                                           _,
                                                                                           parameters,
                                                                                           result,
                                                                                           failure,
                                                                                           _,
                                                                                           _,
                                                                                           _,
                                                                                           _) } } ->
                                List.iter push (parameters @ [ result ] @ Option.toList failure)
                            | _ -> ()

            valid
            && (recipes.Values
                |> Seq.forall (fun term ->
                    normalizeScalarConstantWithEvidenceIndexed
                        byKey
                        applicationsByKey
                        arraysByKey
                        budget
                        resolveRelation
                        declarations
                        applications
                        arrays
                        conformances
                        constantParameters
                        Map.empty
                        constants
                        term
                        (Some evidence)
                    |> function
                        | Ok _ -> true
                        | Error _ -> false))

    let validCallableTypeIdentity declarationKey kind =
        match kind with
        | CallableTypeContract(unsafeCallerObligation,
                               scoped,
                               escaping,
                               noAlloc,
                               nonBlocking,
                               noPanic,
                               noTrap,
                               invocation,
                               parameterModes,
                               parameters,
                               result,
                               failure,
                               execution,
                               effects,
                               relations,
                               accesses) ->
            let identity =
                callableTypeIdentity
                    unsafeCallerObligation
                    scoped
                    escaping
                    noAlloc
                    nonBlocking
                    noPanic
                    noTrap
                    invocation
                    parameterModes
                    (parameters @ [ result ] @ (failure |> Option.toList))
                    (callableExecutionIdentity execution)
                    effects
                    (relations |> List.map ContentHash.value)
                    accesses

            StableKey.value declarationKey = "buk.structural/type/callable/" + identity
        | CFunctionPointerContract(convention, parameters, result) ->
            declarationKey = cFunctionPointerTypeKey convention parameters result
        | TupleContract elements -> declarationKey = tupleTypeKey elements
        | FailureSetContract members -> declarationKey = StableIdentity.failureSetKey members
        | _ -> true

    let tryExactProjectedOwner (owners: Set<StableKey>) (declaration: DeclarationContract) =
        let key = StableKey.value declaration.DeclarationKey
        let suffix = $"/member/{declaration.Name}"

        if key.Length > suffix.Length && key.EndsWith(suffix, StringComparison.Ordinal) then
            StableKey.create (key.Substring(0, key.Length - suffix.Length))
            |> Result.toOption
            |> Option.filter owners.Contains
        else
            None

    let validProjectedGenerativeContract
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (sharedTypeIndex: ProjectedTypeIndex option)
        (constructorParameters: (StableKey * int) list)
        (ownerType: StableKey option)
        (genericParameters: StableKey list)
        (marker: StableKey option)
        (concurrencyPrimitive: ConcurrencyPrimitive option)
        (parameters: ParameterContract list)
        (takeFailureDispositions: (int * TakeFailureDispositionContract list) list)
        resultType
        failureType
        (constraints: ConstraintContract list)
        =
        match marker with
        | None -> concurrencyPrimitive <> Some RuntimeHostEntry
        | Some marker ->
            let typeIndex =
                sharedTypeIndex
                |> Option.defaultWith (fun () -> projectedTypeIndex declarations typeApplications fixedArrays)

            let mutable cutoff = false

            let contains =
                fun key ->
                    let found, exceeded = projectedTypeContainsIndexed typeIndex Map.empty marker key

                    cutoff <- cutoff || exceeded
                    found

            let escapingCallableContainsMarker =
                typeIndex.EscapingCallableKeys
                |> List.exists (fun key -> cutoff || contains key)

            let carriers =
                parameters
                |> List.filter (fun parameter -> parameter.Role = Ordinary && contains parameter.TypeKey)

            let validSupport =
                parameters
                |> List.forall (fun parameter ->
                    not (contains parameter.TypeKey)
                    || parameter.Role = Ordinary
                    || (parameter.Role = UsingCapability && parameter.Mode = Look))

            let validCarrierDisposition =
                parameters
                |> List.tryFindIndex (fun parameter -> contains parameter.TypeKey)
                |> Option.bind (fun index -> takeFailureDispositions |> List.tryFind (fst >> (=) index))
                |> Option.forall (fun (_, dispositions) ->
                    dispositions
                    |> List.forall (function
                        | DischargedContract _
                        | EnvironmentDischargedContract _
                        | CommittedContract _
                        | InvokedContract _ -> true
                        | ReturnedContract
                        | TransferredContract _ -> false))

            let validCarrier (parameter: ParameterContract) =
                Map.tryFind parameter.TypeKey typeIndex.Declarations
                |> Option.exists (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration type' ->
                        match type'.Kind with
                        | CallableTypeContract(_,
                                               scoped,
                                               escaping,
                                               _,
                                               _,
                                               _,
                                               _,
                                               invocation,
                                               _,
                                               callableParameters,
                                               callableResult,
                                               callableFailure,
                                               _,
                                               _,
                                               _,
                                               _) ->
                            parameter.Role = Ordinary
                            && parameter.Mode = Take
                            && scoped
                            && not escaping
                            && invocation = Take
                            && (callableParameters |> List.exists contains)
                            && not (contains callableResult)
                            && (callableFailure |> Option.forall (contains >> not))
                        | _ -> false
                    | _ -> false)

            let lexicalSupportSubjects =
                parameters
                |> List.choose (fun parameter ->
                    if parameter.Role = UsingCapability then
                        Some parameter.TypeKey
                    else
                        None)
                |> Set.ofList

            concurrencyPrimitive = Some RuntimeHostEntry
            && (genericParameters |> List.filter ((=) marker) |> List.length) = 1
            && (constructorParameters |> List.exists (fst >> (=) marker) |> not)
            && (ownerType |> Option.forall (contains >> not))
            && carriers.Length = 1
            && (carriers |> List.forall validCarrier)
            && validSupport
            && validCarrierDisposition
            && not escapingCallableContainsMarker
            && not (contains resultType)
            && (failureType |> Option.forall (contains >> not))
            && (constraints
                |> List.forall (fun constraint' ->
                    not (contains constraint'.SubjectTypeKey)
                    && ((constraint'.ArgumentTypeKeys |> List.forall (contains >> not))
                        || lexicalSupportSubjects.Contains constraint'.SubjectTypeKey)))
            && not cutoff



    let validDispositionCategory isType isInfallibleFunction isTakeCallable allowUnknown parameterType =
        function
        | ReturnedContract -> true
        | TransferredContract key -> isType key || allowUnknown
        | DischargedContract key
        | CommittedContract key -> isInfallibleFunction key || allowUnknown
        | InvokedContract key
        | EnvironmentDischargedContract key -> key = parameterType && (isTakeCallable key || allowUnknown)

    let conformanceMatchChildren (applicationsByKey: Map<StableKey, TypeApplicationContract>) expected found =
        match Map.tryFind expected applicationsByKey, Map.tryFind found applicationsByKey with
        | Some left, Some right when
            left.TemplateKey = right.TemplateKey
            && left.HoleIndexes = right.HoleIndexes
            && left.ArgumentKeys.Length = right.ArgumentKeys.Length
            ->
            Some(List.zip left.ArgumentKeys right.ArgumentKeys)
        | _ -> None

    let private verifySemanticIndexCore
        prepareLookups
        (publicComparisons: PublicConformanceComparisons option)
        (owner: StableKey)
        resolveRelation
        hasRelation
        hasGeneric
        (additionalTypes: Set<StableKey>)
        (additionalCallables: Set<StableKey>)
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        =
        let hasDuplicate (key: 'a -> 'b) (values: 'a list) =
            values |> List.countBy key |> List.exists (fun (_, count) -> count <> 1)

        let declarationKeys = declarations |> List.map _.DeclarationKey |> Set.ofList
        let applicationKeys = typeApplications |> List.map _.TypeKey |> Set.ofList
        let fixedArrayKeys = fixedArrays |> List.map _.TypeKey |> Set.ofList
        let conformanceKeys = conformances |> List.map _.ConformanceKey |> Set.ofList

        let relationReferences =
            (declarations
             |> List.collect (fun declaration ->
                 declaration.Relations
                 @ (match declaration.Shape with
                    | InterfaceDeclaration interface' -> interface'.Methods |> List.collect _.Relations
                    | TypeDeclaration { Kind = CallableTypeContract(_,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    _,
                                                                    relations,
                                                                    _) } -> relations
                    | _ -> [])))
            @ (conformances
               |> List.collect (fun conformance ->
                   conformance.AssociatedItems
                   |> List.choose (function
                       | _, AssociatedRelationContract hash -> Some hash
                       | _ -> None)))

        let relationsValid =
            relationReferences
            |> List.distinct
            |> List.forall (resolveRelation >> Result.isOk)

        let byKey, applicationsByKey, fixedArraysByKey = prepareLookups ()

        // Private applications can fill a previously absent public lookup. Both Some and None
        // must agree before a public pair is reusable. Private rows cannot impersonate public keys.
        let pairFacts =
            publicComparisons
            |> Option.filter (fun facts ->
                facts.HeadLookups
                |> Set.forall (fun key -> Map.tryFind key applicationsByKey = Map.tryFind key facts.Applications))

        let pairMemo select (left: ConformanceContract) (right: ConformanceContract) =
            pairFacts
            |> Option.bind (fun facts ->
                let publicRow row =
                    Map.tryFind row.ConformanceKey facts.PublicRows
                    |> Option.exists (fun admitted -> obj.ReferenceEquals(admitted, row))

                if publicRow left && publicRow right then
                    Some(select facts)
                else
                    None)

        let typeOwnerKeys =
            Set.union
                (declarations
                 |> List.choose (fun declaration ->
                     match declaration.Shape with
                     | TypeDeclaration _ -> Some declaration.DeclarationKey
                     | _ -> None)
                 |> Set.ofList)
                applicationKeys

        let owned key =
            declarationOwnedByPackage
                (fun application -> Map.tryFind application applicationsByKey |> Option.map _.TemplateKey)
                owner
                key

        let foreignConformanceMember key =
            not (owned key) && StableKey.hasStep "conformance" key && StableKey.isMember key

        let memberOwnerKeys =
            Set.unionMany
                [ declarations
                  |> List.choose (fun declaration ->
                      match declaration.Shape with
                      | TypeDeclaration _
                      | InterfaceDeclaration _ -> Some declaration.DeclarationKey
                      | _ -> None)
                  |> Set.ofList
                  applicationKeys
                  conformanceKeys ]

        let conformancesByKey =
            conformances
            |> List.map (fun value -> value.ConformanceKey, value)
            |> Map.ofList

        let cyclicParent =
            let states = Dictionary<StableKey, byte>()
            let mutable cyclic = false
            let mutable work = 0

            for conformance in conformances do
                if not cyclic && not (states.ContainsKey conformance.ConformanceKey) then
                    let path = ResizeArray<StableKey>()
                    let mutable current = Some conformance.ConformanceKey

                    while current.IsSome && not cyclic do
                        work <- work + 1

                        if work > 65536 then
                            cyclic <- true
                        else
                            let key = current.Value

                            match states.TryGetValue key with
                            | true, 1uy -> cyclic <- true
                            | true, _ -> current <- None
                            | _ ->
                                states[key] <- 1uy
                                path.Add key

                                current <-
                                    Map.tryFind key conformancesByKey
                                    |> Option.bind _.ParentConformanceKey
                                    |> Option.filter conformancesByKey.ContainsKey

                    for key in path do
                        states[key] <- 2uy

            cyclic

        let invalidParent conformance =
            conformance.ParentConformanceKey
            |> Option.exists (fun parentKey ->
                parentKey = conformance.ConformanceKey
                || not (conformanceKeys.Contains parentKey)
                || (Map.tryFind parentKey conformancesByKey
                    |> Option.exists (fun parent ->
                        parent.InterfaceKey <> conformance.InterfaceKey
                        || (parent.MemberBindings |> List.map _.Slot |> Set.ofList)
                           <> (conformance.MemberBindings |> List.map _.Slot |> Set.ofList)
                        || (parent.AssociatedItems |> List.map fst |> Set.ofList)
                           <> (conformance.AssociatedItems |> List.map fst |> Set.ofList))))

        let identityProblem =
            hasDuplicate _.DeclarationKey declarations
            || hasDuplicate (fun (value: TypeApplicationContract) -> value.TypeKey) typeApplications
            || hasDuplicate (fun (value: FixedArrayContract) -> value.TypeKey) fixedArrays
            || hasDuplicate
                (fun (application: TypeApplicationContract) ->
                    application.TemplateKey, application.ArgumentKeys, application.HoleIndexes)
                typeApplications
            || hasDuplicate (fun (array: FixedArrayContract) -> array.ElementTypeKey, array.Length) fixedArrays
            || hasDuplicate _.ConformanceKey conformances
            || not (Set.intersect declarationKeys applicationKeys).IsEmpty
            || not (Set.intersect declarationKeys fixedArrayKeys).IsEmpty
            || not (Set.intersect declarationKeys conformanceKeys).IsEmpty
            || not (Set.intersect applicationKeys fixedArrayKeys).IsEmpty
            || not (Set.intersect applicationKeys conformanceKeys).IsEmpty
            || not (Set.intersect fixedArrayKeys conformanceKeys).IsEmpty
            || conformances
               |> List.exists (fun conformance ->
                   hasDuplicate fst conformance.AssociatedItems
                   || hasDuplicate _.Slot conformance.MemberBindings
                   || invalidParent conformance)
            || cyclicParent

        // Take-failure rows are re-derived per declaration, under the Copy rows of the
        // function and of the conformances that bind it as a member (IE-04, BF-G5C).
        let dispositionCopyUnder =
            projectedDispositionCopyIndexed byKey applicationsByKey fixedArraysByKey

        let declarationCopyBound = declarationCopyBound conformances

        let constructorParameterArities =
            declarations |> List.collect _.ConstructorParameters |> Map.ofList

        let constructorArity key =
            Map.tryFind key constructorParameterArities
            |> Option.orElseWith (fun () ->
                Map.tryFind key applicationsByKey
                |> Option.bind (fun application ->
                    if application.HoleIndexes.IsEmpty then
                        None
                    else
                        Some application.HoleIndexes.Length))

        let validName (value: string) =
            Regex.IsMatch(value, "^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)

        let builtinType key =
            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)
            |> Option.exists (BuiltinTypeIdentity.arity >> (=) 0)

        let constantParameterTypes =
            (declarations |> List.collect _.ConstantParameters)
            @ (conformances |> List.collect _.ConstantParameters)
            |> Map.ofList

        // Choose recipes before indexing: an earlier scalar row survives a later
        // non-scalar duplicate, which the raw identity checks will reject separately.
        let scalarConstants =
            declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration { Kind = ScalarConstantArgumentContract term } ->
                    Some(declaration.DeclarationKey, term)
                | _ -> None)
            |> Map.ofList

        let constantType key =
            match Map.tryFind key constantParameterTypes with
            | Some valueType -> Some valueType
            | None ->
                match Map.tryFind key byKey with
                | Some { Shape = TypeDeclaration { Kind = ScalarConstantArgumentContract term } } ->
                    Some term.ValueTypeKey
                | _ -> None

        let concreteType key =
            constantType key |> Option.isNone
            && (builtinType key
                || additionalTypes.Contains key
                || (applicationsByKey |> Map.tryFind key |> Option.exists _.HoleIndexes.IsEmpty)
                || fixedArraysByKey.ContainsKey key
                || match Map.tryFind key byKey with
                   | Some { Shape = TypeDeclaration _ } -> true
                   | _ -> false)

        let declaredGenericKeys =
            Set.union
                (declarations
                 |> List.collect (fun declaration ->
                     match declaration.Shape with
                     | ConstantDeclaration _ -> []
                     | TypeDeclaration type' -> type'.GenericParameters |> List.map snd
                     | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
                     | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
                     | InterfaceDeclaration interface' ->
                         [ yield interface'.SelfTypeKey
                           yield! interface'.GenericParameters |> List.map snd
                           yield! interface'.AssociatedTypes |> List.map (fun (_, item, _) -> item)
                           yield!
                               interface'.Methods
                               |> List.collect (fun method' -> method'.GenericParameters |> List.map snd) ])
                 |> Set.ofList)
                (conformances |> List.collect _.GenericParameters |> Set.ofList)

        let declaredType key =
            concreteType key
            || (not (Map.containsKey key constructorParameterArities)
                && not (constantParameterTypes.ContainsKey key)
                && declaredGenericKeys.Contains key)

        let selectionValueType (selection: AssociatedConstantSelectionContract) =
            match Map.tryFind selection.InterfaceKey byKey with
            | Some { Shape = InterfaceDeclaration interface' } when
                declaredType selection.SubjectTypeKey
                && interface'.GenericParameters.Length = selection.ArgumentKeys.Length
                ->
                let kindMatches (parameter, argument) =
                    match
                        Map.tryFind parameter constructorParameterArities, Map.tryFind parameter constantParameterTypes
                    with
                    | Some arity, _ -> constructorArity argument = Some arity
                    | _, Some valueType -> constantType argument = Some valueType
                    | _ -> declaredType argument

                if
                    List.zip (List.map snd interface'.GenericParameters) selection.ArgumentKeys
                    |> List.forall kindMatches
                then
                    interface'.AssociatedConsts
                    |> List.tryPick (fun (name, valueType, _) -> if name = selection.Name then Some valueType else None)
                else
                    None
            | _ -> None

        let genericParameter (declaration: DeclarationContract) key =
            match declaration.Shape with
            | ConstantDeclaration _ -> false
            | TypeDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | TypeAliasDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | FunctionDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | InterfaceDeclaration value ->
                value.SelfTypeKey = key
                || (value.GenericParameters |> List.exists (snd >> (=) key))
                || (value.AssociatedTypes |> List.exists (fun (_, item, _) -> item = key))
                || (value.AssociatedConstructors |> List.exists (fun (_, item, _, _) -> item = key))
                || (value.Methods
                    |> List.exists (fun method' -> method'.GenericParameters |> List.exists (snd >> (=) key)))

        let genericType declaration key =
            not (Map.containsKey key constructorParameterArities)
            && not (constantParameterTypes.ContainsKey key)
            && genericParameter declaration key

        let validType declaration key =
            (constantType key |> Option.isNone)
            && (concreteType key
                || genericType declaration key
                || (match declaration.Shape with
                    | TypeDeclaration type' ->
                        match type'.Kind with
                        | CallableTypeContract _
                        | CFunctionPointerContract _
                        | FailureSetContract _
                        | TupleContract _ -> declaredType key
                        | _ -> false
                    | _ -> false)
                || declaration.GenericCapsule.IsSome)

        let validConstraint declaration (constraint': ConstraintContract) =
            match Map.tryFind constraint'.InterfaceKey byKey with
            // A structural predicate row bounds one of the declaration's own generic parameters
            // and takes no arguments (decision GC4); it never names a concrete type.
            | None when BuiltinPredicateIdentity.isPredicateKey (StableKey.value constraint'.InterfaceKey) ->
                genericParameter declaration constraint'.SubjectTypeKey
                && constraint'.ArgumentTypeKeys.IsEmpty
            | Some { Shape = InterfaceDeclaration interface' } ->
                let kindMatches parameter argument =
                    match Map.tryFind parameter constructorParameterArities with
                    | Some arity -> constructorArity argument = Some arity
                    | None ->
                        match Map.tryFind parameter constantParameterTypes with
                        | Some expected -> constantType argument = Some expected
                        | None -> validType declaration argument

                kindMatches interface'.SelfTypeKey constraint'.SubjectTypeKey
                && interface'.GenericParameters.Length = constraint'.ArgumentTypeKeys.Length
                && (List.zip (interface'.GenericParameters |> List.map snd) constraint'.ArgumentTypeKeys
                    |> List.forall (fun (parameter, argument) -> kindMatches parameter argument))
            | Some _ -> false
            | None ->
                declaration.GenericCapsule.IsSome
                && (validType declaration constraint'.SubjectTypeKey
                    || genericParameter declaration constraint'.SubjectTypeKey)
                && (constraint'.ArgumentTypeKeys
                    |> List.forall (fun argument ->
                        validType declaration argument || genericParameter declaration argument))

        let validParameter declaration (parameter: ParameterContract) =
            let builtin key =
                BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

            let allocator = builtin parameter.TypeKey = Some BuiltinTypeIdentity.Allocator

            let constrainedAllocator =
                match declaration.Shape with
                | FunctionDeclaration function' ->
                    function'.Constraints
                    |> List.exists (fun constraint' ->
                        constraint'.SubjectTypeKey = parameter.TypeKey
                        && builtin constraint'.InterfaceKey = Some BuiltinTypeIdentity.Allocator
                        && constraint'.ArgumentTypeKeys.IsEmpty)
                | _ -> false

            validName parameter.Name
            && validType declaration parameter.TypeKey
            && (match parameter.Role with
                | Ordinary -> not allocator || parameter.Mode = Look
                | UsingCapability -> not allocator && parameter.Mode = Look
                | StorageDestination -> (allocator || constrainedAllocator) && parameter.Mode = Look)

        let validParameterRoles (parameters: ParameterContract list) =
            parameters
            |> List.filter (fun parameter -> parameter.Role = StorageDestination)
            |> List.length
            |> fun count -> count <= 1

        let associatedSlots = ProjectionTypeIndex.associatedSlotKeys declarations

        // `genericParameters`: a generic function's own parameters, whose Look parameters
        // may carry a Change when their type may become a write token (OD2b).
        let validAccessSummary
            validatePaths
            (genericParameters: StableKey list)
            hasReceiver
            (parameters: ParameterContract list)
            accesses
            =
            let undetermined =
                ProjectionTypeIndex.undeterminedKey
                    applicationsByKey
                    (Set.union associatedSlots (Set.ofList genericParameters))

            let parameterArray = List.toArray parameters

            let parameter place =
                match place.Root with
                | ReceiverRoot when hasReceiver && parameterArray.Length > 0 -> Some parameterArray[0]
                | ParameterRoot index when index < 0 -> None
                | ParameterRoot index ->
                    let index = index + if hasReceiver then 1 else 0

                    if index >= 0 && index < parameterArray.Length then
                        Some parameterArray[index]
                    else
                        None
                | _ -> None

            accesses = (accesses |> AccessSummary.create |> AccessSummary.accesses)
            && (not validatePaths
                || validBoundaryPlacePathsIndexed
                    byKey
                    applicationsByKey
                    hasReceiver
                    parameters
                    (accesses |> List.map _.Target))
            && (accesses
                |> List.forall (fun access ->
                    parameter access.Target
                    |> Option.exists (fun parameter ->
                        AccessSummary.admits
                            (ProjectionTypeIndex.writeTokenKey applicationsByKey parameter.TypeKey
                             || (not genericParameters.IsEmpty && undetermined parameter.TypeKey))
                            parameter.Mode
                            access.AccessKind)))

        let validConstant typeKey value =
            match BuiltinTypeIdentity.tryParseStableKey (StableKey.value typeKey), value with
            | _, ScalarRecipeConstantContract key ->
                match Map.tryFind key byKey with
                | Some { Shape = TypeDeclaration { Kind = ScalarConstantArgumentContract term } } ->
                    term.ValueTypeKey = typeKey
                    && (match term.Kind with
                        | ScalarValueContract _ -> false
                        | _ -> true)
                    && validScalarConstantWithSelection
                        selectionValueType
                        (fun parameter -> Map.tryFind parameter constantParameterTypes)
                        term
                | _ -> false
            | Some BuiltinTypeIdentity.F64, FloatBitsConstantContract _ -> true
            | Some BuiltinTypeIdentity.F32, FloatBitsConstantContract bits -> bits <= uint64 UInt32.MaxValue
            | Some BuiltinTypeIdentity.I32, Int32ConstantContract _
            | Some BuiltinTypeIdentity.Bool, BooleanConstantContract _ -> true
            | Some BuiltinTypeIdentity.StringView, TextConstantContract bytes ->
                ImmutableBytes.isValid bytes
                && (decodeText (Convert.ToBase64String(bytes.ToArray())) |> Result.isOk)
            | Some identity, Int64ConstantContract value -> BuiltinTypeIdentity.signedConstantFits identity value
            | Some identity, UnsignedConstantContract value -> BuiltinTypeIdentity.unsignedConstantFits identity value
            | None, UnsignedConstantContract bits ->
                match Map.tryFind typeKey byKey with
                | Some { Shape = TypeDeclaration { Kind = FlagsEnumContract
                                                   IntegerRepresentation = Some integerKey
                                                   Cases = cases } } ->
                    let allBits =
                        cases
                        |> List.choose (fun case ->
                            match case.FlagsRole, case.DiscriminantBits with
                            | FlagsAtom, Some atom -> Some atom
                            | _ -> None)
                        |> List.fold (|||) 0UL

                    let inWidth =
                        match BuiltinTypeIdentity.tryParseStableKey (StableKey.value integerKey) with
                        | Some identity when identity <> BuiltinTypeIdentity.Rune ->
                            BuiltinTypeIdentity.unsignedConstantFits identity bits
                        | _ -> false

                    inWidth && (bits &&& ~~~allBits) = 0UL
                | _ -> false
            | _ -> false

        let scopedConstantBudget = Meta.constantBudget ()

        let scopedConstant allowed evidence typeKey value =
            validConstant typeKey value
            && (match value with
                | ScalarRecipeConstantContract key ->
                    match Map.tryFind key byKey with
                    | Some { Shape = TypeDeclaration { Kind = ScalarConstantArgumentContract term } } ->
                        let pending = Stack<StableKey>(scalarConstantDependencies term)
                        let visited = HashSet<StableKey>()
                        let mutable valid = true
                        let mutable work = 0

                        while pending.Count > 0 && valid do
                            work <- work + 1

                            if work > 65536 then
                                valid <- false
                            else
                                let key = pending.Pop()

                                if visited.Add key then
                                    if declaredGenericKeys.Contains key && not (Set.contains key allowed) then
                                        valid <- false
                                    else
                                        match
                                            Map.tryFind key applicationsByKey,
                                            Map.tryFind key fixedArraysByKey,
                                            Map.tryFind key byKey
                                        with
                                        | Some application, _, _ -> List.iter pending.Push application.ArgumentKeys
                                        | _, Some array, _ ->
                                            List.iter
                                                pending.Push
                                                (array.ElementTypeKey :: extentDependencies array.Length)
                                        | _,
                                          _,
                                          Some { Shape = TypeDeclaration { Kind = ScalarConstantArgumentContract nested } } ->
                                            List.iter pending.Push (scalarConstantDependencies nested)
                                        | _, _, Some { Shape = TypeDeclaration { Kind = TupleContract elements } } ->
                                            List.iter pending.Push elements
                                        | _,
                                          _,
                                          Some { Shape = TypeDeclaration { Kind = CallableTypeContract(_,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _,
                                                                                                       parameters,
                                                                                                       result,
                                                                                                       failure,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _,
                                                                                                       _) } } ->
                                            List.iter pending.Push (parameters @ [ result ] @ Option.toList failure)
                                        | _ -> ()

                        valid
                        && (normalizeScalarConstantWithEvidenceIndexed
                                byKey
                                applicationsByKey
                                fixedArraysByKey
                                scopedConstantBudget
                                resolveRelation
                                declarations
                                typeApplications
                                fixedArrays
                                conformances
                                constantParameterTypes
                                Map.empty
                                scalarConstants
                                term
                                (Some evidence)
                            |> function
                                | Ok _ -> true
                                | Error _ -> false)
                    | _ -> false
                | _ -> true)

        // `copyBound` is the declaration's own scope (declarationCopyBound); an interface
        // method's rows stay abstract, so it has none.
        let validDispositions
            (declaration: DeclarationContract)
            (copyBound: CopyBounds<StableKey>)
            (failureType: StableKey option)
            (parameters: ParameterContract list)
            (rows: (int * TakeFailureDispositionContract list) list)
            =
            let takeIndices =
                parameters
                |> List.map (fun parameter -> parameter.Mode, parameter.TypeKey)
                |> OwnershipObligations.takeFailureDispositionIndices
                    (dispositionCopyUnder copyBound)
                    failureType.IsSome

            let validDisposition parameterType =
                validDispositionCategory
                    (validType declaration)
                    (fun key ->
                        Map.tryFind key byKey
                        |> Option.exists (fun target ->
                            match target.Shape with
                            | FunctionDeclaration function' -> function'.FailureType.IsNone
                            | _ -> false))
                    (fun key ->
                        Map.tryFind key byKey
                        |> Option.exists (fun target ->
                            match target.Shape with
                            | TypeDeclaration { Kind = CallableTypeContract(_,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            Take,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _) } -> true
                            | _ -> false))
                    declaration.GenericCapsule.IsSome
                    parameterType

            rows |> List.map fst = takeIndices
            && rows = (rows |> List.distinct |> List.sort)
            && (rows
                |> List.forall (fun (index, dispositions) ->
                    List.contains index takeIndices
                    && not dispositions.IsEmpty
                    && dispositions = (dispositions |> List.distinct |> List.sort)
                    && (dispositions |> List.forall (validDisposition parameters[index].TypeKey))))

        let validAuthenticatedTypeShape (declaration: DeclarationContract) (type': TypeDeclarationContract) =
            match AuthenticatedTypeIdentity.tryStableKey (StableKey.value declaration.DeclarationKey) with
            | None -> true
            | Some identity ->
                let expected = AuthenticatedTypeIdentity.shape identity
                let parameters = type'.GenericParameters |> List.map snd

                let parameter index = parameters |> List.tryItem index

                let fields =
                    type'.Fields
                    |> List.map (fun field ->
                        expected.Fields
                        |> List.tryFindIndex (fst >> (=) field.Name)
                        |> Option.bind (fun fieldIndex ->
                            match expected.Fields[fieldIndex] with
                            | _, GenericArgument parameterIndex ->
                                parameter parameterIndex
                                |> Option.filter ((=) field.TypeKey)
                                |> Option.map (fun _ -> field.Name)
                            | _, BuiltinField identity ->
                                if
                                    BuiltinTypeIdentity.tryParseStableKey (StableKey.value field.TypeKey) = Some
                                        identity
                                then
                                    Some field.Name
                                else
                                    None))

                let cases =
                    type'.Cases
                    |> List.map (fun case' ->
                        expected.Cases
                        |> List.tryFind (fst >> (=) case'.Name)
                        |> Option.bind (fun (_, parameterIndexes) ->
                            if case'.Fields.Length <> parameterIndexes.Length then
                                None
                            else
                                List.zip case'.Fields parameterIndexes
                                |> List.forall (fun (field, parameterIndex) ->
                                    parameter parameterIndex = Some field.TypeKey)
                                |> fun valid -> if valid then Some case'.Name else None))

                type'.GenericParameters |> List.map fst = expected.GenericParameters
                && (match expected.Kind, type'.Kind with
                    | AuthenticatedStruct, StructContract
                    | AuthenticatedUnion, UnionContract
                    | AuthenticatedEnum, EnumContract -> true
                    | AuthenticatedOpaque, OpaqueContract payload ->
                        BuiltinTypeIdentity.tryParseStableKey (StableKey.value payload) = Some BuiltinTypeIdentity.I32
                    | _ -> false)
                && not type'.Sealed
                && not type'.InlineOpaque
                && type'.Representation.IsNone
                && not type'.MoveOnlyRoot
                && not type'.MustDropRoot
                && not type'.NoSendRoot
                && not type'.NoSuspendRoot
                && fields = (expected.Fields |> List.map (fst >> Some))
                && cases = (expected.Cases |> List.map (fst >> Some))

        let scalarBudget = Meta.constantBudget ()

        let scalarTerms =
            byKey
            |> Map.toList
            |> List.choose (fun (key, declaration) ->
                match declaration.Shape with
                | TypeDeclaration { Kind = ScalarConstantArgumentContract term } -> Some(key, term)
                | _ -> None)
            |> Map.ofList

        let canonicalScalar term =
            normalizeScalarConstant
                scalarBudget
                resolveRelation
                declarations
                typeApplications
                fixedArrays
                conformances
                constantParameterTypes
                Map.empty
                scalarTerms
                term
            |> Result.map ((=) term)
            |> Result.defaultValue false

        let validOpaqueAccess (declaration: DeclarationContract) =
            let ownerType key =
                Map.tryFind key byKey
                |> Option.bind (fun owner ->
                    if owner.ModuleKey <> declaration.ModuleKey then
                        None
                    else
                        match owner.Shape with
                        | TypeDeclaration type' when
                            type'.Sealed
                            || (match type'.Kind with
                                | OpaqueContract _
                                | OpaqueInlineContract -> true
                                | _ -> false)
                            ->
                            Some type'
                        | _ -> None)

            let fieldSegment index name =
                match name with
                | "" -> $"item{index}"
                | "<representation>" -> "representation"
                | name -> name

            let fieldKeys owner (type': TypeDeclarationContract) =
                let fieldKeysFor owner =
                    let productFields =
                        match type'.Kind with
                        | OpaqueContract _ -> [ $"{StableKey.value owner}/field/Value" ]
                        | _ ->
                            type'.Fields
                            |> List.mapi (fun index field ->
                                let segment =
                                    match type'.Kind with
                                    | OpaqueInlineContract -> $"Item{index + 1}"
                                    | _ -> fieldSegment index field.Name

                                $"{StableKey.value owner}/field/{segment}")

                    let caseFields =
                        type'.Cases
                        |> List.collect (fun case ->
                            case.Fields
                            |> List.mapi (fun index field ->
                                $"{StableKey.value owner}/case/{case.Name}/field/{fieldSegment index field.Name}"))

                    productFields @ caseFields

                Set.ofList (fieldKeysFor owner)

            function
            | None -> true
            | Some access ->
                let valid =
                    access.Construction |> List.distinct = access.Construction
                    && access.Fields |> List.distinct = access.Fields
                    && access.Operations |> List.distinct = access.Operations
                    && access.Construction |> List.forall (ownerType >> Option.isSome)
                    && access.Fields
                       |> List.forall (fun (owner, field) ->
                           ownerType owner
                           |> Option.exists (fun type' -> Set.contains (StableKey.value field) (fieldKeys owner type')))
                    && access.Operations
                       |> List.forall (fun (owner, field, mode, operation) ->
                           (mode = OpaqueDirect || mode = OpaqueView || mode = OpaqueMutView)
                           && (operation = AccessLook || operation = AccessChange || operation = AccessTake)
                           && (ownerType owner
                               |> Option.exists (fun type' ->
                                   Set.contains (StableKey.value field) (fieldKeys owner type'))))

                valid

        let shapeProblem (declaration: DeclarationContract) =
            match declaration.Shape with
            | TypeDeclaration type' ->
                let finiteScalarProblem =
                    let cases =
                        type'.Cases
                        |> List.map (fun case ->
                            ({ DiscriminantBits = case.DiscriminantBits
                               FlagsRole = case.FlagsRole
                               HasFields = not case.Fields.IsEmpty }
                            : FiniteScalarAdmission.CaseFact))

                    let shape =
                        type'.IntegerRepresentation
                        |> Option.bind (fun key ->
                            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)
                            |> Option.bind FiniteScalarAdmission.builtinShape)

                    if
                        FiniteScalarAdmission.invalidProjected
                            (match type'.Kind with
                             | EnumContract -> true
                             | _ -> false)
                            (match type'.Kind with
                             | FlagsEnumContract -> true
                             | _ -> false)
                            type'.IntegerRepresentation.IsSome
                            shape
                            cases
                    then
                        Some "BKI241 invalid finite-scalar facts"
                    else
                        match type'.Kind with
                        | EnumContract
                        | FlagsEnumContract when type'.Cases |> List.forall (fun case -> case.Fields.IsEmpty) ->
                            let memberConstant name =
                                StableKey.create (StableKey.value declaration.DeclarationKey + "/member/" + name)
                                |> Result.toOption
                                |> Option.bind (fun key -> Map.tryFind key byKey)

                            let expectedCount =
                                uint64 (
                                    match type'.Kind with
                                    | FlagsEnumContract ->
                                        type'.Cases
                                        |> List.filter (fun case -> case.FlagsRole = FlagsAtom)
                                        |> List.length
                                    | _ -> type'.Cases.Length
                                )

                            let countProblem =
                                match memberConstant "Count" with
                                | None -> None
                                | Some { Shape = ConstantDeclaration(typeKey, UnsignedConstantContract n) } when
                                    n = expectedCount
                                    && BuiltinTypeIdentity.tryParseStableKey (StableKey.value typeKey) = Some
                                        BuiltinTypeIdentity.USize
                                    ->
                                    None
                                | Some _ -> Some "BKI241 invalid finite-scalar facts"

                            let flagsIdentityProblem =
                                match type'.Kind with
                                | FlagsEnumContract ->
                                    let allBits =
                                        type'.Cases
                                        |> List.choose (fun case ->
                                            match case.FlagsRole, case.DiscriminantBits with
                                            | FlagsAtom, Some atom -> Some atom
                                            | _ -> None)
                                        |> List.fold (|||) 0UL

                                    let pin name expected =
                                        match memberConstant name with
                                        | None -> None
                                        | Some { Shape = ConstantDeclaration(typeKey, UnsignedConstantContract n) } when
                                            n = expected && typeKey = declaration.DeclarationKey
                                            ->
                                            None
                                        | Some _ -> Some "BKI241 invalid finite-scalar facts"

                                    pin "Empty" 0UL |> Option.orElseWith (fun () -> pin "All" allBits)
                                | _ -> None

                            countProblem |> Option.orElse flagsIdentityProblem
                        | _ -> None

                if finiteScalarProblem.IsSome then
                    finiteScalarProblem
                elif
                    not (validAuthenticatedTypeShape declaration type')
                    || type'.Fields
                       |> List.exists (fun field ->
                           (not (validName field.Name)
                            && (match type'.Kind with
                                | TupleContract _ -> false
                                | _ -> true))
                           || not (validType declaration field.TypeKey))
                    || type'.Cases
                       |> List.exists (fun case ->
                           not (validName case.Name)
                           || case.Fields
                              |> List.exists (fun field ->
                                  not (validName field.Name) || not (validType declaration field.TypeKey)))
                    || type'.GenericParameters
                       |> List.exists (fun (name, key) ->
                           not (validName name) || not (genericParameter declaration key))
                    // A generic type's own bounds (decision GC5) are ordinary constraint rows.
                    || type'.Constraints |> List.exists (validConstraint declaration >> not)
                    || (match type'.Kind with
                        | ScalarConstantArgumentContract term ->
                            not (
                                validScalarConstantWithSelection
                                    selectionValueType
                                    (fun key -> Map.tryFind key constantParameterTypes)
                                    term
                            )
                            || not (canonicalScalar term)
                            || declaration.DeclarationKey <> scalarConstantKey term
                            || declaration.ModuleKey
                               <> (StableKey.create "buk.structural" |> Result.defaultWith invalidOp)
                            || not type'.GenericParameters.IsEmpty
                            || type'.Representation.IsSome
                            || type'.MoveOnlyRoot
                            || type'.MustDropRoot
                            || type'.NoSendRoot
                            || type'.NoSuspendRoot
                            || not type'.Fields.IsEmpty
                            || not type'.Cases.IsEmpty
                            || not declaration.ConstantParameters.IsEmpty
                            || not declaration.ConstructorParameters.IsEmpty
                            || not declaration.Relations.IsEmpty
                            || declaration.CodeSymbol.IsSome
                        | OpaqueContract payload ->
                            not (validType declaration payload)
                            || type'.Sealed
                            || type'.InlineOpaque
                            || not type'.Fields.IsEmpty
                            || not type'.Cases.IsEmpty
                        | OpaqueInlineContract ->
                            type'.Representation.IsSome
                            || type'.Sealed
                            || not type'.InlineOpaque
                            || type'.Cases.Length <> 0
                            || type'.Fields.IsEmpty
                            || (type'.Fields
                                |> List.mapi (fun index field -> field.Name <> $"Item{index + 1}")
                                |> List.contains true)
                        | TupleContract elements ->
                            not (validCallableTypeIdentity declaration.DeclarationKey type'.Kind)
                            || type'.Representation.IsSome
                            || not type'.Cases.IsEmpty
                            || elements.Length <> type'.Fields.Length
                            || (elements |> List.exists (validType declaration >> not))
                            || (List.zip elements type'.Fields
                                |> List.mapi (fun index (element, field) ->
                                    field.Name <> string index || field.TypeKey <> element)
                                |> List.contains true)
                        | FailureSetContract members ->
                            not (validCallableTypeIdentity declaration.DeclarationKey type'.Kind)
                            || members.Length < 2
                            || (members |> List.distinct).Length <> members.Length
                            || members
                               <> (members
                                   |> List.sortWith (fun left right ->
                                       StringComparer.Ordinal.Compare(StableKey.value left, StableKey.value right)))
                            || members.Length <> type'.Cases.Length
                            || not type'.Fields.IsEmpty
                            || type'.Representation.IsSome
                            || type'.InlineOpaque
                            || (members |> List.exists (validType declaration >> not))
                            || (members.Length = type'.Cases.Length
                                && List.exists2
                                    (fun member' (case: CaseContract) ->
                                        case.Fields |> List.map (fun (field: FieldContract) -> field.TypeKey)
                                        <> [ member' ])
                                    members
                                    type'.Cases)
                        | CFunctionPointerContract(_, parameters, result) ->
                            not (validCallableTypeIdentity declaration.DeclarationKey type'.Kind)
                            || not (validType declaration result)
                            || (parameters |> List.exists (validType declaration >> not))
                        | CallableTypeContract(_,
                                               scoped,
                                               escaping,
                                               _,
                                               nonBlocking,
                                               _,
                                               _,
                                               invocation,
                                               modes,
                                               parameters,
                                               result,
                                               failure,
                                               _,
                                               effects,
                                               _,
                                               _) ->
                            let callableType key =
                                declaredType key || declaration.GenericCapsule.IsSome

                            not (validCallableTypeIdentity declaration.DeclarationKey type'.Kind)
                            || not (validEffectContract nonBlocking effects)
                            || scoped && escaping
                            || type'.MoveOnlyRoot <> (invocation = Take)
                            || modes.Length <> parameters.Length
                            || not (callableType result)
                            || (failure |> Option.exists (callableType >> not))
                            || (parameters |> List.exists (callableType >> not))
                        | _ ->
                            type'.InlineOpaque
                            || (type'.Sealed
                                && (match type'.Kind with
                                    | StructContract
                                    | UnionContract -> false
                                    | _ -> true)))
                then
                    Some "invalid typed declaration shape"
                else
                    None
            | ConstantDeclaration(typeKey, value) ->
                let invalidOwner =
                    if StableKey.isMember declaration.DeclarationKey then
                        match
                            tryExactProjectedOwner typeOwnerKeys declaration
                            |> Option.bind (fun key -> Map.tryFind key byKey)
                        with
                        | Some { Shape = TypeDeclaration _ } -> false
                        | _ -> true
                    else
                        StableKey.value declaration.DeclarationKey
                        <> StableKey.value declaration.ModuleKey + "/const/" + declaration.Name

                if
                    invalidOwner
                    || not (
                        scopedConstant
                            (tryExactProjectedOwner typeOwnerKeys declaration
                             |> Option.bind (fun owner -> Map.tryFind owner byKey)
                             |> Option.map (fun owner -> owner.ConstantParameters |> List.map fst |> Set.ofList)
                             |> Option.defaultValue Set.empty)
                            []
                            typeKey
                            value
                    )
                    || value = UnitConstantContract
                    || not declaration.ConstructorParameters.IsEmpty
                    || not declaration.Relations.IsEmpty
                    || declaration.GenericCapsule.IsSome
                    || declaration.CodeSymbol.IsSome
                then
                    Some "invalid constant declaration contract"
                else
                    None
            | TypeAliasDeclaration alias ->
                if
                    alias.GenericParameters
                    |> List.exists (fun (name, key) -> not (validName name) || not (genericParameter declaration key))
                    || (not (validType declaration alias.TargetTypeKey)
                        && constructorArity alias.TargetTypeKey |> Option.isNone)
                then
                    Some "invalid type alias contract"
                else
                    None
            | FunctionDeclaration function' ->
                let cleanupOwner =
                    tryExactProjectedOwner typeOwnerKeys declaration
                    |> Option.bind (fun owner ->
                        match Map.tryFind owner byKey, Map.tryFind owner applicationsByKey with
                        | Some { Shape = TypeDeclaration { MustDropRoot = true } }, _ -> Some owner
                        | _, Some application ->
                            match Map.tryFind application.TemplateKey byKey with
                            | Some { Shape = TypeDeclaration { MustDropRoot = true } } -> Some owner
                            | _ when
                                match
                                    BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey)
                                with
                                | Some BuiltinTypeIdentity.List
                                | Some BuiltinTypeIdentity.SmallList
                                | Some BuiltinTypeIdentity.SmallListIterator
                                | Some BuiltinTypeIdentity.OwnedArray
                                | Some BuiltinTypeIdentity.Shared
                                | Some BuiltinTypeIdentity.Weak -> true
                                | _ -> false
                                ->
                                Some owner
                            | _ -> None
                        | _ -> None)

                let dispositionsValid =
                    validDispositions
                        declaration
                        (declarationCopyBound declaration.DeclarationKey function'.Constraints)
                        function'.FailureType
                        function'.Parameters
                        function'.TakeFailureDispositions

                let cleanupValid =
                    not function'.IsCleanup
                    || (function'.HasReceiver
                        && function'.Parameters.Length = 1
                        && function'.Parameters.Head.Name = "self"
                        && function'.Parameters.Head.Role = Ordinary
                        && function'.Parameters.Head.Mode = Take
                        && (cleanupOwner
                            |> Option.exists (fun owner ->
                                owner = function'.Parameters.Head.TypeKey || declaration.GenericCapsule.IsSome))
                        && BuiltinTypeIdentity.tryParseStableKey (StableKey.value function'.ResultType) = Some
                            BuiltinTypeIdentity.Unit
                        && function'.FailureType.IsNone
                        && function'.NoAlloc
                        && not function'.MayPanic
                        && not function'.MayTrap
                        && function'.Execution = DirectContract)

                let primitiveValid =
                    match function'.CompilerPrimitive with
                    | None -> true
                    | Some primitive ->
                        let validate =
                            match primitive with
                            | SuspendExecution ->
                                CompilerPrimitiveContract.validSuspendExecution (
                                    BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.I32
                                )
                            | ProcessArgumentCount
                            | ProcessArgument ->
                                CompilerPrimitiveContract.validProcessArguments
                                    primitive
                                    (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.USize)
                                    (fun key ->
                                        StableKey.create key
                                        |> Result.toOption
                                        |> Option.bind (fun key -> Map.tryFind key applicationsByKey)
                                        |> Option.exists (fun application ->
                                            BuiltinTypeIdentity.tryParseStableKey (
                                                StableKey.value application.TemplateKey
                                            ) = Some BuiltinTypeIdentity.Span
                                            && application.HoleIndexes.IsEmpty
                                            && (match application.ArgumentKeys with
                                                | [ element ] ->
                                                    match
                                                        BuiltinTypeIdentity.tryParseStableKey (
                                                            StableKey.value element
                                                        )
                                                    with
                                                    | Some BuiltinTypeIdentity.U8
                                                    | Some BuiltinTypeIdentity.U16 -> true
                                                    | _ -> false
                                                | _ -> false)))

                        declaration.GenericCapsule.IsNone
                        && function'.Ffi.IsNone
                        && function'.ConcurrencyPrimitive.IsNone
                        && function'.RuntimeLinkRole.IsNone
                        && not function'.MayPanic
                        && (function'.MayTrap = (primitive = ProcessArgument))
                        && validate
                            { GenericArity = function'.GenericParameters.Length
                              OwnerType = tryExactProjectedOwner typeOwnerKeys declaration |> Option.map StableKey.value
                              IsCleanup = function'.IsCleanup
                              HasReceiver = function'.HasReceiver
                              UnsafeCallerObligation = function'.UnsafeCallerObligation
                              CExported = function'.CExported
                              ParameterRoles = function'.Parameters |> List.map _.Role
                              ParameterModes = function'.Parameters |> List.map _.Mode
                              ParameterTypes = function'.Parameters |> List.map (_.TypeKey >> StableKey.value)
                              ResultType = StableKey.value function'.ResultType
                              FailureType = function'.FailureType |> Option.map StableKey.value
                              Pure = function'.Pure
                              NoAlloc = function'.NoAlloc
                              NonBlocking = function'.NonBlocking
                              Effects = function'.Effects.Domains |> Set.ofList
                              Blocking = function'.Effects.Blocking
                              ActualExecution =
                                match function'.ActualExecution with
                                | DirectContract -> Direct
                                | SelectableContract -> Selectable
                                | SuspendingContract -> Suspending
                              PublishedExecution =
                                match function'.Execution with
                                | DirectContract -> Direct
                                | SelectableContract -> Selectable
                                | SuspendingContract -> Suspending
                              HasBody =
                                declaration.CodeSymbol.IsSome
                                || (declaration.GenericCapsule.IsSome
                                    && additionalCallables.Contains declaration.DeclarationKey) }

                let concurrencyPrimitiveValid =
                    let memberDeclaration =
                        tryExactProjectedOwner typeOwnerKeys declaration |> Option.isSome

                    let receiver mode =
                        memberDeclaration
                        && function'.HasReceiver
                        && (function'.Parameters
                            |> List.tryHead
                            |> Option.exists (fun parameter -> parameter.Mode = mode))

                    let common =
                        function'.CompilerPrimitive.IsNone
                        && function'.Ffi.IsNone
                        && not function'.CExported
                        && function'.RuntimeLinkRole.IsNone

                    match function'.ConcurrencyPrimitive with
                    | None -> true
                    | Some RuntimeHostEntry ->
                        common
                        && memberDeclaration
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                        && function'.GenerativeParameter.IsSome
                        && function'.ActualExecution = DirectContract
                        && function'.Execution = DirectContract
                    | Some MutexAcquire
                    | Some MutexScopedAcquire
                    | Some RwLockReadAcquire
                    | Some RwLockWriteAcquire
                    | Some RwLockScopedReadAcquire
                    | Some RwLockScopedWriteAcquire -> common && receiver Change && not function'.IsCleanup
                    | Some LockGuardRelease ->
                        common
                        && receiver Take
                        && function'.IsCleanup
                        && function'.Parameters.Length = 1
                    | Some RetainedCallbackFinish ->
                        common
                        && receiver Take
                        && function'.Parameters.Length = 1
                        && (not function'.IsCleanup
                            || (BuiltinTypeIdentity.tryParseStableKey (StableKey.value function'.ResultType) = Some
                                    BuiltinTypeIdentity.Unit
                                && function'.FailureType.IsNone))
                    | Some RetainedCallbackStart ->
                        common
                        && not memberDeclaration
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                    | Some RuntimeScopeSpawn -> common && receiver Change && not function'.IsCleanup
                    | Some StructuredCallbackScope ->
                        common
                        && not memberDeclaration
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                        && (function'.Parameters |> List.map _.Role) = [ Ordinary
                                                                         Ordinary
                                                                         UsingCapability
                                                                         StorageDestination ]
                        && (function'.Parameters |> List.map _.Mode) = [ Look; Take; Look; Look ]
                    | Some StructuredChildStart ->
                        common
                        && receiver Change
                        && not function'.IsCleanup
                        && (function'.Parameters |> List.map _.Mode) = [ Change; Take ]

                let generativeValid =
                    let owner = tryExactProjectedOwner typeOwnerKeys declaration

                    validProjectedGenerativeContract
                        declarations
                        typeApplications
                        fixedArrays
                        None
                        declaration.ConstructorParameters
                        owner
                        (function'.GenericParameters |> List.map snd)
                        function'.GenerativeParameter
                        function'.ConcurrencyPrimitive
                        function'.Parameters
                        function'.TakeFailureDispositions
                        function'.ResultType
                        function'.FailureType
                        function'.Constraints
                    && (function'.GenerativeParameter.IsNone || declaration.GenericCapsule.IsSome)
                    && (function'.GenerativeParameter.IsNone || owner.IsSome)

                let runtimeLinkValid =
                    let common =
                        declaration.GenericCapsule.IsNone
                        && function'.GenericParameters.IsEmpty
                        && function'.CompilerPrimitive.IsNone
                        && function'.ConcurrencyPrimitive.IsNone
                        && function'.Ffi.IsNone
                        && not function'.CExported
                        && not function'.UnsafeCallerObligation
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                        && function'.FailureType.IsNone
                        && function'.ActualExecution = DirectContract
                        && function'.Execution = DirectContract
                        && not (StableKey.isMember declaration.DeclarationKey)

                    match function'.RuntimeLinkRole with
                    | None -> true
                    | Some ForeignThreadStartSupport ->
                        common && (function'.Parameters |> List.map _.Mode) = [ Look; Look ]
                    | Some ForeignThreadJoinSupport ->
                        common
                        && (function'.Parameters |> List.map _.Mode) = [ Take ]
                        && BuiltinTypeIdentity.tryParseStableKey (StableKey.value function'.ResultType) = Some
                            BuiltinTypeIdentity.Bool

                // A capsule belongs to the package that declares it (decision CP2): a
                // republished generic of another package names neither a capsule nor a
                // native symbol. Ownership is checked before the contract itself.
                if declaration.GenericCapsule.IsSome && not (owned declaration.DeclarationKey) then
                    Some "BKI243 generic capsule is not declared by this package"
                elif
                    not function'.GenericParameters.IsEmpty
                    && declaration.CodeSymbol.IsSome
                    && not (owned declaration.DeclarationKey)
                then
                    Some "BKI243 a republished generic of another package names a native symbol"
                elif
                    not (validType declaration function'.ResultType)
                    || (function'.FailureType |> Option.exists (validType declaration >> not))
                    || not (validParameterRoles function'.Parameters)
                    || (function'.Parameters |> List.exists (validParameter declaration >> not))
                    || (function'.GenericParameters
                        |> List.exists (fun (name, key) ->
                            not (validName name) || not (genericParameter declaration key)))
                    || (function'.GenerativeParameter
                        |> Option.exists (fun marker ->
                            function'.GenericParameters |> List.exists (snd >> (=) marker) |> not))
                    || (function'.Constraints |> List.exists (validConstraint declaration >> not))
                    || (function'.HasReceiver
                        && (function'.Parameters.IsEmpty || function'.Parameters.Head.Name <> "self"))
                    || not (validEffectContract function'.NonBlocking function'.Effects)
                    || not (
                        validAccessSummary
                            declaration.GenericCapsule.IsNone
                            (function'.GenericParameters |> List.map snd)
                            function'.HasReceiver
                            function'.Parameters
                            function'.Accesses
                    )
                    || (declaration.GenericCapsule.IsNone && function'.OpaqueAccess.IsSome)
                    || not (validOpaqueAccess declaration function'.OpaqueAccess)
                    || not (
                        validLockOrderPathsIndexed
                            byKey
                            applicationsByKey
                            function'.HasReceiver
                            function'.Parameters
                            function'.LockOrder
                    )
                    || not dispositionsValid
                    || not cleanupValid
                    || not primitiveValid
                    || not concurrencyPrimitiveValid
                    || not generativeValid
                    || not runtimeLinkValid
                then
                    Some "invalid callable contract"
                elif declaration.GenericCapsule.IsSome && declaration.CodeSymbol.IsSome then
                    Some "generic callable has a native symbol"
                // A republished generic of another package: its owner's bundle publishes
                // the capsule.
                elif
                    declaration.GenericCapsule.IsNone
                    && declaration.CodeSymbol.IsNone
                    && not function'.GenericParameters.IsEmpty
                    && not (owned declaration.DeclarationKey)
                then
                    None
                elif
                    declaration.GenericCapsule.IsNone
                    && not (
                        additionalCallables.Contains declaration.DeclarationKey
                        && declaration.CodeSymbol.IsNone
                    )
                    && (match function'.CExported, function'.Ffi, declaration.CodeSymbol with
                        | true, None, Some symbol -> symbol <> declaration.Name
                        | true, _, _ -> true
                        | false, Some _, Some symbol ->
                            String.IsNullOrWhiteSpace symbol || symbol |> Seq.exists Char.IsControl
                        | false, Some _, None -> true
                        | false, None, symbol -> symbol <> Some(codeSymbol declaration.DeclarationKey))
                then
                    Some "invalid package-stable native symbol"
                else
                    None
            | InterfaceDeclaration interface' ->
                let associatedNames =
                    (interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name))
                    @ (interface'.AssociatedConstructors |> List.map (fun (name, _, _, _) -> name))
                    @ (interface'.AssociatedConsts |> List.map (fun (name, _, _) -> name))
                    @ (interface'.AssociatedRelations |> List.map fst)

                let methodNames = interface'.Methods |> List.map _.Name
                let memberPrefix = StableKey.value declaration.DeclarationKey + "/member/"
                let interfacePrefix = StableKey.value declaration.DeclarationKey

                let symbolicKeys =
                    interface'.SelfTypeKey :: (interface'.GenericParameters |> List.map snd)
                    @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                    @ (interface'.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))

                let canonicalSymbols =
                    StableKey.value interface'.SelfTypeKey = interfacePrefix + "/Self"
                    && (interface'.GenericParameters
                        |> List.forall (fun (name, key) -> StableKey.value key = interfacePrefix + "/parameter/" + name))
                    && (interface'.AssociatedTypes
                        |> List.forall (fun (name, key, _) ->
                            StableKey.value key = interfacePrefix + "/associated/" + name))
                    && (interface'.AssociatedConstructors
                        |> List.forall (fun (name, key, _, _) ->
                            StableKey.value key = interfacePrefix + "/associated/" + name))

                let defaultNoopValid =
                    not interface'.DefaultNoop
                    || (match interface'.GenericParameters, interface'.Methods with
                        | [ _, payload ], [ method' ] ->
                            not method'.HasReceiver
                            && method'.GenericParameters.IsEmpty
                            && method'.Parameters.Length = 1
                            && method'.Parameters.Head.Role = Ordinary
                            && method'.Parameters.Head.Mode = Take
                            && method'.Parameters.Head.TypeKey = payload
                            && BuiltinTypeIdentity.tryParseStableKey (StableKey.value method'.ResultType) = Some
                                BuiltinTypeIdentity.Unit
                            && method'.FailureType.IsNone
                            && method'.NoAlloc
                            && method'.NoPanic
                            && method'.NoTrap
                            && method'.Execution = DirectContract
                        | _ -> false)

                if not canonicalSymbols then
                    Some $"noncanonical interface symbolic identity: {declaration.Name}"
                elif symbolicKeys.Length <> (symbolicKeys |> Set.ofList |> Set.count) then
                    Some $"duplicate interface symbolic identity: {declaration.Name}"
                elif
                    not (genericParameter declaration interface'.SelfTypeKey)
                    || not defaultNoopValid
                    // An interface cannot require a structural predicate of its implementers (GC6).
                    || interface'.Constraints
                       |> List.exists (fun constraint' ->
                           BuiltinPredicateIdentity.isPredicateKey (StableKey.value constraint'.InterfaceKey))
                    || associatedNames.Length <> (associatedNames |> Set.ofList |> Set.count)
                    || methodNames.Length <> (methodNames |> Set.ofList |> Set.count)
                    || associatedNames |> List.exists (validName >> not)
                    || methodNames |> List.exists (validName >> not)
                    || interface'.AssociatedTypes
                       |> List.exists (fun (_, _, defaultType) ->
                           defaultType |> Option.exists (validType declaration >> not))
                    || interface'.AssociatedConstructors
                       |> List.exists (fun (_, key, arity, defaultType) ->
                           arity <= 0
                           || Map.tryFind key constructorParameterArities <> Some arity
                           || defaultType |> Option.exists (fun value -> constructorArity value <> Some arity))
                    || interface'.AssociatedConsts
                       |> List.exists (fun (_, typeKey, defaultValue) ->
                           not (validType declaration typeKey)
                           || defaultValue
                              |> Option.exists (
                                  scopedConstant
                                      (interface'.SelfTypeKey :: (interface'.GenericParameters |> List.map snd)
                                       |> Set.ofList)
                                      ({ SubjectTypeKey = interface'.SelfTypeKey
                                         InterfaceKey = declaration.DeclarationKey
                                         ArgumentTypeKeys = interface'.GenericParameters |> List.map snd }
                                       :: interface'.Constraints)
                                      typeKey
                                  >> not
                              ))
                    || interface'.Methods
                       |> List.exists (fun method' ->
                           StableKey.value method'.MemberKey <> memberPrefix + method'.Name
                           || not (validParameterRoles method'.Parameters)
                           || method'.Parameters
                              |> List.exists (fun parameter -> not (validParameter declaration parameter))
                           || not (validType declaration method'.ResultType)
                           || method'.FailureType |> Option.exists (validType declaration >> not)
                           || not (validEffectContract method'.NonBlocking method'.Effects)
                           || method'.GenericParameters
                              |> List.exists (fun (name, key) ->
                                  not (validName name) || not (genericParameter declaration key))
                           || method'.Constraints |> List.exists (validConstraint declaration >> not)
                           || not (
                               validDispositions
                                   declaration
                                   CopyBounds.concrete
                                   method'.FailureType
                                   method'.Parameters
                                   method'.TakeFailureDispositions
                           )
                           || method'.Relations |> List.exists (hasRelation >> not)
                           || not (validAccessSummary true [] method'.HasReceiver method'.Parameters method'.Accesses))
                then
                    Some "invalid typed interface contract"
                else
                    None

        let selectionEvidence =
            signatureSelectionEvidenceIndexed
                byKey
                applicationsByKey
                fixedArraysByKey
                scalarConstants
                constantParameterTypes
                (Meta.constantBudget ())
                resolveRelation
                declarations
                typeApplications
                fixedArrays
                conformances

        let constraintTypes constraints =
            constraints
            |> List.collect (fun (value: ConstraintContract) -> value.SubjectTypeKey :: value.ArgumentTypeKeys)

        let declarationSelectionEvidence (declaration: DeclarationContract) =
            let check parameters evidence roots =
                selectionEvidence (Set.ofList parameters) evidence roots

            match declaration.Shape with
            | TypeDeclaration { Kind = ScalarConstantArgumentContract _ }
            | TypeDeclaration { Kind = TupleContract _ }
            | TypeDeclaration { Kind = FailureSetContract _ }
            | TypeDeclaration { Kind = CallableTypeContract _ }
            | TypeDeclaration { Kind = CFunctionPointerContract _ } -> true
            | TypeDeclaration shape ->
                check
                    (List.map snd shape.GenericParameters)
                    []
                    ((shape.Fields @ (shape.Cases |> List.collect _.Fields)) |> List.map _.TypeKey)
            | TypeAliasDeclaration shape -> check (List.map snd shape.GenericParameters) [] [ shape.TargetTypeKey ]
            | FunctionDeclaration shape ->
                check
                    (List.map snd shape.GenericParameters)
                    shape.Constraints
                    ((shape.Parameters |> List.map _.TypeKey)
                     @ [ shape.ResultType ]
                     @ Option.toList shape.FailureType
                     @ constraintTypes shape.Constraints)
            | ConstantDeclaration _ -> true // scopedConstant checks the actual recipe.
            | InterfaceDeclaration shape ->
                let parameters = shape.SelfTypeKey :: (List.map snd shape.GenericParameters)

                let evidence =
                    { SubjectTypeKey = shape.SelfTypeKey
                      InterfaceKey = declaration.DeclarationKey
                      ArgumentTypeKeys = List.map snd shape.GenericParameters }
                    :: shape.Constraints

                let defaults =
                    (shape.AssociatedTypes |> List.choose (fun (_, _, value) -> value))
                    @ (shape.AssociatedConstructors |> List.choose (fun (_, _, _, value) -> value))

                check parameters evidence (defaults @ constraintTypes shape.Constraints)
                && (shape.Methods
                    |> List.forall (fun method' ->
                        check
                            (parameters @ List.map snd method'.GenericParameters)
                            (evidence @ method'.Constraints)
                            ((method'.Parameters |> List.map _.TypeKey)
                             @ [ method'.ResultType ]
                             @ Option.toList method'.FailureType
                             @ constraintTypes method'.Constraints)))

        let relationProblem =
            if relationsValid then
                None
            else
                Some "invalid relation companion"

        let declarationProblem =
            declarations
            |> List.tryPick (fun declaration ->
                let structuralType =
                    match declaration.Shape with
                    | TypeDeclaration { Kind = ScalarConstantArgumentContract _ }
                    | TypeDeclaration { Kind = TupleContract _ }
                    | TypeDeclaration { Kind = FailureSetContract _ }
                    | TypeDeclaration { Kind = CallableTypeContract _ }
                    | TypeDeclaration { Kind = CFunctionPointerContract _ } -> true
                    | _ -> false

                let genericKeys =
                    match declaration.Shape with
                    | ConstantDeclaration _ -> []
                    | TypeDeclaration shape -> shape.GenericParameters |> List.map snd
                    | TypeAliasDeclaration shape -> shape.GenericParameters |> List.map snd
                    | FunctionDeclaration shape -> shape.GenericParameters |> List.map snd
                    | InterfaceDeclaration shape ->
                        shape.SelfTypeKey
                        :: ((shape.GenericParameters |> List.map snd)
                            @ (shape.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                            @ (shape.Methods
                               |> List.collect (fun method' -> method'.GenericParameters |> List.map snd)))

                if
                    hasDuplicate fst declaration.ConstantParameters
                    || declaration.ConstantParameters
                       |> List.exists (fun (key, valueType) ->
                           not (List.contains key genericKeys)
                           || Map.containsKey key constructorParameterArities
                           || not (builtinType valueType)
                           || not (
                               validScalarConstant
                                   (fun parameter -> if parameter = key then Some valueType else None)
                                   { ValueTypeKey = valueType
                                     Kind = ScalarParameterContract key }
                           ))
                    || hasDuplicate fst declaration.ConstructorParameters
                    || declaration.ConstructorParameters
                       |> List.exists (fun (key, arity) -> arity <= 0 || not (List.contains key genericKeys))
                then
                    Some "invalid constructor parameter contract"
                elif not structuralType && not (validName declaration.Name) then
                    Some "invalid declaration name"
                // Decision SI6: a structural type has one package-independent identity.
                elif
                    structuralType
                    && declaration.ModuleKey
                       <> (StableKey.create "buk.structural" |> Result.defaultWith invalidOp)
                then
                    Some "structural type is projected under a package module"
                elif
                    match declaration.Shape with
                    // A republished member of another package's conformance keeps its
                    // owner in that package's bundle (decision CP2).
                    | FunctionDeclaration _ when StableKey.isMember declaration.DeclarationKey ->
                        tryExactProjectedOwner memberOwnerKeys declaration |> Option.isNone
                        && not (foreignConformanceMember declaration.DeclarationKey)
                    | _ -> false
                then
                    Some "function member identity does not match its exact owner and name"
                elif
                    not structuralType
                    && not (
                        (StableKey.value declaration.DeclarationKey)
                            .StartsWith(StableKey.value declaration.ModuleKey + "/", StringComparison.Ordinal)
                    )
                    && not (
                        applicationKeys
                        |> Seq.exists (fun application ->
                            (StableKey.value declaration.DeclarationKey)
                                .StartsWith(StableKey.value application + "/member/", StringComparison.Ordinal))
                    )
                then
                    Some
                        $"declaration is outside its module identity: declaration={StableKey.value declaration.DeclarationKey} module={StableKey.value declaration.ModuleKey}"
                elif declaration.Relations |> List.exists (hasRelation >> not) then
                    Some "missing relation companion"
                elif declaration.GenericCapsule |> Option.exists (hasGeneric >> not) then
                    Some
                        $"missing generic capsule: declaration={StableKey.value declaration.DeclarationKey} capsule={declaration.GenericCapsule |> Option.map ContentHash.value}"
                elif
                    declaration.CodeSymbol.IsSome
                    && not (
                        match declaration.Shape with
                        | FunctionDeclaration _ -> true
                        | _ -> false
                    )
                then
                    Some "non-callable declaration has a native symbol"
                else
                    shapeProblem declaration
                    |> Option.orElseWith (fun () ->
                        if declarationSelectionEvidence declaration then
                            None
                        else
                            Some "invalid signature scalar selection evidence")
                    |> Option.map (fun problem -> $"{problem}: {declaration.Name}"))

        let conformanceProblem =
            conformances
            |> List.tryPick (fun conformance ->
                let invalidConstantMetadata =
                    hasDuplicate fst conformance.ConstantParameters
                    || (conformance.ConstantParameters
                        |> List.exists (fun (key, valueType) ->
                            not (List.contains key conformance.GenericParameters)
                            || (conformance.ConstructorParameters |> List.exists (fst >> (=) key))
                            || not (
                                validScalarConstant
                                    (fun parameter -> if parameter = key then Some valueType else None)
                                    { ValueTypeKey = valueType
                                      Kind = ScalarParameterContract key }
                            )))

                let invalidFloatProtocol =
                    match
                        BuiltinTypeIdentity.tryParseStableKey (StableKey.value conformance.TargetTypeKey),
                        AuthenticatedProtocolIdentity.tryStableKey (StableKey.value conformance.InterfaceKey)
                    with
                    | Some(BuiltinTypeIdentity.F32 | BuiltinTypeIdentity.F64), Some protocol ->
                        not (AuthenticatedProtocolIdentity.admitsFloatTarget protocol)
                    | _ -> false

                if invalidFloatProtocol then
                    Some "IEEE float cannot conform to Eq or Ord"
                elif invalidConstantMetadata then
                    Some "invalid conformance scalar parameter contract"
                elif
                    not (
                        selectionEvidence
                            (Set.ofList conformance.GenericParameters)
                            ({ SubjectTypeKey = conformance.TargetTypeKey
                               InterfaceKey = conformance.InterfaceKey
                               ArgumentTypeKeys = conformance.InterfaceArguments }
                             :: conformance.Constraints)
                            (conformance.TargetTypeKey :: conformance.InterfaceArguments
                             @ constraintTypes conformance.Constraints
                             @ (conformance.AssociatedItems
                                |> List.choose (fun (_, value) ->
                                    match value with
                                    | AssociatedTypeContract key
                                    | AssociatedConstructorContract(_, key) -> Some key
                                    | _ -> None)))
                    )
                then
                    Some "invalid conformance signature scalar selection evidence"
                else
                    match Map.tryFind conformance.InterfaceKey byKey with
                    | Some { Shape = InterfaceDeclaration interface' } when
                        interface'.GenericParameters.Length <> conformance.InterfaceArguments.Length
                        ->
                        Some "conformance interface arity mismatch"
                    | Some { Shape = InterfaceDeclaration interface' } ->
                        let associated = conformance.AssociatedItems |> Map.ofList

                        let members =
                            conformance.MemberBindings
                            |> List.map (fun binding -> binding.Slot, binding.Target)
                            |> Map.ofList

                        let substitution =
                            [ yield interface'.SelfTypeKey, conformance.TargetTypeKey
                              yield!
                                  List.zip
                                      (interface'.GenericParameters |> List.map snd)
                                      conformance.InterfaceArguments
                              yield!
                                  interface'.AssociatedTypes
                                  |> List.choose (fun (name, key, _) ->
                                      match Map.tryFind name associated with
                                      | Some(AssociatedTypeContract value) -> Some(key, value)
                                      | _ -> None)
                              yield!
                                  interface'.AssociatedConstructors
                                  |> List.choose (fun (name, key, _, _) ->
                                      match Map.tryFind name associated with
                                      | Some(AssociatedConstructorContract(_, value)) -> Some(key, value)
                                      | _ -> None) ]
                            |> Map.ofList

                        let substitute key =
                            Map.tryFind key substitution |> Option.defaultValue key

                        let requiredAssociated =
                            (interface'.AssociatedTypes
                             |> List.map (fun (name, _, _) -> name, "type", None, None))
                            @ (interface'.AssociatedConstructors
                               |> List.map (fun (name, _, arity, _) -> name, "constructor", None, Some arity))
                            @ (interface'.AssociatedConsts
                               |> List.map (fun (name, typeKey, _) -> name, "const", Some typeKey, None))
                            @ (interface'.AssociatedRelations
                               |> List.map (fun (name, _) -> name, "relation", None, None))
                            |> List.map (fun (name, kind, typeKey, arity) -> name, (kind, typeKey, arity))
                            |> Map.ofList

                        let conformanceType key =
                            concreteType key || (conformance.GenericParameters |> List.contains key)

                        let associatedValid =
                            associated.Count = requiredAssociated.Count
                            && requiredAssociated
                               |> Map.forall (fun name (kind, typeKey, arity) ->
                                   match kind, typeKey, arity, Map.tryFind name associated with
                                   | "type", _, _, Some(AssociatedTypeContract key) -> conformanceType key
                                   | "constructor", _, Some expected, Some(AssociatedConstructorContract(actual, key)) ->
                                       actual = expected
                                       && (constructorArity key = Some expected
                                           || conformance.ConstructorParameters |> List.contains (key, expected))
                                   | "const", Some expected, _, Some(AssociatedConstContract value) ->
                                       scopedConstant
                                           (conformance.GenericParameters |> Set.ofList)
                                           ({ SubjectTypeKey = conformance.TargetTypeKey
                                              InterfaceKey = conformance.InterfaceKey
                                              ArgumentTypeKeys = conformance.InterfaceArguments }
                                            :: conformance.Constraints)
                                           (substitute expected)
                                           value
                                   | "relation", _, _, Some(AssociatedRelationContract hash) -> hasRelation hash
                                   | _ -> false)

                        let membersValid =
                            members.Count = interface'.Methods.Length
                            && interface'.Methods
                               |> List.forall (fun method' ->
                                   match Map.tryFind method'.MemberKey members with
                                   | Some bound ->
                                       match Map.tryFind bound byKey with
                                       | Some { Shape = FunctionDeclaration _ } -> true
                                       | _ -> additionalCallables.Contains bound
                                   | None -> false)

                        let selfKindValid =
                            match Map.tryFind interface'.SelfTypeKey constructorParameterArities with
                            | Some arity -> constructorArity conformance.TargetTypeKey = Some arity
                            | None -> concreteType conformance.TargetTypeKey

                        let constraintsValid =
                            (conformance.Constraints.IsEmpty
                             || applicationsByKey.ContainsKey conformance.TargetTypeKey)
                            && (conformance.Constraints
                                |> List.forall (fun prerequisite ->
                                    (conformance.GenericParameters
                                     |> List.exists (fun key -> key = prerequisite.SubjectTypeKey))
                                    && (match Map.tryFind prerequisite.InterfaceKey byKey with
                                        | Some { Shape = InterfaceDeclaration required } ->
                                            required.GenericParameters.Length = prerequisite.ArgumentTypeKeys.Length
                                        // A structural predicate row takes no arguments (decision GC4).
                                        | None when
                                            BuiltinPredicateIdentity.isPredicateKey (
                                                StableKey.value prerequisite.InterfaceKey
                                            )
                                            ->
                                            prerequisite.ArgumentTypeKeys.IsEmpty
                                        | _ -> false)))

                        let interfaceArgumentsValid =
                            interface'.GenericParameters.Length = conformance.InterfaceArguments.Length
                            && (List.zip interface'.GenericParameters conformance.InterfaceArguments
                                |> List.forall (fun ((_, parameter), argument) ->
                                    match Map.tryFind parameter constructorParameterArities with
                                    | Some arity -> constructorArity argument = Some arity
                                    | None ->
                                        match Map.tryFind parameter constantParameterTypes with
                                        | Some expected -> constantType argument = Some expected
                                        | None ->
                                            conformanceType argument
                                            && not (
                                                conformance.ConstructorParameters |> List.exists (fst >> (=) argument)
                                            )
                                            && not (
                                                conformance.ConstantParameters |> List.exists (fst >> (=) argument)
                                            )))

                        if not selfKindValid then
                            Some "conformance target type is not declared"
                        elif not constraintsValid then
                            Some "invalid conformance prerequisites"
                        elif conformance.InterfaceArguments.Length <> interface'.GenericParameters.Length then
                            Some "conformance interface arity mismatch"
                        elif not interfaceArgumentsValid then
                            Some "conformance interface argument type is not declared"
                        elif not associatedValid then
                            Some "invalid conformance associated items"
                        elif not membersValid then
                            Some
                                $"invalid conformance member bindings: {StableKey.value conformance.ConformanceKey} members={members
                                                                                                                             |> Map.toList
                                                                                                                             |> List.map (fun (slot, bound) -> StableKey.value slot, StableKey.value bound, Map.containsKey bound byKey)} required={interface'.Methods
                                                                                                                                                                                                                                                    |> List.map (fun method' -> StableKey.value method'.MemberKey)}"
                        else
                            None
                    | _ -> Some "conformance interface is not declared")


        let associatedSlots =
            declarations
            |> List.collect (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration interface' ->
                    interface'.AssociatedTypes |> List.map (fun (_, slot, _) -> slot, interface')
                | _ -> [])
            |> Map.ofList

        let applicationProblem =
            typeApplications
            |> List.tryPick (fun (application: TypeApplicationContract) ->
                let parameterKinds =
                    match BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) with
                    | Some identity when BuiltinTypeIdentity.arity identity > 0 ->
                        Some(List.replicate (BuiltinTypeIdentity.arity identity) None)
                    | _ ->
                        match Map.tryFind application.TemplateKey constructorParameterArities with
                        | Some arity -> Some(List.replicate arity None)
                        | None when Map.containsKey application.TemplateKey associatedSlots ->
                            let interface' = associatedSlots[application.TemplateKey]
                            Some(List.replicate (interface'.GenericParameters.Length + 1) None)
                        | None ->
                            Map.tryFind application.TemplateKey byKey
                            |> Option.bind (fun declaration ->
                                match declaration.Shape with
                                | TypeDeclaration type' when not type'.GenericParameters.IsEmpty ->
                                    type'.GenericParameters
                                    |> List.map (fun (_, key) -> Map.tryFind key constructorParameterArities)
                                    |> Some
                                | _ -> None)

                let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                let canonicalHoles =
                    application.HoleIndexes = (application.HoleIndexes |> List.distinct |> List.sort)
                    && application.HoleIndexes
                       |> List.forall (fun index -> index >= 0 && index < length)

                let arguments = Queue<StableKey>(application.ArgumentKeys)
                let holes = application.HoleIndexes |> Set.ofList

                let slots =
                    if canonicalHoles then
                        [ 0 .. length - 1 ]
                        |> List.map (fun index ->
                            if holes.Contains index then
                                None
                            else
                                Some(arguments.Dequeue()))
                        |> Some
                    else
                        None

                let constantSlots =
                    Map.tryFind application.TemplateKey byKey
                    |> Option.map (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration shape ->
                            shape.GenericParameters
                            |> List.map (snd >> fun key -> Map.tryFind key constantParameterTypes)
                        | _ -> [])
                    |> Option.defaultValue (
                        if associatedSlots.ContainsKey application.TemplateKey then
                            None
                            :: (associatedSlots[application.TemplateKey].GenericParameters
                                |> List.map (snd >> fun key -> Map.tryFind key constantParameterTypes))
                        else
                            List.replicate length None
                    )

                let scalarKindsValid =
                    match slots with
                    | Some slots when constantSlots.Length = slots.Length ->
                        List.zip constantSlots slots
                        |> List.forall (function
                            | _, None -> true
                            | Some expected, Some argument -> constantType argument = Some expected
                            | None, Some argument -> constantType argument |> Option.isNone)
                    | _ -> false

                let kindValid =
                    scalarKindsValid
                    && (match parameterKinds, slots with
                        | Some kinds, Some slots when kinds.Length = slots.Length ->
                            List.zip kinds slots
                            |> List.forall (function
                                | _, None -> true
                                | Some expectedArity, Some argument -> constructorArity argument = Some expectedArity
                                | None, Some argument ->
                                    constructorArity argument |> Option.isNone
                                    && (declaredType argument || constantType argument |> Option.isSome))
                        | _ -> false)

                let expectedIdentity =
                    slots
                    |> Option.map (fun slots ->
                        if application.HoleIndexes.IsEmpty then
                            typeApplicationKey application.TemplateKey application.ArgumentKeys
                        else
                            typeConstructorKey application.TemplateKey slots)

                if
                    not canonicalHoles
                    || (Map.containsKey application.TemplateKey associatedSlots
                        && not application.HoleIndexes.IsEmpty)
                    || Some application.TypeKey <> expectedIdentity
                    || not kindValid
                then
                    let declaredGenerics = additionalTypes |> Seq.map StableKey.value |> Seq.toList

                    Some
                        $"invalid type application '{StableKey.value application.TypeKey}' from '{StableKey.value application.TemplateKey}': arguments={application.ArgumentKeys
                                                                                                                                                        |> List.map (fun key -> StableKey.value key, declaredType key)} holes={application.HoleIndexes} kinds={parameterKinds} canonical={canonicalHoles} identity={Some application.TypeKey = expectedIdentity} kind={kindValid} declaredGenerics={declaredGenerics}"
                else
                    None)

        let fixedArrayProblem =
            fixedArrays
            |> List.tryPick (fun array ->
                if
                    array.TypeKey <> fixedArrayKey array.ElementTypeKey array.Length
                    || not (declaredType array.ElementTypeKey)
                    || (match array.Length with
                        | KnownExtentContract _ -> false
                        | DependentExtentContract key ->
                            constantType key
                            <> Some(
                                StableKey.create (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.USize)
                                |> Result.defaultWith invalidOp
                            ))
                then
                    Some "invalid fixed-array type"
                else
                    None)

        let mutable conformanceMatchWork = 0

        let chargeConformanceMatch () =
            conformanceMatchWork <- conformanceMatchWork + 1

            if conformanceMatchWork > 1048576 then
                invalidOp "BND001 projection conformance matching exceeds the admitted work budget"

        let replayConformanceMatch charges =
            if charges <= 1048576 - conformanceMatchWork then
                conformanceMatchWork <- conformanceMatchWork + charges
            else
                // The original solver stops at the first visit past the bound.
                conformanceMatchWork <- 1048577
                invalidOp "BND001 projection conformance matching exceeds the admitted work budget"

        let conformanceMatchChildren = conformanceMatchChildren applicationsByKey

        let conformanceBindingsCore (general: ConformanceContract) (specific: ConformanceContract) =
            if
                general.InterfaceKey <> specific.InterfaceKey
                || general.InterfaceArguments.Length <> specific.InterfaceArguments.Length
            then
                None
            else
                let parameters = general.GenericParameters |> Set.ofList

                SemanticTypeGraph.tryMatchPairs
                    chargeConformanceMatch
                    parameters
                    conformanceMatchChildren
                    ((general.TargetTypeKey, specific.TargetTypeKey)
                     :: List.zip general.InterfaceArguments specific.InterfaceArguments)

        let conformanceBindings general specific =
            comparisonWithReplay
                (fun () -> conformanceMatchWork)
                replayConformanceMatch
                (pairMemo _.Bindings general specific)
                (struct (general.ConformanceKey, specific.ConformanceKey))
                (fun () -> conformanceBindingsCore general specific)

        let conformanceSubsumes general specific =
            conformanceBindings general specific |> Option.isSome

        let specializationContractMatches (parent: ConformanceContract) (child: ConformanceContract) =
            match conformanceBindings parent child with
            | None -> false
            | Some bindings ->
                let rec substitute visiting key =
                    match Map.tryFind key bindings with
                    | Some value when not (Set.contains key visiting) -> substitute (Set.add key visiting) value
                    | _ ->
                        match Map.tryFind key applicationsByKey with
                        | Some application ->
                            if application.HoleIndexes.IsEmpty then
                                typeApplicationKey
                                    (substitute (Set.add key visiting) application.TemplateKey)
                                    (application.ArgumentKeys |> List.map (substitute (Set.add key visiting)))
                            else
                                let holes = application.HoleIndexes |> Set.ofList
                                let supplied = Queue<StableKey>(application.ArgumentKeys)
                                let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                                typeConstructorKey
                                    (substitute (Set.add key visiting) application.TemplateKey)
                                    [ for index in 0 .. length - 1 do
                                          if holes.Contains index then
                                              yield None
                                          else
                                              yield Some(substitute (Set.add key visiting) (supplied.Dequeue())) ]
                        | None -> key

                let normalize =
                    function
                    | AssociatedTypeContract key -> AssociatedTypeContract(substitute Set.empty key)
                    | AssociatedConstructorContract(arity, key) ->
                        AssociatedConstructorContract(arity, substitute Set.empty key)
                    | value -> value

                (parent.AssociatedItems
                 |> List.map (fun (name, value) -> name, normalize value)
                 |> Map.ofList) = (child.AssociatedItems |> Map.ofList)
                && (parent.MemberBindings |> List.map _.Slot |> Set.ofList) = (child.MemberBindings
                                                                               |> List.map _.Slot
                                                                               |> Set.ofList)

        let conformancesOverlapCore (left: ConformanceContract) (right: ConformanceContract) =
            if
                left.InterfaceKey <> right.InterfaceKey
                || left.InterfaceArguments.Length <> right.InterfaceArguments.Length
            then
                false
            else
                let variables =
                    Set.union (left.GenericParameters |> Set.ofList) (right.GenericParameters |> Set.ofList)

                let pending = Stack<StableKey * StableKey>()
                let visited = HashSet<StableKey * StableKey>()
                let mutable bindings = Map.empty
                let mutable matched = true
                let seen = HashSet<StableKey>()

                let resolve root =
                    seen.Clear()
                    let mutable current = root
                    let mutable following = true

                    while following && seen.Add current do
                        chargeConformanceMatch ()

                        match Map.tryFind current bindings with
                        | Some next -> current <- next
                        | None -> following <- false

                    current

                pending.Push(left.TargetTypeKey, right.TargetTypeKey)

                for pair in List.zip left.InterfaceArguments right.InterfaceArguments |> List.rev do
                    pending.Push pair

                while matched && pending.Count > 0 do
                    chargeConformanceMatch ()
                    let left, right = pending.Pop()
                    let left, right = resolve left, resolve right

                    if left = right || not (visited.Add((left, right))) then
                        ()
                    elif variables.Contains left then
                        bindings <- Map.add left right bindings
                    elif variables.Contains right then
                        bindings <- Map.add right left bindings
                    else
                        match conformanceMatchChildren left right with
                        | Some pairs ->
                            for pair in List.rev pairs do
                                pending.Push pair
                        | None -> matched <- false

                matched

        let conformancesOverlap left right =
            comparisonWithReplay
                (fun () -> conformanceMatchWork)
                replayConformanceMatch
                (pairMemo _.Overlaps left right)
                (struct (left.ConformanceKey, right.ConformanceKey))
                (fun () -> conformancesOverlapCore left right)

        let conformanceModule (key: StableKey) =
            match StableKey.firstStepOf [ "conformance" ] key with
            | Some(owner, _, _) -> StableKey.value owner
            | None -> StableKey.value key

        let specializationProblem =
            let buckets =
                conformances
                |> List.groupBy (fun conformance -> conformance.InterfaceKey, conformance.InterfaceArguments.Length)
                |> Map.ofList

            let mutable work = 0
            let mutable exceeded = false

            let charge action left right =
                work <- work + 1

                if work > 1048576 then
                    exceeded <- true
                    false
                else
                    action left right

            conformances
            |> List.tryPick (fun child ->
                if exceeded then
                    Some "conformance specialization exceeds the bounded work budget"
                else
                    let candidates =
                        Map.tryFind (child.InterfaceKey, child.InterfaceArguments.Length) buckets
                        |> Option.defaultValue []

                    let overlapping =
                        candidates
                        |> List.filter (fun candidate ->
                            candidate.ConformanceKey <> child.ConformanceKey
                            && charge conformancesOverlap candidate child)

                    let subsumes left right = charge conformanceSubsumes left right

                    let identical =
                        overlapping
                        |> List.exists (fun candidate -> subsumes candidate child && subsumes child candidate)

                    let ambiguous =
                        overlapping
                        |> List.exists (fun candidate -> not (subsumes candidate child || subsumes child candidate))

                    let parents =
                        overlapping
                        |> List.filter (fun parent -> subsumes parent child && not (subsumes child parent))
                        |> Specialization.immediateParents subsumes child

                    let expectedParent =
                        match parents with
                        | [ parent ] -> Some parent
                        | _ -> None

                    if exceeded then
                        Some "conformance specialization exceeds the bounded work budget"
                    elif identical || ambiguous || parents.Length > 1 then
                        Some "invalid or ambiguous specialization overlap"
                    elif expectedParent |> Option.map _.ConformanceKey <> child.ParentConformanceKey then
                        Some "invalid specialization parent"
                    elif
                        expectedParent
                        |> Option.exists (fun parent -> not (specializationContractMatches parent child))
                    then
                        Some "specialization contract mismatch"
                    elif
                        expectedParent
                        |> Option.exists (fun parent ->
                            conformanceModule parent.ConformanceKey
                            <> conformanceModule child.ConformanceKey)
                    then
                        Some "foreign specialization parent"
                    else
                        None)

        let cyclicStructuralType =
            let pending = Dictionary<StableKey, int>()
            let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()

            let structural key =
                applicationsByKey.ContainsKey key || fixedArraysByKey.ContainsKey key

            let add key dependencies =
                let dependencies = dependencies |> List.filter structural |> List.distinct
                pending[key] <- dependencies.Length

                for dependency in dependencies do
                    match dependents.TryGetValue dependency with
                    | true, values -> values.Add key
                    | false, _ -> dependents[dependency] <- ResizeArray([ key ])

            for KeyValue(key, (application: TypeApplicationContract)) in applicationsByKey do
                add key (application.TemplateKey :: application.ArgumentKeys)

            for KeyValue(key, array) in fixedArraysByKey do
                add key [ array.ElementTypeKey ]

            let ready =
                Queue<StableKey>(
                    pending
                    |> Seq.choose (fun pair -> if pair.Value = 0 then Some pair.Key else None)
                )

            let mutable completed = 0

            while ready.Count > 0 do
                let key = ready.Dequeue()
                completed <- completed + 1

                match dependents.TryGetValue key with
                | true, values ->
                    for dependent in values do
                        pending[dependent] <- pending[dependent] - 1

                        if pending[dependent] = 0 then
                            ready.Enqueue dependent
                | false, _ -> ()

            completed <> applicationsByKey.Count + fixedArraysByKey.Count

        match
            (if identityProblem then
                 Some "duplicate or colliding semantic identity"
             else
                 None)
            |> Option.orElse relationProblem
            |> Option.orElse declarationProblem
            |> Option.orElse applicationProblem
            |> Option.orElse fixedArrayProblem
            |> Option.orElse specializationProblem
            |> Option.orElse (
                if cyclicStructuralType then
                    Some "cyclic structural type"
                else
                    None
            )
            |> Option.orElse conformanceProblem
        with
        | Some problem when problem.StartsWith("BKI", StringComparison.Ordinal) -> Error(VerificationFailed problem)
        | Some problem -> Error(VerificationFailed $"BKI201 {problem}")
        | None -> Ok()

    let private verifySemanticIndexUsing
        prepareLookups
        publicComparisons
        (owner: StableKey)
        (resolveRelation: ContentHash -> Result<RelationSummary, BkiError>)
        hasRelation
        hasGeneric
        additionalTypes
        additionalCallables
        declarations
        typeApplications
        fixedArrays
        conformances
        =
        // Declaration keys are read by position, so one outside the key grammar is refused.
        match
            declarations
            |> List.tryFind (fun (declaration: DeclarationContract) ->
                not (StableKey.isDeclarationKey declaration.DeclarationKey))
        with
        | Some declaration ->
            Error(
                VerificationFailed
                    $"BKI249 declaration key '{StableKey.value declaration.DeclarationKey}' is outside the key grammar"
            )
        | None ->

            scalarDeclarationBudget declarations
            |> Result.bind (fun () ->
                verifySemanticIndexCore
                    prepareLookups
                    publicComparisons
                    owner
                    resolveRelation
                    hasRelation
                    hasGeneric
                    additionalTypes
                    additionalCallables
                    declarations
                    typeApplications
                    fixedArrays
                    conformances)

    /// Combined capsule inputs keep their original lists for duplicate checks and
    /// budget charging; immutable maps only replace repeated lookup preparation.
    let verifySemanticIndexIndexed byKey applicationsByKey fixedArraysByKey =
        verifySemanticIndexUsing (fun () -> byKey, applicationsByKey, fixedArraysByKey)

    let verifySemanticIndex
        publicComparisons
        owner
        resolveRelation
        hasRelation
        hasGeneric
        additionalTypes
        additionalCallables
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        conformances
        =
        verifySemanticIndexUsing
            (fun () ->
                (declarations
                 |> List.map (fun value -> value.DeclarationKey, value)
                 |> Map.ofList),
                (typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList),
                (fixedArrays |> List.map (fun value -> value.TypeKey, value) |> Map.ofList))
            publicComparisons
            owner
            resolveRelation
            hasRelation
            hasGeneric
            additionalTypes
            additionalCallables
            declarations
            typeApplications
            fixedArrays
            conformances
